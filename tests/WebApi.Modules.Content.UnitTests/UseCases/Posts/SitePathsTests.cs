using System.Text.Json;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

/// <summary>
/// SEO phase 3 (9a): every language of a post in its own subfolder, <c>/{language}/{address}</c>; what language a post is
/// written in; how a requested address is split into its language and the rest.
/// </summary>
public class SitePathsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);

    private static Post Live(string? inLanguage, string pattern, params (string Culture, string Slug)[] slugs)
    {
        var values = new Dictionary<string, object> { ["headline"] = "Cairo" };
        if (inLanguage is not null) values["inLanguage"] = inLanguage;
        var root = new PostDocument(PostKinds.News, 1, JsonSerializer.SerializeToElement(values), JsonSerializer.SerializeToElement(new { }), []);
        var post = WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "Cairo", "", Now, PostKinds.News, root), 3);
        if (slugs.Length > 0)
            post.Edit(PostEditor.Owner, PostBuilder.Owner, Now, TimeSpan.Zero, new PostChange(Slugs: slugs.ToDictionary(s => s.Culture, s => s.Slug)));
        post.Submit(PostBuilder.Owner, Now);
        post.Accept(PostBuilder.Manager, PostBuilder.Shift, Now);
        post.Assign(PostBuilder.Manager, PostBuilder.Reviewer, Now);
        post.Approve(PostBuilder.Reviewer, Now);
        post.Publish(PostBuilder.Desk, Now, urlPrefix: "news", urlPattern: pattern);
        return post;
    }

    private static void Translate(Post post, string language) =>
        post.Translate(PostBuilder.Desk, language, new Dictionary<string, IReadOnlyDictionary<string, TranslatedText>>
        {
            ["$root"] = new Dictionary<string, TranslatedText> { ["headline"] = new(JsonSerializer.SerializeToElement("Le Caire"), "x") }
        }, Now);

    [Fact]
    public void Each_language_has_its_own_slugs_address_in_its_subfolder()
    {
        var post = Live("en", UrlPatterns.Default, ("en", "cairo"), ("ar", "القاهرة"));

        Assert.Equal("en", SitePaths.Original(post));
        Assert.Equal(["en", "ar"], SitePaths.Languages(post, "en"));
        Assert.Equal("/en/news/cairo", SitePaths.Path(post, "en", "en"));
        Assert.Equal("/ar/news/القاهرة", SitePaths.Path(post, "ar", "en"));
        // A language without a slug of its own takes the post's own.
        Assert.Equal("/fr/news/cairo", SitePaths.Path(post, "fr", "en"));
    }

    [Fact]
    public void Dated_news_has_one_address_for_every_language_each_in_its_subfolder()
    {
        var post = Live("ar", UrlPatterns.Dated, ("ar", "القاهرة"));
        Translate(post, "en-GB");

        var paths = SitePaths.Paths(post, SitePaths.Original(post));

        Assert.Equal([("ar", $"/ar/news/2026/12/02/{post.PublicId}"), ("en-GB", $"/en-gb/news/2026/12/02/{post.PublicId}")], paths);
    }

    [Fact]
    public void The_original_language_is_the_roots_then_a_slug_not_translated_then_english()
    {
        Assert.Equal("ar-EG", SitePaths.Original(Live("ar-EG", UrlPatterns.Default, ("en", "cairo"))));
        Assert.Equal("ar", SitePaths.Original(Live(null, UrlPatterns.Default, ("en", "cairo"), ("ar", "القاهرة"))));
        Assert.Equal("ar", SitePaths.Original(Live(null, UrlPatterns.Dated, ("ar", "القاهرة"))));
        Assert.Equal("en", SitePaths.Original(Live("not a tag", UrlPatterns.Default)));
    }

    [Fact]
    public void A_post_not_live_has_no_paths()
    {
        var post = WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "Draft", "", Now), 4);

        Assert.Empty(SitePaths.Languages(post, "en"));
        Assert.Null(SitePaths.Path(post, "en", "en"));
    }

    [Theory]
    [InlineData("ar-EG", "ar")]
    [InlineData("AR", "ar")]
    [InlineData("en-GB", "en-GB")]
    [InlineData("en-GB-oxendict", "en-GB")]
    [InlineData("fr", null)]
    [InlineData(null, null)]
    public void A_reader_gets_the_language_asked_or_its_parent(string? asked, string? expected) =>
        Assert.Equal(expected, SitePaths.Match(asked, ["ar", "en-GB"]));

    [Theory]
    [InlineData("en/news", "en", "news")]
    [InlineData("ar-EG/news/2026/12/02", "ar-EG", "news/2026/12/02")]
    [InlineData("news", null, "news")]                  // an address made before subfolders
    [InlineData("news/local", "news", "local")]         // looks like a language: the resolver tries both readings
    [InlineData("en/", null, "en/")]
    [InlineData("1x/news", null, "1x/news")]
    public void A_requested_prefix_is_split_into_its_language_and_the_rest(string prefix, string? language, string rest) =>
        Assert.Equal((language, rest), SitePaths.Split(prefix));
}
