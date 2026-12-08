using System.Globalization;
using System.Text.Json;
using soft.square.net.Module.Content;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate;

/// <summary>
/// Factbox and correction (proposal #20, DynamicFields 1.0.0-preview.10): what the API says of them beside their title, how
/// the pages put it in words (Arabic and English), and the body upgrade that brings them into a post's body.
/// </summary>
public class BlockSummariesTests
{
    private static JsonElement Values(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static PostNode Block(string id, string field, string values) =>
        new(id, PostKinds.News, field, 1, Values(values), Values("{}"), []);

    private static ContentItem Content(string field, string values) =>
        ContentItem.Create(PostBuilder.Owner, "daily", "politics", null, Block("", field, values), Pipeline.StartStage, TestClock.Start);

    // ---- Core: the summary ----

    [Fact]
    public void A_factbox_counts_its_facts_and_its_title_is_the_list_title()
    {
        var content = Content("block.factbox", """{ "title": "Key facts", "items": ["Opened: 2026", " ", { "ar": "القاعات: 12", "en": "Halls: 12" }], "source": "x" }""");

        BlockSummaries.Of(content.FieldKey, content.Node).ShouldBe(new BlockSummary("factbox", Count: 2));
        content.Title.ShouldBe("Key facts");
        BlockSummaries.Of("block.factbox", Values("{}")).ShouldBe(new BlockSummary("factbox", Count: 0));
    }

    [Fact]
    public void A_correction_gives_its_kind_and_date_as_stored()
    {
        var content = Content("block.correction", """{ "kind": "clarification", "text": "The minister spoke on Monday.", "date": "2026-12-08" }""");

        BlockSummaries.Of(content.FieldKey, content.Node).ShouldBe(new BlockSummary("correction", "clarification", "2026-12-08"));
        content.Title.ShouldBe("The minister spoke on Monday.");
    }

    [Theory]
    [InlineData("""{ "kind": "retraction", "date": "8/12/2026" }""")]
    [InlineData("""{ "kind": 3, "date": null }""")]
    [InlineData("""{}""")]
    public void A_kind_DynamicFields_does_not_offer_or_a_bad_date_is_left_out(string values) =>
        BlockSummaries.Of("block.correction", Values(values)).ShouldBe(new BlockSummary("correction"));

    [Theory]
    [InlineData("block.factbox-sports", "factbox")]
    [InlineData("block.correction.local", "correction")]
    [InlineData("block.factboxes", null)]
    [InlineData("block.quote", null)]
    [InlineData(null, null)]
    public void A_tenants_copy_under_the_starter_key_is_summarized_too(string? field, string? block) =>
        BlockSummaries.Of(field, Values("{}"))?.Block.ShouldBe(block);

    [Fact]
    public void The_correction_kinds_are_DynamicFields_ones_and_the_pages_name_each()
    {
        BlockSummaries.CorrectionKinds.ShouldBe(["correction", "update", "clarification"]);
        ContentNames.CorrectionKinds.Select(k => k.Key).ShouldBe(BlockSummaries.CorrectionKinds);
    }

    // ---- Client: the words ----

    private static string Translate(string text) => "ar:" + text;
    private static string Format(string template, object value) => "ar:" + template.Replace("{0}", value.ToString(), StringComparison.Ordinal);

    [Fact]
    public void The_pages_say_how_many_facts_and_which_kind_on_which_day()
    {
        var en = CultureInfo.GetCultureInfo("en");

        ContentNames.Summary("factbox", null, null, 3, Translate, Format, en).ShouldBe("ar:Facts: 3");
        ContentNames.Summary("correction", "update", "2026-12-08", null, Translate, Format, en).ShouldBe("ar:Update · 8 December 2026");
        ContentNames.Summary("correction", null, "2026-12-08", null, Translate, Format, en).ShouldBe("8 December 2026");
        ContentNames.Summary("correction", "clarification", null, null, Translate, Format, en).ShouldBe("ar:Clarification");
        ContentNames.Summary("correction", null, null, null, Translate, Format, en).ShouldBeNull();
        ContentNames.Summary("quote", null, null, null, Translate, Format, en).ShouldBeNull();
        ContentNames.Summary(null, null, null, null, Translate, Format, en).ShouldBeNull();
    }

    [Theory]
    [InlineData("ar", "8 ديسمبر 2026")]
    [InlineData("ar-SA", "8 ديسمبر 2026")] // its own calendar is Umm al-Qura: the day is still written on the Gregorian one
    [InlineData("en", "8 December 2026")]
    public void A_day_is_written_in_the_UI_language_on_the_Gregorian_calendar(string culture, string expected) =>
        ContentNames.Day("2026-12-08", CultureInfo.GetCultureInfo(culture)).ShouldBe(expected);

    [Fact]
    public void A_day_that_is_not_a_date_shows_as_stored() =>
        ContentNames.Day("soon", CultureInfo.GetCultureInfo("en")).ShouldBe("soon");

    [Fact]
    public void The_new_starter_blocks_have_titles()
    {
        ContentNames.Block("block.factbox", null, Translate).ShouldBe("ar:Factbox");
        ContentNames.Block("block.correction", "Correction", Translate).ShouldBe("ar:Correction");
        ContentNames.Block("block.correction", "Errata", Translate).ShouldBe("Errata");
    }

    // ---- The body upgrade: a factbox and a correction placed before the body are wrapped like any block ----

    [Fact]
    public void The_body_migration_wraps_a_factbox_and_a_correction_with_their_values_unchanged()
    {
        var factbox = Content("block.factbox", """{ "title": "Key facts", "items": ["Opened: 2026"] }""");
        var correction = Content("block.correction", """{ "kind": "correction", "text": "Fixed the year.", "date": "2026-12-08" }""");
        var contents = new[] { factbox, correction }.ToDictionary(c => c.Id);
        var post = WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "A title", "", TestClock.Start, PostKinds.News,
            PostComposition.Working(Document(), [factbox.Id, correction.Id], contents), [new ContentRef(factbox.Id), new ContentRef(correction.Id)]), 9);

        var result = BodyMigration.Wrap(post, contents, Pipeline, new BodyMigration.Target(KindVersion: 2, BodyVersion: 3), TestClock.Start)
            .ShouldNotBeNull();

        var body = result.Created.ShouldHaveSingleItem();
        body.FieldKey.ShouldBe("block.body");
        post.Contents.Select(c => c.ContentId).ShouldBe([body.Id, factbox.Id, correction.Id]);
        post.Contents.Skip(1).ShouldAllBe(c => c.ParentId == body.Id);
        var working = JsonSerializer.Deserialize<PostDocument>(post.DocumentJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!
            .Children.ShouldHaveSingleItem();
        working.Children.Select(n => n.SchemaId).ShouldBe(["block.factbox", "block.correction"]);
        working.Children[1].Content.GetProperty("kind").GetString().ShouldBe("correction");
        BlockSummaries.Of(correction.FieldKey, correction.Node).ShouldBe(new BlockSummary("correction", "correction", "2026-12-08"));
    }
}
