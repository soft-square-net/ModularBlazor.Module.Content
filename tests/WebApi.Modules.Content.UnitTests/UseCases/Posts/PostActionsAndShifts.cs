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

    /// <summary>Exactly these actions, and no other.</summary>
    private static PostActions Only(params string[] offered)
    {
        bool Has(string name) => offered.Contains(name);
        offered.ShouldBeSubsetOf(typeof(PostActions).GetProperties().Select(p => p.Name));
        return new PostActions(Accept: Has("Accept"), Assign: Has("Assign"), Return: Has("Return"),
            SaveCategories: Has("SaveCategories"), EditValues: Has("EditValues"), Submit: Has("Submit"), Approve: Has("Approve"),
            Publish: Has("Publish"), Schedule: Has("Schedule"), Unschedule: Has("Unschedule"), Translate: Has("Translate"), AddContent: Has("AddContent"),
            Unpublish: Has("Unpublish")) { ApproveInOne = Has("ApproveInOne"), ApproveAndPublish = Has("ApproveAndPublish") };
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

        actions.ShouldBe(Only("Return"));
    }

    [Fact]
    public async Task TheReviewerOfAWorkflowsPostIsOfferedTheReturnAndTheirEdits()
    {
        var actions = await ActionsAsync(OfTheWorkflow(PostBuilder.InReview(Now)), PostBuilder.Reviewer, workflowOwns: true,
            ContentPermissions.Review);

        actions.ShouldBe(Only("Return", "Approve", "ApproveInOne", "SaveCategories", "EditValues", "Translate"));
    }

    [Fact]
    public async Task TheManualDeskIsOfferedWhatTheStateAllows()
    {
        var actions = await ActionsAsync(PostBuilder.Submitted(Now), PostBuilder.Manager, workflowOwns: false,
            ContentPermissions.Accept, ContentPermissions.Assign, ContentPermissions.Return);

        actions.ShouldBe(Only("Accept", "Assign", "Return"));
    }

    private void HoldsReview(string user) => _fixture.Access.UserHasPermissionAsync(user, ContentPermissions.Review,
        Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns(true);

    /// <summary>One step to an approval, and to the site, only for who may take every step in between.</summary>
    [Theory]
    [InlineData(false, new[] { ContentPermissions.Assign }, true, false, false)] // may not accept
    [InlineData(false, new[] { ContentPermissions.Accept }, true, false, false)] // may not assign
    [InlineData(false, new[] { ContentPermissions.Accept, ContentPermissions.Assign }, false, false, false)] // no review
    [InlineData(false, new[] { ContentPermissions.Accept, ContentPermissions.Assign }, true, true, false)]
    [InlineData(false, new[] { ContentPermissions.Accept, ContentPermissions.Assign, ContentPermissions.Publish }, true, true, false)] // not of their own review
    [InlineData(false, new[] { ContentPermissions.Accept, ContentPermissions.Assign, ContentPermissions.Publish, ContentPermissions.Editor }, true, true, true)]
    [InlineData(true, new[] { ContentPermissions.Assign, ContentPermissions.Publish, ContentPermissions.Editor }, true, true, true)] // accepted already
    public async Task OneStepIsOfferedToWhoMayTakeThemAll(bool accepted, string[] permissions, bool review, bool approve, bool publish)
    {
        var post = PostBuilder.Submitted(Now);
        if (accepted) post.Accept(PostBuilder.Manager, PostBuilder.Shift, Now);
        if (review) HoldsReview("editor-1");

        var actions = await ActionsAsync(post, "editor-1", workflowOwns: false, permissions);

        actions.ApproveInOne.ShouldBe(approve);
        actions.ApproveAndPublish.ShouldBe(publish);
    }

    /// <summary>A post in someone else's review is not taken from them, whatever the caller may do.</summary>
    [Fact]
    public async Task APostInAnothersReviewIsNotOfferedInOneStep()
    {
        HoldsReview("editor-1");
        var actions = await ActionsAsync(PostBuilder.InReview(Now), "editor-1", workflowOwns: false,
            ContentPermissions.Accept, ContentPermissions.Assign, ContentPermissions.Publish, ContentPermissions.Editor);

        actions.ApproveInOne.ShouldBeFalse();
        actions.ApproveAndPublish.ShouldBeFalse();
    }

    /// <summary>A reviewer without the review now is named in the refusal, never shown as a user id.</summary>
    [Theory]
    [InlineData("Mona Reviewer", "'Mona Reviewer' does not hold")]
    [InlineData(null, "The person you chose does not hold")]
    public async Task ARefusedReviewerIsNamed(string? name, string expected)
    {
        var names = Substitute.For<IUserNames>();
        names.ResolveAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(name is null ? [] : [new UserDisplayName("reviewer-2", name)]);
        _fixture.Services.GetService(typeof(IUserNames)).Returns(names);

        var result = await new ReviewShifts(_fixture.Grants, _fixture.Clock, _fixture.Services).NotAReviewerAsync("reviewer-2", Ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.Single().ShouldStartWith(expected);
        result.Errors.Single().ShouldNotContain("reviewer-2");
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
        reviewer.ShouldBe(Only());

        var desk = await ActionsAsync(post, PostBuilder.Desk, workflowOwns: false, ContentPermissions.Publish, ContentPermissions.Return);
        desk.ShouldBe(Only("SaveCategories", "EditValues", "Translate", "Unpublish"));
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

        actions.ShouldBe(Only("Return", "SaveCategories"));
    }

    /// <summary>
    /// "New content" takes both of CreateContentHandler's checks: editing the post now, and the author right. The author
    /// right is all it takes beside the edit, on a post the workflow works on too: no assignee is named.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAuthorWhoMayEditThePostIsOfferedANewContent(bool workflowOwns)
    {
        var actions = await ActionsAsync(OfTheWorkflow(PostBuilder.Draft(Now)), PostBuilder.Owner, workflowOwns,
            ContentPermissions.Author);

        actions.AddContent.ShouldBeTrue();
    }

    [Theory]
    [InlineData(PostBuilder.Owner, ContentPermissions.Manage)] // edits their draft, may not write new contents
    [InlineData("another-author", ContentPermissions.Author, ContentPermissions.Manage)] // may write and see, not edit this draft
    public async Task ANewContentNeedsTheEditAndTheAuthorRight(string user, params string[] permissions)
    {
        var actions = await ActionsAsync(PostBuilder.Draft(Now), user, workflowOwns: false, permissions);

        actions.AddContent.ShouldBeFalse();
    }

    [Theory]
    [InlineData(PostBuilder.Owner, true)]
    [InlineData("someone-else", false)]
    public async Task OnlyTheOwnerIsOfferedTheSubmission(string user, bool expected)
    {
        var actions = await ActionsAsync(PostBuilder.Draft(Now), user, workflowOwns: false, ContentPermissions.Manage);

        actions.Submit.ShouldBe(expected);
    }

    [Theory]
    [InlineData(PostBuilder.Reviewer, true, true)]
    [InlineData(PostBuilder.Reviewer, false, false)] // their shift is over
    [InlineData("another-reviewer", true, false)] // not the assigned one
    public async Task OnlyTheAssignedReviewerOnShiftIsOfferedTheApproval(string user, bool holdsReview, bool expected)
    {
        var actions = await ActionsAsync(PostBuilder.InReview(Now), user, workflowOwns: false,
            holdsReview ? [ContentPermissions.Editor, ContentPermissions.Review] : [ContentPermissions.Editor]); // the editor right lets them see it

        actions.Approve.ShouldBe(expected);
    }

    /// <summary>
    /// The desk presses Publish now or Schedule on a post the newsroom workflow works on too: publishing is no assignment,
    /// so <c>content.publish</c> on the post is all it takes (for a post they neither wrote nor reviewed).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheDeskIsOfferedPublishingAndSchedulingOnAWorkflowsPostToo(bool workflowOwns)
    {
        var actions = await ActionsAsync(OfTheWorkflow(PostBuilder.Approved(Now)), PostBuilder.Desk, workflowOwns,
            ContentPermissions.Publish);

        actions.ShouldBe(Only("Publish", "Schedule", "SaveCategories", "EditValues", "Translate"));
    }

    [Fact]
    public async Task AScheduledPostIsAlsoOfferedTheUnscheduling()
    {
        var post = PostBuilder.Approved(Now);
        post.Schedule(PostBuilder.Desk, Now.AddHours(1), Now, urlPrefix: "news");

        var actions = await ActionsAsync(post, PostBuilder.Desk, workflowOwns: true, ContentPermissions.Publish);

        actions.Publish.ShouldBeTrue();
        actions.Schedule.ShouldBeTrue();
        actions.Unschedule.ShouldBeTrue();
    }

    /// <summary>Publishing what you reviewed needs the standing editor right; stopping its publication does not.</summary>
    [Fact]
    public async Task TheReviewerOnTheDeskNeedsTheEditorRightToPublishButNotToUnschedule()
    {
        var post = PostBuilder.Approved(Now);
        post.Schedule(PostBuilder.Desk, Now.AddHours(1), Now, urlPrefix: "news");

        var without = await ActionsAsync(post, PostBuilder.Reviewer, workflowOwns: false, ContentPermissions.Publish);
        without.Publish.ShouldBeFalse();
        without.Schedule.ShouldBeFalse();
        without.Unschedule.ShouldBeTrue();

        _fixture.Allow(ContentPermissions.Editor);
        var with = (await _fixture.Details.GetAsync(7, Ct)).Value.Actions;
        with.Publish.ShouldBeTrue();
        with.Schedule.ShouldBeTrue();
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
                new AssignmentRights(_fixture.PostAccess, _fixture.Options), _fixture.ReviewShifts, _fixture.Workflow)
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
