using System.Text.Json;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;

/// <summary>The plain body, the one text outside the document, translated as <c>$root.body</c>.</summary>
public class PlainBodyTranslations
{
    private static readonly DateTimeOffset Now = TestClock.Start;

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    /// <summary>A news post whose root has no body, as DynamicFields' starter kinds make them.</summary>
    private static Post Draft(string body = "The English body", string root = """{ "headline": "A title" }""") =>
        Post.Create(PostBuilder.Owner, PostBuilder.Category(), "A title", body, Now,
            document: new PostDocument("post.news", 1, Json(root), Json("{}"), []));

    private static Dictionary<string, IReadOnlyDictionary<string, TranslatedText>> Overlay(string key, string json) => new()
    {
        [PostTranslationRules.RootId] = new Dictionary<string, TranslatedText> { [key] = new(Json(json), "hash") }
    };

    private static void TranslateBody(Post post, string language, string text, string actor = PostBuilder.Owner) =>
        post.Translate(actor, language, Overlay("body", JsonSerializer.Serialize(text)), Now);

    private static void Publish(Post post)
    {
        post.Submit(PostBuilder.Owner, Now);
        post.Accept(PostBuilder.Manager, PostBuilder.Shift, Now);
        post.Assign(PostBuilder.Manager, PostBuilder.Reviewer, Now);
        post.Approve(PostBuilder.Reviewer, Now);
        post.Publish(PostBuilder.Desk, Now);
    }

    [Theory]
    [InlineData("""{ "headline": "A title" }""")]
    [InlineData("""{ "headline": "A title", "body": "" }""")]
    public void ThePlainBodyIsTranslatedWhenTheRootHasNoBodyText(string root)
    {
        var post = Draft(root: root);

        TranslateBody(post, "ar", "النص العربي");

        post.Translations.ShouldHaveSingleItem().Nodes["$root"]["body"].Value.GetString().ShouldBe("النص العربي");
        post.Body.ShouldBe("The English body");
        post.State.ShouldBe(PostState.Draft);
    }

    [Theory]
    [InlineData("", "\"x\"", "no text value")]
    [InlineData("   ", "\"x\"", "no text value")]
    [InlineData("A body", "\"  \"", "not empty")]
    [InlineData("A body", "[\"x\"]", "not empty")]
    public void ABodyTranslationMustFitThePlainBody(string body, string json, string message)
    {
        var error = Should.Throw<DomainException>(() => Draft(body).Translate(PostBuilder.Owner, "ar", Overlay("body", json), Now));
        error.Message.ShouldContain(message);
    }

    [Fact]
    public void OnlyTheRootTakesThePlainBody()
    {
        var nodes = new Dictionary<string, IReadOnlyDictionary<string, TranslatedText>>
        {
            ["text1"] = new Dictionary<string, TranslatedText> { ["body"] = new(Json("\"x\""), "hash") }
        };

        Should.Throw<DomainException>(() => Draft().Translate(PostBuilder.Owner, "ar", nodes, Now)).Message.ShouldContain("no node");
    }

    [Fact]
    public void ReadersGetTheTranslatedBodyElseTheOriginal()
    {
        var post = Draft();
        TranslateBody(post, "ar", "النص العربي");
        post.Translate(PostBuilder.Owner, "fr", Overlay("headline", "\"Un titre\""), Now);
        Publish(post);

        PublishedSnapshot.Of(post, "ar")!.Body.ShouldBe("النص العربي");
        PublishedSnapshot.Of(post, "ar-EG")!.Body.ShouldBe("النص العربي");
        PublishedSnapshot.Of(post, null)!.Body.ShouldBe("The English body");
        PublishedSnapshot.Of(post, "de")!.Body.ShouldBe("The English body");
        PublishedSnapshot.Of(post, "fr")!.Body.ShouldBe("The English body"); // translated, but not its body
        PublishedSnapshot.Of(post, "ar")!.Document.Content.TryGetProperty("body", out _).ShouldBeFalse();
    }

    [Fact]
    public void TheChainFillsTheBodyFromAParentCulture()
    {
        var post = Draft();
        TranslateBody(post, "ar", "النص العربي");
        post.Translate(PostBuilder.Owner, "ar-EG", Overlay("headline", "\"عنوان\""), Now);
        Publish(post);

        var egyptian = PublishedSnapshot.Of(post, "ar-EG")!;

        egyptian.ServedLanguages.ShouldBe(["ar-EG", "ar"]);
        egyptian.Body.ShouldBe("النص العربي");
    }

    [Fact]
    public void ABodyTheRootHoldsIsServedAsADocumentValueOnly()
    {
        var post = Draft("Plain text", """{ "headline": "A title", "body": "The document's body" }""");
        TranslateBody(post, "ar", "نص الوثيقة");
        Publish(post);

        var arabic = PublishedSnapshot.Of(post, "ar")!;

        arabic.Document.RootText("body").ShouldBe("نص الوثيقة");
        arabic.Body.ShouldBe("Plain text");
    }

    [Fact]
    public void APublishedPostGetsABodyTranslationAtOnce()
    {
        var post = Draft();
        Publish(post);

        TranslateBody(post, "ar", "النص العربي", PostBuilder.Desk);

        post.State.ShouldBe(PostState.Published);
        PublishedSnapshot.Of(post, "ar")!.Body.ShouldBe("النص العربي");
    }

    [Fact]
    public void ADeskEditOfTheBodyLeavesTheLiveBodyAndItsTranslation()
    {
        var post = Draft();
        TranslateBody(post, "ar", "النص العربي");
        Publish(post);

        post.EditByDesk(PostBuilder.Desk, "A title", "A new body", Now);
        TranslateBody(post, "ar", "نص جديد", PostBuilder.Desk);

        PublishedSnapshot.Of(post, "ar")!.Body.ShouldBe("النص العربي"); // waits for the next publication
        PublishedSnapshot.Of(post, null)!.Body.ShouldBe("The English body");
    }

    [Fact]
    public void AChangedBodyKeepsItsTranslationAndAnEmptiedOneDropsIt()
    {
        var post = Draft();
        TranslateBody(post, "ar", "النص العربي");

        post.EditByOwner(PostBuilder.Owner, "A title", "Another body", Now, TimeSpan.FromMinutes(10));
        post.Translations.ShouldHaveSingleItem().Nodes["$root"].Keys.ShouldBe(["body"]); // stale, by its hash

        post.EditByOwner(PostBuilder.Owner, "A title", "", Now, TimeSpan.FromMinutes(10));
        post.Translations.ShouldBeEmpty();
    }

    [Fact]
    public void EditingTheDocumentKeepsTheBodyTranslation()
    {
        var post = Draft();
        TranslateBody(post, "ar", "النص العربي");

        post.EditByOwner(PostBuilder.Owner, "A title", "The English body", Now, TimeSpan.FromMinutes(10),
            new PostDocument("post.news", 1, Json("""{ "headline": "Another headline" }"""), Json("{}"), []));

        post.Translations.ShouldHaveSingleItem().Nodes["$root"].Keys.ShouldBe(["body"]);
    }
}
