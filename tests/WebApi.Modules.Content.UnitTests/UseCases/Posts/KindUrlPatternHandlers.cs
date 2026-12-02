using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Clock;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Publish;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

/// <summary>Each kind's URL pattern: listed with an example, set by a tenant-wide content manager, used when publishing.</summary>
public class KindUrlPatternHandlers
{
    private readonly PostFixture _fixture = new(PostBuilder.Owner);
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<Result<IReadOnlyList<PostKindInfo>>> ListAsync() =>
        new ListPostKindsHandler(_fixture.Kinds, _fixture.PostAccess).Handle(new ListPostKindsQuery(), Ct).AsTask();

    private Task<Result<PostKindUrlPatternDto>> SetAsync(string kind, string? pattern) =>
        new SetPostKindUrlPatternHandler(_fixture.Store, _fixture.PostAccess, _fixture.Kinds)
            .Handle(new SetPostKindUrlPatternCommand(kind, pattern), Ct).AsTask();

    private void AllowManage() =>
        _fixture.Access.ScopesAsync(ContentPermissions.Manage, Arg.Any<CancellationToken>()).Returns([AccessScope.Tenant]);

    private Post Approved(string kind)
    {
        var now = _fixture.Clock.Now;
        var post = WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "A title", "", now, kind), 7);
        post.Submit(PostBuilder.Owner, now);
        post.Accept(PostBuilder.Manager, PostBuilder.Shift, now);
        post.Assign(PostBuilder.Manager, PostBuilder.Reviewer, now);
        post.Approve(PostBuilder.Reviewer, now);
        _fixture.Stored(post);
        _fixture.SignIn(PostBuilder.Desk);
        _fixture.Allow(ContentPermissions.Publish);
        return post;
    }

    private Task<Result<PostDetail>> PublishAsync(Post post) =>
        new PublishPostHandler(_fixture.Changes, _fixture.PostAccess, _fixture.Desk, _fixture.Kinds, _fixture.Validation, _fixture.Workflow, _fixture.Gate)
            .Handle(new PublishPostCommand(post.Id, post.Version), Ct).AsTask();

    [Fact]
    public async Task TheKindsComeWithTheirDefaultPatternsAndAnExample()
    {
        var kinds = (await ListAsync()).Value;

        var news = kinds.Single(k => k.Key == PostKinds.News);
        news.UrlPattern.ShouldBe(UrlPatterns.Dated);
        news.UrlPatternIsDefault.ShouldBeTrue();
        news.UrlExample.ShouldBe($"/news/2026/11/20/{PostKindRules.ExamplePublicId}");
        var article = kinds.Single(k => k.Key == PostKinds.Article);
        article.UrlPattern.ShouldBe(UrlPatterns.Default);
        article.UrlExample.ShouldBe($"/articles/{PostKindRules.ExampleSlug}");
    }

    [Fact]
    public async Task AManagerSetsAKindsPatternAndPublishingUsesIt()
    {
        AllowManage();

        var set = await SetAsync(PostKinds.Article, "/{urlPrefix}/{year}/{slug}/");

        set.IsSuccess.ShouldBeTrue(string.Join(" ", set.ValidationErrors.Select(e => e.ErrorMessage)));
        set.Value.UrlPattern.ShouldBe("{urlPrefix}/{year}/{slug}");
        set.Value.UrlPatternIsDefault.ShouldBeFalse();
        _fixture.Store.KindUrls.ShouldHaveSingleItem().Kind.ShouldBe(PostKinds.Article);
        (await ListAsync()).Value.Single(k => k.Key == PostKinds.Article).UrlExample.ShouldBe("/articles/2026/my-post");

        var post = Approved(PostKinds.Article);
        var published = await PublishAsync(post);

        published.IsSuccess.ShouldBeTrue(string.Join(" ", published.Errors));
        published.Value.CanonicalPath.ShouldBe($"/articles/2026/{post.StablePublicId}"); // no slug: the public id
        published.Value.UrlPattern.ShouldBe("{urlPrefix}/{year}/{slug}");
    }

    [Fact]
    public async Task ABlankPatternRestoresTheKindsDefault()
    {
        AllowManage();
        (await SetAsync(PostKinds.News, "{urlPrefix}/{slug}")).IsSuccess.ShouldBeTrue();

        var reset = await SetAsync(PostKinds.News, "  ");

        reset.Value.UrlPattern.ShouldBe(UrlPatterns.Dated);
        reset.Value.UrlPatternIsDefault.ShouldBeTrue();
        _fixture.Store.KindUrls.ShouldBeEmpty();
    }

    [Fact]
    public async Task AnInvalidPatternIsRefusedWithItsReason()
    {
        AllowManage();

        var result = await SetAsync(PostKinds.News, "{urlPrefix}/{hour}/{publicId}");

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.ValidationErrors.ShouldHaveSingleItem().ErrorMessage.ShouldContain("'{hour}' is not a URL pattern token");
        _fixture.Store.KindUrls.ShouldBeEmpty();
    }

    [Fact]
    public async Task OnlyATenantWideContentManagerSetsAPattern()
    {
        var result = await SetAsync(PostKinds.News, UrlPatterns.Default);

        result.Status.ShouldBe(ResultStatus.Forbidden);
        _fixture.Store.KindUrls.ShouldBeEmpty();
    }

    /// <summary>The row the <c>ExistingNewsKeepSlugs</c> migration writes for a tenant that already published news.</summary>
    private void KeptSlugs() =>
        _fixture.Store.KindUrls.Add(PostKindUrl.Create(PostKinds.News, UrlPatterns.Default, "content:existing-news", _fixture.Clock.Now));

    [Fact]
    public async Task ATenantThatAlreadyHadNewsKeepsSlugAddressesUntilAnAdminOptsIn()
    {
        KeptSlugs();

        var news = (await ListAsync()).Value.Single(k => k.Key == PostKinds.News);
        news.UrlPattern.ShouldBe(UrlPatterns.Default);
        news.UrlPatternIsDefault.ShouldBeFalse(); // so "Use the default" (dated) is offered
        news.UrlExample.ShouldBe($"/news/{PostKindRules.ExampleSlug}");
        var post = Approved(PostKinds.News);
        (await _fixture.Details.GetAsync(post.Id, Ct)).Value.PlannedPaths!.Values.ShouldBe([$"/news/{post.StablePublicId}"]);

        AllowManage();
        var optedIn = await SetAsync(PostKinds.News, null); // the kinds page's "Use the default"

        optedIn.Value.UrlPattern.ShouldBe(UrlPatterns.Dated);
        optedIn.Value.UrlPatternIsDefault.ShouldBeTrue();
        _fixture.Store.KindUrls.ShouldBeEmpty();
        var published = await PublishAsync(post);
        published.Value.CanonicalPath.ShouldBe($"/news/2026/11/20/{post.StablePublicId}");
    }

    [Fact]
    public async Task ANewTenantsNewsIsDated()
    {
        var post = Approved(PostKinds.News);

        var published = await PublishAsync(post);

        published.IsSuccess.ShouldBeTrue(string.Join(" ", published.Errors));
        published.Value.CanonicalPath.ShouldBe($"/news/2026/11/20/{post.StablePublicId}");
        published.Value.UrlPattern.ShouldBe(UrlPatterns.Dated);
    }

    [Fact]
    public async Task ANewsPostScheduledBeforePatternsWereKeptGoesOutUnderTheTenantsPattern()
    {
        KeptSlugs();
        var post = Approved(PostKinds.News);
        post.Schedule(PostBuilder.Desk, _fixture.Clock.Now.AddMinutes(5), _fixture.Clock.Now, urlPrefix: "news");
        typeof(Post).GetProperty(nameof(Post.ScheduledUrlPattern))!.SetValue(post, null); // as scheduled before patterns were kept

        _fixture.Access.UserId.Returns((string?)null); // the clock acts for no user
        _fixture.Clock.Advance(TimeSpan.FromMinutes(10));
        (await new DuePublishing(_fixture.Reader, _fixture.Posts, _fixture.PostAccess, _fixture.PostContents, _fixture.Workflow, _fixture.Store)
            .PublishAsync(post.Id, Ct)).ShouldBeTrue();

        post.PublishedUrlPattern.ShouldBe(UrlPatterns.Default);
        post.CanonicalPath().ShouldBe($"/news/{post.StablePublicId}");
    }

    [Fact]
    public async Task APostShowsTheAddressItWouldGetBeforeItIsPublished()
    {
        var post = Approved(PostKinds.News);

        var detail = (await _fixture.Details.GetAsync(post.Id, Ct)).Value;

        detail.UrlPattern.ShouldBe(UrlPatterns.Dated);
        detail.CanonicalPath.ShouldBeNull();
        detail.PlannedPaths.ShouldBe(new Dictionary<string, string>
        {
            [PostAddress.NoCulture] = $"/news/2026/11/20/{post.StablePublicId}"
        });
    }
}
