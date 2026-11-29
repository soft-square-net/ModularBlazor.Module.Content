using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Workflow;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Workflow;

/// <summary>
/// A run's <c>assign</c> of a post's reviewer is no looser than assigning and handing over by hand: replacing or removing a
/// reviewer needs the decider's transfer right too, and without a person's decision the run takes nothing from anyone.
/// </summary>
public class RunReviewerAssignment
{
    private const string Chief = "chief";
    private const string Next = "reviewer-2";
    private readonly RunFixture _run = new();
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public RunReviewerAssignment()
    {
        _run.Grant(PostBuilder.Reviewer, ContentPermissions.Review);
        _run.Grant(Next, ContentPermissions.Review);
    }

    private WorkflowCommand Assign(Post post, string? assignee, string? decider = null) =>
        _run.Command(post, WorkflowCommandTypes.Assign, decider) with { AssigneeId = assignee };

    private async Task<ResultStatus> Status(Post post, WorkflowCommand command) => (await _run.SendAsync(post, command)).Status;

    private Post Submitted()
    {
        var post = _run.Bound();
        post.Submit(PostBuilder.Owner, _run.Now);
        return post;
    }

    private Post InReview()
    {
        var post = Submitted();
        post.Assign(PostBuilder.Manager, PostBuilder.Reviewer, _run.Now);
        return post;
    }

    [Theory]
    [InlineData(Next)]
    [InlineData(PostBuilder.Reviewer)]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task WithoutADecisionNobodysReviewIsReplacedOrRemoved(string? assignee)
    {
        var post = InReview();
        var version = post.Version;

        var result = await _run.SendAsync(post, Assign(post, assignee));

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Errors.ShouldContain(e => e.Contains("reviewer of a post in review"));
        post.State.ShouldBe(PostState.InReview);
        post.AssigneeId.ShouldBe(PostBuilder.Reviewer);
        post.Version.ShouldBe(version);
    }

    [Theory]
    [InlineData(Next, ContentPermissions.Assign)]
    [InlineData(Next, ContentPermissions.Transfer)]
    [InlineData(null, ContentPermissions.Assign)]
    [InlineData(null, ContentPermissions.Transfer)]
    public async Task ReplacingOrRemovingAReviewerTakesMoreThanOneOfTheTwoRights(string? assignee, string only)
    {
        var post = InReview();
        _run.Grant(Chief, only);

        (await Status(post, Assign(post, assignee, Chief))).ShouldBe(ResultStatus.Forbidden);

        post.AssigneeId.ShouldBe(PostBuilder.Reviewer);
        post.State.ShouldBe(PostState.InReview);
    }

    [Theory]
    [InlineData(Next, PostState.InReview)]
    [InlineData(null, PostState.Accepted)]
    public async Task WithBothRightsThePersonReplacesOrRemovesTheReviewer(string? assignee, PostState state)
    {
        var post = InReview();
        _run.Grant(Chief, ContentPermissions.Assign, ContentPermissions.Transfer);

        await _run.DoAsync(post, Assign(post, assignee, Chief));

        post.State.ShouldBe(state);
        post.AssigneeId.ShouldBe(assignee);
    }

    [Fact]
    public async Task NobodyAssignsADraft()
    {
        var post = _run.Bound();
        _run.Grant(Chief, ContentPermissions.Assign, ContentPermissions.Transfer);

        (await Status(post, Assign(post, Next))).ShouldBe(ResultStatus.Conflict);
        (await Should.ThrowAsync<DomainException>(() => _run.SendAsync(post, Assign(post, Next, Chief))))
            .Message.ShouldBe("Cannot assign a Post that is Draft.");

        post.State.ShouldBe(PostState.Draft);
        post.OwnerMayEdit(_run.Now, TimeSpan.FromHours(24)).ShouldBeTrue();
    }

    [Fact]
    public async Task WithoutADecisionAPostIsNotTakenFromAnOwnerWhoMayStillEditIt()
    {
        var post = Submitted();

        var result = await _run.SendAsync(post, Assign(post, Next));

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Errors.ShouldContain(e => e.Contains("from its owner"));
        post.State.ShouldBe(PostState.Submitted);
    }

    [Fact]
    public async Task OnceTheOwnersEditWindowHasClosedNoDecisionIsNeeded()
    {
        var post = Submitted();
        _run.Posts.Clock.Advance(_run.Posts.Options.Value.OwnerEditWindow);

        await _run.DoAsync(post, Assign(post, Next));

        post.AssigneeId.ShouldBe(Next);
    }

    [Fact]
    public async Task APersonWithTheAssignRightAssignsASubmittedPost()
    {
        var post = Submitted();
        (await Status(post, Assign(post, Next, Chief))).ShouldBe(ResultStatus.Forbidden);
        _run.Grant(Chief, ContentPermissions.Assign);

        await _run.DoAsync(post, Assign(post, Next, Chief));

        post.State.ShouldBe(PostState.InReview);
    }

    [Theory]
    [InlineData(PostState.Accepted)]
    [InlineData(PostState.Processed)]
    public async Task APostNobodyHoldsIsAssignedWithoutADecision(PostState from)
    {
        var post = from == PostState.Accepted ? Submitted() : _run.Bound();
        if (from == PostState.Accepted) post.Accept(PostBuilder.Manager, null, _run.Now);
        else post.MarkProcessed(RunFixture.Engine, _run.Now);

        await _run.DoAsync(post, Assign(post, Next));

        post.State.ShouldBe(PostState.InReview);
        post.AssigneeId.ShouldBe(Next);
    }

    [Theory]
    [InlineData(PostState.Submitted)]
    [InlineData(PostState.Accepted)]
    public async Task ThereIsNoReviewerToRemoveOutsideReview(PostState from)
    {
        var post = Submitted();
        if (from == PostState.Accepted) post.Accept(PostBuilder.Manager, null, _run.Now);
        _run.Grant(Chief, ContentPermissions.Assign, ContentPermissions.Transfer);

        await Should.ThrowAsync<DomainException>(() => _run.SendAsync(post, Assign(post, null, Chief)));

        post.State.ShouldBe(from);
    }
}
