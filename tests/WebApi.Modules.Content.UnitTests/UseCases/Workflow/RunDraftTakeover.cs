using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Workflow;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Workflow;

/// <summary>
/// A run takes no post from an owner who may still edit it unless the owner hands it in: neither in one step nor by
/// marking it processed first and assigning it after.
/// </summary>
public class RunDraftTakeover
{
    private const string Next = "reviewer-2";
    private const string Chief = "chief";
    private readonly RunFixture _run = new();

    public RunDraftTakeover() => _run.Grant(Next, ContentPermissions.Review);

    private async Task<ResultStatus> Status(Post post, WorkflowCommand command) => (await _run.SendAsync(post, command)).Status;

    private WorkflowCommand Assign(Post post) =>
        _run.Command(post, WorkflowCommandTypes.Assign) with { AssigneeId = Next };

    private WorkflowCommand Processed(Post post, string? decider = null) =>
        _run.Command(post, WorkflowCommandTypes.MarkProcessed, decider);

    [Theory]
    [InlineData(PostState.Draft)]
    [InlineData(PostState.Returned)]
    [InlineData(PostState.Submitted)]
    public async Task WithoutAPersonNeitherStepTakesThePostFromAnOwnerWhoMayStillEditIt(PostState state)
    {
        var post = In(state);

        // The two-step route: with no required content open, mark it processed and then give it a reviewer.
        (await Status(post, Processed(post))).ShouldBe(ResultStatus.Conflict);
        post.State.ShouldBe(state);
        if (state == PostState.Submitted)
            (await Status(post, Assign(post))).ShouldBe(ResultStatus.Conflict);

        post.State.ShouldBe(state);
        post.AssigneeId.ShouldBeNull();
        post.OwnerMayEdit(_run.Now, _run.Posts.Options.Value.OwnerEditWindow).ShouldBeTrue();
        _run.Posts.Store.Commands.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(PostState.Draft)]
    [InlineData(PostState.Returned)]
    [InlineData(PostState.Submitted)]
    public async Task SomeoneElsesDecisionDoesNotHandThePostIn(PostState state)
    {
        var post = In(state);
        _run.Grant(Chief, [.. ContentPermissions.All.Select(p => p.Name)]);
        var before = _run.Posts.Store.Commands.Count;

        (await Status(post, Processed(post, Chief))).ShouldBe(ResultStatus.Forbidden);

        post.State.ShouldBe(state);
        _run.Posts.Store.Commands.Count.ShouldBe(before);
    }

    [Theory]
    [InlineData(PostState.Draft)]
    [InlineData(PostState.Returned)]
    [InlineData(PostState.Submitted)]
    public async Task TheOwnerHandsItInAndThenTheWorkflowMayAssignIt(PostState state)
    {
        var post = In(state);

        await _run.DoAsync(post, Processed(post, PostBuilder.Owner));
        post.State.ShouldBe(PostState.Processed);
        post.History[^1].Actor.ShouldBe(PostBuilder.Owner);
        await _run.DoAsync(post, Assign(post));

        post.State.ShouldBe(PostState.InReview);
        post.AssigneeId.ShouldBe(Next);
    }

    [Fact]
    public async Task OnceTheEditWindowHasClosedASubmittedPostIsProcessedWithoutAPerson()
    {
        var post = In(PostState.Submitted);
        _run.Posts.Clock.Advance(_run.Posts.Options.Value.OwnerEditWindow);

        await _run.DoAsync(post, Processed(post));

        post.State.ShouldBe(PostState.Processed);
    }

    [Fact]
    public async Task ADecisionOnItIsStillOnlyTheOwnersAfterTheWindow()
    {
        var post = In(PostState.Submitted);
        _run.Posts.Clock.Advance(_run.Posts.Options.Value.OwnerEditWindow);

        (await Status(post, Processed(post, Chief))).ShouldBe(ResultStatus.Forbidden);
    }

    private Post In(PostState state)
    {
        var post = _run.Bound();
        if (state == PostState.Draft) return post;
        post.Submit(PostBuilder.Owner, _run.Now, byRun: true);
        if (state == PostState.Returned)
        {
            post.Assign(PostBuilder.Manager, PostBuilder.Reviewer, _run.Now, null, byRun: true);
            post.Return(PostBuilder.Reviewer, "Again.", _run.Now);
        }

        post.State.ShouldBe(state);
        return post;
    }
}
