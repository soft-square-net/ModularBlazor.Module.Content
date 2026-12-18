using Ardalis.Specification;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.AutoAssign;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.HandOverShiftWork;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

/// <summary>
/// The automation the workflow calls: the choice of the editor an accepted work goes to (<see cref="AutoAssignPostHandler.Pick"/>),
/// and the handover of a shift's unfinished reviews at its end.
/// </summary>
public class AutoAssignAndHandoverTests
{
    private readonly PostFixture _fixture = new(PostBuilder.Manager);
    private CancellationToken Ct => TestContext.Current.CancellationToken;
    private DateTimeOffset Now => _fixture.Clock.Now;

    public AutoAssignAndHandoverTests()
    {
        _fixture.Allow(ContentPermissions.Transfer);
        _fixture.Access.ScopesAsync(ContentPermissions.Transfer, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<string>>([AccessScope.Tenant]));
    }

    /// <summary>An accepted post with the given id, into <c>shift-1</c>, in the politics category.</summary>
    private Post Accepted(int id = 7)
    {
        var post = PostBuilder.Submitted(Now);
        post.Accept(PostBuilder.Manager, PostBuilder.Shift, Now);
        WithId(post, id);
        return post;
    }

    private AccessGrant Grant(string user, string source = "shift:1", DateTimeOffset? from = null, DateTimeOffset? to = null,
        string permission = ContentPermissions.Review, string scope = "category:politics") =>
        new(Guid.NewGuid(), "tenant", user, permission, scope, from ?? Now.AddHours(-1), to ?? Now.AddHours(7), source, Now, null);

    [Fact]
    public void TheEditorIsPickedByThePostIdFromTheSortedCandidates()
    {
        var grants = new[] { Grant("bob"), Grant("alice") };

        AutoAssignPostHandler.Pick(Accepted(7), grants, Now).ShouldBe("bob");   // 7 % 2 = 1 -> second of [alice, bob]
        AutoAssignPostHandler.Pick(Accepted(8), grants, Now).ShouldBe("alice"); // 8 % 2 = 0 -> first
    }

    [Fact]
    public void TheOwnerAndTheGrantsThatDoNotCountAreLeftOut()
    {
        var grants = new[]
        {
            Grant(PostBuilder.Owner),                                    // the owner of the post
            Grant("ended", to: Now.AddHours(-1)),                        // the shift has ended
            Grant("later", from: Now.AddHours(1)),                       // not started yet
            Grant("standing", source: "standing"),                       // not a shift grant
            Grant("accept-only", permission: ContentPermissions.Accept), // not the review right
            Grant("sports", scope: "category:sports"),                   // another category
            Grant("carol"),                                              // the only eligible one
        };

        AutoAssignPostHandler.Pick(Accepted(), grants, Now).ShouldBe("carol");
    }

    [Fact]
    public void WithNoEligibleEditorThereIsNoPick()
    {
        AutoAssignPostHandler.Pick(Accepted(), [Grant(PostBuilder.Owner)], Now).ShouldBeNull();
    }

    [Fact]
    public async Task HandingOverMovesTheShiftsUnfinishedReviewsBackToTheQueue()
    {
        var post = PostBuilder.InReview(Now); // accepted into shift-1, reviewed by reviewer-1
        WithId(post, 7);
        _fixture.Stored(post);
        _fixture.Posts.ListAsync(Arg.Any<ISpecification<Post>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<ISpecification<Post>>().Evaluate(_fixture.Store.Posts).ToList());

        var handler = new HandOverShiftWorkHandler(_fixture.Posts, _fixture.PostAccess);
        var moved = await handler.Handle(new HandOverShiftWorkCommand(PostBuilder.Shift), Ct);

        moved.IsSuccess.ShouldBeTrue(string.Join(" ", moved.Errors));
        moved.Value.ShouldBe(1);
        post.State.ShouldBe(PostState.Accepted);
        post.AssigneeId.ShouldBeNull();
        post.TransferredFromShift.ShouldBe(PostBuilder.Shift);
    }

    [Fact]
    public async Task HandingOverNeedsTenantWideTransferRight()
    {
        _fixture.Access.ScopesAsync(ContentPermissions.Transfer, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<string>>(["category:politics"]));
        var post = PostBuilder.InReview(Now);
        WithId(post, 7);
        _fixture.Stored(post);
        _fixture.Posts.ListAsync(Arg.Any<ISpecification<Post>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<ISpecification<Post>>().Evaluate(_fixture.Store.Posts).ToList());

        var handler = new HandOverShiftWorkHandler(_fixture.Posts, _fixture.PostAccess);
        var moved = await handler.Handle(new HandOverShiftWorkCommand(PostBuilder.Shift), Ct);

        moved.IsSuccess.ShouldBeFalse();
        post.State.ShouldBe(PostState.InReview);
    }
}
