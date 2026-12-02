using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;

/// <summary>A kind's URL pattern: checked, rendered, and kept with the live version; news is dated by its first publication.</summary>
public class PostUrlPatterns
{
    private static readonly DateTimeOffset Now = TestClock.Start; // 2026-11-20 09:00 UTC

    [Theory]
    [InlineData("{urlPrefix}/{slug}")]
    [InlineData("{urlPrefix}/{year}/{month}/{day}/{publicId}")]
    [InlineData("/{urlPrefix}/{year}/{month}/{day}/{publicId}/")]
    [InlineData("{urlPrefix}/{year}-{month}/{slug}")]
    [InlineData("stories/{urlPrefix}/{publicId}")]
    [InlineData("archive/{year}/{publicId}")]
    public void AValidPatternIsAccepted(string pattern) => UrlPatterns.Problem(pattern).ShouldBeNull();

    [Theory]
    [InlineData("", "required")]
    [InlineData("{urlPrefix}/{title}", "'{title}' is not a URL pattern token")]
    [InlineData("{urlPrefix}/{year}/{hour}/{slug}", "'{hour}' is not a URL pattern token")]
    [InlineData("{urlPrefix}/{year}", "last segment")]
    [InlineData("{urlPrefix}/{slug}-{publicId}", "last segment")]
    [InlineData("{slug}", "at least one segment")]
    [InlineData("{urlPrefix}/{slug}/{publicId}", "may only be the last segment")]
    [InlineData("{urlPrefix}/{year}/{year}/{slug}", "more than once")]
    [InlineData("{urlPrefix}//{slug}", "empty segment")]
    [InlineData("{urlPrefix}/News/{slug}", "lowercase")]
    [InlineData("{urlPrefix}/{year/{slug}", "braces")]
    [InlineData("{urlPrefix}/-{year}/{slug}", "not a valid address")]
    public void AnInvalidPatternIsRefusedWithTheReason(string pattern, string reason) =>
        UrlPatterns.Problem(pattern).ShouldNotBeNull().ShouldContain(reason);

    [Fact]
    public void ADatedPathIsZeroPaddedFromTheUtcDay()
    {
        // 23:30 at UTC-3 is the next day in UTC.
        var at = new DateTimeOffset(2026, 3, 1, 23, 30, 0, TimeSpan.FromHours(-3));

        UrlPatterns.RenderPath(UrlPatterns.Dated, "news", UrlPatterns.DateOf(at), "a-slug", "k3x9")
            .ShouldBe("/news/2026/03/02/k3x9");
        UrlPatterns.RenderPath(UrlPatterns.Default, "ar/news", UrlPatterns.DateOf(at), "a-slug", "k3x9").ShouldBe("/ar/news/a-slug");
    }

    [Fact]
    public void NewsIsDatedByDefaultAndEveryOtherKindKeepsItsSlug()
    {
        UrlPatterns.DefaultFor(PostKinds.News).ShouldBe("{urlPrefix}/{year}/{month}/{day}/{publicId}");
        UrlPatterns.DefaultFor("News").ShouldBe(UrlPatterns.Dated); // the old enum name too
        UrlPatterns.DefaultFor(PostKinds.Article).ShouldBe("{urlPrefix}/{slug}");
        UrlPatterns.DefaultFor("post.live-blog").ShouldBe(UrlPatterns.Default);
        UrlPatterns.IsValid(UrlPatterns.Dated).ShouldBeTrue();
    }

    [Fact]
    public void ADatedPostHasOneAddressWithItsPublicIdUnderItsFirstPublishDay()
    {
        var post = WithSlugs(PostBuilder.Approved(Now));

        post.Publish(PostBuilder.Desk, Now, urlPrefix: "news", urlPattern: UrlPatterns.Dated);

        post.FirstPublishedAt.ShouldBe(Now);
        post.PublishedUrlPattern.ShouldBe(UrlPatterns.Dated);
        var address = post.Addresses.ShouldHaveSingleItem();
        address.Culture.ShouldBe(PostAddress.NoCulture);
        address.Prefix.ShouldBe("news/2026/11/20");
        address.Slug.ShouldBe(post.StablePublicId);
        post.CanonicalPath(["ar"]).ShouldBe($"/news/2026/11/20/{post.StablePublicId}");
    }

    [Fact]
    public void ARepublishedDatedPostKeepsItsAddressAndItsFirstPublishDate()
    {
        var post = PostBuilder.Approved(Now);
        post.Publish(PostBuilder.Desk, Now, urlPrefix: "news", urlPattern: UrlPatterns.Dated);
        var first = post.CanonicalPath();

        var later = Now.AddDays(40);
        post.EditByDesk(PostBuilder.Desk, "A newer title", "A body", later);
        post.Publish(PostBuilder.Desk, later, urlPrefix: "news", urlPattern: UrlPatterns.Dated);

        post.FirstPublishedAt.ShouldBe(Now);
        post.PublishedAt.ShouldBe(later);
        post.CanonicalPath().ShouldBe(first);
        post.Addresses.ShouldHaveSingleItem().IsLive.ShouldBeTrue();
    }

    [Fact]
    public void ATakenDownPostPublishedAgainKeepsItsFirstPublishDate()
    {
        var post = PostBuilder.Approved(Now);
        post.Publish(PostBuilder.Desk, Now, urlPrefix: "news", urlPattern: UrlPatterns.Dated);
        post.Unpublish(PostBuilder.Desk, PostRemovalReasons.Unpublished, null, Now.AddDays(1));
        post.PublishedUrlPattern.ShouldBeNull();

        post.Publish(PostBuilder.Desk, Now.AddDays(5), urlPrefix: "news", urlPattern: UrlPatterns.Dated);

        post.FirstPublishedAt.ShouldBe(Now);
        post.CanonicalPath().ShouldBe($"/news/2026/11/20/{post.StablePublicId}");
    }

    [Fact]
    public void APostPublishedUnderTheSlugPatternMovesToItsDatedAddressWhenNextPublished()
    {
        var post = WithSlugs(PostBuilder.Approved(Now));
        post.Publish(PostBuilder.Desk, Now, urlPrefix: "news"); // before patterns: the default
        post.PublishedUrlPattern.ShouldBe(UrlPatterns.Default);
        post.CanonicalPath(["en"]).ShouldBe("/news/final-day");

        var later = Now.AddDays(3);
        post.EditByDesk(PostBuilder.Desk, "A newer title", "A body", later);
        post.Publish(PostBuilder.Desk, later, urlPrefix: "news", urlPattern: UrlPatterns.Dated);

        post.CanonicalPath(["en"]).ShouldBe($"/news/2026/11/20/{post.StablePublicId}"); // the first publication's day
        post.Addresses.Where(a => !a.IsLive).Select(a => a.Path).ShouldBe(["/news/al-yawm", "/news/final-day"], ignoreOrder: true);
    }

    [Fact]
    public void AScheduledPostKeepsThePatternItWasScheduledWith()
    {
        var post = PostBuilder.Approved(Now);
        post.Schedule(PostBuilder.Desk, Now.AddHours(1), Now, urlPrefix: "news", urlPattern: UrlPatterns.Dated);
        post.ScheduledUrlPattern.ShouldBe(UrlPatterns.Dated);

        post.PublishIfDue("clock", Now.AddHours(1), urlPrefix: post.ScheduledUrlPrefix, urlPattern: post.ScheduledUrlPattern).ShouldBeTrue();

        post.CanonicalPath().ShouldBe($"/news/2026/11/20/{post.StablePublicId}");
    }

    [Fact]
    public void AnInvalidPatternIsRefusedWhenPublishing() =>
        Should.Throw<DomainException>(() => PostBuilder.Approved(Now).Publish(PostBuilder.Desk, Now, urlPrefix: "news", urlPattern: "{urlPrefix}/{x}"));

    [Fact]
    public void ThePlannedPathsAreWhatAPublicationNowWouldGive()
    {
        var post = WithSlugs(PostBuilder.Approved(Now));

        post.PlannedPaths("news", UrlPatterns.Dated, Now.AddDays(2))
            .ShouldBe(new Dictionary<string, string> { [PostAddress.NoCulture] = $"/news/2026/11/22/{post.StablePublicId}" });
        post.PlannedPaths("articles", UrlPatterns.Default, Now)
            .ShouldBe(new Dictionary<string, string> { ["ar"] = "/articles/al-yawm", ["en"] = "/articles/final-day" });
        post.PlannedPaths(null, UrlPatterns.Dated, Now).ShouldBeEmpty();

        post.Publish(PostBuilder.Desk, Now, urlPrefix: "news", urlPattern: UrlPatterns.Dated);
        post.PlannedPaths("news", UrlPatterns.Dated, Now.AddDays(9)).Values.ShouldHaveSingleItem().ShouldContain("/2026/11/20/");
    }

    [Fact]
    public void AnOldPostsFirstPublishDateComesFromItsHistory()
    {
        var post = PostBuilder.Approved(Now);
        post.Publish(PostBuilder.Desk, Now, urlPrefix: "news");
        post.FirstPublishedAt.ShouldBe(Now);

        // A post published before the date was kept: nothing to record once it is set.
        post.RecordFirstPublished().ShouldBeFalse();
    }

    [Fact]
    public void AKindsOwnPatternIsChecked()
    {
        var row = PostKindUrl.Create("News", "/{urlPrefix}/{year}/{publicId}/", "admin", Now);

        row.Kind.ShouldBe(PostKinds.News);
        row.Pattern.ShouldBe("{urlPrefix}/{year}/{publicId}");
        Should.Throw<DomainException>(() => row.Set("{urlPrefix}", "admin", Now));
    }

    private static Post WithSlugs(Post post)
    {
        post.Edit(PostEditor.Desk, PostBuilder.Desk, Now, TimeSpan.Zero,
            new PostChange(Slugs: new Dictionary<string, string> { ["en"] = "final-day", ["ar"] = "al-yawm" }));
        return post;
    }
}
