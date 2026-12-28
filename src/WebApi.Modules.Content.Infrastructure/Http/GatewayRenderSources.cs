using soft.square.net.WebApi.SharedKernel;
using soft.square.net.WebApi.Modules.Content.Core.AuthorAggregate;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Host;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished;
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
/// DynamicFields' published field versions for the value rules of the public post (<see cref="IPublishedFields"/>), asked
/// with Content's service client when one is set, so what readers get does not depend on who asks; without one as
/// <see cref="GatewayRenderCatalogSource"/> asks. The same cache: a published field version is read once per tenant.
/// </summary>
public sealed class GatewayPublishedFields(RenderGateway gateway) : IPublishedFields
{
    public async Task<DynamicFields.Rendering.Model.RenderField?> FieldAsync(string key, int version, CancellationToken ct)
    {
        var tenant = gateway.TenantId;
        return await new HttpRenderCatalogSource(await gateway.ServiceClientAsync(ct), () => tenant).FieldAsync(key, version, ct);
    }
}

/// <summary>
/// The library's host contract over the gateway: Storage's image information (signed in:
/// <c>GET /api/storage/items/{id}/image</c>; an anonymous reader: the public <c>GET /api/storage/images/{tenant}/{id}</c>),
/// the names of Keywords concepts and Taxonomies terms in the page's language (their <c>lookup</c> routes) with the
/// tenant's pages for them (<see cref="RenderOptions.KeywordUrlTemplate"/>, <see cref="RenderOptions.TermUrlTemplate"/>;
/// a term has one name, in its scheme's language, so on a page in another language it takes the name of the tenant's
/// category of that term, else of the concept it is linked to, when that has one in the language),
/// members' public names (the platform's <see cref="IUserNames"/>, for signed-in callers only), files that are not
/// images, author pages for bylines (<see cref="RenderOptions.AuthorUrlTemplate"/>) and the public origin Storage's paths
/// are under. Whatever fails is left out.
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

        // A public page is the same whoever asks for it: Content's own client, never the caller's rights.
        var http = anonymous ? await gateway.ServiceClientAsync(ct) : await gateway.ClientAsync(ct);
        var (images, files) = await FilesAsync(http, needs.Assets, needs.Versions, anonymous, ct);
        var concepts = new Dictionary<string, RenderConcept>(StringComparer.Ordinal);
        foreach (var (id, concept) in await NamesAsync<ConceptWire>(http, "Keywords", "api/keywords/concepts/lookup", needs.Keywords,
                     "&language=" + Uri.EscapeDataString(culture), c => (Id(c.Id), new RenderConcept(c.Name, Url: Page(o.KeywordUrlTemplate, c.Id, c.Slug, null, culture))), ct))
            concepts[id] = concept;
        // Terms apart from concepts: both modules number from 1, so one id can name a keyword and a term.
        var terms = new Dictionary<string, RenderConcept>(StringComparer.Ordinal);
        foreach (var (id, term) in await TermsAsync(http, needs.Terms, culture, ct))
            terms[id] = term;
        var users = anonymous ? null : await UsersAsync(needs.Users, culture, ct);
        var authors = AuthorPages(needs.Authors, culture);
        var (embeds, providers) = await EmbedsAsync(http, needs.Embeds, ct);
        return new RenderSources { Images = images, Files = files, Concepts = concepts, Terms = terms, Users = users, Authors = authors,
            AssetOrigin = origin, Embeds = embeds, EmbedProviders = providers };
    }

    /// <summary>The most embeds whose oEmbed text one page asks DynamicFields for; the rest show the provider's name.</summary>
    public const int MaxEmbeds = 12;

    /// <summary>
    /// The page's embeds (DF research #19): the providers the tenant allows now (<c>GET /api/dynamicfields/embeds/settings</c>;
    /// a provider turned off since shows as a link) and each address's oEmbed title and author
    /// (<c>GET /api/dynamicfields/embeds/preview</c>, which DynamicFields fetches with a timeout and caches; plain text, never
    /// the provider's HTML). Whatever fails is left out: the placeholder then names the provider only, and every provider
    /// the content was saved with stays shown.
    /// </summary>
    private async Task<(Dictionary<string, RenderEmbed>?, IReadOnlySet<string>?)> EmbedsAsync(HttpClient http, IReadOnlySet<string> urls, CancellationToken ct)
    {
        if (urls.Count == 0) return (null, null);
        HashSet<string>? allowed = null;
        var embeds = new Dictionary<string, RenderEmbed>(StringComparer.Ordinal);
        try
        {
            using (var response = await http.GetAsync("api/dynamicfields/embeds/settings", ct))
                if (response.IsSuccessStatusCode && await response.Content.ReadFromJsonAsync<EmbedSettingsWire>(Json, ct) is { Providers: { } list })
                    allowed = [.. list.Where(p => p.Allowed && p.Key is { Length: > 0 }).Select(p => p.Key!)];
            foreach (var url in urls.Take(MaxEmbeds))
            {
                using var response = await http.GetAsync("api/dynamicfields/embeds/preview?url=" + Uri.EscapeDataString(url), ct);
                if (!response.IsSuccessStatusCode) continue;
                if (await response.Content.ReadFromJsonAsync<EmbedPreviewWire>(Json, ct) is { } preview
                    && (preview.Title is { Length: > 0 } || preview.AuthorName is { Length: > 0 }))
                    embeds[url] = new RenderEmbed(preview.Title, preview.AuthorName, preview.ThumbnailUrl);
            }
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException
                                      || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            log.LogDebug(e, "DynamicFields did not answer for the page's embeds; their placeholders name the provider only");
        }
        return (embeds.Count == 0 ? null : embeds, allowed);
    }

    private sealed record EmbedSettingsWire(List<EmbedProviderWire>? Providers);
    private sealed record EmbedProviderWire(string? Key, bool Allowed);
    private sealed record EmbedPreviewWire(string? Title, string? AuthorName, string? ThumbnailUrl);

    /// <summary>
    /// Each file: an image's information (signed in: <c>items/{id}/image</c>; anonymous: the public
    /// <c>images/{tenant}/{id}</c>), else, for a file that is not an image, its name and type from <c>items/{id}</c> with
    /// its public address <c>/api/storage/public/{tenant}/{id}/{name}</c> (which works for files in public folders only).
    /// Storage has no anonymous route for a file's name, so an anonymous reader gets non-image files only through the
    /// service client, when it may read them. A file whose scan is not clean is left out.
    /// </summary>
    private async Task<(Dictionary<string, RenderImage>, Dictionary<string, RenderFile>)> FilesAsync(HttpClient http, IReadOnlySet<string> ids,
        IReadOnlyDictionary<string, int> versions, bool anonymous, CancellationToken ct)
    {
        var images = new Dictionary<string, RenderImage>(StringComparer.Ordinal);
        var files = new Dictionary<string, RenderFile>(StringComparer.Ordinal);
        var tenant = Uri.EscapeDataString(gateway.TenantId ?? "");
        foreach (var id in ids.Take(MaxFiles))
        {
            var escaped = Uri.EscapeDataString(id);
            // A live post's pinned version (MD2): Storage answers with it, its paths under /v{n}, while it is held.
            var pinned = versions.TryGetValue(id, out var version) ? $"?fileVersion={version.ToString(CultureInfo.InvariantCulture)}" : "";
            var infoFailed = false; // Storage's image information did not answer (an error, a timeout), as against "not an image"
            try
            {
                using (var response = await http.GetAsync(anonymous ? $"api/storage/images/{tenant}/{escaped}{pinned}" : $"api/storage/items/{escaped}/image{pinned}", ct))
                {
                    if (response.IsSuccessStatusCode && await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct) is { ValueKind: JsonValueKind.Object } info)
                    {
                        // Width and height come from Storage's stored size; 0 when Storage does not know it yet (the renderer then reserves a box).
                        images[id] = RenderImage.FromStorage(info) with { FileId = id };
                        continue;
                    }
                    infoFailed = (int)response.StatusCode >= 500;
                }
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException
                                          || (e is TaskCanceledException && !ct.IsCancellationRequested))
            {
                log.LogDebug(e, "Storage did not answer the image information for file {File}; it is passed without sizes", id);
                infoFailed = true;
            }
            try
            {
                if (!infoFailed)
                {
                    // Not an image (or not one Storage shows this caller): the file itself, if the caller may read it.
                    using var response2 = await http.GetAsync($"api/storage/items/{escaped}", ct);
                    if (!response2.IsSuccessStatusCode) continue; // not readable, gone: left out
                    if ((await response2.Content.ReadFromJsonAsync<ItemDetailWire>(Json, ct))?.Item is { Name.Length: > 0 } file && file.IsClean)
                        files[id] = new RenderFile(PublicPath(tenant, escaped, id, versions, file.Name), file.Name, file.ContentType);
                }
                else
                {
                    // The image information failed: the file still reaches the page, by its public address and without sizes
                    // (the renderer reserves a 16:9 box), rather than being dropped.
                    files[id] = new RenderFile(PublicPath(tenant, escaped, id, versions, null));
                }
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException
                                          || (e is TaskCanceledException && !ct.IsCancellationRequested))
            {
                log.LogDebug(e, "Storage did not answer for file {File}; it is passed without a name or sizes", id);
                files.TryAdd(id, new RenderFile(PublicPath(tenant, escaped, id, versions, null)));
            }
        }
        return (images, files);
    }

    /// <summary>A file's public address (<c>/api/storage/public/{tenant}/{id}[/v{n}]/{name}</c>); the name is only for the reader's sake, "file" without one.</summary>
    private static string PublicPath(string tenant, string escapedId, string id, IReadOnlyDictionary<string, int> versions, string? name)
    {
        var leaf = Uri.EscapeDataString(string.IsNullOrEmpty(name) ? "file" : name);
        return versions.TryGetValue(id, out var v)
            ? $"/api/storage/public/{tenant}/{escapedId}/v{v.ToString(CultureInfo.InvariantCulture)}/{leaf}"
            : $"/api/storage/public/{tenant}/{escapedId}/{leaf}";
    }

    private async Task<List<(string Id, RenderConcept Concept)>> NamesAsync<T>(HttpClient http, string service, string path,
        IReadOnlySet<string> ids, string extra, Func<T, (string, RenderConcept)> map, CancellationToken ct)
    {
        // Both modules number their ids; anything else cannot name one.
        var numbers = ids.Select(id => int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : (int?)null)
            .OfType<int>().Distinct().ToList();
        return [.. (await LookupAsync<T>(http, service, path, numbers, extra, ct))
            .Select(map).Where(found => found is ({ Length: > 0 }, { Name.Length: > 0 }))];
    }

    /// <summary>The items a module's <c>lookup</c> route answers for these ids, a batch at a time; what fails is left out.</summary>
    private async Task<List<T>> LookupAsync<T>(HttpClient http, string service, string path, IReadOnlyList<int> ids, string extra,
        CancellationToken ct)
    {
        var result = new List<T>();
        foreach (var chunk in ids.Chunk(Batch))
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
                result.AddRange(await response.Content.ReadFromJsonAsync<List<T>>(Json, ct) ?? []);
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

    /// <summary>
    /// The terms as the page names them: by their own name, or, on a page in another language than their scheme's, by the
    /// name of the tenant's category of the term (as the section's own list page is), else by the name of the concept they
    /// stand for, when Keywords has one in the page's language (one request for them all).
    /// </summary>
    private async Task<List<(string Id, RenderConcept Concept)>> TermsAsync(HttpClient http, IReadOnlySet<string> ids, string culture,
        CancellationToken ct)
    {
        var numbers = ids.Select(id => int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : (int?)null)
            .OfType<int>().Distinct().ToList();
        var terms = await LookupAsync<TermWire>(http, "Taxonomies", "api/taxonomies/terms/lookup", numbers, "", ct);
        // Without the scheme's language (an older Taxonomies) the term's own name stays.
        var others = terms.Where(t => t.Language is { Length: > 0 } language && !SameLanguage(language, culture)).ToList();
        var sections = others.Count == 0 ? [] : await SectionNamesAsync(culture, ct);
        var foreign = others.Where(t => t.ConceptId is not null && !sections.ContainsKey(t.Id))
            .Select(t => t.ConceptId!.Value).Distinct().ToList();
        var translated = foreign.Count == 0 ? []
            : (await LookupAsync<ConceptWire>(http, "Keywords", "api/keywords/concepts/lookup", foreign,
                    "&language=" + Uri.EscapeDataString(culture), ct))
                .Where(c => c.Name.Length > 0 && c.Languages?.Any(l => SameLanguage(l, culture)) == true)
                .ToDictionary(c => c.Id, c => c.Name);

        var o = options.Value.Render;
        string NameOf(TermWire t) => !others.Contains(t) ? t.Name
            : sections.TryGetValue(t.Id, out var section) ? section
            : t.ConceptId is { } concept && translated.TryGetValue(concept, out var name) ? name : t.Name;
        return [.. terms
            .Select(t => (Id(t.Id), new RenderConcept(NameOf(t), Url: Page(o.TermUrlTemplate, t.Id, t.Slug, t.SchemeKey, culture))))
            .Where(found => found is ({ Length: > 0 }, { Name.Length: > 0 }))];
    }

    /// <summary>
    /// The names of the tenant's categories in the page's language, by their term. Categories are named in English and
    /// Arabic; one that nobody named in Arabic (its Arabic name is then the English one) has no name for an Arabic page.
    /// </summary>
    private async Task<Dictionary<int, string>> SectionNamesAsync(string culture, CancellationToken ct)
    {
        var arabic = SameLanguage(culture, "ar");
        if ((!arabic && !SameLanguage(culture, "en"))
            || services.GetService(typeof(IReadRepository<Category>)) is not IReadRepository<Category> categories) return [];
        return (await categories.ListAsync(ct)).Where(c => c.TermId is not null && (!arabic || c.NameAr != c.NameEn))
            .GroupBy(c => c.TermId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderBy(c => c.Id, StringComparer.Ordinal).First().NameIn(culture));
    }

    /// <summary>Whether two language tags name one language ("ar" and "ar-EG" do).</summary>
    private static bool SameLanguage(string a, string b) =>
        string.Equals(a.Split('-', '_')[0], b.Split('-', '_')[0], StringComparison.OrdinalIgnoreCase);

    private async Task<Dictionary<string, RenderPerson>?> UsersAsync(IReadOnlySet<string> ids, string culture, CancellationToken ct)
    {
        if (ids.Count == 0 || services.GetService(typeof(IUserNames)) is not IUserNames names) return null;
        try
        {
            var found = await names.ResolveAsync([.. ids.Take(IUserNames.MaxIds)], ct);
            var pages = await RecordsAsync(ct);
            return found.Where(n => !string.IsNullOrWhiteSpace(n.DisplayName))
                .ToDictionary(n => n.UserId, n => new RenderPerson(n.DisplayName,
                    pages.TryGetValue(n.UserId, out var slug) ? AuthorPage(slug, culture) : null), StringComparer.Ordinal);
        }
        catch (Exception e) when (e is UserNamesUnavailableException or UnauthorizedAccessException or ArgumentException)
        {
            log.LogDebug(e, "Member names are not available; those values are left out");
            return null;
        }
    }

    /// <summary>The members with a published author record, and its address: only they have a page of their own.</summary>
    private async Task<Dictionary<string, string>> RecordsAsync(CancellationToken ct) =>
        services.GetService(typeof(IReadRepository<AuthorProfile>)) is IReadRepository<AuthorProfile> authors
            ? (await authors.ListAsync(ct)).Where(a => a.Published && a.UserId is not null)
                .GroupBy(a => a.UserId!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Slug, StringComparer.Ordinal)
            : [];

    /// <summary>The bylines written as text, with their author pages; null when there are none or no template.</summary>
    private Dictionary<string, RenderPerson>? AuthorPages(IReadOnlySet<string> names, string culture)
    {
        if (names.Count == 0 || string.IsNullOrWhiteSpace(options.Value.Render.AuthorUrlTemplate)) return null;
        var authors = new Dictionary<string, RenderPerson>(StringComparer.Ordinal);
        foreach (var name in names)
            if (AuthorPage(name, culture) is { } url) authors[name] = new RenderPerson(name, url);
        return authors.Count == 0 ? null : authors;
    }

    /// <summary>An author's page from <see cref="RenderOptions.AuthorUrlTemplate"/>; null without one or without a slug.</summary>
    private string? AuthorPage(string name, string culture)
    {
        var template = options.Value.Render.AuthorUrlTemplate;
        if (string.IsNullOrWhiteSpace(template) || Slug(name) is not { Length: > 0 } slug) return null;
        var url = template.Replace("{slug}", Uri.EscapeDataString(slug), StringComparison.Ordinal)
            .Replace("{language}", Uri.EscapeDataString(culture), StringComparison.Ordinal)
            .Replace("{tenant}", Uri.EscapeDataString(gateway.TenantId ?? ""), StringComparison.Ordinal);
        return url.StartsWith('/') ? options.Value.Render.SiteBaseUrl.TrimEnd('/') + url : url;
    }

    /// <summary>
    /// A name as a slug, as Storage makes them for renditions: letters and digits of any script in lower case, single
    /// hyphens between words, at most 80 characters.
    /// </summary>
    public static string Slug(string text) => soft.square.net.WebApi.Modules.Content.Core.AuthorAggregate.AuthorSlug.From(text);

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    /// <summary>A concept's or term's page from the template; a path goes after the site's address.</summary>
    private string? Page(string template, int id, string? slug, string? scheme, string culture)
    {
        if (string.IsNullOrWhiteSpace(template)) return null;
        var url = template.Replace("{id}", Id(id), StringComparison.Ordinal)
            .Replace("{slug}", Uri.EscapeDataString(slug ?? Id(id)), StringComparison.Ordinal)
            .Replace("{scheme}", Uri.EscapeDataString(scheme ?? ""), StringComparison.Ordinal)
            .Replace("{language}", Uri.EscapeDataString(culture.Split('-', '_')[0]), StringComparison.Ordinal)
            .Replace("{tenant}", Uri.EscapeDataString(gateway.TenantId ?? ""), StringComparison.Ordinal);
        return url.StartsWith('/') ? options.Value.Render.SiteBaseUrl.TrimEnd('/') + url : url;
    }

    /// <summary>What Content reads of Storage's <c>ItemDetail</c>: the item's name, type and scan state.</summary>
    private sealed record ItemDetailWire(ItemWire? Item);

    private sealed record ItemWire(string? Name, string? ContentType, JsonElement? Scan)
    {
        /// <summary>Clean, or a scan state this reader does not know how to read (Storage refuses unclean files itself).</summary>
        public bool IsClean => Scan is not { ValueKind: JsonValueKind.String } scan || string.Equals(scan.GetString(), "Clean", StringComparison.OrdinalIgnoreCase);
    }

    private sealed record ConceptWire(int Id, string Slug, string Name, List<string>? Languages = null);

    private sealed record TermWire(int Id, string SchemeKey, string Name, string Slug, int? ConceptId = null, string? Language = null);
}
