using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Contracts.Messaging;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

/// <summary>What Module.Seo answered for the tenant's site settings.</summary>
public enum SeoSiteState
{
    /// <summary>Module.Seo answered: <see cref="SeoSiteSettings.Amp"/> and <see cref="SeoSiteSettings.Version"/> are its own.</summary>
    Answered,

    /// <summary>Module.Seo is not installed or not active for the tenant (the gateway has no such route).</summary>
    Absent,

    /// <summary>Module.Seo is there but did not answer (down, an error, a bad answer).</summary>
    Failed
}

/// <summary>The part of Module.Seo's <c>GET /api/seo/site/settings.json</c> Content uses: the policy version and AMP.</summary>
public sealed record SeoSiteSettings(SeoSiteState State, int Version = 0, bool Amp = false)
{
    public static readonly SeoSiteSettings Absent = new(SeoSiteState.Absent);
    public static readonly SeoSiteSettings Failed = new(SeoSiteState.Failed);
}

/// <summary>Reads the tenant's site settings from Module.Seo (the request's tenant).</summary>
public interface ISeoSiteSettingsSource
{
    Task<SeoSiteSettings> SettingsAsync(CancellationToken ct);
}

/// <summary>
/// What <see cref="TenantAmp"/> keeps per tenant, for every request (a singleton): the last answer and until when it is used
/// without asking again.
/// </summary>
public sealed class TenantAmpCache
{
    /// <param name="Amp">AMP from Module.Seo; null when it never answered (or is not installed).</param>
    /// <param name="Version">The policy version <paramref name="Amp"/> comes from.</param>
    /// <param name="FreshUntil">Until when it is used without asking Module.Seo again.</param>
    public sealed record Entry(bool? Amp, int Version, DateTimeOffset FreshUntil);

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

    public Entry? Get(string tenant) => _entries.GetValueOrDefault(tenant);

    public void Set(string tenant, Entry entry) => _entries[tenant] = entry;

    /// <summary>
    /// A new policy version was saved: the next render asks Module.Seo again (the last value stays, for when it does not
    /// answer). False when nothing was kept, or it was already of that version or newer.
    /// </summary>
    public bool Expire(string tenant, int version)
    {
        while (_entries.TryGetValue(tenant, out var entry))
        {
            if (entry.Amp is not null && entry.Version >= version) return false;
            if (_entries.TryUpdate(tenant, entry with { FreshUntil = DateTimeOffset.MinValue }, entry)) return true;
        }
        return false;
    }
}

/// <summary>
/// Whether the tenant's posts have AMP pages: the <c>amp</c> of Module.Seo's publication profile
/// (<c>GET /api/seo/site/settings.json</c>), kept <see cref="Lifetime"/> and dropped at once by <c>seo.policy-changed.v1</c>.
/// Without Module.Seo (not installed or not active for the tenant) AMP is off, as it always was for a tenant that did not ask
/// for it. When Module.Seo does not answer, the last value it gave; with none, off (logged), asked again after
/// <see cref="RetryAfter"/>.
/// </summary>
public sealed class TenantAmp(ISeoSiteSettingsSource seo, TenantAmpCache cache, TimeProvider clock, ILogger<TenantAmp> log)
{
    /// <summary>How long an answer is used without asking again: as long as Module.Seo lets caches keep it.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    /// <summary>How long after Module.Seo did not answer it is asked again.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(10);

    /// <summary>AMP when Module.Seo is not there, or never answered: off.</summary>
    public const bool WithoutSeo = false;

    public async Task<bool> OnAsync(string tenant, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var kept = cache.Get(tenant);
        if (kept is not null && kept.FreshUntil > now) return kept.Amp ?? WithoutSeo;

        var answer = await seo.SettingsAsync(ct);
        switch (answer.State)
        {
            case SeoSiteState.Answered:
                if (kept?.Amp is { } before && (before != answer.Amp || kept.Version != answer.Version))
                    log.LogInformation("Module.Seo's policy of tenant {Tenant} is at version {Version}: AMP {Amp}", tenant, answer.Version,
                        answer.Amp ? "on" : "off");
                cache.Set(tenant, new TenantAmpCache.Entry(answer.Amp, answer.Version, now + Lifetime));
                return answer.Amp;
            case SeoSiteState.Absent:
                cache.Set(tenant, new TenantAmpCache.Entry(null, 0, now + Lifetime));
                return WithoutSeo;
            default:
                if (kept?.Amp is { } last)
                {
                    log.LogDebug("Module.Seo did not answer for tenant {Tenant}'s settings; AMP stays {Amp} (version {Version})", tenant,
                        last ? "on" : "off", kept.Version);
                    cache.Set(tenant, kept with { FreshUntil = now + RetryAfter });
                    return last;
                }
                log.LogWarning("Module.Seo did not answer for tenant {Tenant}'s settings and gave none before; AMP is off until it does", tenant);
                cache.Set(tenant, new TenantAmpCache.Entry(null, 0, now + RetryAfter));
                return WithoutSeo;
        }
    }
}

/// <summary>
/// <c>seo.policy-changed.v1</c> (Module.Seo's <c>PolicyChanged</c>, copied: no type is shared between modules): a new version
/// of the tenant's policy was saved. Content asks Module.Seo for the AMP setting again at the next render.
/// </summary>
public sealed record SeoPolicyChange(int Version);

public sealed class SeoPolicyChangedHandler(TenantAmpCache cache, ILogger<SeoPolicyChangedHandler> log) : IIntegrationEventHandler
{
    public const string Type = "seo.policy-changed.v1";

    public Task HandleAsync(IntegrationEnvelope envelope, CancellationToken ct)
    {
        var change = envelope.DataAs<SeoPolicyChange>();
        if (cache.Expire(envelope.TenantId ?? "", change.Version))
            log.LogDebug("Module.Seo's policy of tenant {Tenant} changed to version {Version}; its AMP setting is read again", envelope.TenantId,
                change.Version);
        return Task.CompletedTask;
    }
}
