using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Lists;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Http;

/// <summary>
/// The section terms and concepts the public lists are about, through <see cref="RenderGateway"/> (Content's service client
/// for an anonymous reader), each answer kept <see cref="Lifetime"/> per tenant:
/// <list type="bullet">
/// <item>A term (Taxonomies): by id, <c>GET /api/taxonomies/terms/lookup?ids=</c>; by slug, among the section terms first
/// (the same lookup), else <c>GET /api/taxonomies/terms?search=</c> (an exact slug). Its description from its scheme,
/// <c>GET /api/taxonomies/schemes/{key}</c>. Terms have one name and slug, in their scheme's language.</item>
/// <item>A concept (Keywords): by id, <c>GET /api/keywords/concepts/{id}</c>; by slug, <c>GET /api/keywords/concepts?search=</c>
/// (an exact slug). Its name in the list's language (else its own), one slug and one description.</item>
/// </list>
/// </summary>
public sealed class GatewayListSubjects(RenderGateway gateway, IMemoryCache cache) : IListSubjects
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<ListSubject?> TermAsync(string idOrSlug, string language, IReadOnlyCollection<int> sectionTerms, CancellationToken ct)
    {
        var key = $"content:list-term:{gateway.TenantId}:{idOrSlug}";
        if (!cache.TryGetValue(key, out TermFound? found))
        {
            found = await FindTermAsync(idOrSlug, sectionTerms, ct);
            cache.Set(key, found, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = Lifetime, Size = 1 });
        }
        return found is null ? null : new ListSubject(Id(found.Id), found.Name, found.Slug, found.Description, found.Language);
    }

    public async Task<ListSubject?> ConceptAsync(string idOrSlug, string language, CancellationToken ct)
    {
        var key = $"content:list-concept:{gateway.TenantId}:{idOrSlug}";
        if (!cache.TryGetValue(key, out ConceptWire? concept))
        {
            concept = await FindConceptAsync(idOrSlug, ct);
            cache.Set(key, concept, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = Lifetime, Size = 1 });
        }
        if (concept is null) return null;
        var labels = (concept.Labels ?? []).Where(l => l.Language is { Length: > 0 } && l.Text is { Length: > 0 }
                                                       && string.Equals(l.Kind, "Preferred", StringComparison.OrdinalIgnoreCase)).ToList();
        var named = SitePaths.Match(language, [.. labels.Select(l => l.Language!)]);
        var label = named is null ? null : labels.First(l => l.Language == named);
        return new ListSubject(Id(concept.Id), label?.Text ?? concept.Name ?? concept.Slug ?? Id(concept.Id), concept.Slug ?? Id(concept.Id),
            concept.Description, label?.Language ?? labels.FirstOrDefault(l => l.Text == concept.Name)?.Language ?? "",
            Type: concept.Type, SameAs: concept.SameAs ?? []);
    }

    private async Task<TermFound?> FindTermAsync(string idOrSlug, IReadOnlyCollection<int> sectionTerms, CancellationToken ct)
    {
        var http = await gateway.ClientAsync(ct);
        TermRefWire? term;
        if (int.TryParse(idOrSlug, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            term = (await LookupAsync(http, [id], ct)).FirstOrDefault();
        else
        {
            term = (await LookupAsync(http, sectionTerms, ct)).FirstOrDefault(t => t.Slug == idOrSlug);
            if (term is null)
            {
                var search = await GetAsync<List<TermRefWire>>(http, "Taxonomies",
                    $"api/taxonomies/terms?search={Uri.EscapeDataString(idOrSlug)}&limit=50", ct) ?? [];
                term = search.FirstOrDefault(t => t.Slug == idOrSlug);
            }
        }
        if (term is null) return null;
        var scheme = await GetAsync<SchemeWire>(http, "Taxonomies", $"api/taxonomies/schemes/{Uri.EscapeDataString(term.SchemeKey)}", ct);
        var description = scheme?.Terms?.FirstOrDefault(t => t.Id == term.Id)?.Description;
        return new TermFound(term.Id, term.Name, term.Slug, string.IsNullOrWhiteSpace(description) ? null : description, scheme?.Language ?? "");
    }

    private async Task<IReadOnlyList<TermRefWire>> LookupAsync(HttpClient http, IReadOnlyCollection<int> ids, CancellationToken ct)
    {
        List<TermRefWire> found = [];
        foreach (var batch in ids.Chunk(GatewayRenderLookups.Batch))
            found.AddRange(await GetAsync<List<TermRefWire>>(http, "Taxonomies",
                "api/taxonomies/terms/lookup?" + string.Join("&", batch.Select(i => "ids=" + Id(i))), ct) ?? []);
        return found;
    }

    private async Task<ConceptWire?> FindConceptAsync(string idOrSlug, CancellationToken ct)
    {
        var http = await gateway.ClientAsync(ct);
        if (!int.TryParse(idOrSlug, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            var page = await GetAsync<ConceptPageWire>(http, "Keywords",
                $"api/keywords/concepts?search={Uri.EscapeDataString(idOrSlug)}&pageSize=50", ct);
            if (page?.Items?.FirstOrDefault(c => c.Slug == idOrSlug) is not { } match) return null;
            id = match.Id;
        }
        var concept = await GetAsync<ConceptWire>(http, "Keywords", $"api/keywords/concepts/{Id(id)}", ct);
        return concept is null || string.Equals(concept.Status, "Retired", StringComparison.OrdinalIgnoreCase) ? null : concept;
    }

    /// <summary>The module's JSON answer; null for a 404 (not found, or the module is not there). Anything else that is no answer throws.</summary>
    private static async Task<T?> GetAsync<T>(HttpClient http, string service, string url, CancellationToken ct) where T : class
    {
        try
        {
            using var response = await http.GetAsync(url, ct);
            // A 404 is the module's own "not found" or, without a problem body, nothing mapped at the route (the module is not
            // installed or not active for the tenant): either way there is no such term or concept. A 401 stays a failure:
            // it is also what a mapped route answers when Content has no service client for an anonymous reader.
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            if (!response.IsSuccessStatusCode)
                throw new ListSubjectUnavailableException($"{service} answered {(int)response.StatusCode}: the list's {Subject(service)} cannot be read.");
            return await response.Content.ReadFromJsonAsync<T>(Json, ct);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException
                                      || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new ListSubjectUnavailableException($"{service} could not be reached: the list's {Subject(service)} cannot be read.", e);
        }
    }

    private static string Subject(string service) => service == "Keywords" ? "concept" : "term";

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    private sealed record TermFound(int Id, string Name, string Slug, string? Description, string Language);

    /// <summary>What Content reads of Taxonomies' <c>TermRefDto</c>.</summary>
    private sealed record TermRefWire(int Id, string SchemeKey, string Name, string Slug);

    /// <summary>What Content reads of Taxonomies' <c>SchemeDto</c>: its language and its terms' descriptions.</summary>
    private sealed record SchemeWire(string? Language, List<SchemeTermWire>? Terms);

    private sealed record SchemeTermWire(int Id, string? Description);

    /// <summary>What Content reads of Keywords' <c>ConceptDto</c>.</summary>
    private sealed record ConceptWire(int Id, string? Slug, string? Type, string? Name, string? Description, string? Status,
        List<LabelWire>? Labels, List<string>? SameAs);

    private sealed record LabelWire(string? Language, string? Text, string? Kind);

    private sealed record ConceptPageWire(List<ConceptRefWire>? Items);

    private sealed record ConceptRefWire(int Id, string Slug);
}
