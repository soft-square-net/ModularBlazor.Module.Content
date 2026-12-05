using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.WebApi.Contracts.Live;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Data.Messaging;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Events;
using soft.square.net.WebApi.Modules.Content.Core.FeedAggregate;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Live;
using soft.square.net.WebApi.Modules.Content.UseCases.Withdrawals;
using soft.square.net.WebApi.Modules.Content.Core.WithdrawalAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Lists;

namespace soft.square.net.WebApi.Modules.Content.IntegrationTests.Data;

/// <summary>
/// One in-memory SQLite database with the module's model (EnsureCreated, not the per-provider migrations: those are
/// checked with <c>dotnet ef migrations has-pending-model-changes</c>). Each <see cref="For"/> call is a new context,
/// as a new request would get, for the given tenant, with the module's domain event handlers (the feed's outbox, the
/// recomposition of posts) running in its saves as in the application.
/// </summary>
public sealed class ContentDatabase : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly DbContextOptions<ContentDbContext> _options;

    public ContentDatabase()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<ContentDbContext>().UseSqlite(_connection).Options;
        using var context = For("acme");
        context.Database.EnsureCreated();
    }

    /// <param name="live">Receives the live nudges of committed feed rows (the module's <c>LivePostPublisher</c>), when given.</param>
    /// <param name="access">The caller, as the application's container gives it to the context (who acts as whom), when given.</param>
    public ContentDbContext For(string? tenantId, ILiveNotifier? live = null, IAccessScopes? access = null, IAssetPinningPorts? assets = null)
    {
        ContentDbContext? context = null;
        var services = new ServiceCollection();
        services.AddScoped<DomainEventDispatcher>();
        services.AddScoped<IContentStore>(_ => new ContentStore(context!));
        services.AddScoped<PostContents>();
        services.AddScoped<IDomainEventHandler<FeedEvent>, FeedWriter>();
        services.AddScoped<IDomainEventHandler<FeedEvent>, FeedEventsToOutbox>();
        services.AddScoped<IDomainEventHandler<FeedEvent>, RecomposePostsOnContentChange>();
        services.AddScoped<IDomainEventHandler<ContentWorkItemChanged>, WorkItemsToOutbox>();
        services.AddScoped<IDomainEventHandler<ContentWorkItemRemoved>, WorkItemRemovalsToOutbox>();
        services.AddScoped<IIntegrationEvents>(_ => new OutboxRows(context!));
        services.AddScoped<ContentEventPublisher>();
        services.AddScoped<IDomainEventHandler<PostLiveChanged>, LiveVersionToOutbox>();
        services.AddScoped<IPostListings>(_ => new PostListingStore(context!));
        services.AddScoped<IDomainEventHandler<PostLiveChanged>, PostListingWriter>(); // the public lists
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddScoped<IFeedCommitObserver, LivePostPublisher>();
        if (live is not null) services.AddSingleton(live);
        // MD3: a withdrawal's work item and follower; with asset ports, also the holds released after the commit.
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<IDomainEventHandler<AssetWithdrawalChanged>, AssetWithdrawalsToOutbox>();
        services.AddScoped<IDomainEventHandler<PostLiveChanged>, WithdrawalFollower>();
        if (assets is not null)
        {
            services.AddSingleton(assets);
            services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
            services.AddScoped<AssetPinning>();
            services.AddScoped<IFeedCommitObserver, AssetHoldsAfterWithdrawal>();
        }
        var provider = services.BuildServiceProvider().CreateScope().ServiceProvider;
        var options = new DbContextOptionsBuilder<ContentDbContext>(_options).UseApplicationServiceProvider(provider).Options;
        return context = access is null
            ? new ContentDbContext(options, new TestTenant(tenantId))
            : new ContentDbContext(options, new TestTenant(tenantId), access);
    }

    public void Dispose() => _connection.Dispose();

    /// <summary>The platform's outbox write: a row of the context's outbox, written by its next save.</summary>
    private sealed class OutboxRows(ContentDbContext db) : IIntegrationEvents
    {
        public IntegrationEnvelope Publish(string type, object data, string subject, string? unitPath = null, string? orgId = null)
        {
            var id = Guid.NewGuid();
            var envelope = new IntegrationEnvelope(id, type, db.CurrentTenantId!, subject, DateTimeOffset.UtcNow, id.ToString("n"), "content",
                JsonSerializer.SerializeToElement(data, data.GetType(), IntegrationEnvelope.JsonOptions), orgId, unitPath);
            db.Set<OutboxMessage>().Add(new OutboxMessage
            {
                Id = id,
                Type = type,
                TenantId = envelope.TenantId,
                Envelope = JsonSerializer.Serialize(envelope, IntegrationEnvelope.JsonOptions),
                OccurredAt = envelope.OccurredAt
            });
            return envelope;
        }
    }

    private sealed class TestTenant(string? id) : ITenantContext
    {
        public TenantInfo? Tenant { get; } = id is null ? null : new TenantInfo(id, id, TenantStatus.Active, [], "", "");
        public string? ResolvedBy => "test";
    }
}
