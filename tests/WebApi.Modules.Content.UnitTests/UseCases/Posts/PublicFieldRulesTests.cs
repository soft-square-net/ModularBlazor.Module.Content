using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Logic;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Resolve;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

/// <summary>
/// The public post follows DynamicFields' value rules (its <c>docs/field-rules.md</c>), as the post's page does: the stored
/// snapshot holds every value as written, so what a show-when rule hides is left out, a calculated value is computed, and
/// without the rules nothing is served.
/// </summary>
public class PublicFieldRulesTests
{
    private const string Kind = PostKinds.News;
    private const string Quote = "block.quote";

    private readonly PostFixture _fixture = new(PostBuilder.Owner);
    private readonly FakeFields _fields = new();
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private PublishedFieldRules Rules => new(_fields, NullLogger<PublishedFieldRules>.Instance);

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static ValueRules ShownWhen(string key) =>
        new(VisibleWhen: new ValueCondition([new ValueTest(key, TestOperator.Is, ["true"])]));

    private static PostNode Node(string id, object values, params PostNode[] children) =>
        new(id, Kind, Quote, 1, Json(values), Json(new { }), children);

    private Post Live(Post post)
    {
        var now = _fixture.Clock.Now;
        post.Submit(PostBuilder.Owner, now);
        post.Accept(PostBuilder.Manager, PostBuilder.Shift, now);
        post.Assign(PostBuilder.Manager, PostBuilder.Reviewer, now);
        post.Approve(PostBuilder.Reviewer, now);
        post.Publish(PostBuilder.Desk, now, urlPrefix: "news");
        _fixture.Stored(post);
        return post;
    }

    private Post Published(object root, string body = "", params PostNode[] children) =>
        Live(WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "The Cairo derby", body, _fixture.Clock.Now, Kind,
            new PostDocument(Kind, 1, Json(root), Json(new { }), children)), 7));

    /// <summary>A live match report: its score is for when the match has finished, its goals were typed over.</summary>
    private Post MatchReport(bool finished, string body = "") => Published(new
    {
        headline = "The Cairo derby", inLanguage = "en",
        home = 3, away = 2, finished, score = "Ahly three, Zamalek two", goals = "Typed by hand"
    }, body);

    private Task<Result<PublishedPost>> GetAsync(Post post, string? culture = null, PublicPostLinking? linking = null) =>
        new GetPublishedPostHandler(_fixture.Reader, Rules, linking).Handle(new GetPublishedPostQuery(post.StablePublicId, culture), Ct).AsTask();

    private Task<Result<ResolvedAddress>> ResolveAsync(Post post, bool withLanguage = true)
    {
        var address = post.Addresses.First(a => a.IsLive);
        return new ResolveAddressHandler(_fixture.Reader, _fixture.Store, Rules)
            .Handle(new ResolveAddressQuery((withLanguage ? "en/" : "") + address.Prefix, address.Slug), Ct).AsTask();
    }

    private static PublishedPost Served(Result<PublishedPost> result)
    {
        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        return result.Value;
    }

    private static TranslatedText Text(string value) => new(Json(value), "hash");

    // ---- The root's values ----

    [Fact]
    public async Task A_value_its_show_when_rule_hides_is_not_in_the_public_post()
    {
        var post = Served(await GetAsync(MatchReport(finished: false)));

        var root = post.Document.Content;
        Assert.False(root.TryGetProperty("score", out _));
        Assert.Equal("The Cairo derby", root.GetProperty("headline").GetString());
        Assert.False(root.GetProperty("finished").GetBoolean());
        Assert.DoesNotContain("Zamalek", JsonSerializer.Serialize(post, JsonSerializerOptions.Web), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_value_is_in_the_public_post_when_its_show_when_rule_holds()
    {
        var post = Served(await GetAsync(MatchReport(finished: true)));

        Assert.Equal("Ahly three, Zamalek two", post.Document.Content.GetProperty("score").GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_calculated_value_is_the_computed_one_whatever_is_stored(bool finished)
    {
        var post = Served(await GetAsync(MatchReport(finished)));

        Assert.Equal("Goals in the match: 5", post.Document.Content.GetProperty("goals").GetString());
        Assert.DoesNotContain("Typed by hand", JsonSerializer.Serialize(post, JsonSerializerOptions.Web), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_calculated_value_that_was_never_stored_is_there()
    {
        var post = Served(await GetAsync(Published(new { headline = "The Cairo derby", inLanguage = "en", home = 1, away = 0 })));

        Assert.Equal("Goals in the match: 1", post.Document.Content.GetProperty("goals").GetString());
    }

    [Fact]
    public async Task A_hidden_value_reads_as_empty_to_the_other_rules()
    {
        _fields.Add(new RenderProperty("verdict", "Verdict", PropertyKind.Text)
        {
            Rules = new ValueRules(VisibleWhen: new ValueCondition([new ValueTest("score", TestOperator.IsSet)]))
        });
        object Report(bool finished) => new { headline = "The Cairo derby", inLanguage = "en", finished, score = "3-2", verdict = "A deserved win" };

        var running = Served(await GetAsync(Published(Report(finished: false))));
        var over = Served(await GetAsync(Published(Report(finished: true))));

        Assert.False(running.Document.Content.TryGetProperty("verdict", out _));
        Assert.Equal("A deserved win", over.Document.Content.GetProperty("verdict").GetString());
    }

    [Fact]
    public async Task A_kind_without_rules_is_served_as_it_is_stored()
    {
        _fields.Fields[(Kind, 1)] = _fields.Fields[(Kind, 1)] with
        {
            Properties = [.. _fields.Fields[(Kind, 1)].Properties.Select(p => p with { Rules = null })]
        };
        var stored = MatchReport(finished: false);

        var post = Served(await GetAsync(stored));

        Assert.Equal("Ahly three, Zamalek two", post.Document.Content.GetProperty("score").GetString());
        Assert.Equal("Typed by hand", post.Document.Content.GetProperty("goals").GetString());
    }

    [Fact]
    public async Task The_stored_snapshot_keeps_what_the_rules_hide()
    {
        var stored = MatchReport(finished: false);
        var before = stored.PublishedDocumentJson;

        Served(await GetAsync(stored));

        Assert.Equal(before, stored.PublishedDocumentJson);
        Assert.Contains("Zamalek", stored.PublishedDocumentJson!, StringComparison.Ordinal);
    }

    // ---- Contents in the post ----

    [Fact]
    public async Task Each_content_follows_its_own_fields_rules_however_deep_it_is()
    {
        var stored = Published(new { headline = "The Cairo derby", inLanguage = "en" }, "",
            Node("q1", new { text = "We won", named = true, source = "The coach", said = "Typed by hand" },
                Node("q2", new { text = "We lost", named = false, source = "A player who asked not to be named", said = "Typed by hand" })));

        var post = Served(await GetAsync(stored));

        var outer = Assert.Single(post.Document.Children);
        Assert.Equal("The coach", outer.Content.GetProperty("source").GetString());
        Assert.Equal("Said: We won", outer.Content.GetProperty("said").GetString());
        var inner = Assert.Single(outer.Children);
        Assert.Equal("q2", inner.NodeId);
        Assert.False(inner.Content.TryGetProperty("source", out _));
        Assert.Equal("We lost", inner.Content.GetProperty("text").GetString());
        Assert.Equal("Said: We lost", inner.Content.GetProperty("said").GetString());
    }

    [Fact]
    public async Task A_content_whose_field_version_DynamicFields_does_not_have_is_served_without_its_values()
    {
        var stored = Published(new { headline = "The Cairo derby", inLanguage = "en" }, "",
            Node("q1", new { text = "We won", source = "A player who asked not to be named" }, Node("q2", new { text = "Inside it" })));
        _fields.Fields.Remove((Quote, 1));

        var post = Served(await GetAsync(stored));

        var gone = Assert.Single(post.Document.Children);
        Assert.Equal(("q1", Quote), (gone.NodeId, gone.SchemaId));
        Assert.Equal("{}", gone.Content.GetRawText());
        Assert.Empty(gone.Children);
        Assert.Equal("The Cairo derby", post.Document.Content.GetProperty("headline").GetString());
    }

    // ---- Translations (?culture=) ----

    [Theory]
    [InlineData("ar", "ديربي القاهرة")]
    [InlineData("ar-EG", "ديربي القاهرة")]
    [InlineData("fr", "The Cairo derby")]
    [InlineData(null, "The Cairo derby")]
    public async Task The_title_is_the_translated_headline_in_the_language_served(string? culture, string title)
    {
        var stored = Published(new { headline = "The Cairo derby", inLanguage = "en" });
        stored.Translate(PostBuilder.Desk, "ar", new Dictionary<string, IReadOnlyDictionary<string, TranslatedText>>
        {
            [PostTranslationRules.RootId] = new Dictionary<string, TranslatedText> { ["headline"] = Text("ديربي القاهرة") }
        }, _fixture.Clock.Now);

        Assert.Equal(title, Served(await GetAsync(stored, culture)).Title);
    }

    [Fact]
    public async Task A_translation_without_the_headline_keeps_the_posts_title()
    {
        var stored = Published(new { headline = "A derby to remember", inLanguage = "en" }, "", Node("q1", new { text = "We won" }));
        stored.Translate(PostBuilder.Desk, "ar", new Dictionary<string, IReadOnlyDictionary<string, TranslatedText>>
        {
            ["q1"] = new Dictionary<string, TranslatedText> { ["text"] = Text("فزنا") }
        }, _fixture.Clock.Now);

        Assert.Equal("The Cairo derby", Served(await GetAsync(stored, culture: "ar")).Title);
    }

    [Fact]
    public async Task A_hidden_values_translation_is_not_served_either()
    {
        var stored = Published(new { headline = "The Cairo derby", inLanguage = "en", finished = false, score = "Ahly three, Zamalek two" }, "",
            Node("q1", new { text = "We won", named = false, source = "A player" }));
        stored.Translate(PostBuilder.Desk, "ar", new Dictionary<string, IReadOnlyDictionary<string, TranslatedText>>
        {
            [PostTranslationRules.RootId] = new Dictionary<string, TranslatedText>
            {
                ["headline"] = Text("ديربي القاهرة"), ["score"] = Text("الأهلي ثلاثة، الزمالك اثنان")
            },
            ["q1"] = new Dictionary<string, TranslatedText> { ["text"] = Text("فزنا"), ["source"] = Text("لاعب") }
        }, _fixture.Clock.Now);

        var post = Served(await GetAsync(stored, culture: "ar-EG"));

        Assert.Equal(["ar"], post.ServedLanguages);
        var root = post.Document.Content;
        Assert.Equal("ديربي القاهرة", root.GetProperty("headline").GetString());
        Assert.False(root.TryGetProperty("score", out _));
        var quote = Assert.Single(post.Document.Children).Content;
        Assert.Equal("فزنا", quote.GetProperty("text").GetString());
        Assert.False(quote.TryGetProperty("source", out _));
    }

    [Fact]
    public async Task A_calculated_value_is_computed_from_the_values_in_the_language_served()
    {
        var stored = Published(new { headline = "The Cairo derby", inLanguage = "en" }, "", Node("q1", new { text = "We won" }));
        stored.Translate(PostBuilder.Desk, "ar", new Dictionary<string, IReadOnlyDictionary<string, TranslatedText>>
        {
            ["q1"] = new Dictionary<string, TranslatedText> { ["text"] = Text("فزنا") }
        }, _fixture.Clock.Now);

        var arabic = Served(await GetAsync(stored, culture: "ar"));
        var english = Served(await GetAsync(stored));

        Assert.Equal("Said: فزنا", Assert.Single(arabic.Document.Children).Content.GetProperty("said").GetString());
        Assert.Equal("Said: We won", Assert.Single(english.Document.Children).Content.GetProperty("said").GetString());
    }

    // ---- The plain body beside the root ----

    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "The full time report.")]
    public async Task The_plain_body_is_served_only_while_the_rules_show_the_body(bool finished, string served)
    {
        _fields.Add(new RenderProperty("body", "Body", PropertyKind.RichText) { Rules = ShownWhen("finished") });

        var post = Served(await GetAsync(MatchReport(finished, "The full time report.")));

        Assert.Equal(served, post.Body);
        Assert.False(post.Document.Content.TryGetProperty("body", out _));
    }

    [Theory]
    [InlineData("ar")]
    [InlineData(null)]
    public async Task A_hidden_plain_body_is_served_in_no_language(string? culture)
    {
        _fields.Add(new RenderProperty("body", "Body", PropertyKind.RichText) { Rules = ShownWhen("finished") });
        var stored = MatchReport(finished: false, "The full time report.");
        stored.Translate(PostBuilder.Desk, "ar", new Dictionary<string, IReadOnlyDictionary<string, TranslatedText>>
        {
            [PostTranslationRules.RootId] = new Dictionary<string, TranslatedText> { ["body"] = Text("تقرير نهاية المباراة.") }
        }, _fixture.Clock.Now);

        var post = Served(await GetAsync(stored, culture));

        Assert.Equal("", post.Body);
    }

    [Fact]
    public async Task A_hidden_body_of_the_roots_own_takes_the_plain_body_with_it()
    {
        _fields.Add(new RenderProperty("body", "Body", PropertyKind.RichText) { Rules = ShownWhen("finished") });
        var stored = Published(new { headline = "The Cairo derby", inLanguage = "en", finished = false, body = "<p>The full time report.</p>" },
            "The full time report.");

        var post = Served(await GetAsync(stored));

        Assert.False(post.Document.Content.TryGetProperty("body", out _));
        Assert.Equal("", post.Body);
    }

    [Fact]
    public async Task A_calculated_body_is_the_computed_text()
    {
        _fields.Add(new RenderProperty("body", "Body", PropertyKind.Text) { Rules = new ValueRules(Formula: "concat(\"Full time, goals: \", home + away)") });

        var post = Served(await GetAsync(MatchReport(finished: true, "Typed by hand")));

        Assert.Equal("Full time, goals: 5", post.Body);
        Assert.Equal("Full time, goals: 5", post.Document.Content.GetProperty("body").GetString());
    }

    // ---- Pinned files (MD2) ----

    [Theory]
    [InlineData("file-2")]
    [InlineData("file-1")]
    public async Task A_hidden_files_pin_goes_with_it_unless_a_value_that_stays_names_the_file(string thumbnail)
    {
        _fields.Add(new RenderProperty("photo", "Photo", PropertyKind.Asset) { Rules = ShownWhen("finished") },
            new RenderProperty("thumbnail", "Thumbnail", PropertyKind.Asset));
        var pins = new Dictionary<string, object>
        {
            ["file-1"] = new { fileVersion = 3, texts = new { en = new { caption = "The winning goal" } } }
        };
        pins[thumbnail] = thumbnail == "file-1" ? pins["file-1"] : new { fileVersion = 1 };
        var document = new PostDocument(Kind, 1, Json(new Dictionary<string, object>
        {
            ["finished"] = false, ["photo"] = "file-1", ["thumbnail"] = thumbnail, [PostAssetPins.Key] = pins
        }), Json(new { }), []);

        var read = await Rules.ApplyAsync(document, "", "en", Ct);

        var content = read.Document.Content;
        Assert.False(content.TryGetProperty("photo", out _));
        Assert.Equal([thumbnail], content.GetProperty(PostAssetPins.Key).EnumerateObject().Select(p => p.Name));
        Assert.Equal(thumbnail == "file-1", content.GetRawText().Contains("The winning goal", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_content_left_without_pinned_files_has_no_pins()
    {
        _fields.Add(new RenderProperty("photo", "Photo", PropertyKind.Asset) { Rules = ShownWhen("finished") });
        var document = new PostDocument(Kind, 1, Json(new Dictionary<string, object>
        {
            ["finished"] = false, ["photo"] = "file-1", [PostAssetPins.Key] = new Dictionary<string, object> { ["file-1"] = new { fileVersion = 3 } }
        }), Json(new { }), []);

        var read = await Rules.ApplyAsync(document, "", "en", Ct);

        Assert.False(read.Document.Content.TryGetProperty(PostAssetPins.Key, out _));
    }

    // ---- What is made from the values ----

    [Theory]
    [InlineData(false, new[] { "12" })]
    [InlineData(true, new[] { "12", "7" })]
    public async Task The_public_post_carries_only_the_concepts_its_shown_values_name(bool finished, string[] named)
    {
        _fields.Add(new RenderProperty("about", "About", PropertyKind.Keyword, SchemaProperty: "about"),
            new RenderProperty("mentions", "Mentions", PropertyKind.Keyword, SchemaProperty: "mentions") { Rules = ShownWhen("finished") });
        var stored = Published(new { headline = "The Cairo derby", inLanguage = "en", finished, about = "12", mentions = new[] { "7" } });
        var concepts = Substitute.For<IPostConceptSource>();
        concepts.ConceptsAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<PostConcept>?>(
                [.. call.Arg<IReadOnlyCollection<string>>().Select(id => new PostConcept(id, "concept-" + id, [], []))]));
        var linking = new PublicPostLinking(_fields, concepts, Substitute.For<IKeywordLinkingSource>(), NullLogger<PublicPostLinking>.Instance);

        var post = Served(await GetAsync(stored, linking: linking));

        Assert.Equal(named, post.Concepts!.Select(c => c.Id));
    }

    // ---- The post found by its address ----

    [Fact]
    public async Task A_post_found_by_its_address_follows_the_rules_too()
    {
        var result = await ResolveAsync(MatchReport(finished: false));

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        Assert.Equal(AddressStatus.Found, result.Value.Status);
        var root = result.Value.Post!.Document.Content;
        Assert.False(root.TryGetProperty("score", out _));
        Assert.Equal("Goals in the match: 5", root.GetProperty("goals").GetString());
        Assert.DoesNotContain("Zamalek", JsonSerializer.Serialize(result.Value, JsonSerializerOptions.Web), StringComparison.Ordinal);
    }

    // ---- Without DynamicFields' answer ----

    [Fact]
    public async Task When_DynamicFields_does_not_answer_the_post_is_unavailable()
    {
        var stored = MatchReport(finished: false);
        _fields.Fails = true;

        var result = await GetAsync(stored);

        Assert.Equal(ResultStatus.Unavailable, result.Status);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task When_DynamicFields_does_not_answer_for_one_content_the_post_is_unavailable()
    {
        var stored = Published(new { headline = "The Cairo derby", inLanguage = "en" }, "",
            Node("q1", new { text = "We won", named = false, source = "A player" }));
        _fields.FailsFor = Quote;

        var result = await GetAsync(stored);

        Assert.Equal(ResultStatus.Unavailable, result.Status);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task When_DynamicFields_has_no_field_for_the_root_the_post_is_unavailable()
    {
        var stored = MatchReport(finished: false);
        _fields.Fields.Remove((Kind, 1));

        var result = await GetAsync(stored);

        Assert.Equal(ResultStatus.Unavailable, result.Status);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task When_DynamicFields_does_not_answer_a_found_address_is_unavailable_and_a_redirect_still_answers()
    {
        var stored = MatchReport(finished: false);
        _fields.Fails = true;

        var found = await ResolveAsync(stored);
        var moved = await ResolveAsync(stored, withLanguage: false);

        Assert.Equal(ResultStatus.Unavailable, found.Status);
        Assert.Null(found.Value);
        Assert.True(moved.IsSuccess, string.Join("; ", moved.Errors));
        Assert.Equal(AddressStatus.Moved, moved.Value.Status);
        Assert.Null(moved.Value.Post);
    }

    [Fact]
    public async Task A_post_of_a_title_and_a_body_only_has_no_rules_to_wait_for()
    {
        var stored = Live(WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "A title", "A body", _fixture.Clock.Now, Kind), 7));
        _fields.Fails = true;

        var post = Served(await GetAsync(stored));

        Assert.Equal(PostDocument.LegacySchemaId, post.Document.SchemaId);
        Assert.Equal("A body", post.Body);
    }

    /// <summary>
    /// DynamicFields' fields: a match report whose score shows once the match has finished and whose goals are calculated,
    /// and a quote whose source shows once it may be named.
    /// </summary>
    private sealed class FakeFields : IPublishedFields, IRenderCatalogSource
    {
        public Dictionary<(string, int), RenderField> Fields { get; } = new()
        {
            [(Kind, 1)] = new RenderField(Kind, 1, "News", "NewsArticle",
            [
                new RenderProperty("headline", "Headline", PropertyKind.Text, SchemaProperty: "headline"),
                new RenderProperty("inLanguage", "Language", PropertyKind.Text, SchemaProperty: "inLanguage"),
                new RenderProperty("home", "Home goals", PropertyKind.Integer),
                new RenderProperty("away", "Away goals", PropertyKind.Integer),
                new RenderProperty("finished", "Finished", PropertyKind.Boolean),
                new RenderProperty("score", "Final score", PropertyKind.Text) { Rules = ShownWhen("finished") },
                new RenderProperty("goals", "Goals", PropertyKind.Text) { Rules = new ValueRules(Formula: "concat(\"Goals in the match: \", home + away)") }
            ], CanBeRoot: true, UrlPrefix: "news"),
            [(Quote, 1)] = new RenderField(Quote, 1, "Quote", null,
            [
                new RenderProperty("text", "Text", PropertyKind.Text),
                new RenderProperty("named", "May be named", PropertyKind.Boolean),
                new RenderProperty("source", "Source", PropertyKind.Text) { Rules = ShownWhen("named") },
                new RenderProperty("said", "Said", PropertyKind.Text) { Rules = new ValueRules(Formula: "concat(\"Said: \", text)") }
            ])
        };

        public bool Fails { get; set; }
        public string? FailsFor { get; set; }

        /// <summary>More values of the match report.</summary>
        public void Add(params RenderProperty[] more) =>
            Fields[(Kind, 1)] = Fields[(Kind, 1)] with { Properties = [.. Fields[(Kind, 1)].Properties, .. more] };

        public Task<RenderField?> FieldAsync(string key, int version, CancellationToken ct = default) =>
            Fails || key == FailsFor ? throw new HttpRequestException("DynamicFields is down") : Task.FromResult(Fields.GetValueOrDefault((key, version)));

        public Task<IReadOnlyList<DisplayResolution>> ResolveAsync(IReadOnlyList<DisplayRequest> requests, CancellationToken ct = default) =>
            throw new InvalidOperationException("The public post resolves no displays.");
    }
}
