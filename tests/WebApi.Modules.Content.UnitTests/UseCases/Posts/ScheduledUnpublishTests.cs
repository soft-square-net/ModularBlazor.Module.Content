using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Clock;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Publish;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Schedule;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.UnpublishAt;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

/// <summary>Taking a live post down at a set time (an offer that ends): the setting, its rules, and the clock.</summary>
public class ScheduledUnpublishTests
{
    private readonly PostFixture _fixture = new(PostBuilder.Owner);
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private Post Approved()
    {
        var now = _fixture.Clock.Now;
        var post = WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "A title", "", now, PostKinds.News), 7);
        post.Submit(PostBuilder.Owner, now);
        post.Accept(PostBuilder.Manager, PostBuilder.Shift, now);
        post.Assign(PostBuilder.Manager, PostBuilder.Reviewer, now);
        post.Approve(PostBuilder.Reviewer, now);
        _fixture.Stored(post);
        _fixture.SignIn(PostBuilder.Desk);
        _fixture.Allow(ContentPermissions.Publish);
        return post;
    }

    private async Task<Post> LiveAsync()
    {
        var post = Approved();
        (await new PublishPostHandler(_fixture.Changes, _fixture.PostAccess, _fixture.Desk, _fixture.Kinds, _fixture.Validation, _fixture.Workflow,
            _fixture.Gate).Handle(new PublishPostCommand(post.Id, post.Version), Ct)).IsSuccess.ShouldBeTrue();
        return post;
    }

    private Task<Result<PostDetail>> SetAsync(Post post, DateTimeOffset? at) =>
        new SetUnpublishAtHandler(_fixture.Changes, _fixture.PostAccess).Handle(new SetUnpublishAtCommand(post.Id, post.Version, at), Ct).AsTask();

    private DuePublishing Clock => new(_fixture.Reader, _fixture.Posts, _fixture.PostAccess, _fixture.PostContents, _fixture.Workflow, _fixture.Store);

    [Fact]
    public async Task ALivePostGetsATimeAndKeepsItsVersion()
    {
        var post = await LiveAsync();
        var version = post.Version;
        var at = _fixture.Clock.Now.AddDays(2);

        var result = await SetAsync(post, at);

        result.IsSuccess.ShouldBeTrue(string.Join(" ", result.Errors));
        result.Value.UnpublishAt.ShouldBe(at);
        post.Version.ShouldBe(version); // a note on the post, not a change of it
        post.History.ShouldContain(e => e.Action == Post.UnpublishAtSetAction);
    }

    [Fact]
    public async Task ATimeInThePastOrForAPostThatIsNotOnlineIsRefused()
    {
        var live = await LiveAsync();
        await Should.ThrowAsync<DomainException>(() => SetAsync(live, _fixture.Clock.Now.AddMinutes(-1)));
        live.UnpublishAt.ShouldBeNull();

        var approved = Approved();
        await Should.ThrowAsync<DomainException>(() => SetAsync(approved, _fixture.Clock.Now.AddDays(1)));
    }

    [Fact]
    public async Task ASetTimeCanBeClearedAgain()
    {
        var post = await LiveAsync();
        (await SetAsync(post, _fixture.Clock.Now.AddDays(1))).IsSuccess.ShouldBeTrue();

        (await SetAsync(post, null)).IsSuccess.ShouldBeTrue();

        post.UnpublishAt.ShouldBeNull();
        post.History.ShouldContain(e => e.Action == Post.UnpublishAtClearedAction);
    }

    [Fact]
    public async Task ThePublishRightIsNeededToSetIt()
    {
        var post = await LiveAsync();
        _fixture.SignIn(PostBuilder.Owner);
        _fixture.Access.HasPermissionAsync(ContentPermissions.Publish, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns(false);

        (await SetAsync(post, _fixture.Clock.Now.AddDays(1))).Status.ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public async Task ThePostComesDownWhenItsTimeComesAndNotBefore()
    {
        var post = await LiveAsync();
        (await SetAsync(post, _fixture.Clock.Now.AddHours(2))).IsSuccess.ShouldBeTrue();
        _fixture.Access.UserId.Returns((string?)null); // the clock acts for no user

        _fixture.Clock.Advance(TimeSpan.FromHours(1));
        (await Clock.UnpublishAsync(post.Id, Ct)).ShouldBeFalse();
        post.PublishedAt.ShouldNotBeNull();

        _fixture.Clock.Advance(TimeSpan.FromHours(2));
        (await Clock.UnpublishAsync(post.Id, Ct)).ShouldBeTrue();

        post.PublishedAt.ShouldBeNull();
        post.UnpublishAt.ShouldBeNull();
        post.History.ShouldContain(e => e.Action == "unpublished" && e.Actor == ReviewHandover.ClockActor);
        (await Clock.UnpublishAsync(post.Id, Ct)).ShouldBeFalse(); // nothing left to do
    }

    [Fact]
    public async Task AScheduledPostsTimeMustComeAfterItIsPublishedAndGoesWithTheSchedule()
    {
        var post = Approved();
        var publishAt = _fixture.Clock.Now.AddHours(1);
        (await new SchedulePostHandler(_fixture.Changes, _fixture.PostAccess, _fixture.Desk, _fixture.Kinds, _fixture.Validation, _fixture.Workflow,
            _fixture.Gate).Handle(new SchedulePostCommand(post.Id, post.Version, publishAt), Ct)).IsSuccess.ShouldBeTrue();

        await Should.ThrowAsync<DomainException>(() => SetAsync(post, publishAt.AddMinutes(-5)));
        (await SetAsync(post, publishAt.AddDays(1))).IsSuccess.ShouldBeTrue();
        post.UnpublishAt.ShouldNotBeNull();

        post.Unschedule(PostBuilder.Desk, _fixture.Clock.Now);

        post.UnpublishAt.ShouldBeNull();
    }
}
