using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Http;

/// <summary>
/// Keywords' concepts for the public post, one <c>GET /api/keywords/concepts/{id}</c> each (the only route with every
/// label and the <c>sameAs</c> links; <c>lookup</c> gives one name), through <see cref="RenderGateway"/> (the caller, or
/// Content's service client for an anonymous reader). Each answer is kept <see cref="Lifetime"/> per tenant, an unknown or
/// retired concept too. Hidden labels (misspellings) are never carried.
/// </summary>
public sealed class GatewayPostConcepts(RenderGateway gateway, IMemoryCache cache, ILogger<GatewayPostConcepts> log) : IPostConceptSource
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<PostConcept>?> ConceptsAsync(IReadOnlyCollection<string> ids, CancellationToken ct)
    {
        var tenant = gateway.TenantId ?? "";
        var found = new Dictionary<string, PostConcept?>(StringComparer.Ordinal);
        var missing = new List<string>();
        foreach (var id in ids.Distinct(StringComparer.Ordinal))
        {
            // Keywords numbers its concepts; anything else names none.
            if (!int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out _)) continue;
            if (cache.TryGetValue(Key(tenant, id), out PostConcept? hit)) found[id] = hit;
            else missing.Add(id);
        }

        var failed = false;
        if (missing.Count > 0)
        {
            // Kept for the whole tenant and shown to readers: Content's own client, whoever asks.
            var http = await gateway.ServiceClientAsync(ct);
            var answers = await Task.WhenAll(missing.Select(id => FetchAsync(http, id, ct)));
            foreach (var (id, ok, concept) in answers)
            {
                if (!ok) { failed = true; continue; }
                found[id] = concept;
                cache.Set(Key(tenant, id), concept, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = Lifetime, Size = 1 });
            }
        }
        var concepts = found.Values.OfType<PostConcept>().ToList();
        // Nothing answered at all: Keywords is not there (or refused), which is not the same as "no concepts".
        return failed && concepts.Count == 0 && found.Count == 0 ? null : concepts;
    }

    private async Task<(string Id, bool Ok, PostConcept? Concept)> FetchAsync(HttpClient http, string id, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync($"api/keywords/concepts/{id}", ct);
            if (response.StatusCode == HttpStatusCode.NotFound && IsProblem(response)) return (id, true, null); // no such concept
            if (!response.IsSuccessStatusCode)
            {
                log.LogDebug("Keywords answered {Status} for concept {Concept}; it is left out of the public post", (int)response.StatusCode, id);
                return (id, false, null);
            }
            var concept = await response.Content.ReadFromJsonAsync<ConceptWire>(Json, ct);
            return (id, true, concept is null ? null : Of(id, concept));
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException
                                      || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            log.LogDebug(e, "Keywords did not answer for concept {Concept}; it is left out of the public post", id);
            return (id, false, null);
        }
    }

    /// <summary>A 404 from Keywords itself (a problem body), not from a gateway that has no Keywords route.</summary>
    private static bool IsProblem(HttpResponseMessage response) =>
        response.Content.Headers.ContentType?.MediaType is "application/problem+json";

    /// <summary>The concept as the public post carries it; null for a retired one (it is not linked).</summary>
    public static PostConcept? Of(string id, ConceptWire wire)
    {
        if (string.Equals(wire.Status, "Retired", StringComparison.OrdinalIgnoreCase)) return null;
        var labels = (wire.Labels ?? []).Where(l => !string.IsNullOrWhiteSpace(l.Language) && !string.IsNullOrWhiteSpace(l.Text)
                                                    && !string.Equals(l.Kind, "Hidden", StringComparison.OrdinalIgnoreCase))
            .GroupBy(l => l.Language!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var texts = g.OrderBy(l => string.Equals(l.Kind, "Alternate", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                    .Select(l => l.Text!.Trim()).Distinct(StringComparer.Ordinal).ToList();
                return new ConceptNames(g.Key, texts[0], [.. texts.Skip(1)]);
            }).ToList();
        return new PostConcept(id, wire.Slug ?? id, labels, [.. (wire.SameAs ?? []).Where(u => !string.IsNullOrWhiteSpace(u))]);
    }

    private static string Key(string tenant, string id) => $"content:concept:{tenant}:{id}";

    /// <summary>What Content reads of Keywords' <c>ConceptDto</c>.</summary>
    public sealed record ConceptWire(int Id, string? Slug, string? Status, IReadOnlyList<LabelWire>? Labels, IReadOnlyList<string>? SameAs);

    public sealed record LabelWire(string? Language, string? Text, string? Kind);
}

/// <summary>
/// The keyword-link settings of the tenant's SEO policy: <c>GET /api/seo/policy</c> through <see cref="RenderGateway"/>,
/// its <c>linking</c> section (<c>enabled</c>, <c>maxLinks</c>, <c>rel</c>, <c>tagPrefix</c>; <c>concepts</c> when the
/// policy names which kinds to link) and <c>version</c>. Module.Seo always sends the section (its starter values for a
/// policy saved before it existed); null when Module.Seo is not installed (the gateway has no such route), is older than
/// the section, or does not answer. Kept <see cref="Lifetime"/> per tenant, a "none" too.
/// </summary>
public sealed class GatewayKeywordLinking(RenderGateway gateway, IMemoryCache cache, ILogger<GatewayKeywordLinking> log) : IKeywordLinkingSource
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<KeywordLinking?> LinkingAsync(CancellationToken ct)
    {
        var key = "content:keyword-linking:" + (gateway.TenantId ?? "");
        if (cache.TryGetValue(key, out KeywordLinking? hit)) return hit;
        KeywordLinking? linking;
        try
        {
            var http = await gateway.ClientAsync(ct);
            using var response = await http.GetAsync("api/seo/policy", ct);
            if (response.StatusCode is HttpStatusCode.NotFound) linking = null; // Module.Seo is not installed
            else if (!response.IsSuccessStatusCode)
            {
                log.LogDebug("Module.Seo answered {Status} for the policy; the public post carries no linking settings", (int)response.StatusCode);
                return null; // not kept: it may answer next time
            }
            else linking = Read(await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct));
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException
                                      || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            log.LogDebug(e, "Module.Seo did not answer for the policy; the public post carries no linking settings");
            return null;
        }
        cache.Set(key, linking, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = Lifetime, Size = 1 });
        return linking;
    }

    /// <summary>Module.Seo's starter number of keyword links per post, for a <c>linking</c> section that leaves it out.</summary>
    public const int StarterMaxLinks = 10;

    /// <summary>The settings in a policy (<c>PolicyDto</c>); null when it has no <c>linking</c> section.</summary>
    public static KeywordLinking? Read(JsonElement policy)
    {
        if (policy.ValueKind != JsonValueKind.Object || !policy.TryGetProperty("linking", out var links)
            || links.ValueKind != JsonValueKind.Object) return null;
        var enabled = !links.TryGetProperty("enabled", out var on) || on.ValueKind != JsonValueKind.False;
        // 0 means no links (not "not set"); left out, Module.Seo's starter number.
        var maxLinks = links.TryGetProperty("maxLinks", out var n) && n.TryGetInt32(out var count) ? Math.Max(count, 0) : StarterMaxLinks;
        return new KeywordLinking(enabled, maxLinks, Text(links, "rel"), Text(links, "tagPrefix"),
            links.TryGetProperty("concepts", out var kinds) && kinds.ValueKind == JsonValueKind.Array
                ? [.. kinds.EnumerateArray().Where(k => k.ValueKind == JsonValueKind.String).Select(k => k.GetString()!).Where(k => k.Length > 0)]
                : [],
            policy.TryGetProperty("version", out var v) && v.TryGetInt32(out var version) ? version : null);
    }

    private static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;
}
