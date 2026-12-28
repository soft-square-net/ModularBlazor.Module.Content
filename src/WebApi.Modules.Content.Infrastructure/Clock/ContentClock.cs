using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Clock;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Clock;

/// <summary>
/// One clock tick of a tenant at a time, across every replica of every pool that runs the module: a try-lock, so a
/// replica that does not get it skips the tenant for this tick (another one is running it).
/// </summary>
public interface IContentClockLock
{
    /// <summary>The lock, held until disposed; null when another replica holds it.</summary>
    Task<IAsyncDisposable?> TryAcquireAsync(TenantInfo tenant, CancellationToken ct);
}

/// <summary>The lock in the tenant's own database: the platform's advisory lock (as for migrations), without waiting.</summary>
public sealed class TenantDatabaseClockLock(TenantDatabases databases) : IContentClockLock
{
    public const string LockName = "content:clock";

    public Task<IAsyncDisposable?> TryAcquireAsync(TenantInfo tenant, CancellationToken ct)
    {
        var server = databases.ServerOf(tenant);
        var connection = server.Adapter.LockConnectionString(server.ConnectionString, databases.ConnectionString(tenant));
        return server.Adapter.TryLockAsync(connection, $"{tenant.DatabaseName}:{LockName}", ct);
    }
}

/// <summary>
/// The tenants the module serves on this replica: added when the module's tenant initializers have run for one
/// (registered after the migrations and the backfill), so the clock never queries a database that is not migrated yet.
/// </summary>
public sealed class ContentClockTenants : ITenantInitializer
{
    private readonly ConcurrentDictionary<string, bool> _ready = new(StringComparer.OrdinalIgnoreCase);

    public Task InitializeAsync(TenantInfo tenant, CancellationToken ct)
    {
        _ready[tenant.Id] = true;
        return Task.CompletedTask;
    }

    public bool IsReady(string tenantId) => _ready.ContainsKey(tenantId);
}

/// <summary>
/// The module's clock (a hosted service of the module's container, stopped on unload). Every
/// <see cref="ContentOptions.ClockInterval"/> it does the module's timed work for every active tenant it serves, under
/// <see cref="IContentClockLock"/>: it publishes due posts (<see cref="DuePublishing"/>), hands back reviews whose
/// reviewer lost the review right (<see cref="ReviewHandover"/>), both left to the workflow for the posts of its runs, and
/// ends expired content locks (<see cref="LockExpiry"/>). Each post is handled in a tenant scope of its own, so one that fails (a racing change,
/// say) is logged and tried again at the next tick without holding up the others; a tenant that fails likewise.
/// </summary>
public sealed class ContentClock(
    IServiceProvider services, ITenantDirectory tenants, ContentClockTenants ready, IContentClockLock locks,
    IOptions<ContentOptions> options, ILogger<ContentClock> log) : BackgroundService
{
    /// <summary>The due posts this replica has already warned about (it can't publish them), so each is named once.</summary>
    private readonly ConcurrentDictionary<(string Tenant, int Post), bool> _warned = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = options.Value.ClockInterval > TimeSpan.Zero ? options.Value.ClockInterval : TimeSpan.FromSeconds(15);
        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await RunOnceAsync(stoppingToken);
                }
                catch (Exception e) when (e is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    log.LogWarning(e, "The content clock's tick failed; retrying in {Interval}.", interval);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The module is unloading.
        }
    }

    /// <summary>One tick: every active tenant the module serves.</summary>
    public async Task RunOnceAsync(CancellationToken ct)
    {
        foreach (var tenant in tenants.All.Where(t => t.IsActive && ready.IsReady(t.Id)))
            await TickAsync(tenant, ct);
    }

    /// <summary>One tenant's tick, when this replica gets the tenant's lock. Never throws but on cancellation.</summary>
    public async Task TickAsync(TenantInfo tenant, CancellationToken ct)
    {
        try
        {
            await using var held = await locks.TryAcquireAsync(tenant, ct);
            if (held is null) return; // another replica runs this tenant's tick
            await PublishDueAsync(tenant, ct);
            await UnpublishDueAsync(tenant, ct);
            await ReleaseTranslationsDueAsync(tenant, ct);
            await WarnOfUnpublishableAsync(tenant, ct);
            await HandOverReviewsAsync(tenant, ct);
            await ReleaseExpiredLocksAsync(tenant, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.LogWarning(e, "The content clock could not run for tenant {Tenant}; it tries again at the next tick.", tenant.Id);
        }
    }

    private Task PublishDueAsync(TenantInfo tenant, CancellationToken ct) =>
        ForBatchesAsync(tenant, DuePublishing.BatchSize,
            (provider, after) => provider.GetRequiredService<DuePublishing>().DueAsync(after, ct),
            async ids =>
            {
                foreach (var id in ids)
                    await ForPostAsync(tenant, id, "publish", async provider =>
                    {
                        if (await provider.GetRequiredService<DuePublishing>().PublishAsync(id, ct))
                            log.LogInformation("Content clock, tenant {Tenant}: post {Post} was published as scheduled.", tenant.Id, id);
                    }, ct);
            }, ct);

    private Task UnpublishDueAsync(TenantInfo tenant, CancellationToken ct) =>
        ForBatchesAsync(tenant, DuePublishing.BatchSize,
            (provider, after) => provider.GetRequiredService<DuePublishing>().UnpublishDueAsync(after, ct),
            async ids =>
            {
                foreach (var id in ids)
                    await ForPostAsync(tenant, id, "take down", async provider =>
                    {
                        if (await provider.GetRequiredService<DuePublishing>().UnpublishAsync(id, ct))
                            log.LogInformation("Content clock, tenant {Tenant}: post {Post} was taken down at its set time.", tenant.Id, id);
                    }, ct);
            }, ct);

    private Task ReleaseTranslationsDueAsync(TenantInfo tenant, CancellationToken ct) =>
        ForBatchesAsync(tenant, DuePublishing.BatchSize,
            (provider, after) => provider.GetRequiredService<DuePublishing>().TranslationReleaseIdsAsync(after, ct),
            async ids =>
            {
                foreach (var id in ids)
                    await ForPostAsync(tenant, id, "release the translations of", async provider =>
                    {
                        var released = await provider.GetRequiredService<DuePublishing>().ReleaseTranslationsAsync(id, ct);
                        if (released.Count > 0)
                            log.LogInformation("Content clock, tenant {Tenant}: post {Post} released its held translation(s) {Languages} at the set time.",
                                tenant.Id, id, string.Join(", ", released));
                    }, ct);
            }, ct);

    private async Task WarnOfUnpublishableAsync(TenantInfo tenant, CancellationToken ct)
    {
        var unseen = new List<int>();
        await ForBatchesAsync(tenant, DuePublishing.BatchSize,
            (provider, after) => provider.GetRequiredService<DuePublishing>().DueWithoutPrefixAsync(after, ct),
            ids =>
            {
                unseen.AddRange(ids.Where(id => _warned.TryAdd((tenant.Id, id), true)));
                return Task.CompletedTask;
            }, ct);
        if (unseen.Count == 0) return;
        log.LogWarning(
            "Content clock, tenant {Tenant}: {Count} due post(s) will NOT be published automatically and stay Scheduled: {Posts}. " +
            "They were scheduled before this version kept the URL prefix with the schedule. For each, use \"Publish now\" or " +
            "schedule it again; or call POST /api/content/posts/publish-due once, which publishes every due post.",
            tenant.Id, unseen.Count, string.Join(", ", unseen));
    }

    private Task HandOverReviewsAsync(TenantInfo tenant, CancellationToken ct) =>
        ForBatchesAsync(tenant, ReviewHandover.BatchSize,
            (provider, after) => provider.GetRequiredService<ReviewHandover>().InReviewAsync(after, ct),
            async ids =>
            {
                foreach (var id in ids)
                    await ForPostAsync(tenant, id, "check the reviewer of", async provider =>
                    {
                        if (await provider.GetRequiredService<ReviewHandover>().CheckAsync(id, ct) == ReviewerCheck.HandedOver)
                            log.LogInformation("Content clock, tenant {Tenant}: post {Post} went back to the review queue.", tenant.Id, id);
                    }, ct);
            }, ct);

    /// <summary>One batch a tick: an expired lock holds nothing back, this only ends it in the history and the feed.</summary>
    private async Task ReleaseExpiredLocksAsync(TenantInfo tenant, CancellationToken ct)
    {
        IReadOnlyList<Guid> expired;
        await using (var scope = services.CreateTenantScope(tenant))
            expired = await scope.ServiceProvider.GetRequiredService<LockExpiry>().ExpiredAsync(ct);
        foreach (var id in expired)
        {
            try
            {
                await using var scope = services.CreateTenantScope(tenant);
                await scope.ServiceProvider.GetRequiredService<LockExpiry>().ReleaseAsync(id, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                log.LogWarning(e, "The content clock could not end the lock of content {Content} of tenant {Tenant}; it tries again at the next tick.",
                    id, tenant.Id);
            }
        }
    }

    /// <summary>Reads post ids in batches by id, each read in a tenant scope of its own, and hands each batch on.</summary>
    private async Task ForBatchesAsync(TenantInfo tenant, int batchSize, Func<IServiceProvider, int, Task<IReadOnlyList<int>>> read,
        Func<IReadOnlyList<int>, Task> handle, CancellationToken ct)
    {
        var after = 0;
        while (!ct.IsCancellationRequested)
        {
            IReadOnlyList<int> ids;
            await using (var scope = services.CreateTenantScope(tenant))
                ids = await read(scope.ServiceProvider, after);

            await handle(ids);

            if (ids.Count < batchSize) return;
            after = ids[^1];
        }
    }

    private async Task ForPostAsync(TenantInfo tenant, int postId, string what, Func<IServiceProvider, Task> work, CancellationToken ct)
    {
        try
        {
            await using var scope = services.CreateTenantScope(tenant);
            await work(scope.ServiceProvider);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.LogWarning(e, "The content clock could not {What} post {Post} of tenant {Tenant}; it tries again at the next tick.",
                what, postId, tenant.Id);
        }
    }
}
