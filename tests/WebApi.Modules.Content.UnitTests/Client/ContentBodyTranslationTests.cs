using System.Text.Json;
using soft.square.net.Module.Content;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Client;

public class ContentBodyTranslationTests
{
    private sealed record Value(string Text);

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Theory]
    [InlineData("""{ "headline": "H" }""", "A body", true)]
    [InlineData("""{ "body": " " }""", "A body", true)]
    [InlineData("""{ "body": "Its own" }""", "A body", false)]
    [InlineData("""{ "body": ["Its own"] }""", "A body", false)]
    [InlineData("""{ "headline": "H" }""", "  ", false)]
    [InlineData("""{ "headline": "H" }""", null, false)]
    public void ThePlainBodyIsTranslatedApartWhenTheRootHasNone(string root, string? body, bool applies) =>
        BodyTranslation.Applies(Json(root), body).ShouldBe(applies);

    /// <summary>The first 16 hex digits of SHA-256 of "s:" and the text, as DynamicFields' ContentTranslator.SourceHash.</summary>
    [Fact]
    public void TheSourceHashIsDynamicFields() => BodyTranslation.SourceHash("abc").ShouldBe("efff0385da714c85");

    [Fact]
    public void SettingTheBodyKeepsTheOtherValuesAndTheGivenNodes()
    {
        var nodes = new Dictionary<string, IDictionary<string, Value>>
        {
            ["$root"] = new Dictionary<string, Value> { ["headline"] = new("H") },
            ["text1"] = new Dictionary<string, Value> { ["text"] = new("T") }
        };

        var with = BodyTranslation.With(nodes, new Value("B"));

        with["$root"].Keys.ShouldBe(["headline", "body"], ignoreOrder: true);
        with["text1"]["text"].Text.ShouldBe("T");
        BodyTranslation.Find(with)!.Text.ShouldBe("B");
        BodyTranslation.Find(nodes).ShouldBeNull();
        BodyTranslation.With<Value>(with, null)["$root"].Keys.ShouldBe(["headline"]);
    }

    [Fact]
    public void RemovingTheOnlyValueRemovesTheRoot()
    {
        var only = BodyTranslation.With<Value>(null, new Value("B"));

        only.Keys.ShouldBe(["$root"]);
        BodyTranslation.With<Value>(only, null).ShouldBeEmpty();
        BodyTranslation.Find<Value>(null).ShouldBeNull();
    }
}
