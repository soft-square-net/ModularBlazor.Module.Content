using soft.square.net.Module.Content;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Client;

/// <summary>The kinds page's live example and the post page's planned address agree with the server's rule.</summary>
public class ContentUrlPatternPreviewTests
{
    private static readonly DateTimeOffset Day = new(2026, 12, 2, 23, 30, 0, TimeSpan.FromHours(-2)); // 2026-12-03 in UTC

    [Theory]
    [InlineData(UrlPatterns.Dated)]
    [InlineData(UrlPatterns.Default)]
    [InlineData("{urlPrefix}/{year}-{month}/{slug}")]
    public void TheExampleIsWhatTheServerMakes(string pattern) =>
        UrlPatternPreview.Example(pattern, "news", Day, "my-post", "k3x9")
            .ShouldBe(UrlPatterns.RenderPath(pattern, "news", UrlPatterns.DateOf(Day), "my-post", "k3x9"));

    [Fact]
    public void AnUnknownTokenShowsAsTyped() =>
        UrlPatternPreview.Example("/{urlPrefix}/{hour}/{slug}/", "news", Day).ShouldBe("/news/{hour}/my-post");

    [Fact]
    public void ThePlannedAddressIsTheLanguagesElseTheOneOfEveryLanguage()
    {
        var perLanguage = new Dictionary<string, string> { ["ar"] = "/news/al-yawm", ["en"] = "/news/today" };
        UrlPatternPreview.PlannedPath(perLanguage, "", "en-GB", "en").ShouldBe("/news/today");
        UrlPatternPreview.PlannedPath(perLanguage, "fr").ShouldBe("/news/al-yawm");
        UrlPatternPreview.PlannedPath(new Dictionary<string, string> { ["und"] = "/news/2026/12/02/k3x9" }, "ar").ShouldBe("/news/2026/12/02/k3x9");
        UrlPatternPreview.PlannedPath(null, "ar").ShouldBeNull();
        UrlPatternPreview.UsesSlug("{urlPrefix}/{slug}").ShouldBeTrue();
        UrlPatternPreview.UsesSlug(UrlPatterns.Dated).ShouldBeFalse();
    }
}
