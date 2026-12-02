using soft.square.net.Module.Content;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Client;

/// <summary>
/// The post page as the host of Module.Seo's panel (its docs/panel.md, "Hosting without a reference"): the keys it sets
/// in the page context, the panel's "go to" and "saved", and where a "go to" lands.
/// </summary>
public class ContentSeoPanelHostTests
{
    /// <summary>The shell's page context: its values, and every set and clear in order.</summary>
    private sealed class PageContext
    {
        public Dictionary<string, string> Values { get; } = [];
        public List<string> Log { get; } = [];
        public Action? Changed { get; set; }

        public SeoPanelHost Host() => new(Get, Set, Clear);

        public string? Get(string key) => Values.GetValueOrDefault(key);

        public void Set(string key, string value)
        {
            Values[key] = value;
            Log.Add($"set {key}={value}");
            Changed?.Invoke();
        }

        public void Clear(string key)
        {
            Values.Remove(key);
            Log.Add($"clear {key}");
            Changed?.Invoke();
        }
    }

    [Fact]
    public void ThePageTellsThePanelThePostItsVersionLanguageAndUnsavedChanges()
    {
        var context = new PageContext();
        var host = context.Host();

        host.Show(12, 3, "ar", dirty: true);

        context.Values.ShouldBe(new Dictionary<string, string>
        {
            ["content.post"] = "12", ["content.post.version"] = "3", ["content.post.culture"] = "ar", ["content.post.dirty"] = "true"
        });
    }

    [Fact]
    public void OnlyWhatChangedIsSetAgainAndWhatWentAwayIsCleared()
    {
        var context = new PageContext();
        var host = context.Host();
        host.Show(12, 3, "ar", dirty: true);
        context.Log.Clear();

        host.Show(12, 3, "ar", dirty: true);
        context.Log.ShouldBeEmpty();

        // Saved: a new version, nothing unsaved; the preview back to the language as written.
        host.Show(12, 4, " ", dirty: false);
        context.Log.ShouldBe(["set content.post.version=4", "clear content.post.culture", "clear content.post.dirty"]);
        context.Values.Keys.ShouldBe(["content.post", "content.post.version"], ignoreOrder: true);
    }

    [Fact]
    public void LeavingThePageClearsItsKeysOnly()
    {
        var context = new PageContext();
        context.Values["contentdesigner.culture"] = "en";
        var host = context.Host();
        host.Show(12, 3, null, dirty: true);

        host.Leave();

        context.Values.Keys.ShouldBe(["contentdesigner.culture"]);
    }

    [Fact]
    public void AGoToForThisPostIsTakenAndClearedAnotherPostsIsLeft()
    {
        var context = new PageContext();
        var host = context.Host();
        context.Values["seo.goto"] = """{"postId":99,"property":"headline","n":1}""";

        host.TakeGoTo(12).ShouldBeNull();
        context.Values.ShouldContainKey("seo.goto");

        context.Values["seo.goto"] = """{"postId":12,"content":"c-1a2b","property":"alt","n":2}""";
        host.TakeGoTo(12).ShouldBe(new SeoGoTo("c-1a2b", "alt", 2));
        context.Values.ShouldNotContainKey("seo.goto");
    }

    [Theory]
    [InlineData("""{"postId":"12","property":"slug","n":5}""", null, "slug", 5)]
    [InlineData("""{"postId":12,"property":"headline"}""", null, "headline", 0)]
    [InlineData("""{"postId":12,"content":"c-9","n":1}""", "c-9", null, 1)]
    public void GoToValuesAreRead(string json, string? content, string? property, int n) =>
        SeoPanelHost.ReadGoTo(json, 12).ShouldBe(new SeoGoTo(content, property, n));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("""{"property":"headline"}""")]
    [InlineData("""{"postId":12,"n":3}""")]
    [InlineData("""{"postId":true,"property":"headline"}""")]
    public void AnythingElseIsNoGoTo(string? json) => SeoPanelHost.ReadGoTo(json, 12).ShouldBeNull();

    [Fact]
    public void ThePanelsSaveIsHeardWhileItIsSetOnce()
    {
        var context = new PageContext();
        var host = context.Host();
        var heard = new List<bool>();
        context.Changed = () => heard.Add(host.TakeSaved());

        // The panel sets the new version and clears it at once; then saves again.
        context.Set("seo.saved", "7");
        context.Clear("seo.saved");
        context.Set("seo.saved", "8");
        context.Clear("seo.saved");
        context.Set("content.post.dirty", "true");

        heard.ShouldBe([true, false, true, false, false]);
    }

    [Theory]
    [InlineData(null, "headline", true, true, SeoPlace.Title)]
    [InlineData(null, "headline", false, true, SeoPlace.Values)]
    [InlineData(null, "body", true, true, SeoPlace.Body)]
    [InlineData(null, "body", true, false, SeoPlace.Values)]
    [InlineData(null, "imageAlt", true, true, SeoPlace.Values)]
    [InlineData(null, "slug", true, true, SeoPlace.Address)]
    [InlineData("c-1", "headline", true, true, SeoPlace.Content)]
    [InlineData("c-1", null, true, true, SeoPlace.Content)]
    public void AGoToLandsWhereThePageEditsTheValue(string? content, string? property, bool headlineIsTitle, bool plainBody, SeoPlace place) =>
        new SeoGoTo(content, property, 1).Place(headlineIsTitle, plainBody).ShouldBe(place);
}
