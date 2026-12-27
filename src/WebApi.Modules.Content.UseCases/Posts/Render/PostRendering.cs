using soft.square.net.WebApi.Modules.Content.Core;
using Microsoft.Extensions.DependencyInjection;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.DynamicFields.Rendering;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Head;
using soft.square.net.DynamicFields.Rendering.Host;
using soft.square.net.DynamicFields.Rendering.Logic;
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
            return Result.Invalid(new ValidationError(nameof(Display), Texts.T("A display key is lowercase letters, digits, '-', '_' and '.'.")));
        var device = RenderDevice.Default;
        if (!string.IsNullOrWhiteSpace(Device) && !Enum.TryParse(Device.Trim(), ignoreCase: true, out device))
            return Result.Invalid(new ValidationError(nameof(Device), Texts.T("The device is default, mobile, tablet, desktop or amp.")));
        if (!string.IsNullOrWhiteSpace(Culture) && !PostTranslationRules.IsLanguage(Culture.Trim()))
            return Result.Invalid(new ValidationError(nameof(Culture), Texts.T("The culture is a language tag such as ar, en or en-GB.")));
        return (display, device);
    }
}

/// <summary>
/// Renders a post through DynamicFields' displays with the shared library (<see cref="DisplayPageRenderer"/>, .NET's
/// HtmlRenderer): the post's tree in the language asked (its translation applied first), the fields and displays from
/// DynamicFields (<see cref="IRenderCatalogSource"/>), what DynamicFields doesn't know from the other modules
/// (<see cref="IRenderLookups"/>), the page's addresses and languages from Content, and the tenant's AMP setting from Module.Seo (<see cref="TenantAmp"/>). The
/// result is the whole document: head and body; on AMP the full AMP document.
/// <para>
/// Who may see what is the caller's business (the handlers): this renders what it is given. Published pages are cached
/// (<see cref="PostRenderCache"/>); working copies (previews) are not.
/// </para>
/// </summary>
public sealed class PostRendering(DisplayPageRenderer renderer, IRenderCatalogSource catalogs, IRenderLookups lookups,
    PostRenderCache cache, ChildPages children, TenantAmp ampSetting, ITenantContext tenant, IOptions<ContentOptions> options, TimeProvider clock, IServiceProvider services,
    ILogger<PostRendering> log)
{
    /// <summary>The language posts are written in when nothing says (<see cref="SitePaths.Original(Post)"/>).</summary>
    public const string FallbackLanguage = SitePaths.FallbackLanguage;

    /// <summary>A path of the gateway (<c>/api/storage/…</c>) as readers ask for it; an address is left as it is.</summary>
    public async Task<string?> PublicAddressAsync(string? url, string culture, CancellationToken ct) =>
        url is not ['/', ..] ? url
        : (await lookups.SourcesAsync(new RenderLookupNeeds(new HashSet<string>(), new HashSet<string>(), new HashSet<string>(), new HashSet<string>()),
            culture, anonymous: true, ct)).AssetOrigin + url;

    /// <summary>
    /// The post's live version (its published snapshot and published translations), always as a reader who is not signed in
    /// sees it, whoever asks: the page is cached for everyone, and another module (ContentDesigner) asks with its own token.
    /// </summary>
    public Task<Result<RenderedPost>> PublishedAsync(Post post, PostRenderAsk ask, CancellationToken ct)
    {
        var read = ask.Read();
        if (!read.IsSuccess) return Task.FromResult(read.As<RenderedPost>());
        var languages = post.PublishedTranslations.Select(t => t.Language).ToList();
        var asked = ask.Culture?.Trim();
        // PublishedSnapshot applies the translations of the culture and its parents, as the permalink serves them.
        var snapshot = GetPublished.PublishedSnapshot.Of(post, asked)!;
        return RenderAsync(post, snapshot.Document, snapshot.Body, snapshot.ServedLanguages, languages, read.Value, anonymous: true,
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

    /// <summary>
    /// The working copy as someone with a preview link sees it: the same page as <see cref="WorkingAsync"/>, with the lookups
    /// answered by Content's service client (the visitor has no sign-in). Never cached.
    /// </summary>
    public Task<Result<RenderedPost>> PreviewAsync(Post post, PostRenderAsk ask, CancellationToken ct)
    {
        var read = ask.Read();
        if (!read.IsSuccess) return Task.FromResult(read.As<RenderedPost>());
        var document = PostDetails.ReadDocument(post.DocumentJson, post.Title, post.Body, $"Post {post.Id} has an invalid document.");
        var translations = post.Translations;
        var served = PostTranslationRules.Chain(ask.Culture?.Trim(), translations.Select(t => t.Language));
        var chain = served.Select(language => translations.First(t => t.Language == language)).ToList();
        return RenderAsync(post, PostTranslationRules.Apply(document, chain), PostTranslationRules.ApplyToPlainBody(document, post.Body, chain),
            served, post.PublishedTranslations.Select(t => t.Language).ToList(), read.Value, anonymous: true, working: true, ct);
    }

    /// <summary>Whether a list rendered for <paramref name="device"/> is AMP markup: the AMP device with the tenant's AMP on.</summary>
    public async Task<bool> ListAmpAsync(RenderDevice device, CancellationToken ct) =>
        device == RenderDevice.Amp && await ampSetting.OnAsync(tenant.TenantId ?? "", ct);

    private async Task<Result<RenderedPost>> RenderAsync(Post post, PostDocument document, string plainBody, IReadOnlyList<string> served,
        IReadOnlyList<string> liveLanguages, (string Display, Device Device) ask, bool anonymous, bool working, CancellationToken ct,
        bool drafts = false)
    {
        // Drafts only ever for a working copy, which is never cached.
        var draftDisplays = drafts && working ? new DraftDisplays(catalogs) : null;
        if (document.SchemaId == PostDocument.LegacySchemaId)
            return Result.Invalid(new ValidationError("PostKind", Texts.T("This post has no kind of DynamicFields to render it with; give it one first.")));

        var o = options.Value.Render;
        var tenantId = tenant.TenantId ?? "";
        var original = working
            ? SitePaths.Working(post, document, options.Value.LanguageOf(tenantId))
            : SitePaths.Original(post, document);
        var culture = served.Count > 0 ? served[0] : original;

        var content = WithoutPostLists(Tree(document));
        var amp = await ampSetting.OnAsync(tenantId, ct);
        // The page's place in the cache but for the display revision, which only DynamicFields knows.
        var key = new PostRenderKey(tenantId, content.Field, content.FieldVersion, ask.Display, -1, ask.Device.ToString(), culture,
            post.Id, ContentVersion(post, working), amp);

        RenderCatalog catalog;
        try { catalog = await new RenderCatalogLoader(draftDisplays ?? catalogs).LoadAsync(content, ask.Display, ask.Device, ct); }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException
                                      || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            log.LogWarning(e, "DynamicFields did not answer for the render of post {Post}", post.Id);
            return Cached(key, working, post.Id) is { } cached ? cached : Result<RenderedPost>.Unavailable(Texts.T("DynamicFields could not be reached to render the post."));
        }
        if (catalog.Field(content.Field, content.FieldVersion) is not { } rootField)
            return Cached(key, working, post.Id) is { } cached ? cached
                : Result<RenderedPost>.Unavailable(Texts.T("DynamicFields gave no field {0} version {1} to render the post with", content.Field, content.FieldVersion)
                    + (anonymous ? Texts.T(" (a public render needs Content's service client, Content:Render:Service*).") : "."));
        // A display the post's kind does not have (the tenant's, a draft when asked, or a starter that fits) is not found:
        // the starter layout stands in only for the default page, so a format a reader asks for is never a generic page.
        if (!HasDisplay(catalog, rootField, content.FieldVersion, ask.Display))
            return Result<RenderedPost>.NotFound(Texts.T("{0} has no display '{1}'.", content.Field, ask.Display));
        content = WithPlainBody(content, rootField, plainBody);
        // A live post's empty caption, alt or credit is Media's, pinned at publish (MD2); a working copy has no pins.
        content = PublishedAssetTexts.Resolve(content, catalog, culture);

        key = key with { Revision = catalog.Display(content.Field, content.FieldVersion, ask.Display)?.Revision ?? -1 };
        if (!working && cache.Get(key) is { } hit) return hit;

        var sources = await lookups.SourcesAsync(Needs(content, catalog), culture, anonymous, ct);
        if (await children.LinksAsync(post, content, PublishedSnapshotChain(culture), o.SiteBaseUrl, working, ct) is { } links)
            sources = sources with { Links = links };
        if (await ReferencedPostsAsync(content, catalog, culture, ct) is { } referenced)
            sources = sources with { Posts = referenced };
        var page = Page(post, culture, original, liveLanguages, amp, working);
        var shown = Shown(content, catalog);
        foreach (var extras in services.GetService<IEnumerable<IPostRenderExtras>>() ?? [])
        {
            try { await extras.BeforeRenderAsync(post, shown, culture, ct); }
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
    /// A live post as an item of a public list (<see cref="Lists.ListPublicPostsQuery"/>), in <paramref name="language"/>
    /// (a subfolder segment: the snapshot in that language, its parents, else its own): its title, summary, lead image and
    /// <c>noindex</c> and <c>canonical</c> values by its kind's roles (the field from DynamicFields; without it, the post's
    /// title alone), its dates and addresses, and with <paramref name="display"/> its HTML in that list display, the title
    /// a heading at <paramref name="headingLevel"/> (a starter display, else the starter layout, when the kind has none),
    /// through the display's tree for <paramref name="device"/>.
    /// The HTML is cached as public pages are (<see cref="PostRenderCache"/>). Null when the post is not live under a prefix.
    /// </summary>
    public async Task<Lists.PublicListItem?> ListItemAsync(Post post, string language, string? display, int headingLevel, CancellationToken ct,
        RenderDevice device = RenderDevice.Default)
    {
        if (post.PublishedAt is not { } publishedAt) return null;
        var snapshot = GetPublished.PublishedSnapshot.Of(post, language)!;
        if (snapshot.CanonicalPath is not { } path) return null;
        var o = options.Value.Render;
        var site = o.SiteBaseUrl.TrimEnd('/');
        var content = Tree(snapshot.Document);
        var culture = snapshot.Language;

        RenderField? field = null;
        if (snapshot.Document.SchemaId != PostDocument.LegacySchemaId)
        {
            try { field = await catalogs.FieldAsync(content.Field, content.FieldVersion, ct); }
            catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException
                                          || (e is TaskCanceledException && !ct.IsCancellationRequested))
            {
                log.LogDebug(e, "DynamicFields did not answer for list item {Post}; it is listed by its title", post.Id);
            }
        }
        // The lead image's alt left empty is Media's, pinned at publish (MD2).
        if (field is not null && PublishedAssetTexts.Fill(content.Content, field, culture) is { } filled) content = content with { Content = filled };
        // The item's values as the post's page shows them (DynamicFields' value rules): what a show-when rule hides is not
        // listed, and a calculated value is the computed one. The list display's render applies the rules itself.
        var values = field is null ? content.Content : RenderLogic.Apply(content, new RenderCatalog().Add(field)).Content;
        string? Text(RenderProperty? p) =>
            p is not null && values.ValueKind == JsonValueKind.Object && values.TryGetProperty(p.Key, out var v)
            && v.ValueKind == JsonValueKind.String && v.GetString()?.Trim() is { Length: > 0 } t ? t : null;

        var title = (field is null ? null : Text(SeoRoles.TitleOf(field))) ?? snapshot.Title;
        var summary = field is null ? null : Text(field.BySchema("description"));
        var noindex = values.ValueKind == JsonValueKind.Object && values.TryGetProperty("noindex", out var n)
                      && n.ValueKind == JsonValueKind.True;
        var canonical = field is null ? null : Text(field.Property("canonical"));
        var own = site + path;
        var elsewhere = canonical is not null && !string.Equals(canonical.TrimEnd('/'), own.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(canonical.TrimEnd('/'), path.TrimEnd('/'), StringComparison.Ordinal);

        Lists.ListImage? lead = null;
        if (field is not null && Text(SeoRoles.LeadImageOf(field)) is { } leadId)
        {
            var sources = await lookups.SourcesAsync(new RenderLookupNeeds(new HashSet<string> { leadId }, new HashSet<string>(),
                new HashSet<string>(), new HashSet<string>()) { Versions = PublishedAssetTexts.Versions(content) }, culture, anonymous: true, ct);
            var alt = Text(field.Property("imageAlt"));
            if (sources.Images?.GetValueOrDefault(leadId) is { } image) lead = ListImage(image, alt, sources.AssetOrigin);
            else lead = new Lists.ListImage(leadId, null, 0, 0, alt, null);
        }

        string? html = null;
        if (display is not null && snapshot.Document.SchemaId != PostDocument.LegacySchemaId)
            html = await ListHtmlAsync(post, snapshot, content, culture, display, device, headingLevel, site.Length == 0 ? null : own, ct);

        return new Lists.PublicListItem(post.StablePublicId, post.PostKind, title, summary, lead, post.FirstPublishedAt ?? publishedAt,
            publishedAt, post.PublishedUpdatedAt ?? publishedAt, path, snapshot.Addresses, noindex, canonical, elsewhere, html);
    }

    /// <summary>The most posts a page's Reference values are looked up for; the rest show the headline they were picked with.</summary>
    public const int MaxReferencedPosts = 24;

    /// <summary>
    /// The posts the tree's Reference values name (<c>RenderSources.Posts</c>, by post id, the key of the
    /// <c>content.posts</c> lookup), as readers get them now: a live post as it is listed (<see cref="ListItemAsync"/>:
    /// its headline, summary, lead image and address in the page's language, else its own) with its kind's schema.org
    /// type; a post that is not live any more by its last published headline, without an address. A post never
    /// published, or one that cannot be read, is left out: the card shows the headline it was picked with. Null when
    /// there are none (or no posts repository, as in a host without Content's database).
    /// </summary>
    private async Task<IReadOnlyDictionary<string, RenderPost>?> ReferencedPostsAsync(RenderContent content, IRenderCatalog catalog,
        string culture, CancellationToken ct)
    {
        var ids = RenderNeeds.Collect(content, catalog).Posts
            .Select(k => int.TryParse(k, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : (int?)null)
            .OfType<int>().Distinct().Take(MaxReferencedPosts).ToList();
        if (ids.Count == 0 || services.GetService(typeof(IReadRepository<Post>)) is not IReadRepository<Post> posts) return null;

        var site = options.Value.Render.SiteBaseUrl.TrimEnd('/');
        var found = new Dictionary<string, RenderPost>(StringComparer.Ordinal);
        foreach (var post in await posts.ListAsync(new Core.PostAggregate.Specifications.EverPublishedPostsByIdsSpec(ids), ct) ?? [])
        {
            var id = post.Id.ToString(CultureInfo.InvariantCulture);
            if (post.PublishedAt is null)
            {
                if (post.PublishedTitle?.Trim() is { Length: > 0 } last) found[id] = new RenderPost(last, PublishedAt: post.FirstPublishedAt, Live: false);
                continue;
            }
            try
            {
                if (await ListItemAsync(post, culture, display: null, headingLevel: 2, ct) is not { } item) continue;
                var document = GetPublished.PublishedSnapshot.Of(post, culture)!.Document;
                var type = document.SchemaId == PostDocument.LegacySchemaId ? null
                    : (await catalogs.FieldAsync(document.SchemaId, document.SchemaVersion, ct))?.SchemaType;
                found[id] = new RenderPost(item.Title, site.Length == 0 ? null : site + item.Path, item.Summary, item.LeadImage?.Image,
                    string.IsNullOrWhiteSpace(type) ? null : type, item.FirstPublishedAt);
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException
                                          || (e is TaskCanceledException && !ct.IsCancellationRequested))
            {
                log.LogDebug(e, "Referenced post {Post} could not be read; it shows the headline it was picked with", post.Id);
            }
        }
        return found.Count == 0 ? null : found;
    }

    /// <summary>The post in a list display (only the body: a list item has no head of its own); null when DynamicFields cannot render it.</summary>
    private async Task<string?> ListHtmlAsync(Post post, GetPublished.PublishedPost snapshot, RenderContent content, string culture,
        string display, RenderDevice device, int headingLevel, string? url, CancellationToken ct)
    {
        var tenantId = tenant.TenantId ?? "";
        // The list's heading level is part of the key: the same display at another level is another fragment.
        var cacheDisplay = $"{display}@list-h{headingLevel.ToString(CultureInfo.InvariantCulture)}";
        // The device is part of the key too: each has its own tree, and AMP its own elements.
        var amp = await ListAmpAsync(device, ct);
        var key = new PostRenderKey(tenantId, content.Field, content.FieldVersion, cacheDisplay, -1, device.ToString(), culture,
            post.Id, ContentVersion(post, working: false), amp);

        RenderCatalog catalog;
        try { catalog = await new RenderCatalogLoader(catalogs).LoadAsync(content, display, device, ct); }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException
                                      || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            log.LogDebug(e, "DynamicFields did not answer for the list display of post {Post}", post.Id);
            return Cached(key, working: false, post.Id)?.Html;
        }
        if (catalog.Field(content.Field, content.FieldVersion) is not { } rootField) return Cached(key, working: false, post.Id)?.Html;
        content = WithPlainBody(content, rootField, snapshot.Body);
        content = PublishedAssetTexts.Resolve(content, catalog, culture);
        key = key with { Revision = catalog.Display(content.Field, content.FieldVersion, display)?.Revision ?? -1 };
        if (cache.Get(key) is { } hit) return hit.Html;

        var sources = await lookups.SourcesAsync(Needs(content, catalog), culture, anonymous: true, ct);
        var indexing = services.GetService(typeof(IEnvironmentIndexing)) as IEnvironmentIndexing;
        var page = new PageInfo { Url = url, OriginalLanguage = snapshot.OriginalLanguage, AmpEnabled = amp, Indexable = indexing?.Indexable ?? true, Now = clock.GetUtcNow() };
        var rendered = await renderer.RenderAsync(new DisplayRenderRequest(content, catalog, display, device, culture,
            RenderMode.List, sources, page, HeadingLevel: headingLevel, UseStarterDisplays: true));
        cache.Set(key, new RenderedPost(rendered.Html, culture, device.ToString(), rendered.Amp), Fields(content));
        return rendered.Html;
    }

    /// <summary>A lead image with the address of its original crop's largest size (a JPEG when Storage makes one).</summary>
    private static Lists.ListImage ListImage(RenderImage image, string? alt, string? origin)
    {
        string? url = image.Url;
        if (image.Path is { Length: > 0 } imagePath)
        {
            var size = image.Crops?.FirstOrDefault(c => c.Name == "original")?.Sizes.OrderByDescending(s => s.Width).FirstOrDefault()
                       ?? new ImageSize(image.Width, image.Height);
            var format = image.Formats is { Count: > 0 } formats
                ? formats.FirstOrDefault(f => f is "jpg" or "jpeg") ?? formats[0]
                : "jpg";
            var rendition = $"{imagePath.TrimEnd('/')}/{size.Width}x{size.Height}/{image.Slug ?? "image"}.{format}"
                            + (image.Version is { Length: > 0 } v ? "?v=" + Uri.EscapeDataString(v) : "");
            url = rendition.StartsWith('/') && origin is { Length: > 0 } ? origin.TrimEnd('/') + rendition : rendition;
        }
        return new Lists.ListImage(image.FileId, url, image.Width, image.Height, alt ?? image.Alt, image);
    }

    /// <summary>
    /// Whether a page can be rendered in <paramref name="display"/>: the default display (<c>full</c>) always can (the
    /// starter layout stands in when the kind has none); any other key only when the tenant has it (or its draft) or the
    /// starter library has one that fits the field, as the renderer chooses (<see cref="DisplayView.Choose"/>).
    /// </summary>
    public static bool HasDisplay(IRenderCatalog catalog, RenderField field, int version, string display) =>
        display == PostRenderAsk.DefaultDisplay
        || DisplayView.Choose(catalog, field, version, [display], starters: true) is not null;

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

    /// <summary>The starter block that lists other posts; ContentDesigner draws it, from the public lists.</summary>
    public const string PostListField = "block.posts";

    /// <summary>
    /// The tree without its post list blocks: their values only name other posts (a source, a count), which a display
    /// render would show as text. ContentDesigner's pages show the posts themselves.
    /// </summary>
    public static RenderContent WithoutPostLists(RenderContent content) =>
        content.Children is not { Count: > 0 } children
            ? content
            : content with { Children = [.. children.Where(c => c.Field != PostListField).Select(WithoutPostLists)] };

    /// <summary>
    /// The tree as its page shows it: its fields' value rules applied, without the contents whose field is not in the
    /// catalog (the renderer leaves those out). The renderer does both itself; this is for what reads the tree beside it.
    /// </summary>
    private static RenderContent Shown(RenderContent content, IRenderCatalog catalog)
    {
        RenderContent Known(RenderContent node) => node.Children is not { Count: > 0 } children
            ? node
            : node with { Children = [.. children.Where(c => catalog.Field(c.Field, c.FieldVersion) is not null).Select(Known)] };
        return RenderLogic.Apply(Known(content), catalog);
    }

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
        HashSet<string> assets = [], keywords = [], terms = [], users = [], embeds = [];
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
                        // An embed's address: its oEmbed text is asked of DynamicFields.
                        PropertyKind.Embed => embeds,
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
        return new(assets, keywords, terms, users) { Authors = authors, Versions = PublishedAssetTexts.Versions(root), Embeds = embeds };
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
