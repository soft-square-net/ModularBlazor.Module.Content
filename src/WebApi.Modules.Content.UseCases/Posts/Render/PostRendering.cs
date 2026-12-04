using Microsoft.Extensions.DependencyInjection;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.DynamicFields.Rendering;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Head;
using soft.square.net.DynamicFields.Rendering.Host;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Contracts.Indexing;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using RenderDevice = soft.square.net.DynamicFields.Rendering.Model.Device;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

/// <summary>
/// A rendered page: the whole HTML document, the language its values are in, the device, whether it is AMP, and which
/// displays it was rendered with (<see cref="RenderDisplays.Published"/>, or <see cref="RenderDisplays.Draft"/> when every
/// display asked for came as a draft).
/// </summary>
public sealed record RenderedPost(string Html, string Culture, string Device, bool Amp, string Displays = RenderDisplays.Published);

/// <summary>What to render a post as: a display key, a device and a language (each optional).</summary>
public sealed record PostRenderAsk(string? Display, string? Device, string? Culture)
{
    public const string DefaultDisplay = "full";
    public const int MaxDisplayLength = 64;

    /// <summary>The display key (lowercase letters, digits, '-' and '.'), the device, or what is wrong with them.</summary>
    public Result<(string Display, RenderDevice Device)> Read()
    {
        var display = string.IsNullOrWhiteSpace(Display) ? DefaultDisplay : Display.Trim();
        if (display.Length > MaxDisplayLength || !display.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '.' or '_'))
            return Result.Invalid(new ValidationError(nameof(Display), "A display key is lowercase letters, digits, '-', '_' and '.'."));
        var device = RenderDevice.Default;
        if (!string.IsNullOrWhiteSpace(Device) && !Enum.TryParse(Device.Trim(), ignoreCase: true, out device))
            return Result.Invalid(new ValidationError(nameof(Device), "The device is default, mobile, tablet, desktop or amp."));
        if (!string.IsNullOrWhiteSpace(Culture) && !PostTranslationRules.IsLanguage(Culture.Trim()))
            return Result.Invalid(new ValidationError(nameof(Culture), "The culture is a language tag such as ar, en or en-GB."));
        return (display, device);
    }
}

/// <summary>
/// Renders a post through DynamicFields' displays with the shared library (<see cref="DisplayPageRenderer"/>, .NET's
/// HtmlRenderer): the post's tree in the language asked (its translation applied first), the fields and displays from
/// DynamicFields (<see cref="IRenderCatalogSource"/>), what DynamicFields doesn't know from the other modules
/// (<see cref="IRenderLookups"/>), and the page's addresses, languages and the tenant's AMP setting from Content. The
/// result is the whole document: head and body; on AMP the full AMP document.
/// <para>
/// Who may see what is the caller's business (the handlers): this renders what it is given. Published pages are cached
/// (<see cref="PostRenderCache"/>); working copies (previews) are not.
/// </para>
/// </summary>
public sealed class PostRendering(DisplayPageRenderer renderer, IRenderCatalogSource catalogs, IRenderLookups lookups,
    PostRenderCache cache, ChildPages children, ITenantContext tenant, IOptions<ContentOptions> options, TimeProvider clock, IServiceProvider services,
    ILogger<PostRendering> log)
{
    /// <summary>The language posts are written in when nothing says (<see cref="SitePaths.Original(Post)"/>).</summary>
    public const string FallbackLanguage = SitePaths.FallbackLanguage;

    /// <summary>The post's live version (its published snapshot and published translations).</summary>
    public Task<Result<RenderedPost>> PublishedAsync(Post post, PostRenderAsk ask, bool anonymous, CancellationToken ct)
    {
        var read = ask.Read();
        if (!read.IsSuccess) return Task.FromResult(read.As<RenderedPost>());
        var languages = post.PublishedTranslations.Select(t => t.Language).ToList();
        var asked = ask.Culture?.Trim();
        // PublishedSnapshot applies the translations of the culture and its parents, as the permalink serves them.
        var snapshot = GetPublished.PublishedSnapshot.Of(post, asked)!;
        return RenderAsync(post, snapshot.Document, snapshot.Body, snapshot.ServedLanguages, languages, read.Value, anonymous,
            working: false, ct);
    }

    /// <summary>
    /// The post as it is being written: its working document and every translation it has (a preview). With
    /// <paramref name="drafts"/>, through the display drafts (<see cref="DraftDisplays"/>) rather than the published displays.
    /// </summary>
    public Task<Result<RenderedPost>> WorkingAsync(Post post, PostRenderAsk ask, CancellationToken ct, bool drafts = false)
    {
        var read = ask.Read();
        if (!read.IsSuccess) return Task.FromResult(read.As<RenderedPost>());
        var document = PostDetails.ReadDocument(post.DocumentJson, post.Title, post.Body, $"Post {post.Id} has an invalid document.");
        var translations = post.Translations;
        var served = PostTranslationRules.Chain(ask.Culture?.Trim(), translations.Select(t => t.Language));
        var chain = served.Select(language => translations.First(t => t.Language == language)).ToList();
        return RenderAsync(post, PostTranslationRules.Apply(document, chain), PostTranslationRules.ApplyToPlainBody(document, post.Body, chain),
            served, post.PublishedTranslations.Select(t => t.Language).ToList(), read.Value, anonymous: false, working: true, ct, drafts);
    }

    private async Task<Result<RenderedPost>> RenderAsync(Post post, PostDocument document, string plainBody, IReadOnlyList<string> served,
        IReadOnlyList<string> liveLanguages, (string Display, Device Device) ask, bool anonymous, bool working, CancellationToken ct,
        bool drafts = false)
    {
        // Drafts only ever for a working copy, which is never cached.
        var draftDisplays = drafts && working ? new DraftDisplays(catalogs) : null;
        if (document.SchemaId == PostDocument.LegacySchemaId)
            return Result.Invalid(new ValidationError("PostKind", "This post has no kind of DynamicFields to render it with; give it one first."));

        var o = options.Value.Render;
        var original = SitePaths.Original(post, document);
        var culture = served.Count > 0 ? served[0] : original;
        var tenantId = tenant.TenantId ?? "";

        var content = Tree(document);
        var amp = o.AmpOn(tenantId);
        // The page's place in the cache but for the display revision, which only DynamicFields knows.
        var key = new PostRenderKey(tenantId, content.Field, content.FieldVersion, ask.Display, -1, ask.Device.ToString(), culture,
            post.Id, ContentVersion(post, working), amp);

        RenderCatalog catalog;
        try { catalog = await new RenderCatalogLoader(draftDisplays ?? catalogs).LoadAsync(content, ask.Display, ask.Device, ct); }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException
                                      || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            log.LogWarning(e, "DynamicFields did not answer for the render of post {Post}", post.Id);
            return Cached(key, working, post.Id) is { } cached ? cached : Result<RenderedPost>.Unavailable("DynamicFields could not be reached to render the post.");
        }
        if (catalog.Field(content.Field, content.FieldVersion) is not { } rootField)
            return Cached(key, working, post.Id) is { } cached ? cached
                : Result<RenderedPost>.Unavailable($"DynamicFields gave no field {content.Field} version {content.FieldVersion} to render the post with"
                    + (anonymous ? " (a public render needs Content's service client, Content:Render:Service*)." : "."));
        content = WithPlainBody(content, rootField, plainBody);

        key = key with { Revision = catalog.Display(content.Field, content.FieldVersion, ask.Display)?.Revision ?? -1 };
        if (!working && cache.Get(key) is { } hit) return hit;

        var sources = await lookups.SourcesAsync(Needs(content, catalog), culture, anonymous, ct);
        if (await children.LinksAsync(post, content, PublishedSnapshotChain(culture), o.SiteBaseUrl, working, ct) is { } links)
            sources = sources with { Links = links };
        var page = Page(post, culture, original, liveLanguages, amp, working);
        foreach (var extras in services.GetService<IEnumerable<IPostRenderExtras>>() ?? [])
        {
            try { await extras.BeforeRenderAsync(post, content, culture, ct); }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                log.LogWarning(e, "{Extras} failed before the render of post {Post}; the page renders without it", extras.GetType().Name, post.Id);
            }
        }
        var rendered = await renderer.RenderAsync(new DisplayRenderRequest(content, catalog, ask.Display, ask.Device, culture,
            RenderMode.Page, sources, page, Preview: working));
        var html = rendered.Document(new DocumentOptions(o.StylesheetList(), string.IsNullOrEmpty(o.AmpCss) ? null : o.AmpCss));
        var result = new RenderedPost(html, culture, ask.Device.ToString(), rendered.Amp,
            draftDisplays is { FellBack: false } ? RenderDisplays.Draft : RenderDisplays.Published);
        if (!working) cache.Set(key, result, Fields(content));
        return result;
    }

    /// <summary>
    /// Without DynamicFields' answer, a published page already rendered (by a signed-in caller, or with the service client)
    /// is still right for this content version: serve it rather than 503. Working copies are never cached.
    /// </summary>
    private RenderedPost? Cached(PostRenderKey key, bool working, int postId)
    {
        if (working || cache.AnyRevision(key) is not { } page) return null;
        log.LogInformation("Post {Post} served from the render cache: DynamicFields gave no field for it", postId);
        return page;
    }

    /// <summary>What changes when the post's content does: its version (every change of the aggregate counts it up).</summary>
    private static string ContentVersion(Post post, bool working) =>
        (working ? "w" : "p") + post.Version.ToString(CultureInfo.InvariantCulture)
        + (post.PublishedUpdatedAt is { } at ? "-" + at.UtcTicks.ToString(CultureInfo.InvariantCulture) : "");

    /// <summary>A post's document as the renderer's tree: each node's field (its schema id) and version, values, style and children.</summary>
    public static RenderContent Tree(PostDocument document) =>
        new(document.SchemaId, document.SchemaVersion, document.Content, document.Style, [.. document.Children.Select(Node)],
            PostTranslationRules.RootId);

    private static RenderContent Node(PostNode node) =>
        new(node.SchemaId, node.SchemaVersion, node.Content, node.Style, [.. node.Children.Select(Node)], node.NodeId);

    /// <summary>
    /// The post's plain body as the root's <c>body</c> value, when the kind has one and the root holds none: the body of a
    /// post written before bodies were contents lives beside the document (<see cref="Post.Body"/>).
    /// </summary>
    private static RenderContent WithPlainBody(RenderContent root, RenderField field, string plainBody)
    {
        const string key = PostTranslationRules.BodyKey;
        if (string.IsNullOrWhiteSpace(plainBody) || field.Property(key) is null || root.Content.ValueKind != JsonValueKind.Object
            || root.Content.TryGetProperty(key, out _))
            return root;
        var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(root.Content.GetRawText()) ?? [];
        values[key] = JsonSerializer.SerializeToElement(plainBody);
        return root with { Content = JsonSerializer.SerializeToElement(values) };
    }

    /// <summary>
    /// The ids the tree's values name, by the kind of each value in its field (the library's own collector merges keywords
    /// and terms), and the bylines written as text.
    /// </summary>
    public static RenderLookupNeeds Needs(RenderContent root, IRenderCatalog catalog)
    {
        HashSet<string> assets = [], keywords = [], terms = [], users = [];
        var authors = new HashSet<string>(StringComparer.Ordinal);
        void Walk(RenderContent c, int depth)
        {
            if (depth > 12) return;
            if (catalog.Field(c.Field, c.FieldVersion) is { } field && c.Content.ValueKind == JsonValueKind.Object)
                foreach (var p in field.Properties)
                {
                    var into = p.Kind switch
                    {
                        PropertyKind.Asset => assets,
                        PropertyKind.Keyword => keywords,
                        PropertyKind.Term => terms,
                        PropertyKind.User => users,
                        // A byline written as text: its author page is looked up by the name as written.
                        PropertyKind.Text when p.SchemaProperty == "author" => authors,
                        _ => null
                    };
                    if (into is null || !c.Content.TryGetProperty(p.Key, out var value)) continue;
                    foreach (var item in value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : Enumerable.Repeat(value, 1))
                        if (item.ValueKind == JsonValueKind.String && item.GetString()?.Trim() is { Length: > 0 } id) into.Add(id);
                }
            foreach (var child in c.Children ?? []) Walk(child, depth + 1);
        }
        Walk(root, 1);
        return new(assets, keywords, terms, users) { Authors = authors };
    }

    /// <summary>Every field the tree uses: a display published for any of them changes the page.</summary>
    public static IReadOnlySet<string> Fields(RenderContent root)
    {
        var fields = new HashSet<string>(StringComparer.Ordinal);
        void Walk(RenderContent c, int depth)
        {
            if (depth > 12) return;
            fields.Add(c.Field);
            foreach (var child in c.Children ?? []) Walk(child, depth + 1);
        }
        Walk(root, 1);
        return fields;
    }

    /// <summary>
    /// The page: its address in this language's subfolder (<see cref="SitePaths"/>), the AMP page, every published language's
    /// address (<c>hreflang</c>), the original language, the site. A
    /// working copy is never indexable and has no addresses unless it is live already.
    /// </summary>
    private PageInfo Page(Post post, string culture, string original, IReadOnlyList<string> liveLanguages, bool amp, bool working)
    {
        var o = options.Value.Render;
        var site = o.SiteBaseUrl.TrimEnd('/');
        string? Url(string path) => site.Length == 0 ? null : site + path;

        // Every language in its subfolder (SitePaths): the page's own, and each published language's for hreflang.
        var languages = SitePaths.Languages(post, original);
        var path = SitePaths.Path(post, SitePaths.Match(culture, languages) ?? original, original);
        var translations = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // hreflang: the languages the post is written or translated in (not a slug's culture without a translation).
        foreach (var (language, address) in SitePaths.Paths(post, original))
            if ((string.Equals(language, original, StringComparison.OrdinalIgnoreCase)
                 || liveLanguages.Contains(language, StringComparer.OrdinalIgnoreCase)) && Url(address) is { } url)
                translations[language] = url;

        var indexing = services.GetService(typeof(IEnvironmentIndexing)) as IEnvironmentIndexing;
        return new PageInfo
        {
            Url = path is null ? null : Url(path),
            AmpUrl = path is null ? null : Url("/amp" + path),
            AmpEnabled = amp,
            Translations = translations.Count > 1 ? translations : null,
            OriginalLanguage = original,
            SiteName = string.IsNullOrWhiteSpace(o.SiteName) ? null : o.SiteName,
            Publisher = string.IsNullOrWhiteSpace(o.SiteName) ? null : new RenderPublisher(o.SiteName, site.Length == 0 ? null : site),
            Indexable = !working && (indexing?.Indexable ?? true),
            Now = clock.GetUtcNow()
        };
    }

    private static IReadOnlyList<string> PublishedSnapshotChain(string culture) => GetPublished.PublishedSnapshot.CultureChain(culture);
}
