using soft.square.net.WebApi.Modules.Content.Core.Common;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Core.Common;

/// <summary>The keyword links the text editor makes: kept when the text is cleaned, and found in it.</summary>
public class KeywordIdsTests
{
    [Fact]
    public void A_keyword_link_survives_the_cleaning_of_a_saved_text()
    {
        const string html = "<p>من <a href=\"/tags/12\">ميناء الإسكندرية</a> اليوم</p>";

        Assert.Contains("<a href=\"/tags/12\">ميناء الإسكندرية</a>", RichTextHtml.Clean(html));
    }

    [Fact]
    public void Each_linked_concept_is_named_once_in_order() =>
        Assert.Equal(["34", "12"], RichTextHtml.KeywordIds("<p><a href=\"/tags/34\">a</a> <a href=\"/tags/12\">b</a> <a href=\"/tags/34\">c</a></p>"));

    [Theory]
    [InlineData(null)]
    [InlineData("plain /tags/12 words")]
    [InlineData("<a href=\"/tags/metro\">typed by hand</a>")]
    [InlineData("<a href=\"/en/tags/12\">typed by hand</a>")]
    [InlineData("<a href=\"https://example.com/tags/12\">elsewhere</a>")]
    public void Other_texts_name_none(string? html) => Assert.Empty(RichTextHtml.KeywordIds(html));
}
