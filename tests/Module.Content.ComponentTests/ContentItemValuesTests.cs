using soft.square.net.Module.Content.Pages;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>The content item page's Values list shows rich text as a reader sees it, never its tags.</summary>
public sealed class ContentItemValuesTests
{
    [Theory]
    [InlineData("<h2>Harbor</h2><p><strong>Ships</strong> &amp; ferries</p>", "Harbor Ships & ferries")]
    [InlineData("<p>One<br>two</p><ul><li>a</li><li>b</li></ul>", "One two a b")]
    [InlineData("Plain text, 3 < 4", "Plain text, 3 < 4")]
    public void RichTextShowsAsPlainText(string value, string expected) =>
        ContentItemPage.PlainText(value).ShouldBe(expected);
}
