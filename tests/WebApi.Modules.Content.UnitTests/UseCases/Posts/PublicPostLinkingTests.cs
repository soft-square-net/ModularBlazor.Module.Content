using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.Seo.Linking.Rendering;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Resolve;
using soft.square.net.WebApi.Modules.Content.Web.Configurations;
using PostConcept = soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished.PostConcept;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

/// <summary>
/// The public post carries what keyword links need (SEO rollout wave 5c): the concepts its Keyword values name (labels per
/// language with alternative labels, slug, <c>sameAs</c>, where they are named) and Module.Seo's linking settings, so a
/// renderer links without a second call. Each part is left out when it cannot be read; the post is served either way.
/// </summary>
public class PublicPostLinkingTests
{
    private const string Kind = PostKinds.News;

    private readonly PostFixture _fixture = new(PostBuilder.Owner);
    private readonly FakeFields _fields = new();
    /// <summary>The fields the value rules are read from: they keep answering when <see cref="_fields"/> is made to fail.</summary>
    private readonly FakeFields _ruleFields = new();
    private readonly FakeConcepts _concepts = new();
    private readonly FakePolicy _policy = new();
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private PublicPostLinking Linking => new(_fields, _concepts, _policy, NullLogger<PublicPostLinking>.Instance);

    private PublishedFieldRules Rules => new(_ruleFields, NullLogger<PublishedFieldRules>.Instance);

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    /// <summary>A live news post naming concepts 12 and 7 as keywords, and 12 again as what it is about.</summary>
    private Post Published()
    {
        var root = new PostDocument(Kind, 1, Json(new
        {
            headline = "Cairo opens its new museum",
            inLanguage = "en",
            keywords = new[] { "12", "7", "not-a-number" },
            about = "12"
        }), Json(new { }), []);
        var post = WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "Cairo opens its new museum", "", _fixture.Clock.Now, Kind, root), 7);
        var now = _fixture.Clock.Now;
        post.Submit(PostBuilder.Owner, now);
        post.Accept(PostBuilder.Manager, PostBuilder.Shift, now);
        post.Assign(PostBuilder.Manager, PostBuilder.Reviewer, now);
        post.Approve(PostBuilder.Reviewer, now);
        post.Publish(PostBuilder.Desk, now, urlPrefix: "news");
        _fixture.Stored(post);
        return post;
    }

    private Task<Result<PublishedPost>> GetAsync(Post post, PublicPostLinking? linking) =>
        new GetPublishedPostHandler(_fixture.Reader, Rules, linking).Handle(new GetPublishedPostQuery(post.StablePublicId), Ct).AsTask();

    [Fact]
    public async Task The_public_post_carries_its_concepts_and_the_linking_settings()
    {
        var post = Published();

        var result = await GetAsync(post, Linking);

        Assert.True(result.IsSuccess);
        var concepts = result.Value.Concepts;
        Assert.NotNull(concepts);
        // In the order the post names them; an id Keywords does not know (not-a-number) is left out.
        Assert.Equal(["12", "7"], concepts.Select(c => c.Id));
        var cairo = concepts[0];
        Assert.Equal("cairo", cairo.Slug);
        Assert.Equal(["keywords", "about"], cairo.From);
        Assert.Equal(["https://www.wikidata.org/wiki/Q85"], cairo.SameAs);
        var arabic = Assert.Single(cairo.Labels, l => l.Language == "ar");
        Assert.Equal("القاهرة", arabic.Name);
        Assert.Equal(["مصر المحروسة"], arabic.Alternates);
        Assert.Equal(_policy.Settings, result.Value.Linking);
        Assert.Equal(1, _concepts.Calls);
    }

    [Fact]
    public async Task Concepts_are_collected_from_the_whole_tree_each_once_with_where_it_is_named()
    {
        var tree = new RenderContent(Kind, 1, Json(new { keywords = new[] { "12", " 7 " }, about = "12" }), Json(new { }),
        [
            new RenderContent("block.text", 1, Json(new { text = "Inside.", tags = new[] { "31", "12" } }), Json(new { }), [], "n1"),
            new RenderContent("block.unknown", 1, Json(new { tags = new[] { "99" } }), Json(new { }), [], "n2")
        ], "root");

        var named = await Linking.NamedAsync(tree, Ct);

        Assert.Equal(["12", "7", "31"], named.Keys);
        Assert.Equal(["keywords", "about", "tags"], named["12"]); // a value without a schema.org property: by its key
        Assert.Equal(["tags"], named["31"]);
    }

    [Fact]
    public async Task Without_Module_Seo_the_linking_settings_are_left_out()
    {
        var post = Published();
        _policy.Settings = null;

        var result = await GetAsync(post, Linking);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value.Linking);
        Assert.NotNull(result.Value.Concepts);
    }

    [Fact]
    public async Task When_DynamicFields_or_Keywords_do_not_answer_the_post_is_served_without_concepts()
    {
        var post = Published();
        _fields.Fails = true;

        var withoutFields = await GetAsync(post, Linking);
        _fields.Fails = false;
        _concepts.Down = true;
        var withoutKeywords = await GetAsync(post, Linking);

        Assert.True(withoutFields.IsSuccess);
        Assert.Null(withoutFields.Value.Concepts);
        Assert.Equal("Cairo opens its new museum", withoutFields.Value.Title);
        Assert.True(withoutKeywords.IsSuccess);
        Assert.Null(withoutKeywords.Value.Concepts);
    }

    [Fact]
    public async Task A_post_without_keywords_carries_an_empty_list_and_Keywords_is_not_asked()
    {
        var post = Published();
        _fields.Fields[(Kind, 1)] = _fields.Fields[(Kind, 1)] with { Properties = [new RenderProperty("headline", "Headline", PropertyKind.Text)] };
        _fields.Fields[("block.text", 1)] = _fields.Fields[("block.text", 1)] with { Properties = [] };

        var result = await GetAsync(post, Linking);

        Assert.NotNull(result.Value.Concepts);
        Assert.Empty(result.Value.Concepts);
        Assert.Equal(0, _concepts.Calls);
    }

    [Fact]
    public async Task A_post_found_by_its_address_carries_them_too()
    {
        var post = Published();
        var address = post.Addresses.First(a => a.IsLive);

        var result = await new ResolveAddressHandler(_fixture.Reader, _fixture.Store, Rules, Linking)
            .Handle(new ResolveAddressQuery("en/" + address.Prefix, address.Slug), Ct);

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        Assert.Equal(AddressStatus.Found, result.Value.Status);
        Assert.NotNull(result.Value.Post?.Concepts);
        Assert.NotNull(result.Value.Post?.Linking);
    }

    [Fact]
    public async Task The_response_keeps_every_field_it_had_and_adds_the_two()
    {
        var post = Published();
        var before = (await GetAsync(post, linking: null)).Value;
        var after = (await GetAsync(post, Linking)).Value;

        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var old = JsonSerializer.SerializeToElement(before, web);
        var now = JsonSerializer.SerializeToElement(after, web);

        foreach (var property in old.EnumerateObject().Where(p => p.Name is not ("concepts" or "linking")))
            Assert.Equal(property.Value.GetRawText(), now.GetProperty(property.Name).GetRawText());
        Assert.Equal(JsonValueKind.Array, now.GetProperty("concepts").ValueKind);
        var concept = now.GetProperty("concepts")[0];
        Assert.Equal("12", concept.GetProperty("id").GetString());
        Assert.Equal("cairo", concept.GetProperty("slug").GetString());
        Assert.Equal(JsonValueKind.Array, concept.GetProperty("labels")[0].GetProperty("alternates").ValueKind);
        Assert.Equal(JsonValueKind.Array, concept.GetProperty("sameAs").ValueKind);
        Assert.Equal(JsonValueKind.Array, concept.GetProperty("from").ValueKind);
        var linking = now.GetProperty("linking");
        Assert.Equal(3, linking.GetProperty("maxLinks").GetInt32());
        Assert.Equal("/tags", linking.GetProperty("tagPrefix").GetString());
    }

    // ------------------------------------------------------------ the readers of Keywords' and Module.Seo's answers

    [Fact]
    public void A_concept_from_Keywords_keeps_its_shown_and_alternative_names_but_never_hidden_ones()
    {
        var wire = new GatewayPostConcepts.ConceptWire(12, "cairo", "Active",
        [
            new("en", "Cairo", "Preferred"), new("ar", "مصر المحروسة", "Alternate"), new("ar", "القاهرة", "Preferred"),
            new("ar", "القاهره", "Hidden"), new("en", "Al-Qahira", "Alternate")
        ], ["https://www.wikidata.org/wiki/Q85", " "]);

        var concept = GatewayPostConcepts.Of("12", wire);

        Assert.NotNull(concept);
        Assert.Equal("12", concept.Id);
        Assert.Equal(["https://www.wikidata.org/wiki/Q85"], concept.SameAs);
        var ar = Assert.Single(concept.Labels, l => l.Language == "ar");
        Assert.Equal("القاهرة", ar.Name);
        Assert.Equal(["مصر المحروسة"], ar.Alternates);
        var en = Assert.Single(concept.Labels, l => l.Language == "en");
        Assert.Equal("Cairo", en.Name);
        Assert.Equal(["Al-Qahira"], en.Alternates);
        Assert.Null(GatewayPostConcepts.Of("12", wire with { Status = "Retired" }));
    }

    [Fact]
    public void The_linking_settings_are_read_from_the_policys_linking_section()
    {
        var policy = JsonSerializer.SerializeToElement(new
        {
            version = 7,
            rules = Array.Empty<object>(),
            linking = new { enabled = false, maxLinks = 4, rel = "nofollow", tagPrefix = "/tag", concepts = new[] { "keywords", "about" } }
        });

        var linking = GatewayKeywordLinking.Read(policy);

        Assert.NotNull(linking);
        Assert.False(linking.Enabled);
        Assert.Equal(4, linking.MaxLinks);
        Assert.Equal("nofollow", linking.Rel);
        Assert.Equal("/tag", linking.TagPrefix);
        Assert.Equal(["keywords", "about"], linking.Concepts);
        Assert.Equal(7, linking.PolicyVersion);
        // 0 is "no links", not "not set".
        Assert.Equal(0, GatewayKeywordLinking.Read(JsonSerializer.SerializeToElement(new { linking = new { maxLinks = 0 } }))!.MaxLinks);
        // A Module.Seo older than the section: nothing to carry.
        Assert.Null(GatewayKeywordLinking.Read(JsonSerializer.SerializeToElement(new { version = 3, rules = Array.Empty<object>() })));
        // Only what is set: on by default, the starter number, no rel, no tag pages.
        var bare = GatewayKeywordLinking.Read(JsonSerializer.SerializeToElement(new { linking = new { } }));
        Assert.NotNull(bare);
        Assert.True(bare.Enabled);
        Assert.Equal(GatewayKeywordLinking.StarterMaxLinks, bare.MaxLinks);
        Assert.Null(bare.Rel);
        Assert.Null(bare.TagPrefix);
        Assert.Empty(bare.Concepts);
        Assert.Null(bare.PolicyVersion);
    }

    [Fact]
    public async Task A_concept_an_editor_linked_in_the_text_gets_no_automatic_link_too()
    {
        var root = new PostDocument(Kind, 1, Json(new
        {
            headline = "The museum opens", inLanguage = "en", body = "<p>In <a href=\"/tags/12\">Cairo</a>, one of many museums</p>", keywords = new[] { "12", "7" }
        }), Json(new { }), []);
        var scope = new SeoRenderScope();

        await new SeoPostRenderExtras(scope, Linking, _concepts, _policy, NullLogger<SeoPostRenderExtras>.Instance)
            .BeforeRenderAsync(Published(), PostRendering.Tree(root), "en", Ct);

        Assert.Equal(["12", "7"], scope.Concepts); // the related posts still know both
        var links = JsonSerializer.Serialize(scope.KeywordLinks);
        Assert.Contains("museums", links);
        Assert.DoesNotContain("cairo", links);
    }

    /// <summary>DynamicFields' fields: the news kind with Keyword values (<c>keywords</c>, <c>about</c>) and a text block with tags.</summary>
    private sealed class FakeFields : IRenderCatalogSource, IPublishedFields
    {
        public Dictionary<(string, int), RenderField> Fields { get; } = new()
        {
            [(Kind, 1)] = new RenderField(Kind, 1, "News", "NewsArticle",
            [
                new RenderProperty("headline", "Headline", PropertyKind.Text, SchemaProperty: "headline"),
                new RenderProperty("keywords", "Keywords", PropertyKind.Keyword, SchemaProperty: "keywords"),
                new RenderProperty("about", "About", PropertyKind.Keyword, SchemaProperty: "about")
            ], CanBeRoot: true, UrlPrefix: "news"),
            [("block.text", 1)] = new RenderField("block.text", 1, "Text", null,
            [
                new RenderProperty("text", "Text", PropertyKind.Text),
                new RenderProperty("tags", "Tags", PropertyKind.Keyword)
            ])
        };

        public bool Fails { get; set; }

        public Task<RenderField?> FieldAsync(string key, int version, CancellationToken ct = default) =>
            Fails ? throw new HttpRequestException("DynamicFields is down") : Task.FromResult(Fields.GetValueOrDefault((key, version)));

        public Task<IReadOnlyList<DisplayResolution>> ResolveAsync(IReadOnlyList<DisplayRequest> requests, CancellationToken ct = default) =>
            throw new InvalidOperationException("The public post resolves no displays.");
    }

    /// <summary>Keywords: concepts 7, 12 and 31.</summary>
    private sealed class FakeConcepts : IPostConceptSource
    {
        public int Calls { get; private set; }
        public bool Down { get; set; }

        private static readonly Dictionary<string, PostConcept> Known = new()
        {
            ["12"] = new("12", "cairo", [new("en", "Cairo", []), new("ar", "القاهرة", ["مصر المحروسة"])], ["https://www.wikidata.org/wiki/Q85"]),
            ["7"] = new("7", "museums", [new("en", "Museums", ["Museum"])], []),
            ["31"] = new("31", "egypt", [new("en", "Egypt", [])], [])
        };

        public Task<IReadOnlyList<PostConcept>?> ConceptsAsync(IReadOnlyCollection<string> ids, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<PostConcept>?>(Down ? null : [.. ids.Where(Known.ContainsKey).Select(id => Known[id])]);
        }
    }

    private sealed class FakePolicy : IKeywordLinkingSource
    {
        public KeywordLinking? Settings { get; set; } = new(true, 3, "nofollow", "/tags", ["keywords", "about"], 7);

        public Task<KeywordLinking?> LinkingAsync(CancellationToken ct) => Task.FromResult(Settings);
    }
}
