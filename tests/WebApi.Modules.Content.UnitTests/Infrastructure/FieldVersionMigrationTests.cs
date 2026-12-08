using System.Text.Json;
using soft.square.net.DynamicFields.Contracts;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Infrastructure;

/// <summary>
/// Proposal #22, the per-post and per-content apply: values move through the field's published specs, a revision is
/// stored, translations follow their keys, a chain goes v1 → v2 → v3, and a second run moves nothing.
/// </summary>
public class FieldVersionMigrationTests
{
    private static readonly DateTimeOffset Now = TestClock.Start;
    private static readonly DateTimeOffset Later = Now.AddHours(1);

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    /// <summary>A news post: a headline and who said it (saidBy), one quote (q1, block.quote v1) with its text and saidBy.</summary>
    private static PostDocument Document(int quoteVersion = 1) => new(
        "post.news", 1,
        Json("""{ "headline": "Final day", "saidBy": "The minister" }"""), Json("{}"),
        [new PostNode("q1", PostKinds.Article, "block.quote", quoteVersion,
            Json("""{ "text": "We are ready", "saidBy": "The coach", "note": "check" }"""), Json("""{ "tone": "loud" }"""), [])]);

    private static Post Draft(PostDocument? document = null) =>
        Post.Create(PostBuilder.Owner, PostBuilder.Category(), "A title", "A body", Now, document: document ?? Document());

    private static Dictionary<string, IReadOnlyDictionary<string, TranslatedText>> English(params (string Node, string Key, string Text)[] values) =>
        values.GroupBy(v => v.Node).ToDictionary(g => g.Key,
            g => (IReadOnlyDictionary<string, TranslatedText>)g.ToDictionary(v => v.Key, v => new TranslatedText(JsonSerializer.SerializeToElement(v.Text), "hash")));

    /// <summary>block.quote v2: saidBy is author, note is gone, the style's tone too.</summary>
    private static FieldMigrationStep QuoteV2 => new(2, new FieldMigrationSpec(1, [
        new MigrationOp(MigrationOps.Rename, From: "saidBy", To: "author"),
        new MigrationOp(MigrationOps.Drop, From: "note"),
        new MigrationOp(MigrationOps.Drop, From: "tone", Scope: MigrationScopes.Style)]));

    /// <summary>block.quote v3: author is speaker, and a source is set when missing.</summary>
    private static FieldMigrationStep QuoteV3 => new(3, new FieldMigrationSpec(2, [
        new MigrationOp(MigrationOps.Rename, From: "author", To: "speaker"),
        new MigrationOp(MigrationOps.SetDefault, To: "source", Value: Json("\"Unknown\""))]));

    /// <summary>post.news v2: saidBy is byline.</summary>
    private static FieldMigrationStep NewsV2 => new(2, new FieldMigrationSpec(1, [new MigrationOp(MigrationOps.Rename, From: "saidBy", To: "byline")]));

    [Fact]
    public void APostsRootMovesAndARevisionOfBeforeAndAfterIsStored()
    {
        var post = Draft();
        var (version, revision) = (post.Version, post.Revision);

        var outcome = FieldVersionMigration.MigratePost(post, "post.news", [NewsV2], Later);

        outcome.Nodes.ShouldBe(1);
        post.SchemaVersion.ShouldBe(2);
        post.Working.SchemaVersion.ShouldBe(2);
        post.Working.RootText("byline").ShouldBe("The minister");
        post.Working.RootText("saidBy").ShouldBeNull();
        post.Version.ShouldBe(version + 1);
        post.Revision.ShouldBe(revision + 2);
        var before = post.Revisions[^2];
        before.Action.ShouldBe(Post.BeforeMigrationAction);
        before.Document.SchemaVersion.ShouldBe(1);
        before.Document.RootText("saidBy").ShouldBe("The minister");
        var after = post.Revisions[^1];
        after.Action.ShouldBe(Post.FieldsMigratedAction);
        after.Document.RootText("byline").ShouldBe("The minister");
        post.History[^1].Action.ShouldBe(Post.FieldsMigratedAction);
        post.State.ShouldBe(PostState.Draft);
    }

    [Fact]
    public void TranslationsFollowTheirKeysAndADroppedKeysTranslationGoes()
    {
        var post = Draft();
        post.Translate(PostBuilder.Owner, "en", English(("$root", "saidBy", "Minister"), ("$root", "headline", "Last day"),
            ("q1", "saidBy", "Coach"), ("q1", "note", "Check"), ("q1", "text", "Ready")), Now);

        FieldVersionMigration.MigratePost(post, "block.quote", [QuoteV2], Later).Nodes.ShouldBe(1);

        var nodes = post.Translations.ShouldHaveSingleItem().Nodes;
        nodes["q1"].Keys.Order().ShouldBe(["author", "text"]);
        nodes["q1"]["author"].Value.GetString().ShouldBe("Coach");
        // The root is another field: its translations stay as they were.
        nodes["$root"].Keys.Order().ShouldBe(["headline", "saidBy"]);
        var quote = post.Working.Children.ShouldHaveSingleItem();
        quote.SchemaVersion.ShouldBe(2);
        quote.Content.GetRawText().ShouldBe("""{"text":"We are ready","author":"The coach"}""");
        quote.Style.GetRawText().ShouldBe("{}");
    }

    [Fact]
    public void AChainGoesFromV1ToV3InOneRunAndTheTranslationFollowsBothSteps()
    {
        var post = Draft();
        post.Translate(PostBuilder.Owner, "en", English(("q1", "saidBy", "Coach")), Now);

        var outcome = FieldVersionMigration.MigratePost(post, "block.quote", [QuoteV3, QuoteV2], Later);

        outcome.Nodes.ShouldBe(1);
        var quote = post.Working.Children.ShouldHaveSingleItem();
        quote.SchemaVersion.ShouldBe(3);
        quote.Content.GetProperty("speaker").GetString().ShouldBe("The coach");
        quote.Content.GetProperty("source").GetString().ShouldBe("Unknown");
        quote.Content.TryGetProperty("author", out _).ShouldBeFalse();
        post.Translations.ShouldHaveSingleItem().Nodes["q1"].Keys.ShouldBe(["speaker"]);
    }

    [Fact]
    public void ANodeAlreadyPartWayOnlyTakesTheRestOfTheChain()
    {
        var post = Draft(Document(quoteVersion: 2) with { });
        var stored = post.Working.Children[0];
        post.Recompose(post.Working with { Children = [stored with { Content = Json("""{ "text": "We are ready", "author": "The coach" }""") }] });

        FieldVersionMigration.MigratePost(post, "block.quote", [QuoteV2, QuoteV3], Later).Nodes.ShouldBe(1);

        post.Working.Children[0].Content.GetRawText().ShouldBe("""{"text":"We are ready","speaker":"The coach","source":"Unknown"}""");
    }

    [Fact]
    public void ASecondRunMovesNothingAndStoresNoRevision()
    {
        var post = Draft();
        FieldVersionMigration.MigratePost(post, "block.quote", [QuoteV2, QuoteV3], Later);
        var (version, revision, document) = (post.Version, post.Revision, post.DocumentJson);

        FieldVersionMigration.MigratePost(post, "block.quote", [QuoteV2, QuoteV3], Later.AddHours(1)).ShouldBe(FieldVersionMigration.Outcome.None);

        post.Version.ShouldBe(version);
        post.Revision.ShouldBe(revision);
        post.DocumentJson.ShouldBe(document);
    }

    [Fact]
    public void APostWithoutTheFieldIsNotChanged()
    {
        var post = Draft();
        var revision = post.Revision;

        FieldVersionMigration.MigratePost(post, "block.image", [QuoteV2], Later).Nodes.ShouldBe(0);

        post.Revision.ShouldBe(revision);
    }

    [Fact]
    public void AVersionWithoutASpecStopsTheChain()
    {
        var post = Draft();

        // v2 published without a spec: nothing says how v1 values move, so none move (not even through v3's).
        FieldVersionMigration.MigratePost(post, "block.quote", [QuoteV3], Later).Nodes.ShouldBe(0);

        post.Working.Children[0].SchemaVersion.ShouldBe(1);
    }

    [Fact]
    public void AWrapStepIsLeftToTheBodyMigration()
    {
        var post = Draft();
        var wrap = new FieldMigrationStep(2, WellKnownMigrations.Body(1, ["block.quote"], 1));

        FieldVersionMigration.MigratePost(post, "post.news", [wrap], Later).Nodes.ShouldBe(0);

        post.SchemaVersion.ShouldBe(1);
        post.Working.Children.ShouldHaveSingleItem().NodeId.ShouldBe("q1");
        FieldVersionMigration.Wraps(wrap).ShouldBeTrue();
    }

    [Fact]
    public void AWarningIsReportedAndTheValueStays()
    {
        var post = Draft();
        // The target is taken: both values stay, and the report says why.
        var clash = new FieldMigrationStep(2, new FieldMigrationSpec(1, [new MigrationOp(MigrationOps.Rename, From: "saidBy", To: "text")]));

        var outcome = FieldVersionMigration.MigratePost(post, "block.quote", [clash], Later);

        outcome.Nodes.ShouldBe(1);
        outcome.Warnings.ShouldHaveSingleItem().Code.ShouldBe(MigrationWarnings.TargetTaken);
        post.Working.Children[0].Content.GetProperty("saidBy").GetString().ShouldBe("The coach");
    }

    [Fact]
    public void ASharedContentGetsANewRevisionAndStaysAcceptedWhenItWas()
    {
        var quote = ContentItem.Create(PostBuilder.Owner, "daily", "politics", null, Document().Children[0], ContentBuilder.Pipeline.StartStage, Now);
        quote.Act(PostBuilder.Owner, ContentBuilder.Pipeline.Actions.Single(a => a.Key == "submit"), null, Now);
        var accept = ContentBuilder.Pipeline.AcceptFrom(quote.Stage)!;
        quote.Act(PostBuilder.Desk, accept, null, Now);
        var (revision, version) = (quote.Revision, quote.Version);
        quote.AcceptedRevision.ShouldBe(revision);

        var outcome = FieldVersionMigration.MigrateContent(quote, "block.quote", [QuoteV2, QuoteV3], Later);

        outcome.Nodes.ShouldBe(1);
        quote.Revision.ShouldBe(revision + 1);
        quote.AcceptedRevision.ShouldBe(revision + 1);
        quote.Version.ShouldBe(version + 1);
        quote.FieldVersion.ShouldBe(3);
        quote.Revisions[^1].FieldVersion.ShouldBe(3);
        quote.Revisions[^2].FieldVersion.ShouldBe(1);
        quote.Node.Content.GetProperty("speaker").GetString().ShouldBe("The coach");
        quote.History[^1].Action.ShouldBe("values migrated");
        quote.Stage.ShouldBe(accept.To);

        FieldVersionMigration.MigrateContent(quote, "block.quote", [QuoteV2, QuoteV3], Later).Nodes.ShouldBe(0);
        quote.Revision.ShouldBe(revision + 1);
    }

    [Fact]
    public void ANodeNestedInAContentMovesToo()
    {
        var image = new PostNode("img1", PostKinds.Article, "block.image", 1, Json("""{ "caption": "Old" }"""), Json("{}"), []);
        var gallery = ContentItem.Create(PostBuilder.Owner, "daily", "politics", null,
            new PostNode("g1", PostKinds.Article, "block.gallery", 1, Json("{}"), Json("{}"), [image]), ContentBuilder.Pipeline.StartStage, Now);
        var captionToAlt = new FieldMigrationStep(2, new FieldMigrationSpec(1, [new MigrationOp(MigrationOps.Rename, From: "caption", To: "alt")]));

        FieldVersionMigration.MigrateContent(gallery, "block.image", [captionToAlt], Later).Nodes.ShouldBe(1);

        gallery.FieldVersion.ShouldBe(1);
        var moved = gallery.Node.Children.ShouldHaveSingleItem();
        moved.SchemaVersion.ShouldBe(2);
        moved.Content.GetProperty("alt").GetString().ShouldBe("Old");
    }

    [Fact]
    public void ChainsFollowTheStepsByTheVersionTheyStartFrom()
    {
        var byFrom = FieldVersionMigration.ByFrom([QuoteV3, QuoteV2]);

        FieldVersionMigration.Chain(byFrom, 1).Select(s => s.Version).ShouldBe([2, 3]);
        FieldVersionMigration.Chain(byFrom, 2).Select(s => s.Version).ShouldBe([3]);
        FieldVersionMigration.Chain(byFrom, 3).ShouldBeEmpty();
    }
}
