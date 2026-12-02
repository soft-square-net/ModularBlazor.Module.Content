using System.Text.Json;
using Ardalis.Specification;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Clock;
using soft.square.net.WebApi.Modules.Content.UseCases.Newsroom;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Publish;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.PublishDue;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Schedule;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Submit;
using soft.square.net.WebApi.Modules.Content.UseCases.Workflow;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Workflow;

/// <summary>
/// Once a run is over (its NewsRoom project killed or finished) its post follows the manual rules and rights again, the run
/// may only take things back, and a schedule a killed run left waits for a person.
/// </summary>
public class RunOverPosts
{
    private readonly RunFixture _run = new();
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task EndAsync(Post post, string state) =>
        new NewsRoomProjectEventsHandler(_run.Posts.Store, _run.Posts.Clock,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<NewsRoomProjectEventsHandler>.Instance)
            .HandleAsync(new IntegrationEnvelope(Guid.NewGuid(), NewsRoomProjectEventsHandler.StateChanged, "acme", "subject",
                _run.Now, "c", "test", JsonSerializer.SerializeToElement(
                    new NewsRoomProjectEvent(RunFixture.Project, post.Id, state), IntegrationEnvelope.JsonOptions)), Ct);

    private void SignInDesk()
    {
        _run.Posts.SignIn(PostBuilder.Desk);
        _run.Posts.Allow(ContentPermissions.Publish);
    }

    private async Task<Result<PostDetail>> Publish(Post post) =>
        await new PublishPostHandler(_run.Posts.Changes, _run.Posts.PostAccess, _run.Posts.Desk, _run.Posts.Kinds,
                _run.Posts.Validation, _run.Posts.Workflow, _run.Posts.Gate)
            .Handle(new PublishPostCommand(post.Id, post.Version), Ct);

    private async Task<Result<PostDetail>> Schedule(Post post, DateTimeOffset at) =>
        await new SchedulePostHandler(_run.Posts.Changes, _run.Posts.PostAccess, _run.Posts.Desk, _run.Posts.Kinds,
                _run.Posts.Validation, _run.Posts.Workflow, _run.Posts.Gate)
            .Handle(new SchedulePostCommand(post.Id, post.Version, at), Ct);

    private async Task<Result<PostDetail>> Submit(Post post) =>
        await new SubmitPostHandler(_run.Posts.Changes, _run.Posts.PostAccess, _run.Posts.Workflow)
            .Handle(new SubmitPostCommand(post.Id, post.Version), Ct);

    /// <summary>What the module's clock and then <c>publish-due</c> publish of this post, once its time has come.</summary>
    private async Task<(bool Clock, bool PublishDue)> PublishDueAsync(Post post)
    {
        var clock = await new DuePublishing(_run.Posts.Reader, _run.Posts.Posts, _run.Posts.PostAccess, _run.Posts.PostContents,
            _run.Posts.Workflow, _run.Posts.Store).PublishAsync(post.Id, Ct);
        _run.Posts.Posts.ListAsync(Arg.Any<ISpecification<Post>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<ISpecification<Post>>().Evaluate([post]).ToList());
        _run.Posts.Access.ScopesAsync(ContentPermissions.Publish, Arg.Any<CancellationToken>()).Returns([AccessScope.Tenant]);
        var due = await new PublishDuePostsHandler(_run.Posts.Posts, _run.Posts.PostAccess, _run.Posts.PostContents, _run.Posts.Kinds,
            _run.Posts.Workflow).Handle(new PublishDuePostsCommand(), Ct);
        due.IsSuccess.ShouldBeTrue();
        return (clock, due.Value.Contains(post.Id));
    }

    private async Task RunSchedulesAsync(Post post)
    {
        _run.Grant(PostBuilder.Desk, ContentPermissions.Publish);
        await _run.DoAsync(post, _run.Command(post, WorkflowCommandTypes.Schedule, PostBuilder.Desk) with { PublishAt = _run.Now.AddMinutes(5) });
    }

    [Fact]
    public async Task APublishedPostOfAFinishedRunIsCorrectedAndRepublishedByHand()
    {
        var post = _run.Bound();
        _run.Grant(PostBuilder.Desk, ContentPermissions.Publish);
        await _run.DoAsync(post, _run.Command(post, WorkflowCommandTypes.Publish, PostBuilder.Desk));
        SignInDesk();
        post.EditByDesk(PostBuilder.Desk, "A corrected title", "", _run.Now);

        // While the run is live, only the run publishes.
        (await Publish(post)).Status.ShouldBe(ResultStatus.Conflict);

        await EndAsync(post, "Published");
        var result = await Publish(post);

        result.IsSuccess.ShouldBeTrue(string.Join(" ", result.Errors));
        post.IsRunOver.ShouldBeTrue();
        post.State.ShouldBe(PostState.Published);
        post.PublishedTitle.ShouldBe("A corrected title");
        post.RunId.ShouldBe(RunFixture.Run);
    }

    [Theory]
    [InlineData("Killed")]
    [InlineData("Published")]
    public async Task ThePostOfARunThatIsOverIsMovedByHandAgain(string end)
    {
        var post = _run.Bound();
        _run.Posts.SignIn(PostBuilder.Owner);
        _run.Posts.Allow(ContentPermissions.Author);

        (await Submit(post)).Status.ShouldBe(ResultStatus.Conflict);
        await EndAsync(post, end);

        (await Submit(post)).IsSuccess.ShouldBeTrue();
        post.State.ShouldBe(PostState.Submitted);
    }

    [Theory]
    [InlineData("Killed")]
    [InlineData("Published")]
    public async Task AfterARunIsOverAPostGivesNobodyMoreThanOneWithoutARun(string end)
    {
        var post = _run.Bound();
        await EndAsync(post, end);
        var plain = new RunFixture();
        var other = plain.Draft();
        other.FollowWorkflowProject(RunFixture.Project, ended: true);

        foreach (var (user, permission) in new (string, string?)[]
                 {
                     (PostBuilder.Owner, ContentPermissions.Author), (PostBuilder.Desk, ContentPermissions.Publish),
                     (PostBuilder.Desk, ContentPermissions.Accept), ("stranger", null)
                 })
        {
            foreach (var fixture in new[] { _run, plain })
            {
                fixture.Posts.SignIn(user);
                if (permission is not null) fixture.Posts.Allow(permission);
            }
            var ofRun = await _run.Posts.Details.GetAsync(post.Id, Ct);
            var without = await plain.Posts.Details.GetAsync(other.Id, Ct);

            ofRun.Status.ShouldBe(without.Status, user);
            if (ofRun.IsSuccess) ofRun.Value.Actions.ShouldBe(without.Value.Actions, user);
        }
    }

    [Fact]
    public async Task PublishingByHandStillNeedsThePublishRight()
    {
        var post = _run.Bound();
        await EndAsync(post, "Killed");
        _run.Posts.SignIn(PostBuilder.Owner);
        _run.Posts.Allow(ContentPermissions.Author);

        (await Publish(post)).Status.ShouldBe(ResultStatus.Forbidden);
        post.PublishedAt.ShouldBeNull();
    }

    [Theory]
    [InlineData(WorkflowCommandTypes.Publish)]
    [InlineData(WorkflowCommandTypes.Schedule)]
    [InlineData(WorkflowCommandTypes.SetState)]
    [InlineData(WorkflowCommandTypes.MarkProcessed)]
    [InlineData(WorkflowCommandTypes.Assign)]
    [InlineData(WorkflowCommandTypes.FileInUnit)]
    public async Task AFinishedRunMayNotMoveItsPostAnyMore(string type)
    {
        var post = _run.Bound();
        await EndAsync(post, "Published");
        var decides = WorkflowCommandTypes.NeedDecision.Contains(type);
        var command = _run.Command(post, type, decides ? PostBuilder.Desk : null) with
        {
            State = type == WorkflowCommandTypes.SetState ? "approved" : null,
            PublishAt = type == WorkflowCommandTypes.Schedule ? _run.Now.AddMinutes(5) : null
        };

        var result = await _run.SendAsync(post, command);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Errors.ShouldContain(e => e.Contains("run is over"));
    }

    [Fact]
    public async Task AFinishedRunMayStillTakeThingsBack()
    {
        var post = _run.Bound();
        _run.Grant(PostBuilder.Desk, ContentPermissions.Publish);
        await _run.DoAsync(post, _run.Command(post, WorkflowCommandTypes.Publish, PostBuilder.Desk));
        await EndAsync(post, "Published");

        await _run.DoAsync(post, _run.Command(post, WorkflowCommandTypes.ReleaseLocks));
        await _run.DoAsync(post, _run.Command(post, WorkflowCommandTypes.Unpublish, PostBuilder.Desk));

        post.PublishedAt.ShouldBeNull();
    }

    [Fact]
    public async Task AScheduleAKilledRunLeftIsNotPublishedOnItsOwn()
    {
        var post = _run.Bound();
        await RunSchedulesAsync(post);
        await EndAsync(post, "Killed");
        _run.Posts.Clock.Advance(TimeSpan.FromMinutes(6));
        SignInDesk();

        (await PublishDueAsync(post)).ShouldBe((false, false));

        post.IsScheduleHeld.ShouldBeTrue();
        post.State.ShouldBe(PostState.Scheduled);
        post.PublishedAt.ShouldBeNull();
    }

    [Fact]
    public async Task APersonWhoSchedulesAgainEndsTheHold()
    {
        var post = _run.Bound();
        await RunSchedulesAsync(post);
        await EndAsync(post, "Killed");
        SignInDesk();

        (await Schedule(post, _run.Now.AddMinutes(10))).IsSuccess.ShouldBeTrue();
        post.IsScheduleHeld.ShouldBeFalse();
        _run.Posts.Clock.Advance(TimeSpan.FromMinutes(11));

        (await PublishDueAsync(post)).Clock.ShouldBeTrue();
        post.State.ShouldBe(PostState.Published);
    }

    [Fact]
    public async Task APersonMayPublishAHeldPost()
    {
        var post = _run.Bound();
        await RunSchedulesAsync(post);
        await EndAsync(post, "Killed");
        SignInDesk();

        (await Publish(post)).IsSuccess.ShouldBeTrue();

        post.State.ShouldBe(PostState.Published);
        post.IsScheduleHeld.ShouldBeFalse();
    }

    [Fact]
    public async Task AScheduleMadeByHandIsNotHeld()
    {
        var post = _run.Draft();
        post.BindRun(RunFixture.Engine, RunFixture.Run, RunFixture.Project, _run.Now); // the switch is off
        SignInDesk();
        post.Submit(PostBuilder.Owner, _run.Now);
        post.Assign("manager-1", "reviewer-1", _run.Now);
        post.Approve("reviewer-1", _run.Now);
        (await Schedule(post, _run.Now.AddMinutes(5))).IsSuccess.ShouldBeTrue();
        await EndAsync(post, "Killed");
        _run.Posts.Clock.Advance(TimeSpan.FromMinutes(6));

        (await PublishDueAsync(post)).Clock.ShouldBeTrue();
    }

    [Fact]
    public async Task TheScheduleOfARunThatFinishedStillFallsDue()
    {
        var post = _run.Bound();
        await RunSchedulesAsync(post);
        await EndAsync(post, "Published");
        _run.Posts.Clock.Advance(TimeSpan.FromMinutes(6));
        SignInDesk();

        (await PublishDueAsync(post)).Clock.ShouldBeTrue();
    }

    [Fact]
    public async Task ARunTakesBackTheScheduleItLeftWhenKilled()
    {
        var post = _run.Bound();
        await RunSchedulesAsync(post);
        await EndAsync(post, "Killed");

        await _run.DoAsync(post, _run.Command(post, WorkflowCommandTypes.Unschedule, PostBuilder.Desk));

        post.State.ShouldBe(PostState.Approved);
        post.ScheduledByRun.ShouldBeFalse();
    }
}
