using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Host;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Http;

/// <summary>
/// DynamicFields' fields and displays for the renderer: the library's <see cref="HttpRenderCatalogSource"/>
/// (<c>GET /api/dynamicfields/fields/{key}/versions/{n}</c>, <c>POST /api/dynamicfields/displays/resolve</c>) through
/// <see cref="RenderGateway"/>. Published field versions are cached for good, displays for five minutes, per tenant (the
/// library's caches; <c>dynamicfields.display-published.v1</c> drops a field's displays at once).
/// </summary>
public sealed class GatewayRenderCatalogSource(RenderGateway gateway) : IRenderCatalogSource
{
    public async Task<DynamicFields.Rendering.Model.RenderField?> FieldAsync(string key, int version, CancellationToken ct = default) =>
        await (await SourceAsync(ct)).FieldAsync(key, version, ct);

    public async Task<IReadOnlyList<DisplayResolution>> ResolveAsync(IReadOnlyList<DisplayRequest> requests, CancellationToken ct = default) =>
        await (await SourceAsync(ct)).ResolveAsync(requests, ct);

    private async Task<HttpRenderCatalogSource> SourceAsync(CancellationToken ct)
    {
        var tenant = gateway.TenantId;
        return new HttpRenderCatalogSource(await gateway.ClientAsync(ct), () => tenant);
    }
}

/// <summary>
/// The library's host contract over the gateway: Storage's image information (signed in:
/// <c>GET /api/storage/items/{id}/image</c>; an anonymous reader: the public <c>GET /api/storage/images/{tenant}/{id}</c>),
/// the names of Keywords concepts and Taxonomies terms in the page's language (their <c>lookup</c> routes) with the
/// tenant's pages for them (<see cref="RenderOptions.KeywordUrlTemplate"/>, <see cref="RenderOptions.TermUrlTemplate"/>),
/// members' public names (the platform's <see cref="IUserNames"/>, for signed-in callers only) and the public origin
/// Storage's paths are under. Whatever fails is left out.
/// </summary>
public sealed class GatewayRenderLookups(RenderGateway gateway, IServiceProvider services, IOptions<ContentOptions> options,
    ILogger<GatewayRenderLookups> log) : IRenderLookups
{
    /// <summary>The most ids one name lookup asks for (they go in the query string), and the most files looked up per page.</summary>
    public const int Batch = 100;
    public const int MaxFiles = 60;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<RenderSources> SourcesAsync(RenderLookupNeeds needs, string culture, bool anonymous, CancellationToken ct)
    {
        var o = options.Value.Render;
        var origin = string.IsNullOrWhiteSpace(o.AssetOrigin) ? gateway.RequestOrigin : o.AssetOrigin.TrimEnd('/');
        if (needs.IsEmpty) return new RenderSources { AssetOrigin = origin };

        var http = await gateway.ClientAsync(ct);
        var images = await ImagesAsync(http, needs.Assets, anonymous, ct);
        var concepts = new Dictionary<string, RenderConcept>(StringComparer.Ordinal);
        foreach (var (id, concept) in await NamesAsync<ConceptWire>(http, "Keywords", "api/keywords/concepts/lookup", needs.Keywords,
                     "&language=" + Uri.EscapeDataString(culture), c => (Id(c.Id), new RenderConcept(c.Name, Url: Page(o.KeywordUrlTemplate, c.Id, c.Slug, null))), ct))
            concepts[id] = concept;
        // One map for both (the library's): a term never hides a concept of the same id.
        foreach (var (id, term) in await NamesAsync<TermWire>(http, "Taxonomies", "api/taxonomies/terms/lookup", needs.Terms, "",
                     t => (Id(t.Id), new RenderConcept(t.Name, Url: Page(o.TermUrlTemplate, t.Id, t.Slug, t.SchemeKey))), ct))
            concepts.TryAdd(id, term);
        var users = anonymous ? null : await UsersAsync(needs.Users, ct);
        return new RenderSources { Images = images, Concepts = concepts, Users = users, AssetOrigin = origin };
    }

    private async Task<Dictionary<string, RenderImage>> ImagesAsync(HttpClient http, IReadOnlySet<string> ids, bool anonymous, CancellationToken ct)
    {
        var found = new Dictionary<string, RenderImage>(StringComparer.Ordinal);
        var tenant = Uri.EscapeDataString(gateway.TenantId ?? "");
        foreach (var id in ids.Take(MaxFiles))
        {
            var path = anonymous ? $"api/storage/images/{tenant}/{Uri.EscapeDataString(id)}" : $"api/storage/items/{Uri.EscapeDataString(id)}/image";
            try
            {
                using var response = await http.GetAsync(path, ct);
                if (!response.IsSuccessStatusCode) continue; // not an image, not public, gone: left out
                var info = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
                if (info.ValueKind == JsonValueKind.Object) found[id] = RenderImage.FromStorage(info) with { FileId = id };
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException
                                          || (e is TaskCanceledException && !ct.IsCancellationRequested))
            {
                log.LogDebug(e, "Storage did not answer for file {File}; it is left out of the page", id);
                break;
            }
        }
        return found;
    }

    private async Task<List<(string Id, RenderConcept Concept)>> NamesAsync<T>(HttpClient http, string service, string path,
        IReadOnlySet<string> ids, string extra, Func<T, (string, RenderConcept)> map, CancellationToken ct)
    {
        var result = new List<(string, RenderConcept)>();
        // Both modules number their ids; anything else cannot name one.
        var numbers = ids.Select(id => int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : (int?)null)
            .OfType<int>().Distinct().ToList();
        foreach (var chunk in numbers.Chunk(Batch))
        {
            try
            {
                var query = string.Join('&', chunk.Select(n => "ids=" + n.ToString(CultureInfo.InvariantCulture))) + extra;
                using var response = await http.GetAsync($"{path}?{query}", ct);
                if (!response.IsSuccessStatusCode)
                {
                    log.LogDebug("{Service} answered {Status} to a name lookup; those values are left out", service, (int)response.StatusCode);
                    break;
                }
                foreach (var item in await response.Content.ReadFromJsonAsync<List<T>>(Json, ct) ?? [])
                    if (map(item) is ({ Length: > 0 }, { Name.Length: > 0 }) found) result.Add(found);
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException
                                          || (e is TaskCanceledException && !ct.IsCancellationRequested))
            {
                log.LogDebug(e, "{Service} did not answer a name lookup; those values are left out", service);
                break;
            }
        }
        return result;
    }

    private async Task<Dictionary<string, RenderPerson>?> UsersAsync(IReadOnlySet<string> ids, CancellationToken ct)
    {
        if (ids.Count == 0 || services.GetService(typeof(IUserNames)) is not IUserNames names) return null;
        try
        {
            var found = await names.ResolveAsync([.. ids.Take(IUserNames.MaxIds)], ct);
            return found.Where(n => !string.IsNullOrWhiteSpace(n.DisplayName))
                .ToDictionary(n => n.UserId, n => new RenderPerson(n.DisplayName), StringComparer.Ordinal);
        }
        catch (Exception e) when (e is UserNamesUnavailableException or UnauthorizedAccessException or ArgumentException)
        {
            log.LogDebug(e, "Member names are not available; those values are left out");
            return null;
        }
    }

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    /// <summary>A concept's or term's page from the template; a path goes after the site's address.</summary>
    private string? Page(string template, int id, string? slug, string? scheme)
    {
        if (string.IsNullOrWhiteSpace(template)) return null;
        var url = template.Replace("{id}", Id(id), StringComparison.Ordinal)
            .Replace("{slug}", Uri.EscapeDataString(slug ?? Id(id)), StringComparison.Ordinal)
            .Replace("{scheme}", Uri.EscapeDataString(scheme ?? ""), StringComparison.Ordinal)
            .Replace("{tenant}", Uri.EscapeDataString(gateway.TenantId ?? ""), StringComparison.Ordinal);
        return url.StartsWith('/') ? options.Value.Render.SiteBaseUrl.TrimEnd('/') + url : url;
    }

    private sealed record ConceptWire(int Id, string Slug, string Name);

    private sealed record TermWire(int Id, string SchemeKey, string Name, string Slug);
}
