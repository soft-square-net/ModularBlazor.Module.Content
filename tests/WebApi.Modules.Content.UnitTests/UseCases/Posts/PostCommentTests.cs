using Ardalis.Specification;
using soft.square.net.WebApi.Modules.Content.Core.CommentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Comments;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

/// <summary>Comments on a post's blocks: the thread rules, who sees them, and that a comment never touches the post.</summary>
public class PostCommentTests
{
    private readonly PostFixture _fixture = new(PostBuilder.Owner);
    private readonly IRepository<PostComment> _store = Substitute.For<IRepository<PostComment>>();
    private readonly List<PostComment> _kept = [];
    private CancellationToken Ct => TestContext.Current.CancellationToken;
    private DateTimeOffset Now => _fixture.Clock.Now;

    public PostCommentTests()
    {
        _store.AddAsync(Arg.Any<PostComment>(), Arg.Any<CancellationToken>()).Returns(call => { _kept.Add(call.Arg<PostComment>()); return call.Arg<PostComment>(); });
        _store.FirstOrDefaultAsync(Arg.Any<ISpecification<PostComment>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(_kept.FirstOrDefault(c => c.Id == _lastAsked)));
    }

    private Guid _lastAsked;

    private Post Draft(string title = "A title")
    {
        var post = WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), title, "A body", Now), 7);
        _fixture.Stored(post);
        return post;
    }

    private PostCommentRules Rules() => new(_fixture.Reader, _fixture.DetailsOf(null));
    private AddPostCommentHandler Add() => new(Rules(), _store, _fixture.PostAccess);

    [Fact]
    public void AThreadStartsOnABlockAndRepliesFollowIt()
    {
        var first = PostComment.Start(7, "$root", "alice", "  Check the date  ", Now);
        var reply = PostComment.Reply(first, "bob", "Fixed", Now.AddMinutes(1));

        first.Text.ShouldBe("Check the date");
        first.IsThreadStart.ShouldBeTrue();
        reply.ParentId.ShouldBe(first.Id);
        reply.NodeId.ShouldBe("$root");
        reply.PostId.ShouldBe(7);
    }

    [Fact]
    public void ACommentNeedsATextOfAtMost2000Characters()
    {
        Should.Throw<DomainException>(() => PostComment.Start(7, "$root", "alice", "   ", Now));
        Should.Throw<DomainException>(() => PostComment.Start(7, "$root", "alice", new string('x', 2001), Now));
        PostComment.Start(7, "$root", "alice", new string('x', 2000), Now).Text.Length.ShouldBe(2000);
    }

    [Fact]
    public void AThreadIsResolvedAndReopenedThroughItsFirstCommentOnly()
    {
        var first = PostComment.Start(7, "$root", "alice", "Check", Now);
        var reply = PostComment.Reply(first, "bob", "Done", Now);

        first.Resolve("bob", Now.AddMinutes(5));
        first.IsResolved.ShouldBeTrue();
        first.ResolvedBy.ShouldBe("bob");
        Should.Throw<DomainException>(() => PostComment.Reply(first, "alice", "One more", Now)); // reopen first
        Should.Throw<DomainException>(() => reply.Resolve("bob", Now));
        Should.Throw<DomainException>(() => reply.Reopen());

        first.Reopen();
        first.IsResolved.ShouldBeFalse();
        first.ResolvedBy.ShouldBeNull();
        PostComment.Reply(first, "alice", "One more", Now).ParentId.ShouldBe(first.Id);
    }

    [Fact]
    public async Task ACommentOnTheRootIsKept_AndTheVersionOfThePostDoesNotChange()
    {
        var post = Draft();
        var version = post.Version;

        var result = await Add().Handle(new AddPostCommentCommand(7, "$root", "Check the headline", null), Ct);

        result.IsSuccess.ShouldBeTrue();
        _kept.ShouldHaveSingleItem().Text.ShouldBe("Check the headline");
        result.Value.Author.ShouldBe(PostBuilder.Owner);
        post.Version.ShouldBe(version);
    }

    [Fact]
    public async Task ABlockThePostDoesNotHaveIsRefused()
    {
        Draft();

        var result = await Add().Handle(new AddPostCommentCommand(7, "no-such-block", "Hello", null), Ct);

        result.IsSuccess.ShouldBeFalse();
        _kept.ShouldBeEmpty();
    }

    [Fact]
    public async Task SomeoneWhoDoesNotSeeThePostCannotCommentOrRead()
    {
        Draft();
        _fixture.SignIn("stranger");

        var added = await Add().Handle(new AddPostCommentCommand(7, "$root", "Hello", null), Ct);
        var listed = await new ListPostCommentsHandler(Rules(), Substitute.For<IReadRepository<PostComment>>()).Handle(new ListPostCommentsQuery(7), Ct);

        added.Status.ShouldBe(Ardalis.Result.ResultStatus.NotFound);
        listed.Status.ShouldBe(Ardalis.Result.ResultStatus.NotFound);
        _kept.ShouldBeEmpty();
    }

    [Fact]
    public async Task AReplyMustPointAtAThreadOfThisPost()
    {
        Draft();
        var other = PostComment.Start(99, "$root", "alice", "Elsewhere", Now);
        _kept.Add(other);
        _lastAsked = other.Id;

        var result = await Add().Handle(new AddPostCommentCommand(7, "$root", "Reply", other.Id), Ct);

        result.Status.ShouldBe(Ardalis.Result.ResultStatus.NotFound);
    }

    [Fact]
    public async Task AnyoneWhoSeesThePostMayResolveAndReopen()
    {
        Draft();
        var first = PostComment.Start(7, "$root", "alice", "Check", Now);
        _kept.Add(first);
        _lastAsked = first.Id;
        var handler = new SetPostCommentResolvedHandler(Rules(), _store, _fixture.PostAccess);

        var resolved = await handler.Handle(new SetPostCommentResolvedCommand(7, first.Id, true), Ct);
        resolved.Value.ResolvedAt.ShouldNotBeNull();
        var reopened = await handler.Handle(new SetPostCommentResolvedCommand(7, first.Id, false), Ct);

        reopened.Value.ResolvedAt.ShouldBeNull();
    }
}
