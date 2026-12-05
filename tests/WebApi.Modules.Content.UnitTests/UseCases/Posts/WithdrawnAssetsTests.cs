using System.Text.Json;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.Revisions;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

/// <summary>MD3: the placeholder of a withdrawn file, in lists, child nodes and translations, and putting it back.</summary>
public sealed class WithdrawnAssetsTests
{
    private static readonly Guid Photo = Guid.Parse("0193a000-0000-7000-8000-000000000001");
    private static readonly Guid Other = Guid.Parse("0193a000-0000-7000-8000-000000000002");
    private static readonly DateTimeOffset At = new(2026, 12, 5, 12, 30, 0, TimeSpan.FromHours(2));

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static PostDocument Document()
    {
        var child = new PostNode("c1", PostKinds.News, "block.gallery", 1,
            Json($$"""{ "photos": ["{{Other}}", "{{Photo}}"], "$assets": { "{{Photo}}": { "fileVersion": 3 } } }"""), Json("{}"), []);
        return PostDocument.NewRoot(PostKinds.News, 1, hasHeadline: true, "Title") with { Children = [child] };
    }

    private static (PostDocument Document, IReadOnlyList<WithdrawnNode> Removed) Replace(int? version) =>
        WithdrawnAssets.Replace(Document(), Photo, version, new Dictionary<string, IReadOnlyCollection<string>>(),
            _ => WithdrawnAssets.Placeholder("rights", At, null, Photo, null, 675));

    [Fact]
    public void ThePlaceholderCarriesNoAddressAndNoSizeUnlessBothSidesAreKnown()
    {
        var value = WithdrawnAssets.Placeholder("rights", At, null, Photo, null, 675);

        value.EnumerateObject().Select(p => p.Name).ShouldBe(["withdrawn", "mediaId", "itemId"]);
        value.GetProperty("withdrawn").GetProperty("at").GetString().ShouldBe("2026-12-05T10:30:00Z");
        WithdrawnAssets.ItemOf(value).ShouldBe(Photo);
    }

    [Fact]
    public void AnItemOfAListInAChildNodeIsReplacedAndPutBack()
    {
        var (replaced, removed) = Replace(version: 3);

        var photos = replaced.Children![0].Content.GetProperty("photos");
        photos[0].GetString().ShouldBe(Other.ToString());
        WithdrawnAssets.ItemOf(photos[1]).ShouldBe(Photo);
        replaced.Children![0].Content.TryGetProperty("$assets", out _).ShouldBeFalse();
        WithdrawnAssets.Uses(replaced, Photo).ShouldBe((false, true));
        var asset = RevisionDiffer.Asset(photos[1], null)!;
        asset.Withdrawn.ShouldBe("rights");

        var (restored, any) = WithdrawnAssets.PutBack(replaced, Photo, removed);

        any.ShouldBeTrue();
        JsonElement.DeepEquals(restored.Children![0].Content, Document().Children![0].Content).ShouldBeTrue();
    }

    [Fact]
    public void AnotherPinnedVersionIsLeftAlone()
    {
        var (replaced, removed) = Replace(version: 2);

        removed.ShouldBeEmpty();
        WithdrawnAssets.Uses(replaced, Photo).ShouldBe((true, false));
    }

    [Fact]
    public void TheDroppedCaptionsTranslationsGoAndComeBack()
    {
        var caption = new TranslatedText(Json("\"جسر\""), "hash");
        var translation = new PostTranslation("ar", new Dictionary<string, IReadOnlyDictionary<string, TranslatedText>>
        {
            ["c1"] = new Dictionary<string, TranslatedText> { ["caption"] = caption }
        }, At, "translator-1");
        var node = new WithdrawnNode("c1", ["photos"], Photo.ToString(),
            new Dictionary<string, JsonElement> { ["caption"] = Json("\"Bridge\"") }, null);

        var (without, removed) = WithdrawnAssets.DropTexts([translation], [node]);

        without.Single().Nodes.ShouldBeEmpty();
        WithdrawnAssets.RestoreTexts(without, removed).Single().Nodes["c1"]["caption"].ShouldBe(caption);
    }
}
