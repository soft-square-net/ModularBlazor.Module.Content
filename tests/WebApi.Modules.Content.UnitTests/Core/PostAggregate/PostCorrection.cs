using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;

/// <summary>A correction asked for on a published post: who asks, how the desk answers, and what readers keep.</summary>
public class PostCorrection
{
    private static readonly DateTimeOffset Now = TestClock.Start;

    private static Post Published()
    {
        var post = WithId(PostBuilder.Approved(Now), 7);
        post.Publish(PostBuilder.Desk, Now);
        Events(post);
        return post;
    }

    private static Post Asked()
    {
        var post = Published();
        post.AskCorrection(PostBuilder.Owner, " The date is wrong ", Now.AddHours(1));
        return post;
    }

    private static IReadOnlyList<PostCorrectionChanged> Events(Post post) =>
        ((IHasDomainEvents)post).TakeDomainEvents().OfType<PostCorrectionChanged>().ToList();

    [Fact]
    public void TheOwnerAsksAndThePostStaysPublished()
    {
        var post = Published();
        var version = post.Version;

        post.AskCorrection(PostBuilder.Owner, " The date is wrong ", Now.AddHours(1));

        post.State.ShouldBe(PostState.Published);
        post.HasOpenCorrection.ShouldBeTrue();
        post.CorrectionNote.ShouldBe("The date is wrong");
        post.Version.ShouldBe(version + 1);
        post.History.Last().Action.ShouldBe("correction asked for");
        post.History.Last().Detail.ShouldBe("The date is wrong");
        var raised = Events(post).ShouldHaveSingleItem();
        raised.Status.ShouldBe(PostCorrectionStatus.Asked);
        raised.PostId.ShouldBe(7);
        raised.OwnerId.ShouldBe(PostBuilder.Owner);
        raised.Scopes.ShouldBe(post.Scopes);
    }

    [Fact]
    public void OnlyTheOwnerAsksOnceOnAPublishedPostWithANote()
    {
        Should.Throw<DomainException>(() => Published().AskCorrection("someone", "x", Now));
        Should.Throw<DomainException>(() => PostBuilder.Approved(Now).AskCorrection(PostBuilder.Owner, "x", Now));
        Should.Throw<DomainException>(() => Published().AskCorrection(PostBuilder.Owner, " ", Now));
        Should.Throw<DomainException>(() => Published().AskCorrection(PostBuilder.Owner, new string('x', Post.MaxNote + 1), Now));
        Should.Throw<DomainException>(() => Asked().AskCorrection(PostBuilder.Owner, "again", Now));
    }

    [Theory]
    [InlineData(null, "The date is wrong")]
    [InlineData("Fix the date only", "Fix the date only")]
    public void AcceptingGivesItBackToTheOwnerAndKeepsTheLiveVersion(string? note, string detail)
    {
        var post = Asked();
        var live = post.PublishedAt;
        Events(post);

        post.AcceptCorrection(PostBuilder.Desk, note, Now.AddHours(2));

        post.State.ShouldBe(PostState.Returned);
        post.CanBeUnpublished.ShouldBeTrue();
        post.PublishedAt.ShouldBe(live);
        post.CorrectionAskedAt.ShouldBeNull();
        post.History.Last().Action.ShouldBe("returned for correction");
        post.History.Last().Detail.ShouldBe(detail);
        Events(post).ShouldHaveSingleItem().Status.ShouldBe(PostCorrectionStatus.Answered);
        post.EditByOwner(PostBuilder.Owner, "A right title", "A body", Now.AddHours(3), TimeSpan.FromMinutes(10));
        post.Title.ShouldBe("A right title");
    }

    [Fact]
    public void DecliningKeepsThePostAndTheAnswerAndTheOwnerMayAskAgain()
    {
        var post = Asked();
        Events(post);

        post.DeclineCorrection(PostBuilder.Desk, "The date is right", Now.AddHours(2));

        post.State.ShouldBe(PostState.Published);
        post.HasOpenCorrection.ShouldBeFalse();
        post.CorrectionAnswer.ShouldBe("The date is right");
        Events(post).ShouldHaveSingleItem().Status.ShouldBe(PostCorrectionStatus.Answered);

        post.AskCorrection(PostBuilder.Owner, "It is not", Now.AddHours(3));
        post.HasOpenCorrection.ShouldBeTrue();
        post.CorrectionAnswer.ShouldBeNull();
        Events(post).ShouldHaveSingleItem().Status.ShouldBe(PostCorrectionStatus.Asked);
    }

    [Fact]
    public void AnAnswerNeedsARequestAndADeclineNeedsAReason()
    {
        Should.Throw<DomainException>(() => Published().AcceptCorrection(PostBuilder.Desk, null, Now));
        Should.Throw<DomainException>(() => Published().DeclineCorrection(PostBuilder.Desk, "no", Now));
        Should.Throw<DomainException>(() => Asked().DeclineCorrection(PostBuilder.Desk, "", Now));
    }

    [Fact]
    public void TakingThePostDownClosesTheRequest()
    {
        var post = Asked();
        Events(post);

        post.Unpublish(PostBuilder.Desk, "unpublished", "Wrong story", Now.AddHours(2));

        post.CorrectionAskedAt.ShouldBeNull();
        Events(post).ShouldHaveSingleItem().Status.ShouldBe(PostCorrectionStatus.Closed);
    }
}
