using System.Text.Json;
using Ardalis.Specification;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.DynamicFields.Rendering;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Host;
using soft.square.net.DynamicFields.Rendering.Logic;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Content.Core.AuthorAggregate;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.ListPublished;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Lists;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

/// <summary>
/// SEO phase 3 (9a): the public lists. Each item carries what a list page, a sitemap and a feed need, in the list's
/// language, and its HTML in a list display when asked; a list about a section term or a concept carries it in that
/// language; what is asked is checked.
/// </summary>
public class PublicListTests
{
    private const string Kind = PostKinds.News;

    private readonly PostFixture _fixture = new(PostBuilder.Owner);
    private readonly FakeCatalog _catalog = new();
    private readonly FakeLookups _lookups = new();
    private readonly FakeListings _listings = new();
    private readonly IListSubjects _subjects = Substitute.For<IListSubjects>();
    private readonly IReadRepository<Category> _categories = Substitute.For<IReadRepository<Category>>();
    private readonly IReadRepository<AuthorProfile> _authors = Substitute.For<IReadRepository<AuthorProfile>>();
    private readonly ITenantContext _tenant = Substitute.For<ITenantContext>();
    private readonly PostRenderCache _cache;
    private readonly List<Post> _posts = [];
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public PublicListTests()
    {
        _tenant.TenantId.Returns("acme");
        _fixture.Options.Value.Render.SiteBaseUrl = "https://news.example.com";
        _cache = new PostRenderCache(_fixture.Options, _fixture.Clock);
        _fixture.Reader.ListAsync(Arg.Any<ISpecification<Post>>(), Arg.Any<CancellationToken>())
            .Returns(ci => ((ISpecification<Post>)ci[0]).Evaluate(_posts).ToList());
        _categories.ListAsync(Arg.Any<CancellationToken>()).Returns([]);
        _authors.ListAsync(Arg.Any<CancellationToken>()).Returns([]);
    }

    private ListPublicPostsHandler Handler()
    {
        var rendering = new PostRendering(new DisplayPageRenderer(new ServiceCollection().BuildServiceProvider(), NullLoggerFactory.Instance),
            _catalog, _lookups, _cache, new ChildPages(_fixture.ContentReader, _fixture.Reader),
            new TenantAmp(Seo(), new TenantAmpCache(), _fixture.Clock, NullLogger<TenantAmp>.Instance), _tenant, _fixture.Options, _fixture.Clock,
            Substitute.For<IServiceProvider>(), NullLogger<PostRendering>.Instance);
        var linking = new PublicPostLinking(_catalog, Substitute.For<IPostConceptSource>(), Substitute.For<IKeywordLinkingSource>(),
            NullLogger<PublicPostLinking>.Instance);
        return new ListPublicPostsHandler(_listings, _fixture.Reader, _categories, _subjects,
            new ListingConcepts(_listings, _fixture.Reader, linking, new PublishedFieldRules(_catalog, NullLogger<PublishedFieldRules>.Instance),
                NullLogger<ListingConcepts>.Instance), rendering, _authors,
            new ListingAuthors(_listings, _fixture.Reader, _catalog, new PublishedFieldRules(_catalog, NullLogger<PublishedFieldRules>.Instance),
                NullLogger<ListingAuthors>.Instance));
    }

    private ISeoSiteSettingsSource Seo()
    {
        var seo = Substitute.For<ISeoSiteSettingsSource>();
        seo.SettingsAsync(Arg.Any<CancellationToken>()).Returns(_ => _seo);
        return seo;
    }

    /// <summary>The tenant's AMP setting (Module.Seo); off, as without Module.Seo.</summary>
    private SeoSiteSettings _seo = SeoSiteSettings.Absent;

    private Task<Result<PublicList>> ListAsync(ListPublicPostsQuery query) => Handler().Handle(query, Ct).AsTask();

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    /// <summary>A live news post with these root values, the next id.</summary>
    private Post Live(object values, params (string Culture, string Slug)[] slugs) => LiveIn(PostBuilder.Category(), values, slugs);

    private Post LiveIn(Category category, object values, params (string Culture, string Slug)[] slugs)
    {
        var root = new PostDocument(Kind, 1, Json(values), Json(new { }), []);
        var post = WithId(Post.Create(PostBuilder.Owner, category, "Plain title", "", _fixture.Clock.Now, Kind, root), _posts.Count + 1);
        var now = _fixture.Clock.Now;
        if (slugs.Length > 0)
            post.Edit(PostEditor.Owner, PostBuilder.Owner, now, TimeSpan.Zero, new PostChange(Slugs: slugs.ToDictionary(s => s.Culture, s => s.Slug)));
        post.Submit(PostBuilder.Owner, now);
        post.Accept(PostBuilder.Manager, PostBuilder.Shift, now);
        post.Assign(PostBuilder.Manager, PostBuilder.Reviewer, now);
        post.Approve(PostBuilder.Reviewer, now);
        post.Publish(PostBuilder.Desk, now, urlPrefix: "news");
        _posts.Add(post);
        return post;
    }

    [Fact]
    public async Task Each_item_carries_what_a_list_a_sitemap_and_a_feed_need_in_the_lists_language()
    {
        var post = Live(new
        {
            headline = "Cairo opens its new museum", description = "The hall is open.", inLanguage = "en", image = "file-1",
            imageAlt = "The great hall", noindex = true, canonical = "https://elsewhere.example.com/museum"
        }, ("en", "museum"));
        post.Translate(PostBuilder.Desk, "ar", new Dictionary<string, IReadOnlyDictionary<string, TranslatedText>>
        {
            [PostTranslationRules.RootId] = new Dictionary<string, TranslatedText>
            {
                ["headline"] = new(Json("القاهرة تفتتح متحفها"), "x"), ["description"] = new(Json("القاعة مفتوحة."), "x")
            }
        }, _fixture.Clock.Now);
        _listings.Page = new ListingPage(41, [post.Id]);

        var result = await ListAsync(new ListPublicPostsQuery("AR", Page: 3, PageSize: 20));

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors.Concat(result.ValidationErrors.Select(e => e.ErrorMessage))));
        Assert.Equal(new ListingFilter("ar"), _listings.Filter);
        Assert.Equal((40, 20), (_listings.Skip, _listings.Take));
        var list = result.Value;
        Assert.Equal(("ar", 3, 20, 41), (list.Language, list.Page, list.PageSize, list.Total));
        var item = Assert.Single(list.Items);
        Assert.Equal("القاهرة تفتتح متحفها", item.Title);
        Assert.Equal("القاعة مفتوحة.", item.Summary);
        Assert.Equal("/ar/news/museum", item.Path);
        Assert.Equal([new PublishedAddress("en", "/en/news/museum"), new PublishedAddress("ar", "/ar/news/museum")], item.Addresses);
        Assert.True(item.NoIndex);
        Assert.Equal("https://elsewhere.example.com/museum", item.Canonical);
        Assert.True(item.CanonicalElsewhere);
        Assert.Equal(post.FirstPublishedAt, item.FirstPublishedAt);
        Assert.Equal(post.PublishedAt, item.PublishedAt);
        Assert.Null(item.Html);
        var image = Assert.IsType<ListImage>(item.LeadImage);
        Assert.Equal("file-1", image.FileId);
        Assert.Equal("https://api.example.com/api/storage/public/acme/file-1/1920x1080/museum.jpg?v=3", image.Url);
        Assert.Equal("The great hall", image.Alt);
        Assert.True(_lookups.LastAnonymous);
    }

    [Fact]
    public async Task A_canonical_that_is_the_posts_own_address_is_not_elsewhere()
    {
        var post = Live(new { headline = "Museum", inLanguage = "en", canonical = "https://news.example.com/en/news/museum" }, ("en", "museum"));
        _listings.Page = new ListingPage(1, [post.Id]);

        var item = Assert.Single((await ListAsync(new ListPublicPostsQuery("en"))).Value.Items);

        Assert.False(item.CanonicalElsewhere);
        Assert.False(item.NoIndex);
        Assert.Null(item.LeadImage);
    }

    // ---- Value rules (DynamicFields' docs/field-rules.md): a list shows what the post's page shows ----

    /// <summary>The news kind with these rules on its summary, a city, and whether a summary is wanted.</summary>
    private void SummaryRules(ValueRules rules)
    {
        var news = _catalog.Fields[(Kind, 1)];
        _catalog.Fields[(Kind, 1)] = news with
        {
            Properties =
            [
                .. news.Properties.Select(p => p.Key == "description" ? p with { Rules = rules } : p),
                new RenderProperty("city", "City", PropertyKind.Text),
                new RenderProperty("withSummary", "With a summary", PropertyKind.Boolean)
            ]
        };
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "The hall is open.")]
    public async Task A_summary_is_listed_only_while_its_show_when_rule_holds(bool withSummary, string? listed)
    {
        SummaryRules(new ValueRules(VisibleWhen: new ValueCondition([new ValueTest("withSummary", TestOperator.Is, ["true"])])));
        var post = Live(new { headline = "Museum", description = "The hall is open.", inLanguage = "en", withSummary });
        _listings.Page = new ListingPage(1, [post.Id]);

        var item = Assert.Single((await ListAsync(new ListPublicPostsQuery("en"))).Value.Items);

        Assert.Equal("Museum", item.Title);
        Assert.Equal(listed, item.Summary);
    }

    [Fact]
    public async Task A_calculated_summary_is_listed_as_computed()
    {
        SummaryRules(new ValueRules(Formula: "concat(city, \" opens its museum.\")"));
        var post = Live(new { headline = "Museum", description = "Typed by hand", inLanguage = "en", city = "Cairo" });
        _listings.Page = new ListingPage(1, [post.Id]);

        var item = Assert.Single((await ListAsync(new ListPublicPostsQuery("en"))).Value.Items);

        Assert.Equal("Cairo opens its museum.", item.Summary);
    }

    [Fact]
    public async Task Without_DynamicFields_an_item_is_listed_by_its_title()
    {
        var post = Live(new { headline = "Museum", description = "Open.", inLanguage = "en" });
        _listings.Page = new ListingPage(1, [post.Id]);
        _catalog.Fails = true;

        var item = Assert.Single((await ListAsync(new ListPublicPostsQuery("en", Display: "card"))).Value.Items);

        Assert.Equal("Plain title", item.Title);
        Assert.Null(item.Summary);
        Assert.Null(item.Html);
    }

    [Fact]
    public async Task With_a_display_each_item_has_its_html_with_the_title_at_the_lists_heading_level()
    {
        var post = Live(new { headline = "Cairo opens its new museum", description = "The hall is open.", inLanguage = "en" });
        _listings.Page = new ListingPage(1, [post.Id]);

        var result = await ListAsync(new ListPublicPostsQuery("en", Display: "card", HeadingLevel: 3));

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        Assert.Equal("card", result.Value.Display);
        var html = Assert.Single(result.Value.Items).Html;
        Assert.NotNull(html);
        Assert.Contains("<h3", html, StringComparison.Ordinal);
        Assert.Contains("Cairo opens its new museum", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<h1", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<html", html, StringComparison.Ordinal); // a fragment, not a page
        Assert.Contains(_catalog.Requests, r => r.Display == "card");

        // Cached as public pages are: the second list renders nothing again.
        var calls = _lookups.Calls;
        await ListAsync(new ListPublicPostsQuery("en", Display: "card", HeadingLevel: 3));
        Assert.Equal(calls, _lookups.Calls);
        // Another level is another fragment.
        var h4 = Assert.Single((await ListAsync(new ListPublicPostsQuery("en", Display: "card", HeadingLevel: 4))).Value.Items).Html;
        Assert.Contains("<h4", h4!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_section_terms_list_is_narrowed_to_it_and_names_it_in_the_lists_language()
    {
        _categories.ListAsync(Arg.Any<CancellationToken>()).Returns([
            Category.Create("daily-politics", "daily", "Politics", "سياسة", termId: 12),
            Category.Create("daily-economy", "daily", "Economy", termId: 13)
        ]);
        _subjects.TermAsync("politics", "ar", Arg.Any<IReadOnlyCollection<int>>(), Arg.Any<CancellationToken>())
            .Returns(new ListSubject("12", "Politics", "politics", "Who governs.", "en"));

        var result = await ListAsync(new ListPublicPostsQuery("ar", Term: "politics"));

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        Assert.Equal(new ListingFilter("ar", TermId: 12), _listings.Filter);
        await _subjects.Received().TermAsync("politics", "ar", Arg.Is<IReadOnlyCollection<int>>(t => t.Order().SequenceEqual(new[] { 12, 13 })),
            Arg.Any<CancellationToken>());
        // Taxonomies names it in English only: the category of the term gives the Arabic name.
        Assert.Equal(new ListSubject("12", "سياسة", "politics", "Who governs.", "ar"), result.Value.Term);
        Assert.Null(result.Value.Concept);
    }

    [Fact]
    public async Task A_concepts_list_reads_the_concepts_of_new_versions_first()
    {
        _catalog.Fields[(Kind, 1)] = _catalog.Fields[(Kind, 1)] with
        {
            Properties = [.. _catalog.Fields[(Kind, 1)].Properties, new RenderProperty("keywords", "Keywords", PropertyKind.Keyword, SchemaProperty: "keywords")]
        };
        var post = Live(new { headline = "Museum", inLanguage = "en", keywords = new[] { "34", "7" } });
        _listings.Unindexed.Add(post.Id);
        _subjects.ConceptAsync("34", "en", Arg.Any<CancellationToken>())
            .Returns(new ListSubject("34", "Egyptian Museum", "egyptian-museum", "A museum in Cairo.", "en", Type: "Museum", SameAs: ["https://www.wikidata.org/wiki/Q201219"]));

        var result = await ListAsync(new ListPublicPostsQuery("en", Concept: "34"));

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        Assert.Equal(["34", "7"], _listings.Concepts[post.Id]);
        Assert.Equal(new ListingFilter("en", ConceptId: "34"), _listings.Filter);
        Assert.Equal("egyptian-museum", result.Value.Concept!.Slug);
    }

    [Theory]
    [InlineData(false, new[] { "7" })]
    [InlineData(true, new[] { "7", "34" })]
    public async Task A_post_is_listed_under_a_concept_only_while_a_value_that_names_it_is_shown(bool withMentions, string[] indexed)
    {
        _catalog.Fields[(Kind, 1)] = _catalog.Fields[(Kind, 1)] with
        {
            Properties =
            [
                .. _catalog.Fields[(Kind, 1)].Properties,
                new RenderProperty("keywords", "Keywords", PropertyKind.Keyword, SchemaProperty: "keywords"),
                new RenderProperty("withMentions", "With mentions", PropertyKind.Boolean),
                new RenderProperty("mentions", "Mentions", PropertyKind.Keyword, SchemaProperty: "mentions")
                {
                    Rules = new ValueRules(VisibleWhen: new ValueCondition([new ValueTest("withMentions", TestOperator.Is, ["true"])]))
                }
            ]
        };
        var post = Live(new { headline = "Museum", inLanguage = "en", withMentions, keywords = new[] { "7" }, mentions = new[] { "34" } });
        _listings.Unindexed.Add(post.Id);
        _subjects.ConceptAsync("34", "en", Arg.Any<CancellationToken>()).Returns(new ListSubject("34", "Museum", "museum", null, "en"));

        var result = await ListAsync(new ListPublicPostsQuery("en", Concept: "34"));

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        Assert.Equal(indexed, _listings.Concepts[post.Id]);
    }

    [Fact]
    public async Task A_post_is_listed_under_the_concepts_its_texts_link_to_in_every_language()
    {
        _catalog.Fields[(Kind, 1)] = _catalog.Fields[(Kind, 1)] with
        {
            Properties = [.. _catalog.Fields[(Kind, 1)].Properties, new RenderProperty("keywords", "Keywords", PropertyKind.Keyword, SchemaProperty: "keywords")]
        };
        var post = Live(new { headline = "The port", description = "<p>From <a href=\"/tags/12\">the port</a></p>", inLanguage = "en", keywords = new[] { "7", "12" } });
        post.Translate(PostBuilder.Desk, "ar", new Dictionary<string, IReadOnlyDictionary<string, TranslatedText>>
        {
            [PostTranslationRules.RootId] = new Dictionary<string, TranslatedText> { ["description"] = new(Json("<p>من <a href=\"/tags/34\">الميناء</a></p>"), "x") }
        }, _fixture.Clock.Now);
        _listings.Unindexed.Add(post.Id);
        _subjects.ConceptAsync("34", "ar", Arg.Any<CancellationToken>()).Returns(new ListSubject("34", "الميناء", "port", null, "ar"));

        await ListAsync(new ListPublicPostsQuery("ar", Concept: "34"));

        Assert.Equal(["7", "12", "34"], _listings.Concepts[post.Id]);
    }

    [Fact]
    public async Task When_DynamicFields_does_not_answer_the_concepts_wait()
    {
        var post = Live(new { headline = "Museum", inLanguage = "en" });
        _listings.Unindexed.Add(post.Id);
        _catalog.Fails = true;
        _subjects.ConceptAsync("34", "en", Arg.Any<CancellationToken>()).Returns(new ListSubject("34", "Museum", "museum", null, "en"));

        var result = await ListAsync(new ListPublicPostsQuery("en", Concept: "34"));

        Assert.True(result.IsSuccess);
        Assert.Empty(_listings.Concepts);
    }

    [Fact]
    public async Task A_term_or_concept_that_does_not_exist_is_not_found_and_an_unreachable_module_is_unavailable()
    {
        Assert.Equal(ResultStatus.NotFound, (await ListAsync(new ListPublicPostsQuery("en", Term: "nothing"))).Status);
        Assert.Equal(ResultStatus.NotFound, (await ListAsync(new ListPublicPostsQuery("en", Concept: "nothing"))).Status);

        _subjects.ConceptAsync("down", "en", Arg.Any<CancellationToken>()).Returns<ListSubject?>(_ => throw new ListSubjectUnavailableException("Keywords is down"));
        Assert.Equal(ResultStatus.Unavailable, (await ListAsync(new ListPublicPostsQuery("en", Concept: "down"))).Status);
        Assert.Null(_listings.Filter);
    }

    [Theory]
    [InlineData("not a language", 1, 20, null, 2)]
    [InlineData("en", 0, 20, null, 2)]
    [InlineData("en", 1, 101, null, 2)]
    [InlineData("en", 1, 20, "Card!", 2)]
    [InlineData("en", 1, 20, "card", 1)]
    [InlineData("en", 1, 20, "card", 7)]
    public async Task What_is_asked_is_checked(string language, int page, int pageSize, string? display, int heading) =>
        Assert.Equal(ResultStatus.Invalid,
            (await ListAsync(new ListPublicPostsQuery(language, page, pageSize, Display: display, HeadingLevel: heading))).Status);

    /// <summary>A card display whose trees differ by device, so each view's output can be told apart.</summary>
    private static DisplayResolution CardPerDevice(DisplayRequest request)
    {
        static object Tree(string mark) => new
        {
            kind = "stack", id = "root",
            children = new object[]
            {
                new { kind = "text", id = "mark", text = new { en = mark } },
                new { kind = "value", id = "image", property = "image", @as = "image" },
                new { kind = "value", id = "title", property = "headline", @as = "heading" }
            }
        };
        var trees = JsonSerializer.SerializeToElement(new
        {
            @default = Tree("default tree"), mobile = Tree("mobile tree"), tablet = Tree("tablet tree"),
            desktop = Tree("desktop tree"), amp = Tree("amp tree")
        }).Deserialize<DisplayTrees>(RenderJson.Options)!;
        return new DisplayResolution(request.Field, request.Version, request.Display, true,
            [new ResolvedDisplay("card", 4, null, null, trees)]);
    }

    [Theory]
    [InlineData(null, "default", "default tree", false)]
    [InlineData("mobile", "mobile", "mobile tree", false)]
    [InlineData("tablet", "tablet", "tablet tree", false)]
    [InlineData("desktop", "desktop", "desktop tree", false)]
    [InlineData("amp", "amp", "amp tree", true)]
    public async Task Each_device_gets_the_displays_tree_for_it_and_its_own_cache_entry(string? device, string named, string tree, bool amp)
    {
        _seo = new(SeoSiteState.Answered, 1, Amp: true);
        _catalog.Displays = CardPerDevice;
        var post = Live(new { headline = "Museum", inLanguage = "en", image = "file-1" });
        _listings.Page = new ListingPage(1, [post.Id]);
        await ListAsync(new ListPublicPostsQuery("en", Display: "card")); // the default view is cached already

        var list = (await ListAsync(new ListPublicPostsQuery("en", Display: "card", Device: device))).Value;

        Assert.Equal((named, amp), (list.Device, list.Amp));
        var html = Assert.Single(list.Items).Html!;
        Assert.Contains(tree, html, StringComparison.Ordinal);
        Assert.Contains(amp ? "<amp-img" : "<img", html, StringComparison.Ordinal);
        if (!amp) Assert.DoesNotContain("<amp-", html, StringComparison.Ordinal);
        Assert.Contains("<h2", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_AMP_off_the_amp_view_is_the_mobile_tree_as_normal_html()
    {
        _catalog.Displays = CardPerDevice;
        var post = Live(new { headline = "Museum", inLanguage = "en", image = "file-1" });
        _listings.Page = new ListingPage(1, [post.Id]);

        var list = (await ListAsync(new ListPublicPostsQuery("en", Display: "card", Device: "amp"))).Value;

        Assert.False(list.Amp);
        var html = Assert.Single(list.Items).Html!;
        Assert.Contains("mobile tree", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<amp-", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("amp")]
    public async Task A_withdrawn_lead_image_is_a_placeholder_in_the_list(string? device)
    {
        _seo = new(SeoSiteState.Answered, 1, Amp: true);
        var post = Live(new
        {
            headline = "Museum", inLanguage = "en",
            image = new { withdrawn = new { reason = "legal", at = "2026-12-05T00:00:00Z" }, itemId = "file-1", width = 1200, height = 675 }
        });
        _listings.Page = new ListingPage(1, [post.Id]);

        var item = Assert.Single((await ListAsync(new ListPublicPostsQuery("en", Display: "card", Device: device))).Value.Items);

        Assert.Null(item.LeadImage);
        Assert.Contains("Image withdrawn", item.Html!, StringComparison.Ordinal);
        Assert.DoesNotContain("<img", item.Html!, StringComparison.Ordinal);
        Assert.DoesNotContain("<amp-img", item.Html!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task One_post_is_a_list_of_one_when_it_is_live_in_the_language()
    {
        var post = Live(new { headline = "Museum", inLanguage = "en" });

        var one = (await ListAsync(new ListPublicPostsQuery("en", Display: "teaser", Post: post.StablePublicId))).Value;
        var other = (await ListAsync(new ListPublicPostsQuery("ar", Display: "teaser", Post: post.StablePublicId))).Value;
        var none = (await ListAsync(new ListPublicPostsQuery("en", Post: "nothing"))).Value;

        Assert.Equal(1, one.Total);
        Assert.Contains("Museum", Assert.Single(one.Items).Html!, StringComparison.Ordinal);
        Assert.Empty(other.Items); // not translated: not listed in Arabic
        Assert.Empty(none.Items);
        Assert.Equal(0, none.Total);
        Assert.Null(_listings.Filter); // the index is not read
    }

    [Fact]
    public async Task An_authors_list_finds_their_bylines_in_any_of_their_names()
    {
        var record = AuthorProfile.Create();
        record.Change("mona-ali", "user-7", null, published: true,
            [new AuthorText("en", "Mona Ali", "Writes about cities."), new AuthorText("ar", "منى علي", null)], []);
        _authors.ListAsync(Arg.Any<CancellationToken>()).Returns([record]);
        _catalog.Fields[(Kind, 1)] = _catalog.Fields[(Kind, 1)] with
        {
            Properties =
            [
                .. _catalog.Fields[(Kind, 1)].Properties,
                new RenderProperty("by", "By", PropertyKind.Text, SchemaProperty: "author"),
                new RenderProperty("editor", "Editor", PropertyKind.User, SchemaProperty: "author")
            ]
        };
        var post = Live(new { headline = "A title", by = "منى علي", editor = "user-9" }, ("en", "a-title"));
        _listings.UnindexedBylines.Add(post.Id);
        _listings.Page = new ListingPage(1, [post.Id]);

        var result = await ListAsync(new ListPublicPostsQuery("ar", Author: "mona-ali"));

        Assert.Equal(["s:منى-علي", "u:user-9"], _listings.Bylines[post.Id].Order(StringComparer.Ordinal));
        Assert.Equal(["s:mona-ali", "s:منى-علي", "u:user-7"], _listings.Filter!.AuthorKeys!.Order(StringComparer.Ordinal));
        Assert.Equal(("mona-ali", "منى علي"), (result.Value.Author!.Id, result.Value.Author.Name));
        // The Arabic byline's own link finds the same author, at the record's address.
        Assert.Equal("mona-ali", (await ListAsync(new ListPublicPostsQuery("ar", Author: "منى-علي"))).Value.Author!.Slug);
    }

    /// <summary>The kind with a byline written as text, and one naming a member.</summary>
    private void WithBylines() => _catalog.Fields[(Kind, 1)] = _catalog.Fields[(Kind, 1)] with
    {
        Properties =
        [
            .. _catalog.Fields[(Kind, 1)].Properties,
            new RenderProperty("by", "By", PropertyKind.Text, Multiple: true, SchemaProperty: "author"),
            new RenderProperty("editor", "Editor", PropertyKind.User, SchemaProperty: "author")
        ]
    };

    [Fact]
    public async Task A_byline_without_a_record_has_a_page_with_its_name_as_the_posts_write_it()
    {
        WithBylines();
        var post = Live(new { headline = "A title", by = new[] { "فريق الرياضة", "سلمى فؤاد" } }, ("ar", "a-title"));
        post.Translate(PostBuilder.Desk, "en", new Dictionary<string, IReadOnlyDictionary<string, TranslatedText>>
        {
            [PostTranslationRules.RootId] = new Dictionary<string, TranslatedText> { ["by"] = new(Json(new[] { "Sports Desk", "Salma Fouad" }), "x") }
        }, _fixture.Clock.Now);
        _listings.UnindexedBylines.Add(post.Id);
        _listings.Page = new ListingPage(1, [post.Id]);

        var arabic = (await ListAsync(new ListPublicPostsQuery("ar", Author: "سلمى-فؤاد"))).Value.Author!;

        // The translated names too: the English page links those.
        Assert.Equal(["s:salma-fouad", "s:sports-desk", "s:سلمى-فؤاد", "s:فريق-الرياضة"], _listings.Bylines[post.Id].Order(StringComparer.Ordinal));
        Assert.Equal(["s:سلمى-فؤاد"], _listings.Filter!.AuthorKeys!);
        Assert.Equal(("سلمى-فؤاد", "سلمى فؤاد", "Person"), (arabic.Slug, arabic.Name, arabic.Type));
        Assert.Null(arabic.Image);
        Assert.Null(arabic.Description);
        Assert.Equal("Salma Fouad", (await ListAsync(new ListPublicPostsQuery("en", Author: "salma-fouad"))).Value.Author!.Name);
        // The same address on the page of the other language: the person's name in that language.
        Assert.Equal("Salma Fouad", (await ListAsync(new ListPublicPostsQuery("en", Author: "سلمى-فؤاد"))).Value.Author!.Name);
    }

    [Fact]
    public async Task A_public_post_names_its_authors_and_never_a_member_without_a_public_record()
    {
        WithBylines();
        var record = AuthorProfile.Create();
        record.Change("mona-ali", "user-1", null, published: true, [new AuthorText("ar", "منى علي", null), new AuthorText("en", "Mona Ali", null)], []);
        var hidden = AuthorProfile.Create();
        hidden.Change("omar", "user-2", null, published: false, [new AuthorText("en", "Omar Said", null)], []);
        _authors.ListAsync(Arg.Any<CancellationToken>()).Returns([record, hidden]);
        var rules = new PublishedFieldRules(_catalog, NullLogger<PublishedFieldRules>.Instance);
        var bylines = new PublicBylines(new ListingAuthors(_listings, _fixture.Reader, _catalog, rules, NullLogger<ListingAuthors>.Instance),
            _authors, NullLogger<PublicBylines>.Instance);
        async Task<IReadOnlyList<PostAuthor>?> Of(string editor) => (await bylines.AddAsync(PublishedSnapshot.Of(
            Live(new { headline = "A title", by = new[] { "سلمى فؤاد", "!!!" }, editor }, ("en", "a-title-" + editor)), "en")!, Ct)).Authors;

        Assert.Equal([new("سلمى فؤاد", "سلمى-فؤاد"), new("!!!", null), new("Mona Ali", "mona-ali")], await Of("user-1"));
        Assert.Equal([new("سلمى فؤاد", "سلمى-فؤاد"), new("!!!", null)], await Of("user-2"));
    }

    [Fact]
    public void A_public_post_names_the_term_of_its_category()
    {
        var filed = LiveIn(Category.Create("daily-politics", "daily", "Politics", "سياسة", termId: 12), new { headline = "A title" }, ("en", "a"));
        var plain = LiveIn(Category.Create("daily-other", "daily", "Other"), new { headline = "B title" }, ("en", "b"));

        Assert.Equal(12, PublishedSnapshot.Of(filed, "en")!.CategoryTermId);
        Assert.Null(PublishedSnapshot.Of(plain, "en")!.CategoryTermId);
    }

    [Fact]
    public async Task A_name_no_live_post_has_is_no_author()
    {
        Assert.Equal(ResultStatus.NotFound, (await ListAsync(new ListPublicPostsQuery("en", Author: "nobody"))).Status);
        Assert.Equal(ResultStatus.NotFound, (await ListAsync(new ListPublicPostsQuery("en", Author: "!!!"))).Status);
    }

    [Fact]
    public async Task An_unpublished_record_keeps_its_photo_and_biography_to_itself()
    {
        WithBylines();
        var record = AuthorProfile.Create();
        record.Change("mona-ali", null, "https://cdn.example.com/mona.jpg", published: false, [new AuthorText("en", "Mona Ali", "Secret.")], []);
        _authors.ListAsync(Arg.Any<CancellationToken>()).Returns([record]);
        var post = Live(new { headline = "A title", by = new[] { "Mona Ali" } }, ("en", "a-title"));
        _listings.Page = new ListingPage(1, [post.Id]);

        var author = (await ListAsync(new ListPublicPostsQuery("en", Author: "mona-ali"))).Value.Author!;

        Assert.Equal(("Mona Ali", null, null, null), (author.Name, author.Description, author.Image, author.Links));
    }

    [Fact]
    public async Task An_unpublished_author_has_no_list()
    {
        var record = AuthorProfile.Create();
        record.Change("mona-ali", null, null, published: false, [new AuthorText("en", "Mona Ali", null)], []);
        _authors.ListAsync(Arg.Any<CancellationToken>()).Returns([record]);

        Assert.Equal(ResultStatus.NotFound, (await ListAsync(new ListPublicPostsQuery("en", Author: "mona-ali"))).Status);
    }

    [Fact]
    public async Task One_post_and_a_term_or_an_unknown_device_are_refused()
    {
        Assert.Equal(ResultStatus.Invalid, (await ListAsync(new ListPublicPostsQuery("en", Term: "politics", Post: "p1"))).Status);
        Assert.Equal(ResultStatus.Invalid, (await ListAsync(new ListPublicPostsQuery("en", Device: "watch"))).Status);
    }

    [Fact]
    public void A_posts_own_display_render_leaves_post_list_blocks_out()
    {
        static RenderContent Node(string field, params RenderContent[] children) => new(field, 1, Json(new { }), Json(new { }), children);
        var tree = Node("post.news", Node("block.body", Node("block.posts"), Node("block.section", Node("block.posts"), Node("block.text"))));

        var body = Assert.Single(PostRendering.WithoutPostLists(tree).Children!);

        var section = Assert.Single(body.Children!);
        Assert.Equal("block.text", Assert.Single(section.Children!).Field);
    }

    /// <summary>The index in memory: answers <see cref="Page"/> and records what it was asked.</summary>
    private sealed class FakeListings : IPostListings
    {
        public ListingPage Page { get; set; } = new(0, []);
        public ListingFilter? Filter { get; private set; }
        public int Skip { get; private set; }
        public int Take { get; private set; }
        public List<int> Unindexed { get; } = [];
        public Dictionary<int, List<string>> Concepts { get; } = [];

        public Task SyncAsync(int postId, IReadOnlyCollection<string> languages, DateTimeOffset sortAt, bool newValues, CancellationToken ct) =>
            Task.CompletedTask;

        public Task RemoveAsync(int postId, CancellationToken ct) => Task.CompletedTask;

        public Task<IReadOnlyList<int>> UnindexedAsync(int take, CancellationToken ct) => Task.FromResult<IReadOnlyList<int>>([.. Unindexed.Take(take)]);

        public Task<bool> IndexConceptsAsync(int postId, IReadOnlyCollection<string> conceptIds, CancellationToken ct)
        {
            Concepts[postId] = [.. conceptIds];
            Unindexed.Remove(postId);
            return Task.FromResult(true);
        }

        public List<int> UnindexedBylines { get; } = [];
        public Dictionary<int, List<string>> Bylines { get; } = [];

        public Task<IReadOnlyList<int>> UnindexedAuthorsAsync(int take, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<int>>([.. UnindexedBylines.Take(take)]);

        public Task<bool> IndexAuthorsAsync(int postId, IReadOnlyCollection<string> authorKeys, CancellationToken ct)
        {
            Bylines[postId] = [.. authorKeys];
            UnindexedBylines.Remove(postId);
            return Task.FromResult(true);
        }

        public Task<ListingPage> PageAsync(ListingFilter filter, int skip, int take, CancellationToken ct)
        {
            (Filter, Skip, Take) = (filter, skip, take);
            return Task.FromResult(Page);
        }
    }

    /// <summary>DynamicFields: the news kind; no display of the tenant's own (the library's starter display or layout serves).</summary>
    private sealed class FakeCatalog : IRenderCatalogSource, IPublishedFields
    {
        public List<DisplayRequest> Requests { get; } = [];
        public bool Fails { get; set; }

        /// <summary>The tenant's display for a request; null: it has none.</summary>
        public Func<DisplayRequest, DisplayResolution>? Displays { get; set; }

        public Dictionary<(string, int), RenderField> Fields { get; } = new()
        {
            [(Kind, 1)] = new RenderField(Kind, 1, "News", "NewsArticle",
            [
                new RenderProperty("headline", "Headline", PropertyKind.Text, SchemaProperty: "headline"),
                new RenderProperty("description", "Description", PropertyKind.Text, SchemaProperty: "description"),
                new RenderProperty("inLanguage", "Language", PropertyKind.Text, SchemaProperty: "inLanguage"),
                new RenderProperty("image", "Image", PropertyKind.Asset, SchemaProperty: "image"),
                new RenderProperty("imageAlt", "Image text", PropertyKind.Text),
                new RenderProperty("canonical", "Canonical", PropertyKind.Url),
                new RenderProperty("noindex", "No index", PropertyKind.Boolean)
            ], CanBeRoot: true, UrlPrefix: "news")
        };

        public Task<RenderField?> FieldAsync(string key, int version, CancellationToken ct = default) =>
            Fails ? throw new HttpRequestException("DynamicFields is down") : Task.FromResult(Fields.GetValueOrDefault((key, version)));

        public Task<IReadOnlyList<DisplayResolution>> ResolveAsync(IReadOnlyList<DisplayRequest> requests, CancellationToken ct = default)
        {
            if (Fails) throw new HttpRequestException("DynamicFields is down");
            Requests.AddRange(requests);
            return Task.FromResult<IReadOnlyList<DisplayResolution>>(Displays is null ? [] : [.. requests.Where(r => r.Display == "card").Select(Displays)]);
        }
    }

    /// <summary>Storage: an image for <c>file-1</c>; counts its calls.</summary>
    private sealed class FakeLookups : IRenderLookups
    {
        public int Calls { get; private set; }
        public bool LastAnonymous { get; private set; }

        public Task<RenderSources> SourcesAsync(RenderLookupNeeds needs, string culture, bool anonymous, CancellationToken ct)
        {
            Calls++;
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
