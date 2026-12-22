using soft.square.net.Module.Content;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Client;

/// <summary>Where another module's page may ask to be sent back to from a post: only a path of this app.</summary>
public class ReturnTargetTests
{
    [Theory]
    [InlineData("tournaments/8/results", "tournaments/8/results")]
    [InlineData("/tournaments/8/results?x=1", "/tournaments/8/results?x=1")]
    [InlineData("tournaments/8/results#top", "tournaments/8/results#top")]
    public void A_path_of_the_app_is_followed(string given, string expected) => ReturnTarget.Safe(given).ShouldBe(expected);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("https://evil.example/x")]
    [InlineData("//evil.example/x")]
    [InlineData("\\evil.example")]
    [InlineData("javascript:alert(1)")]
    [InlineData("/javascript:alert(1)")]
    [InlineData("data:text/html,x")]
    [InlineData("a b")]
    [InlineData("a\nb")]
    public void Anything_else_is_not(string? given) => ReturnTarget.Safe(given).ShouldBeNull();

    [Fact]
    public void A_path_that_is_too_long_is_not_followed() => ReturnTarget.Safe(new string('a', ReturnTarget.MaxLength + 1)).ShouldBeNull();

    [Theory]
    [InlineData("tournaments/8/results", "x-1_A", "tournaments/8/results?report=x-1_A")]
    [InlineData("tournaments/8/results?m=2", "x", "tournaments/8/results?m=2&report=x")]
    [InlineData("tournaments/8/results?m=2#top", "x y", "tournaments/8/results?m=2&report=x%20y#top")]
    public void The_post_id_is_added_to_the_query(string path, string id, string expected) => ReturnTarget.WithReport(path, id).ShouldBe(expected);

    [Fact]
    public void An_unsafe_path_or_an_empty_id_gives_no_link()
    {
        ReturnTarget.WithReport("https://evil.example", "x").ShouldBeNull();
        ReturnTarget.WithReport("tournaments/8", " ").ShouldBeNull();
    }
}
