using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Assign;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

/// <summary>
/// What a post says its caller may do (<see cref="PostDetail.Actions"/>), and which shift it shows as holding its review
/// (<see cref="PostDetail.AcceptedShiftId"/>) as the review moves.
/// </summary>
public class PostActionsAndShifts
{
    private readonly PostFixture _fixture = new(PostBuilder.Manager);
    private CancellationToken Ct => TestContext.Current.CancellationToken;
    private DateTimeOffset Now => _fixture.Clock.Now;

    private async Task<PostActions> ActionsAsync(Post post, string user, bool workflowOwns, params string[] permissions)
    {
        _fixture.Options.Value.Newsroom.WorkflowOwnsAssignment = workflowOwns;
        _fixture.SignIn(user);
        foreach (var permission in permissions) _fixture.Allow(permission);
        WithId(post, 7);
        _fixture.Stored(post);
        var detail = await _fixture.Details.GetAsync(7, Ct);
        detail.IsSuccess.ShouldBeTrue(string.Join(" ", detail.Errors));
        return detail.Value.Actions;
    }

    private static Post OfTheWorkflow(Post post)
    {
        post.FollowWorkflowProject(Guid.NewGuid(), ended: false);
        return post;
    }

    [Fact]
    public async Task OnAWorkflowsPostTheDeskIsOfferedTheReturnOnly()
    {
        var actions = await ActionsAsync(OfTheWorkflow(PostBuilder.Submitted(Now)), "moderator", workflowOwns: true,
            ContentPermissions.Accept, ContentPermissions.Assign, ContentPermissions.Return);

        actions.ShouldBe(new PostActions(Accept: false, Assign: false, Return: true, SaveCategories: false, EditValues: false));
    }

    [Fact]
    public async Task TheReviewerOfAWorkflowsPostIsOfferedTheReturnAndTheirEdits()
    {
        var actions = await ActionsAsync(OfTheWorkflow(PostBuilder.InReview(Now)), PostBuilder.Reviewer, workflowOwns: true,
            ContentPermissions.Review);

        actions.ShouldBe(new PostActions(Accept: false, Assign: false, Return: true, SaveCategories: true, EditValues: true));
    }

    [Fact]
    public async Task TheManualDeskIsOfferedWhatTheStateAllows()
    {
        var actions = await ActionsAsync(PostBuilder.Submitted(Now), PostBuilder.Manager, workflowOwns: false,
            ContentPermissions.Accept, ContentPermissions.Assign, ContentPermissions.Return);

        actions.ShouldBe(new PostActions(Accept: true, Assign: true, Return: true, SaveCategories: false, EditValues: false));
    }

    /// <summary>The state decides too: a post in review is neither accepted nor assigned, a published one not returned.</summary>
    [Fact]
    public async Task APostInReviewIsNotOfferedForAssignment()
    {
        var actions = await ActionsAsync(PostBuilder.InReview(Now), PostBuilder.Manager, workflowOwns: false,
            ContentPermissions.Accept, ContentPermissions.Assign);

        actions.Accept.ShouldBeFalse();
        actions.Assign.ShouldBeFalse();
    }

    [Fact]
    public async Task APublishedPostIsEditedByTheDeskOnly()
    {
        var post = PostBuilder.Approved(Now);
        post.Publish(PostBuilder.Desk, Now);

        var reviewer = await ActionsAsync(post, PostBuilder.Reviewer, workflowOwns: false, ContentPermissions.Review);
        reviewer.ShouldBe(new PostActions(false, false, false, false, false));

        var desk = await ActionsAsync(post, PostBuilder.Desk, workflowOwns: false, ContentPermissions.Publish, ContentPermissions.Return);
        desk.ShouldBe(new PostActions(false, false, false, SaveCategories: true, EditValues: true));
    }

    /// <summary>Seeing someone's draft does not let anyone but its owner edit it.</summary>
    [Fact]
    public async Task AnotherUsersDraftIsNotEditable()
    {
        var actions = await ActionsAsync(PostBuilder.Draft(Now), "admin", workflowOwns: false,
            ContentPermissions.Review, ContentPermissions.Publish, ContentPermissions.Manage);

        actions.EditValues.ShouldBeFalse();
        actions.SaveCategories.ShouldBeFalse();
    }

    [Fact]
    public async Task TheOwnerEditsADraftAndASubmissionOnlyWithinTheWindow()
    {
        var post = PostBuilder.Submitted(Now);
        var actions = await ActionsAsync(post, PostBuilder.Owner, workflowOwns: false);
        actions.EditValues.ShouldBeTrue();
        actions.SaveCategories.ShouldBeTrue();

        _fixture.Clock.Advance(_fixture.Options.Value.OwnerEditWindow);
        var later = (await _fixture.Details.GetAsync(7, Ct)).Value.Actions;
        later.EditValues.ShouldBeFalse();
        later.SaveCategories.ShouldBeFalse();
    }

    /// <summary>The workflow files a post whatever its state, but is no editor of it.</summary>
    [Fact]
    public async Task TheWorkflowSavesCategoriesButIsNotOfferedTheValues()
    {
        var actions = await ActionsAsync(OfTheWorkflow(PostBuilder.InReview(Now)), "workflow", workflowOwns: true,
            ContentPermissions.UnitAssign);

        actions.ShouldBe(new PostActions(Accept: false, Assign: false, Return: true, SaveCategories: true, EditValues: false));
    }

    private AccessGrant Grant(string source, DateTimeOffset from, DateTimeOffset? to = null,
        string permission = ContentPermissions.Review, string scope = "category:politics") =>
        new(Guid.NewGuid(), "tenant", "reviewer-2", permission, scope, from, to, source, from, null);

    /// <summary>The workflow assigns a queued post to <c>reviewer-2</c>, who holds these grants.</summary>
    private async Task<string?> ShiftAfterAssigningAsync(Post post, params AccessGrant[] grants)
    {
        _fixture.Options.Value.Newsroom.WorkflowOwnsAssignment = true;
        _fixture.SignIn("workflow");
        _fixture.Allow(ContentPermissions.UnitAssign);
        _fixture.Access.UserHasPermissionAsync("reviewer-2", ContentPermissions.Review, Arg.Any<IReadOnlyCollection<string>>(),
            Arg.Any<CancellationToken>()).Returns(true);
        _fixture.Grants.ListAsync("reviewer-2", null, Arg.Any<CancellationToken>()).Returns(grants);
        WithId(post, 7);
        _fixture.Stored(post);

        var result = await new AssignPostHandler(_fixture.Changes, _fixture.PostAccess,
                new AssignmentRights(_fixture.PostAccess, _fixture.Options), _fixture.ReviewShifts)
            .Handle(new AssignPostCommand(7, post.Version, "reviewer-2"), Ct);

        result.IsSuccess.ShouldBeTrue(string.Join(" ", result.Errors));
        return result.Value.AcceptedShiftId;
    }

    [Fact]
    public async Task AfterAHandoverThePostShowsTheNewReviewersShift()
    {
        var post = PostBuilder.InReview(Now); // accepted into shift-1
        post.CheckReviewer("content:clock", holdsReviewRight: false, Now, TimeSpan.Zero).ShouldBe(ReviewerCheck.HandedOver);
        post.AcceptedShiftId.ShouldBeNull(); // shift-1 holds it no longer

        var shift = await ShiftAfterAssigningAsync(post,
            Grant("shift:1", Now.AddHours(-9), Now.AddHours(-1)), // ended
            Grant("shift:2", Now.AddHours(-1), Now.AddHours(7)),
            Grant("shift:3", Now.AddHours(1), Now.AddHours(9)), // not started
            Grant("shift:4", Now.AddMinutes(-1), permission: ContentPermissions.Accept),
            Grant("shift:5", Now.AddMinutes(-1), scope: "category:sports"));

        shift.ShouldBe("2");
    }

    [Theory]
    [InlineData("1", "1")] // the shift the post was accepted into gives the review: it holds it
    [InlineData("9", "2")] // it does not: the review's own shift, the one that started last
    public async Task AssigningShowsTheShiftThatGivesTheReview(string acceptedInto, string expected)
    {
        var post = PostBuilder.Submitted(Now);
        post.Accept(PostBuilder.Manager, acceptedInto, Now);

        var shift = await ShiftAfterAssigningAsync(post,
            Grant("shift:1", Now.AddHours(-3)), Grant("shift:2", Now.AddHours(-1)));

        shift.ShouldBe(expected);
    }

    /// <summary>A standing reviewer is on no shift: the queue's shift, if any, is all there is to show.</summary>
    [Fact]
    public async Task AStandingReviewerLeavesTheAcceptedShift()
    {
        var post = PostBuilder.Submitted(Now);
        post.Accept(PostBuilder.Manager, PostBuilder.Shift, Now);

        var shift = await ShiftAfterAssigningAsync(post, Grant(GrantSources.Standing, Now.AddDays(-1)));

        shift.ShouldBe(PostBuilder.Shift);
    }

    [Fact]
    public void AReturnedOrTransferredPostShowsNoShift()
    {
        var returned = PostBuilder.InReview(Now);
        returned.Return(PostBuilder.Desk, null, Now);
        returned.AcceptedShiftId.ShouldBeNull();

        var transferred = PostBuilder.InReview(Now);
        transferred.Transfer(PostBuilder.Manager, PostBuilder.Shift, Now);
        transferred.AcceptedShiftId.ShouldBeNull();
        transferred.TransferredFromShift.ShouldBe(PostBuilder.Shift);
    }
}
