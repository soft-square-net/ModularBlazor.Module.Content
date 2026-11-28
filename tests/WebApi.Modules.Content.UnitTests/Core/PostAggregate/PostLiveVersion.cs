using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Unpublish;
using soft.square.net.WebApi.SharedKernel;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;

/// <summary>Wave 6 B1: taking the live version down (the aggregate's rules and the use case's right).</summary>
public class PostLiveVersion
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 9, 0, 0, TimeSpan.Zero);

    private static Post Live()
    {
        var post = PostBuilder.Approved(Now);
        post.Publish(PostBuilder.Desk, Now, urlPrefix: "news");
        return post;
    }

    [Fact]
    public void UnpublishingAPublishedPostLeavesItWaitingForTheDesk()
    {
        var post = Live();
        var version = post.Version;

        post.Unpublish(PostBuilder.Desk, PostRemovalReasons.Unpublished, "  ", Now);

        // Not Approved: workflows publish approved posts, and only the desk may put this one back.
        post.State.ShouldBe(PostState.AwaitingDeskReapproval);
        post.ApprovedVersion.ShouldBeNull();
        post.Version.ShouldBe(version + 1);
        post.PublishedAt.ShouldBeNull();
        post.PublishedDocumentJson.ShouldBeNull();
        post.CanonicalPath().ShouldBeNull();
        post.Addresses.ShouldAllBe(a => !a.IsLive);
        post.History[^1].ShouldSatisfyAllConditions(h => h.Action.ShouldBe("unpublished"), h => h.Detail.ShouldBeNull());
        post.CanBePublished.ShouldBeTrue();
        post.CanBeUnpublished.ShouldBeFalse();
    }

    [Fact]
    public void ATakedownCancelsTheScheduleOfALaterVersion()
    {
        var post = Live();
        post.EditByDesk(PostBuilder.Desk, "A newer title", "A body", Now);
        post.Schedule(PostBuilder.Desk, Now.AddHours(1), Now);

        post.Unpublish(PostBuilder.Desk, PostRemovalReasons.Takedown, null, Now);

        post.State.ShouldBe(PostState.AwaitingDeskReapproval);
        post.ScheduledFor.ShouldBeNull();
        post.IsDue(Now.AddHours(2)).ShouldBeFalse();
        post.Title.ShouldBe("A newer title"); // the working version is kept
        post.History[^1].Action.ShouldBe("taken down");
    }

    [Fact]
    public void ALaterEditThatWentBackToTheAuthorKeepsItsPlaceInTheWorkflow()
    {
        var post = Live();
        post.EditByDesk(PostBuilder.Desk, "A newer title", "A body", Now);
        post.Return(PostBuilder.Desk, "Check the figures", Now);

        post.Unpublish(PostBuilder.Desk, PostRemovalReasons.Unpublished, null, Now);

        post.State.ShouldBe(PostState.Returned);
        post.PublishedAt.ShouldBeNull();
    }

    [Fact]
    public void OnlyALiveVersionIsTakenDownAndOnlyForAKnownReason()
    {
        Should.Throw<DomainException>(() => PostBuilder.Approved(Now).Unpublish(PostBuilder.Desk, PostRemovalReasons.Unpublished, null, Now));
        Should.Throw<DomainException>(() => Live().Unpublish(PostBuilder.Desk, PostRemovalReasons.Deleted, null, Now));
        Should.Throw<DomainException>(() => Live().Unpublish(PostBuilder.Desk, PostRemovalReasons.Takedown, new string('x', 501), Now));
        var post = Live();
        post.Unpublish(PostBuilder.Desk, PostRemovalReasons.Unpublished, null, Now);
        Should.Throw<DomainException>(() => post.Unpublish(PostBuilder.Desk, PostRemovalReasons.Unpublished, null, Now));
    }

    [Fact]
    public void AnAddressIsTheLiveOnesThenTheAskedCulturesThenTheLatestHolders()
    {
        static Post Holding(string culture, DateTimeOffset at, bool live)
        {
            var post = PostBuilder.Approved(at);
            post.EditByDesk(PostBuilder.Desk, "A title", "A body", at);
            post.Edit(PostEditor.Desk, PostBuilder.Desk, at, TimeSpan.Zero,
                new PostChange(Slugs: new Dictionary<string, string> { [culture] = "budget" }));
            post.Publish(PostBuilder.Desk, at, urlPrefix: "news");
            if (!live) post.Unpublish(PostBuilder.Desk, PostRemovalReasons.Unpublished, null, at);
            return post;
        }

        var liveArabic = Holding("ar", Now, live: true).Addresses.Single();
        var liveEnglish = Holding("en", Now.AddDays(-1), live: true).Addresses.Single();
        var goneEnglish = Holding("en", Now.AddDays(1), live: false).Addresses.Single();
        var olderEnglish = Holding("en", Now.AddDays(-2), live: false).Addresses.Single();

        PostAddress.Holder([goneEnglish, liveArabic], ["en"]).ShouldBeSameAs(liveArabic);
        PostAddress.Holder([liveArabic, liveEnglish], ["en-GB", "en"]).ShouldBeSameAs(liveEnglish);
        PostAddress.Holder([liveArabic, liveEnglish], ["ar"]).ShouldBeSameAs(liveArabic);
        PostAddress.Holder([olderEnglish, goneEnglish], []).ShouldBeSameAs(goneEnglish);
        PostAddress.Holder([], ["en"]).ShouldBeNull();
    }

    [Fact]
    public async Task UnpublishingNeedsThePublishRightOnThePost()
    {
        var fixture = new PostFixture(PostBuilder.Desk);
        var post = WithId(Live(), 7);
        fixture.Stored(post);
        var handler = new UnpublishPostHandler(fixture.Changes, fixture.PostAccess);
        var command = new UnpublishPostCommand(7, post.Version, PostRemovalReasons.Takedown);
        fixture.Allow(ContentPermissions.Manage);
        fixture.Allow(ContentPermissions.Review);

        (await handler.Handle(command, TestContext.Current.CancellationToken)).Status.ShouldBe(ResultStatus.Forbidden);
        post.PublishedAt.ShouldNotBeNull();

        fixture.Allow(ContentPermissions.Publish);
        (await handler.Handle(command with { Reason = "spite" }, TestContext.Current.CancellationToken)).Status.ShouldBe(ResultStatus.Invalid);
        var done = await handler.Handle(command, TestContext.Current.CancellationToken);

        done.IsSuccess.ShouldBeTrue(string.Join(" ", done.Errors));
        done.Value.PublishedAt.ShouldBeNull();
        done.Value.CanonicalPath.ShouldBeNull();
        done.Value.Actions.Unpublish.ShouldBeFalse();
        done.Value.Actions.Publish.ShouldBeTrue();
    }
}
