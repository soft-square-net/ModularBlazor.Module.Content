using soft.square.net.WebApi.Modules.Content.Core.FeedAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;

/// <summary>Only a draft that never went out can be deleted.</summary>
public class PostDelete
{
    private static readonly DateTimeOffset Now = TestClock.Start;

    [Fact]
    public void ADraftCanBeDeletedAndTellsTheFeed()
    {
        var post = WithId(PostBuilder.Draft(Now), 4);
        post.CanBeDeleted.ShouldBeTrue();

        post.Delete(PostBuilder.Owner, Now);

        ((IHasDomainEvents)post).TakeDomainEvents().OfType<FeedEvent>().ShouldContain(e => e.PostId == 4 && e.Detail == "deleted");
    }

    [Fact]
    public void ASubmittedPostCannotBeDeleted()
    {
        var post = PostBuilder.Submitted(Now);

        post.CanBeDeleted.ShouldBeFalse();
        Should.Throw<DomainException>(() => post.Delete(PostBuilder.Owner, Now));
    }

    [Fact]
    public void APostThatWasPublishedCannotBeDeletedEvenWhenItIsDraftAgain()
    {
        var post = WithId(PostBuilder.Approved(Now), 7);
        post.Publish(PostBuilder.Desk, Now);

        post.CanBeDeleted.ShouldBeFalse();
    }
}
