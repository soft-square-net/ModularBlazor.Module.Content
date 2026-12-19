using soft.square.net.WebApi.Modules.Content.Core.Common;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;

/// <summary>A post's review as a work item: assigned to the reviewer, closed under them when the post leaves review.</summary>
public class PostReviewWorkItem
{
    private static readonly DateTimeOffset Now = TestClock.Start;

    private static IReadOnlyList<PostReviewChanged> Reviews(Post post) =>
        ((IHasDomainEvents)post).TakeDomainEvents().OfType<PostReviewChanged>().ToList();

    private static Post Accepted()
    {
        var post = WithId(PostBuilder.Submitted(Now), 7);
        post.Accept(PostBuilder.Manager, PostBuilder.Shift, Now);
        Reviews(post);
        return post;
    }

    [Fact]
    public void AssigningAReviewerAssignsTheReview()
    {
        var post = Accepted();

        post.Assign(PostBuilder.Manager, PostBuilder.Reviewer, Now);

        var review = Reviews(post).ShouldHaveSingleItem();
        review.Assigned.ShouldBeTrue();
        review.PostId.ShouldBe(7);
        review.Title.ShouldBe("A title");
        review.State.ShouldBe(PostState.InReview);
        review.PreviousState.ShouldBe(PostState.Accepted);
        review.AssigneeId.ShouldBe(PostBuilder.Reviewer);
        review.PreviousAssigneeId.ShouldBeNull();
    }

    [Fact]
    public void TheWorkflowGivingItToAnotherReviewerMovesTheReview()
    {
        var post = Accepted();
        post.Assign(PostBuilder.Manager, PostBuilder.Reviewer, Now);
        Reviews(post);

        post.Assign("workflow", "reviewer-2", Now, byRun: true);

        var review = Reviews(post).ShouldHaveSingleItem();
        review.Assigned.ShouldBeTrue();
        review.AssigneeId.ShouldBe("reviewer-2");
        review.PreviousAssigneeId.ShouldBe(PostBuilder.Reviewer);
    }

    [Fact]
    public void TheSameReviewerAgainChangesNothing()
    {
        var post = Accepted();
        post.Assign(PostBuilder.Manager, PostBuilder.Reviewer, Now);
        Reviews(post);

        post.Assign("workflow", PostBuilder.Reviewer, Now, byRun: true);

        Reviews(post).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("approve", PostState.Approved)]
    [InlineData("return", PostState.Returned)]
    [InlineData("transfer", PostState.Accepted)]
    public void LeavingReviewClosesItUnderTheReviewer(string how, PostState after)
    {
        var post = Accepted();
        post.Assign(PostBuilder.Manager, PostBuilder.Reviewer, Now);
        Reviews(post);

        switch (how)
        {
            case "approve": post.Approve(PostBuilder.Reviewer, Now); break;
            case "return": post.Return(PostBuilder.Reviewer, "Needs a source", Now); break;
            default: post.Transfer("system", PostBuilder.Shift, Now); break;
        }

        var review = Reviews(post).ShouldHaveSingleItem();
        review.Assigned.ShouldBeFalse();
        review.State.ShouldBe(after);
        review.PreviousState.ShouldBe(PostState.InReview);
        review.AssigneeId.ShouldBe(PostBuilder.Reviewer);
    }

    [Fact]
    public void ChangesOutsideReviewRaiseNothing()
    {
        var post = WithId(PostBuilder.Draft(Now), 7);
        post.Submit(PostBuilder.Owner, Now);
        post.Accept(PostBuilder.Manager, PostBuilder.Shift, Now);

        Reviews(post).ShouldBeEmpty();
    }

    [Fact]
    public void AnUnsavedPostRaisesNothing()
    {
        var post = PostBuilder.InReview(Now);

        Reviews(post).ShouldBeEmpty();
    }
}
