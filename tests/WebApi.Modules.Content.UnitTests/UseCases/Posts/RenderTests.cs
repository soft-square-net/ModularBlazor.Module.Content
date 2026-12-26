using System.Text.Json;
using Ardalis.Specification;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.DynamicFields.Rendering;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Host;
using soft.square.net.DynamicFields.Rendering.Logic;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.DynamicFields.Rendering.Starters;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

/// <summary>
/// The post render (wave 3c): a post rendered through DynamicFields' displays with the shared library, as a whole page;
/// who may see what (the working copy for those who may see the post, the live version for anyone); translations; the
/// page's addresses and AMP; the page cache and its drop on <c>dynamicfields.display-published.v1</c>.
/// </summary>
public class RenderTests
{
    private const string Tenant = "acme";
    private const string Kind = PostKinds.News;

    private readonly PostFixture _fixture = new(PostBuilder.Owner);
    private readonly FakeCatalog _catalog = new();
    private readonly FakeLookups _lookups = new();
    private readonly FakeSeo _seo = new();
    private readonly TenantAmpCache _ampCache = new();
    private readonly PostRenderCache _cache;
    private readonly ITenantContext _tenant = Substitute.For<ITenantContext>();
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public RenderTests()
    {
        _tenant.TenantId.Returns(Tenant);
        _fixture.Options.Value.Render.SiteBaseUrl = "https://news.example.com";
        _fixture.Options.Value.Render.SiteName = "Example News";
        _cache = new PostRenderCache(_fixture.Options, _fixture.Clock);
    }

    private PostRendering Rendering => new(
        new DisplayPageRenderer(new ServiceCollection().BuildServiceProvider(), NullLoggerFactory.Instance),
        _catalog, _lookups, _cache, new ChildPages(_fixture.ContentReader, _fixture.Reader), Amp, _tenant, _fixture.Options, _fixture.Clock, _services,
        NullLogger<PostRendering>.Instance);

    private readonly IServiceProvider _services = Substitute.For<IServiceProvider>();

    private TenantAmp Amp => new(_seo, _ampCache, _fixture.Clock, NullLogger<TenantAmp>.Instance);

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static PostDocument Root(string headline) =>
        new(Kind, 1, Json(new { headline, description = "What happened today.", inLanguage = "en", image = "file-1" }), Json(new { }), []);

    /// <summary>A draft of the news kind, stored, its owner signed in.</summary>
    private Post Draft(string headline = "Cairo opens its new museum")
    {
        var post = WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), headline, "", _fixture.Clock.Now, Kind, Root(headline)), 7);
        _fixture.Stored(post);
        return post;
    }

    private Post Published(string headline = "Cairo opens its new museum") => GoLive(Draft(headline));

    /// <summary>Takes a post through the desk to its live version under <c>/news</c>.</summary>
    private Post GoLive(Post post, PublishPlan? plan = null)
    {
        var now = _fixture.Clock.Now;
        post.Submit(PostBuilder.Owner, now);
        post.Accept(PostBuilder.Manager, PostBuilder.Shift, now);
        post.Assign(PostBuilder.Manager, PostBuilder.Reviewer, now);
        post.Approve(PostBuilder.Reviewer, now);
        post.Publish(PostBuilder.Desk, now, plan, urlPrefix: "news");
        return post;
    }

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, TranslatedText>> Headline(string text) =>
        new Dictionary<string, IReadOnlyDictionary<string, TranslatedText>>
        {
            [PostTranslationRules.RootId] = new Dictionary<string, TranslatedText> { ["headline"] = new(Json(text), "hash") }
        };

    private Task<Result<RenderedPost>> RenderAsync(int id, string? device = null, string? culture = null, string? display = null,
        string? displays = null) =>
        new RenderPostHandler(_fixture.Reader, _fixture.Details, _fixture.Editors, Rendering)
            .Handle(new RenderPostQuery(id, display, device, culture, displays), Ct).AsTask();

    private Task<Result<RenderedPost>> RenderPublicAsync(Post post, string? device = null, string? culture = null, string? display = null) =>
        new RenderPublishedPostHandler(_fixture.Reader, Rendering)
            .Handle(new RenderPublishedPostQuery(post.StablePublicId, display, device, culture), Ct).AsTask();

    // ---- Display keys: a format nobody has is not found (P4) ----

    [Fact]
    public async Task A_display_the_kind_does_not_have_is_not_found_not_a_generic_page()
    {
        var post = Published();

        var working = await RenderAsync(post.Id, display: "full-nothing");
        var live = await RenderPublicAsync(post, display: "full-nothing");

        Assert.Equal(ResultStatus.NotFound, working.Status);
        Assert.Equal(ResultStatus.NotFound, live.Status);
        // Nothing was looked up for a page that is not rendered.
        Assert.Null(_lookups.Needs);
    }

    [Fact]
    public async Task The_default_display_falls_back_to_the_starter_layout_when_the_kind_has_none()
    {
        var post = Published();

        var result = await RenderPublicAsync(post, display: "full");

        Assert.True(result.IsSuccess);
        Assert.Contains("data-df-display=\"starter\"", result.Value.Html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_display_the_tenant_has_renders_with_it()
    {
        var post = Published();
        _catalog.Displays[(Kind, 1, "full-visual")] = new ResolvedDisplay("full-visual", 3, null, null,
            new DisplayTrees(new DisplayNode { Kind = "value", Id = "title", Property = "headline", As = "heading" }));

        var result = await RenderPublicAsync(post, display: "full-visual");

        Assert.True(result.IsSuccess);
        Assert.Contains("data-df-display=\"full-visual\"", result.Value.Html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_starter_format_that_fits_the_kind_renders_without_a_tenant_display()
    {
        _catalog.Fields[(Kind, 1)] = StarterNews;
        var post = Published();

        foreach (var format in StarterFormats.All)
        {
            var result = await RenderPublicAsync(post, display: format.Key);

            Assert.True(result.IsSuccess, format.Key);
            Assert.Contains($"data-df-display=\"{format.Key}\"", result.Value.Html, StringComparison.Ordinal);
        }
    }

    // ---- Factbox and correction (proposal #20): no render source of their own; corrections go in the JSON-LD ----

    /// <summary>DynamicFields' starter <c>block.factbox</c> (1.0.0-preview.10).</summary>
    private static RenderField StarterFactbox { get; } = new("block.factbox", 1, "Factbox", "WPSideBar",
    [
        new RenderProperty("title", "Title", PropertyKind.Text, SchemaProperty: "name"),
        new RenderProperty("items", "Facts", PropertyKind.Text, Multiple: true),
        new RenderProperty("source", "Source", PropertyKind.Text)
    ]);

    /// <summary>DynamicFields' starter <c>block.correction</c> (1.0.0-preview.10).</summary>
    private static RenderField StarterCorrection { get; } = new("block.correction", 1, "Correction", "CorrectionComment",
    [
        new RenderProperty("kind", "Kind", PropertyKind.Choice),
        new RenderProperty("text", "Text", PropertyKind.Text, SchemaProperty: "text"),
        new RenderProperty("date", "Date", PropertyKind.Date, SchemaProperty: "datePublished")
    ]);

    [Fact]
    public async Task A_factbox_and_corrections_render_as_asides_and_corrections_go_in_the_json_ld_without_new_sources()
    {
        _catalog.Fields[("block.factbox", 1)] = StarterFactbox;
        _catalog.Fields[("block.correction", 1)] = StarterCorrection;
        // The kind takes them (a starter body would hold them; here they sit at the top of the post).
        _catalog.Fields[(Kind, 1)] = _catalog.Fields[(Kind, 1)] with
        {
            Children = [new RenderChildRule("block.factbox", 1, null!), new RenderChildRule("block.correction", 1, null!)]
        };
        PostNode Block(string id, string field, object values) => new(id, Kind, field, 1, Json(values), Json(new { }), []);
        var document = Root("Cairo opens its new museum") with
        {
            Children =
            [
                Block("fb", "block.factbox", new { title = "Key facts", items = new[] { "Opened: 2026", "Halls: 12" }, source = "The museum" }),
                Block("c1", "block.correction", new { kind = "correction", text = "An earlier version gave the wrong opening year.", date = "2026-12-07" }),
                Block("c2", "block.correction", new { kind = "update", text = "Ticket prices were added.", date = "2026-12-08" })
            ]
        };
        var post = WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "Cairo opens its new museum", "", _fixture.Clock.Now, Kind, document), 7);
        _fixture.Stored(post);

        var result = await RenderAsync(post.Id);

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        var html = result.Value.Html;
        Assert.Contains("data-df-box=\"sidebar\"", html, StringComparison.Ordinal);
        Assert.Contains("Halls: 12", html, StringComparison.Ordinal);
        Assert.Contains("data-df-note=\"correction\"", html, StringComparison.Ordinal);
        Assert.Contains("data-df-note=\"update\"", html, StringComparison.Ordinal);
        // Nothing to look up for them: no asset, keyword, term, user or embed.
        var needs = _lookups.Needs!;
        Assert.DoesNotContain(needs.Assets, a => a != "file-1");
        Assert.Empty(needs.Embeds);
        Assert.Empty(needs.Users);
        // The post's JSON-LD carries the correction (a CorrectionComment), never the update.
        var ld = string.Concat(System.Text.RegularExpressions.Regex.Matches(html,
            @"<script type=""application/ld\+json""[^>]*>(.*?)</script>", System.Text.RegularExpressions.RegexOptions.Singleline).Select(m => m.Groups[1].Value));
        Assert.Contains("\"correction\"", ld, StringComparison.Ordinal);
        Assert.Contains("CorrectionComment", ld, StringComparison.Ordinal);
        Assert.Contains("wrong opening year", ld, StringComparison.Ordinal);
        Assert.DoesNotContain("Ticket prices", ld, StringComparison.Ordinal);
    }

    /// <summary>The news kind with every value the starter formats show (DynamicFields' starter <c>post.news</c>).</summary>
    private static RenderField StarterNews { get; } = new(Kind, 1, "News", "NewsArticle",
    [
        new RenderProperty("headline", "Headline", PropertyKind.Text, SchemaProperty: "headline"),
        new RenderProperty("description", "Summary", PropertyKind.Text, SchemaProperty: "description"),
        new RenderProperty("inLanguage", "Language", PropertyKind.Text, SchemaProperty: "inLanguage"),
        new RenderProperty("image", "Main image", PropertyKind.Asset, SchemaProperty: "image"),
        new RenderProperty("author", "Author", PropertyKind.Text, SchemaProperty: "author"),
        new RenderProperty("datePublished", "Published", PropertyKind.DateTime, SchemaProperty: "datePublished"),
        new RenderProperty("dateModified", "Modified", PropertyKind.DateTime, SchemaProperty: "dateModified"),
        new RenderProperty("section", "Section", PropertyKind.Term, SchemaProperty: "articleSection"),
        new RenderProperty("keywords", "Keywords", PropertyKind.Keyword, Multiple: true, SchemaProperty: "keywords"),
        new RenderProperty("dateline", "Dateline", PropertyKind.Text, SchemaProperty: "dateline")
    ], CanBeRoot: true, UrlPrefix: "news");

    [Fact]
    public async Task The_owner_gets_the_whole_page_of_a_draft_never_indexed()
    {
        var post = Draft();

        var result = await RenderAsync(post.Id);

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors.Concat(result.ValidationErrors.Select(e => e.ErrorMessage))));
        var html = result.Value.Html;
        Assert.StartsWith("<!DOCTYPE html>", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<title>Cairo opens its new museum", html, StringComparison.Ordinal);
        Assert.Contains("<h1", html, StringComparison.Ordinal);
        Assert.Contains("noindex", html, StringComparison.Ordinal);
        Assert.Contains("application/ld+json", html, StringComparison.Ordinal);
        Assert.Equal("en", result.Value.Culture);
        // Signed in: Storage is asked as the caller, and the image is in the page with an absolute address.
        Assert.False(_lookups.LastAnonymous);
        Assert.Contains("file-1", _lookups.Needs!.Assets);
        Assert.Contains("https://api.example.com/api/storage/public/acme/file-1", html, StringComparison.Ordinal);
    }

    // ---- The tenant's default language, for a post that names none ----

    private const string ArabicHeadline = "القاهرة تفتتح متحفها الجديد";

    /// <summary>A draft whose root has no <c>inLanguage</c>.</summary>
    private Post WithoutLanguage()
    {
        _catalog.Fields[(Kind, 1)] = StarterNews;
        var root = new PostDocument(Kind, 1, Json(new { headline = ArabicHeadline, datePublished = "2026-12-20T09:00:00Z" }), Json(new { }), []);
        var post = WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), ArabicHeadline, "", _fixture.Clock.Now, Kind, root), 7);
        _fixture.Stored(post);
        return post;
    }

    private PostContents Contents => new(_fixture.Store, tenant: _tenant, options: _fixture.Options);

    private static void AssertPage(RenderedPost page, string language, string direction, string month)
    {
        Assert.Equal(language, page.Culture);
        var tag = System.Text.RegularExpressions.Regex.Match(page.Html, "<html[^>]*>").Value;
        Assert.Contains($"lang=\"{language}\"", tag, StringComparison.Ordinal);
        Assert.Contains($"dir=\"{direction}\"", tag, StringComparison.Ordinal);
        var dates = System.Text.RegularExpressions.Regex.Matches(page.Html, "<time[^>]*>(.*?)</time>").Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[1].Value)).ToList();
        Assert.Contains(dates, d => d.Contains(month, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_draft_without_a_language_is_in_the_tenants_default_one()
    {
        _fixture.Options.Value.TenantLanguages = $"other=fr, {Tenant}=ar";
        var post = WithoutLanguage();

        AssertPage((await RenderAsync(post.Id)).Value, "ar", "rtl", "ديسمبر");
    }

    [Fact]
    public async Task The_posts_details_name_the_language_its_page_is_in()
    {
        var post = WithoutLanguage();
        async Task<string> LanguageAsync() => (await _fixture.DetailsOf(_tenant).GetAsync(post.Id, Ct)).Value.Language;

        Assert.Equal("en", await LanguageAsync());

        _fixture.Options.Value.TenantLanguages = $"other=fr, {Tenant}=ar";
        Assert.Equal("ar", await LanguageAsync());

        GoLive(post, await Contents.PlanAsync(post, new Dictionary<Guid, ContentItem>(), Ct));
        _fixture.Options.Value.TenantLanguages = $"{Tenant}=fr"; // a live post keeps the language it went live in
        Assert.Equal("ar", await LanguageAsync());
    }

    [Fact]
    public async Task Without_a_default_language_a_draft_is_english_as_before()
    {
        _fixture.Options.Value.TenantLanguages = "other=ar";
        var post = WithoutLanguage();

        AssertPage((await RenderAsync(post.Id)).Value, "en", "ltr", "Dec");
    }

    [Fact]
    public async Task A_post_goes_live_in_the_default_language_and_keeps_it_when_the_default_changes()
    {
        _fixture.Options.Value.DefaultLanguage = "ar";
        var post = WithoutLanguage();
        GoLive(post, await Contents.PlanAsync(post, new Dictionary<Guid, ContentItem>(), Ct));

        AssertPage((await RenderPublicAsync(post)).Value, "ar", "rtl", "ديسمبر");
        _fixture.Options.Value.DefaultLanguage = "fr";
        Contents.FollowDefaultLanguage(post); // as publishing it again does

        Assert.Equal($"/ar/news/{post.StablePublicId}", SitePaths.Path(post, "ar", SitePaths.Original(post)));
        AssertPage((await RenderAsync(post.Id)).Value, "ar", "rtl", "ديسمبر");
    }

    [Fact]
    public async Task A_post_live_before_the_default_language_was_set_stays_where_it_is()
    {
        var post = GoLive(WithoutLanguage());
        _fixture.Options.Value.DefaultLanguage = "ar";
        Contents.FollowDefaultLanguage(post);

        Assert.Null(post.Language);
        AssertPage((await RenderPublicAsync(post)).Value, "en", "ltr", "Dec");
        AssertPage((await RenderAsync(post.Id)).Value, "en", "ltr", "Dec");
        Assert.Equal($"/en/news/{post.StablePublicId}", SitePaths.Path(post, "en", SitePaths.Original(post)));

        post.Unpublish(PostBuilder.Desk, PostRemovalReasons.Unpublished, null, _fixture.Clock.Now);
        Contents.FollowDefaultLanguage(post); // taken down: its old address still answers in that language
        Assert.Null(post.Language);
    }

    [Fact]
    public async Task A_scheduled_post_takes_the_default_language_when_the_clock_publishes_it()
    {
        _fixture.Options.Value.DefaultLanguage = "ar";
        var post = WithoutLanguage();

        await Contents.DueDocumentAsync(post, Ct);

        Assert.Equal("ar", post.Language);
    }

    [Theory]
    [InlineData("", "", null)]
    [InlineData("ar", "", "ar")]
    [InlineData("ar", "ACME = en-GB", "en-GB")]
    [InlineData("ar", "other=fr", "ar")]
    [InlineData("", "acme=not a tag, acme", null)]
    [InlineData("not a tag", "", null)]
    public void The_default_language_is_the_tenants_own_else_everyones(string all, string perTenant, string? expected) =>
        Assert.Equal(expected, new ContentOptions { DefaultLanguage = all, TenantLanguages = perTenant }.LanguageOf(Tenant));

    [Fact]
    public async Task A_caller_who_may_not_see_the_post_gets_not_found()
    {
        var post = Draft();
        _fixture.SignIn("someone-else");

        var result = await RenderAsync(post.Id);

        Assert.Equal(ResultStatus.NotFound, result.Status);
        Assert.Null(_lookups.Needs);
    }

    [Fact]
    public async Task A_draft_has_no_public_page()
    {
        var post = Draft();

        var result = await RenderPublicAsync(post);

        Assert.Equal(ResultStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task The_public_page_is_the_live_version_while_the_working_copy_shows_the_edit()
    {
        var post = Published("The live headline");
        post.ChangeRoot(PostEditor.Desk, PostBuilder.Desk, 1, Root("The edited headline").Content, Json(new { }), _fixture.Clock.Now,
            TimeSpan.FromDays(1));

        var live = await RenderPublicAsync(post);
        var working = await RenderAsync(post.Id);

        Assert.Contains("The live headline", live.Value.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("The edited headline", live.Value.Html, StringComparison.Ordinal);
        Assert.Contains("The edited headline", working.Value.Html, StringComparison.Ordinal);
        // The live page is the site's, with its address; the working copy still never indexed.
        Assert.Contains($"https://news.example.com/en/news/{post.StablePublicId}", live.Value.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("noindex", live.Value.Html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_translation_that_is_not_live_shows_only_in_the_working_copy()
    {
        var post = Published();
        post.Translate(PostBuilder.Desk, "ar", Headline("القاهرة تفتتح متحفها الجديد"), _fixture.Clock.Now, hold: true);

        var working = await RenderAsync(post.Id, culture: "ar-EG");
        var live = await RenderPublicAsync(post, culture: "ar-EG");

        Assert.Equal("ar", working.Value.Culture);
        Assert.Contains("القاهرة تفتتح متحفها الجديد", working.Value.Html, StringComparison.Ordinal);
        Assert.Contains("dir=\"rtl\"", working.Value.Html, StringComparison.Ordinal);
        Assert.Equal("en", live.Value.Culture);
        Assert.DoesNotContain("القاهرة", live.Value.Html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_live_translation_is_served_to_readers_of_its_language()
    {
        var post = Published();
        post.Translate(PostBuilder.Desk, "ar", Headline("القاهرة تفتتح متحفها الجديد"), _fixture.Clock.Now);

        var live = await RenderPublicAsync(post, culture: "ar");

        Assert.Equal("ar", live.Value.Culture);
        Assert.Contains("lang=\"ar\"", live.Value.Html, StringComparison.Ordinal);
        Assert.Contains("القاهرة تفتتح متحفها الجديد", live.Value.Html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_anonymous_reader_is_looked_up_for_as_anonymous()
    {
        var post = Published();
        _fixture.Access.UserId.Returns((string?)null);

        var live = await RenderPublicAsync(post);

        Assert.True(live.IsSuccess);
        Assert.True(_lookups.LastAnonymous);
    }

    [Fact]
    public async Task A_signed_in_caller_gets_the_published_page_every_reader_gets()
    {
        var post = Published(); // the fixture's caller is signed in, as ContentDesigner's service client is

        var live = await RenderPublicAsync(post);

        Assert.True(live.IsSuccess);
        Assert.True(_lookups.LastAnonymous);
    }

    [Fact]
    public async Task With_amp_on_in_module_seo_the_amp_view_is_the_full_amp_document_and_the_web_page_links_it()
    {
        var post = Published();
        _seo.Answer = new SeoSiteSettings(SeoSiteState.Answered, 3, Amp: true);

        var amp = await RenderPublicAsync(post, device: "amp");
        var web = await RenderPublicAsync(post);

        Assert.True(amp.Value.Amp);
        Assert.Contains("https://cdn.ampproject.org/v0.js", amp.Value.Html, StringComparison.Ordinal);
        Assert.Contains($"https://news.example.com/amp/en/news/{post.StablePublicId}", web.Value.Html, StringComparison.Ordinal);
        Assert.Contains("amphtml", web.Value.Html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_amp_off_in_module_seo_there_is_no_amphtml_link_and_no_amp_view()
    {
        var post = Published();
        _seo.Answer = new SeoSiteSettings(SeoSiteState.Answered, 3, Amp: false);

        var amp = await RenderPublicAsync(post, device: "amp");
        var web = await RenderPublicAsync(post);

        Assert.False(amp.Value.Amp);
        Assert.DoesNotContain("cdn.ampproject.org", amp.Value.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("amphtml", amp.Value.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("amphtml", web.Value.Html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_module_seo_amp_stays_off_as_before()
    {
        var post = Published();
        _seo.Answer = SeoSiteSettings.Absent;

        var amp = await RenderPublicAsync(post, device: "amp");
        var web = await RenderPublicAsync(post);

        Assert.False(amp.Value.Amp);
        Assert.DoesNotContain("amphtml", web.Value.Html, StringComparison.Ordinal);
        // Not asked again for every render.
        Assert.Equal(1, _seo.Calls);
    }

    [Fact]
    public async Task When_module_seo_is_down_the_last_value_it_gave_stays()
    {
        var post = Published();
        _seo.Answer = new SeoSiteSettings(SeoSiteState.Answered, 3, Amp: true);
        Assert.True((await RenderPublicAsync(post, device: "amp")).Value.Amp);

        _seo.Answer = SeoSiteSettings.Failed;
        _fixture.Clock.Advance(TenantAmp.Lifetime + TimeSpan.FromSeconds(1));
        var down = await RenderPublicAsync(post, device: "amp");

        Assert.True(down.Value.Amp);
        Assert.Equal(2, _seo.Calls);
    }

    [Fact]
    public async Task When_module_seo_is_down_and_never_answered_amp_is_off_and_it_is_asked_again_soon()
    {
        var post = Published();
        _seo.Answer = SeoSiteSettings.Failed;

        var down = await RenderPublicAsync(post, device: "amp");
        _seo.Answer = new SeoSiteSettings(SeoSiteState.Answered, 1, Amp: true);
        var stillKept = await RenderPublicAsync(post, device: "amp");
        _fixture.Clock.Advance(TenantAmp.RetryAfter + TimeSpan.FromSeconds(1));
        var back = await RenderPublicAsync(post, device: "amp");

        Assert.False(down.Value.Amp);
        Assert.False(stillKept.Value.Amp);
        Assert.True(back.Value.Amp);
    }

    [Fact]
    public async Task The_setting_is_kept_a_short_while_and_read_again_when_the_policy_version_changes()
    {
        var post = Published();
        _seo.Answer = new SeoSiteSettings(SeoSiteState.Answered, 3, Amp: false);
        Assert.False((await RenderPublicAsync(post, device: "amp")).Value.Amp);

        _seo.Answer = new SeoSiteSettings(SeoSiteState.Answered, 4, Amp: true);
        Assert.False((await RenderPublicAsync(post, device: "amp")).Value.Amp); // kept
        await new SeoPolicyChangedHandler(_ampCache, NullLogger<SeoPolicyChangedHandler>.Instance).HandleAsync(
            new IntegrationEnvelope(Guid.NewGuid(), SeoPolicyChangedHandler.Type, Tenant, "policy", _fixture.Clock.Now, "c", "seo",
                Json(new { version = 4, changedBy = "u-1", at = _fixture.Clock.Now, languages = new[] { "en" } })), Ct);
        var changed = await RenderPublicAsync(post, device: "amp");

        Assert.True(changed.Value.Amp);
        Assert.Equal(2, _seo.Calls);
    }

    [Fact]
    public async Task An_older_policy_event_does_not_drop_a_newer_setting()
    {
        _ampCache.Set(Tenant, new TenantAmpCache.Entry(true, 5, _fixture.Clock.Now + TenantAmp.Lifetime));

        Assert.False(_ampCache.Expire(Tenant, 4));
        Assert.True(_ampCache.Expire(Tenant, 6));
        Assert.True(_ampCache.Get(Tenant)!.Amp);
    }

    [Theory]
    [InlineData("Full Page", null, null)]
    [InlineData(null, "watch", null)]
    [InlineData(null, null, "not a language")]
    public async Task Bad_asks_are_invalid(string? display, string? device, string? culture)
    {
        var post = Draft();

        var result = await RenderAsync(post.Id, device, culture, display);

        Assert.Equal(ResultStatus.Invalid, result.Status);
    }

    [Fact]
    public async Task A_post_without_a_kind_cannot_be_rendered()
    {
        var post = WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "A title", "A body", _fixture.Clock.Now, Kind), 8);
        _fixture.Stored(post);

        var result = await RenderAsync(post.Id);

        Assert.Equal(ResultStatus.Invalid, result.Status);
    }

    [Fact]
    public async Task An_anonymous_reader_without_the_field_and_no_cached_page_gets_unavailable()
    {
        var post = Published();
        Anonymous();
        _catalog.Fields.Clear(); // DynamicFields refuses an anonymous reader (no service client)

        var result = await RenderPublicAsync(post);

        Assert.Equal(ResultStatus.Unavailable, result.Status);
        Assert.Equal(0, _lookups.Calls);
    }

    [Fact]
    public async Task An_anonymous_reader_without_the_field_gets_the_cached_page()
    {
        var post = Published();
        var rendered = await RenderPublicAsync(post); // a signed-in reader, or the service client, rendered it
        Anonymous();
        _catalog.Fields.Clear();

        var result = await RenderPublicAsync(post);

        Assert.True(result.IsSuccess);
        Assert.Equal(rendered.Value.Html, result.Value.Html);
        Assert.Equal(1, _lookups.Calls);
    }

    [Fact]
    public async Task When_DynamicFields_does_not_answer_the_cached_page_is_served()
    {
        var post = Published();
        var rendered = await RenderPublicAsync(post);
        _catalog.Fails = true;

        var result = await RenderPublicAsync(post);

        Assert.True(result.IsSuccess);
        Assert.Equal(rendered.Value.Html, result.Value.Html);
    }

    [Fact]
    public async Task A_cached_page_of_another_language_device_or_version_is_never_the_fallback()
    {
        var post = Published("The live headline");
        await RenderPublicAsync(post);
        Anonymous();
        _catalog.Fields.Clear();

        var mobile = await RenderPublicAsync(post, device: "mobile");
        post.Translate(PostBuilder.Desk, "ar", Headline("عنوان"), _fixture.Clock.Now); // live at once: a new content version
        var changed = await RenderPublicAsync(post);

        Assert.Equal(ResultStatus.Unavailable, mobile.Status);
        Assert.Equal(ResultStatus.Unavailable, changed.Status);
    }

    [Fact]
    public async Task An_expired_page_is_not_the_fallback()
    {
        var post = Published();
        await RenderPublicAsync(post);
        Anonymous();
        _catalog.Fields.Clear();

        _fixture.Clock.Advance(TimeSpan.FromMinutes(11));
        var result = await RenderPublicAsync(post);

        Assert.Equal(ResultStatus.Unavailable, result.Status);
    }

    [Fact]
    public async Task A_working_copy_never_falls_back_to_the_cache()
    {
        var post = Published();
        await RenderPublicAsync(post);
        _catalog.Fields.Clear();

        var result = await RenderAsync(post.Id);

        Assert.Equal(ResultStatus.Unavailable, result.Status);
    }

    private void Anonymous() => _fixture.Access.UserId.Returns((string?)null);

    [Fact]
    public async Task Published_pages_are_cached_until_a_display_of_their_fields_is_published()
    {
        var post = Published();

        await RenderPublicAsync(post);
        await RenderPublicAsync(post);
        Assert.Equal(1, _lookups.Calls);
        Assert.Equal(1, _cache.Count);

        // Another field's display changes nothing; one of the post's kind drops the page.
        await Handle("block.gallery");
        Assert.Equal(1, _cache.Count);
        await Handle(Kind);
        Assert.Equal(0, _cache.Count);

        await RenderPublicAsync(post);
        Assert.Equal(2, _lookups.Calls);
    }

    [Fact]
    public async Task Each_language_and_device_is_its_own_page_and_working_copies_are_not_cached()
    {
        var post = Published();
        post.Translate(PostBuilder.Desk, "ar", Headline("عنوان"), _fixture.Clock.Now);

        await RenderPublicAsync(post);
        await RenderPublicAsync(post, culture: "ar");
        await RenderPublicAsync(post, device: "mobile");
        await RenderAsync(post.Id);
        await RenderAsync(post.Id);

        Assert.Equal(3, _cache.Count);
        Assert.Equal(5, _lookups.Calls);
    }

    [Fact]
    public async Task A_cached_page_expires()
    {
        var post = Published();
        await RenderPublicAsync(post);

        _fixture.Clock.Advance(TimeSpan.FromMinutes(11));
        await RenderPublicAsync(post);

        Assert.Equal(2, _lookups.Calls);
    }

    [Fact]
    public void Needs_tell_keywords_from_terms_and_collect_text_bylines()
    {
        var catalog = new RenderCatalog().Add(new RenderField("post.x", 1, "X", "NewsArticle",
        [
            new RenderProperty("about", "About", PropertyKind.Keyword, Multiple: true),
            new RenderProperty("section", "Section", PropertyKind.Term),
            new RenderProperty("editor", "Editor", PropertyKind.User),
            new RenderProperty("image", "Image", PropertyKind.Asset),
            new RenderProperty("author", "Author", PropertyKind.Text, SchemaProperty: "author"),
            new RenderProperty("headline", "Headline", PropertyKind.Text, SchemaProperty: "headline")
        ]));
        var root = new RenderContent("post.x", 1, Json(new
        {
            about = new[] { "5", "6" }, section = "5", editor = "u-1", image = "f-1", author = " Mona El-Sayed ", headline = "Not an author"
        }));

        var needs = PostRendering.Needs(root, catalog);

        Assert.Equal(["5", "6"], needs.Keywords.Order());
        Assert.Equal(["5"], needs.Terms);
        Assert.Equal(["u-1"], needs.Users);
        Assert.Equal(["f-1"], needs.Assets);
        Assert.Equal(["Mona El-Sayed"], needs.Authors);
    }

    private Task Handle(string field) =>
        new DisplayPublishedHandler(_cache, NullLogger<DisplayPublishedHandler>.Instance).HandleAsync(
            new IntegrationEnvelope(Guid.NewGuid(), DisplayPublishedHandler.Type, Tenant, $"field:{field}", _fixture.Clock.Now, "c", "dynamicfields",
                Json(new { field, display = "full", revision = 2, fits = "^1", removed = false, at = _fixture.Clock.Now })), Ct);

    /// <summary>A post that uses <paramref name="items"/> as its contents, its tree their nodes; and the live posts the database has.</summary>
    private Post WithContents(IReadOnlyList<ContentItem> items, params Post[] live) => WithContents("roundup", items, live);

    private Post WithContents(string publicId, IReadOnlyList<ContentItem> items, params Post[] live)
    {
        foreach (var item in items) _fixture.Store.Add(item);
        _fixture.Reader.ListAsync(Arg.Any<ISpecification<Post>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<ISpecification<Post>>().Evaluate(live).ToList());
        var document = Root("The roundup") with { Children = [.. items.Select(i => i.Node)] };
        return WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "The roundup", "", _fixture.Clock.Now, Kind, document,
            [.. items.Select(i => new ContentRef(i.Id, Required: false))], publicId), 7);
    }

    private Post Other(int id, string? publicId = null) =>
        GoLive(WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), $"Other {id}", "", _fixture.Clock.Now, Kind, Root($"Other {id}"),
            publicId: publicId), id));

    private Task<IReadOnlyDictionary<string, string>?> LinksAsync(Post post, bool working) =>
        new ChildPages(_fixture.ContentReader, _fixture.Reader).LinksAsync(post,
            PostRendering.Tree(PostDetails.ReadDocument(post.DocumentJson, post.Title, post.Body, "bad")), ["ar-EG", "ar"],
            "https://news.example.com/", working, Ct);

    [Fact]
    public async Task A_shared_content_links_to_the_live_page_of_the_post_it_was_written_for()
    {
        var other = Other(8);
        var legacy = Other(9, publicId: "");
        var notLive = WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "Draft", "", _fixture.Clock.Now, Kind, Root("Draft")), 10);
        var shared = Item("From another post", origin: other.StablePublicId);
        var old = Item("From a legacy post", origin: legacy.StablePublicId);
        var draft = Item("From a draft", origin: notLive.StablePublicId);
        var own = Item("Written here");
        var self = Item("Written for this post", origin: "roundup");
        var post = WithContents([shared, old, draft, own, self], other, legacy);

        var links = await LinksAsync(post, working: true);

        Assert.Equal("legacy-9", legacy.StablePublicId);
        Assert.NotNull(links);
        Assert.Equal(2, links.Count);
        Assert.Equal("https://news.example.com/en" + other.CanonicalPath(), links[shared.NodeId]);
        Assert.Equal("https://news.example.com/en" + legacy.CanonicalPath(), links[old.NodeId]);
        Assert.DoesNotContain(draft.NodeId, links.Keys);
        Assert.DoesNotContain(own.NodeId, links.Keys);
        Assert.DoesNotContain(self.NodeId, links.Keys);
    }

    [Fact]
    public async Task The_live_page_links_the_contents_its_version_pinned()
    {
        var other = Other(8);
        var shared = Item("From another post", origin: other.StablePublicId);
        var post = WithContents([shared], other);
        var document = PostDetails.ReadDocument(post.DocumentJson, post.Title, post.Body, "bad");
        GoLive(post, new PublishPlan(new Dictionary<Guid, int> { [shared.Id] = shared.Revision }, document));

        var links = await LinksAsync(post, working: false);

        Assert.NotNull(links);
        Assert.Equal("https://news.example.com/en" + other.CanonicalPath(), links[shared.NodeId]);
    }

    [Fact]
    public async Task Without_a_site_address_or_shared_contents_there_are_no_links()
    {
        var other = Other(8);
        var post = WithContents([Item("Written here")], other);

        Assert.Null(await LinksAsync(post, working: true));
        // The draft's live version pinned nothing yet.
        Assert.Null(await LinksAsync(WithContents([Item("Shared", origin: other.StablePublicId)], other), working: false));
        Assert.Null(await new ChildPages(_fixture.ContentReader, _fixture.Reader).LinksAsync(
            WithContents([Item("Shared", origin: other.StablePublicId)], other), new RenderContent(Kind, 1, Json(new { })), ["en"], "", true, Ct));
    }

    // ------------------------------------------------------------ wave 5c: the studio's check renders with the display drafts

    [Fact]
    public async Task An_editor_renders_with_the_display_drafts_never_cached()
    {
        var post = Draft();

        var result = await RenderAsync(post.Id, displays: "draft");

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        Assert.Equal(RenderDisplays.Draft, result.Value.Displays);
        Assert.NotEmpty(_catalog.Requests);
        Assert.All(_catalog.Requests, r => Assert.True(r.Draft));
        // A second render asks DynamicFields again: nothing of a draft render is kept.
        var asked = _catalog.Requests.Count;
        await RenderAsync(post.Id, displays: "draft");
        Assert.Equal(2 * asked, _catalog.Requests.Count);
    }

    [Fact]
    public async Task By_default_and_for_the_public_page_the_published_displays_serve()
    {
        var post = Published();

        var working = await RenderAsync(post.Id);
        var published = await RenderAsync(post.Id, displays: "published");
        var live = await RenderPublicAsync(post);

        Assert.Equal(RenderDisplays.Published, working.Value.Displays);
        Assert.Equal(RenderDisplays.Published, published.Value.Displays);
        Assert.Equal(RenderDisplays.Published, live.Value.Displays);
        Assert.DoesNotContain(_catalog.Requests, r => r.Draft);
    }

    [Fact]
    public async Task Someone_who_sees_the_post_but_may_not_edit_it_gets_no_draft_render()
    {
        var post = Draft();
        _fixture.SignIn(PostBuilder.Manager);
        _fixture.Allow(ContentPermissions.Accept); // sees every post in the category; edits none of them while they are drafts

        var seen = await RenderAsync(post.Id);
        var drafts = await RenderAsync(post.Id, displays: "draft");

        Assert.True(seen.IsSuccess);
        Assert.Equal(ResultStatus.Forbidden, drafts.Status);
        Assert.Contains(RenderPostHandler.DraftsForEditors, drafts.Errors);
        Assert.DoesNotContain(_catalog.Requests, r => r.Draft);
    }

    [Fact]
    public async Task A_caller_who_may_not_see_the_post_gets_not_found_for_drafts_too()
    {
        var post = Draft();
        _fixture.SignIn("someone-else");

        Assert.Equal(ResultStatus.NotFound, (await RenderAsync(post.Id, displays: "draft")).Status);
    }

    [Theory]
    [InlineData("drafts")]
    [InlineData("live")]
    public async Task Displays_are_published_or_draft(string displays)
    {
        var post = Draft();

        Assert.Equal(ResultStatus.Invalid, (await RenderAsync(post.Id, displays: displays)).Status);
    }

    [Fact]
    public async Task When_DynamicFields_refuses_the_drafts_the_page_says_it_used_the_published_displays()
    {
        var post = Draft();
        _catalog.RefusesDrafts = true;

        var result = await RenderAsync(post.Id, displays: "DRAFT");

        Assert.True(result.IsSuccess);
        Assert.Equal(RenderDisplays.Published, result.Value.Displays);
        Assert.Contains(_catalog.Requests, r => r.Draft);
        Assert.Contains(_catalog.Requests, r => !r.Draft);
    }

    [Fact]
    public async Task Draft_displays_ask_by_key_and_fall_back_only_for_what_was_not_answered()
    {
        var source = new FakeCatalog { RefusesDrafts = true };
        var drafts = new DraftDisplays(source);

        var answers = await drafts.ResolveAsync([new DisplayRequest(Kind, 1, "full"), new DisplayRequest(Kind, 1)], Ct);

        Assert.True(drafts.FellBack);
        Assert.Equal(2, answers.Count);
        // The one without a key is never a draft request (DynamicFields refuses those).
        Assert.Equal([true, false, false], source.Requests.Select(r => r.Draft));
        Assert.True(new DraftDisplays(new FakeCatalog()) is { FellBack: false });
    }

    // ---- Post references (research #18): the referenced posts as readers get them now ----

    [Fact]
    public async Task A_reference_is_a_card_of_the_live_post_and_its_relation_in_json_ld()
    {
        var news = _catalog.Fields[(Kind, 1)];
        _catalog.Fields[(Kind, 1)] = news with
        {
            Properties = [.. news.Properties, new RenderProperty("related", "Related", PropertyKind.Reference, Multiple: true)
                { Reference = new RenderReference(null, "Citation") }]
        };
        var referenced = GoLive(WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "Parliament passes the budget", "",
            _fixture.Clock.Now, Kind, Root("Parliament passes the budget")), 9));
        var document = new PostDocument(Kind, 1, Json(new
        {
            headline = "Budget day", inLanguage = "en",
            related = new object[] { new { key = "9", text = "Picked headline" }, new { key = "12", text = "Never published" } }
        }), Json(new { }), []);
        var post = GoLive(WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "Budget day", "", _fixture.Clock.Now, Kind, document), 7));
        _fixture.Stored(post);
        _fixture.Reader.ListAsync(Arg.Is<ISpecification<Post>>(s => s is soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications.EverPublishedPostsByIdsSpec), Arg.Any<CancellationToken>())
            .Returns(ci => ((ISpecification<Post>)ci[0]).Evaluate([referenced, post]).ToList());
        _services.GetService(typeof(IReadRepository<Post>)).Returns(_fixture.Reader);

        var result = await RenderPublicAsync(post);

        Assert.True(result.IsSuccess);
        var html = result.Value.Html;
        // The live post: its headline now, linked to its page, with its summary.
        Assert.Matches("""<a[^>]+href="https://news\.example\.com/[^"]+"[^>]*>Parliament passes the budget</a>""", html);
        Assert.Contains("What happened today.", html, StringComparison.Ordinal);
        // A post never published: the headline it was picked with, without a link.
        Assert.Contains("Never published", html, StringComparison.Ordinal);
        Assert.DoesNotContain(">Picked headline<", html, StringComparison.Ordinal);
        Assert.Contains("\"citation\"", html, StringComparison.Ordinal);
    }

    // ---- Value rules (DynamicFields' docs/field-rules.md): what readers get, whatever is stored ----

    /// <summary>A published match report: the score shows once the match has finished, the goals are calculated.</summary>
    private Post MatchReport(bool finished)
    {
        var news = _catalog.Fields[(Kind, 1)];
        _catalog.Fields[(Kind, 1)] = news with
        {
            Properties =
            [
                .. news.Properties,
                new RenderProperty("home", "Home goals", PropertyKind.Integer),
                new RenderProperty("away", "Away goals", PropertyKind.Integer),
                new RenderProperty("finished", "Finished", PropertyKind.Boolean),
                new RenderProperty("score", "Final score", PropertyKind.Text)
                {
                    Rules = new ValueRules(VisibleWhen: new ValueCondition([new ValueTest("finished", TestOperator.Is, ["true"])]))
                },
                new RenderProperty("goals", "Goals", PropertyKind.Text)
                {
                    Rules = new ValueRules(Formula: "concat(\"Goals in the match: \", home + away)")
                }
            ]
        };
        _catalog.Displays[(Kind, 1, "full")] = new ResolvedDisplay("full", 1, null, null, new DisplayTrees(new DisplayNode
        {
            Kind = "stack",
            Nodes =
            [
                new DisplayNode { Kind = "value", Id = "title", Property = "headline", As = "heading" },
                new DisplayNode { Kind = "value", Id = "score", Property = "score", As = "text" },
                new DisplayNode { Kind = "value", Id = "goals", Property = "goals", As = "text" }
            ]
        }));
        var document = new PostDocument(Kind, 1, Json(new
        {
            headline = "The Cairo derby", inLanguage = "en",
            home = 3, away = 2, finished, score = "Ahly three, Zamalek two", goals = "Typed by hand"
        }), Json(new { }), []);
        var post = GoLive(WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "The Cairo derby", "", _fixture.Clock.Now, Kind, document), 7));
        _fixture.Stored(post);
        return post;
    }

    [Fact]
    public async Task A_value_its_show_when_rule_hides_is_not_on_the_published_page()
    {
        var result = await RenderPublicAsync(MatchReport(finished: false));

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        Assert.Contains("The Cairo derby", result.Value.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("Ahly three, Zamalek two", result.Value.Html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_value_is_on_the_published_page_when_its_show_when_rule_holds()
    {
        var result = await RenderPublicAsync(MatchReport(finished: true));

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        Assert.Contains("Ahly three, Zamalek two", result.Value.Html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_calculated_value_is_the_computed_one_on_the_published_page()
    {
        var result = await RenderPublicAsync(MatchReport(finished: true));

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        Assert.Contains("Goals in the match: 5", result.Value.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("Typed by hand", result.Value.Html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_other_modules_add_to_the_page_is_made_from_the_values_the_page_shows()
    {
        var extras = new SeenByExtras();
        _services.GetService(typeof(IEnumerable<IPostRenderExtras>)).Returns(new IPostRenderExtras[] { extras });

        var result = await RenderPublicAsync(MatchReport(finished: false));

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        var values = Assert.IsType<RenderContent>(extras.Content).Content;
        Assert.Equal("The Cairo derby", values.GetProperty("headline").GetString());
        Assert.False(values.TryGetProperty("score", out _));
        Assert.Equal("Goals in the match: 5", values.GetProperty("goals").GetString());
    }

    private sealed class SeenByExtras : IPostRenderExtras
    {
        public RenderContent? Content { get; private set; }

        public Task BeforeRenderAsync(Post post, RenderContent content, string culture, CancellationToken ct)
        {
            Content = content;
            return Task.CompletedTask;
        }
    }

    /// <summary>DynamicFields: the news kind, version 1, and no display of the tenant's own (the library's starters serve).</summary>
    private sealed class FakeCatalog : IRenderCatalogSource
    {
        /// <summary>Every display request, in order.</summary>
        public List<DisplayRequest> Requests { get; } = [];

        /// <summary>DynamicFields does not give this caller the drafts (it answers nothing for them).</summary>
        public bool RefusesDrafts { get; set; }

        public Dictionary<(string, int), RenderField> Fields { get; } = new()
        {
            [(Kind, 1)] = new RenderField(Kind, 1, "News", "NewsArticle",
            [
                new RenderProperty("headline", "Headline", PropertyKind.Text, SchemaProperty: "headline"),
                new RenderProperty("description", "Description", PropertyKind.Text, SchemaProperty: "description"),
                new RenderProperty("inLanguage", "Language", PropertyKind.Text, SchemaProperty: "inLanguage"),
                new RenderProperty("image", "Image", PropertyKind.Asset, SchemaProperty: "image")
            ], CanBeRoot: true, UrlPrefix: "news")
        };

        /// <summary>The tenant's published displays, by field, version and key.</summary>
        public Dictionary<(string, int, string), ResolvedDisplay> Displays { get; } = [];

        /// <summary>DynamicFields cannot be reached.</summary>
        public bool Fails { get; set; }

        public Task<RenderField?> FieldAsync(string key, int version, CancellationToken ct = default) =>
            Fails ? throw new HttpRequestException("DynamicFields is down") : Task.FromResult(Fields.GetValueOrDefault((key, version)));

        public Task<IReadOnlyList<DisplayResolution>> ResolveAsync(IReadOnlyList<DisplayRequest> requests, CancellationToken ct = default)
        {
            Requests.AddRange(requests);
            return Task.FromResult<IReadOnlyList<DisplayResolution>>(
                [.. requests.Where(r => !(r.Draft && RefusesDrafts))
                    .Select(r => new DisplayResolution(r.Field, r.Version, r.Display, Fields.ContainsKey((r.Field, r.Version)),
                        !r.Draft && r.Display is { } key && Displays.GetValueOrDefault((r.Field, r.Version, key)) is { } own ? [own] : []))]);
        }
    }

    /// <summary>Module.Seo's site settings: <see cref="Answer"/> (AMP off by default); counts its calls.</summary>
    private sealed class FakeSeo : ISeoSiteSettingsSource
    {
        public SeoSiteSettings Answer { get; set; } = new(SeoSiteState.Answered, 1, Amp: false);
        public int Calls { get; private set; }

        public Task<SeoSiteSettings> SettingsAsync(CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(Answer);
        }
    }

    /// <summary>Storage, Keywords, Taxonomies and the members: an image for <c>file-1</c>; counts its calls.</summary>
    private sealed class FakeLookups : IRenderLookups
    {
        public int Calls { get; private set; }
        public RenderLookupNeeds? Needs { get; private set; }
        public bool LastAnonymous { get; private set; }

        public Task<RenderSources> SourcesAsync(RenderLookupNeeds needs, string culture, bool anonymous, CancellationToken ct)
        {
            Calls++;
            Needs = needs;
            LastAnonymous = anonymous;
            return Task.FromResult(new RenderSources
            {
                AssetOrigin = "https://api.example.com",
                Images = new Dictionary<string, RenderImage>
                {
                    ["file-1"] = new("file-1", 1920, 1080, Path: "/api/storage/public/acme/file-1", Slug: "museum", Version: "3",
                        Formats: ["webp", "jpg"], Crops: [new ImageCrop("original", 16d / 9, [new ImageSize(1280, 720), new ImageSize(1920, 1080)])],
                        Alt: "The museum's hall")
                }
            });
        }
    }
}
