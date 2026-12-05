using System.Reflection;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Core.Revisions;

public class PostRevisionTests
{
    private static readonly DateTimeOffset Now = TestClock.Start;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    [Fact]
    public void ANewPostHasItsFirstRevision()
    {
        var post = PostBuilder.Draft(Now);

        post.Revision.ShouldBe(1);
        post.Revisions.Single().ShouldSatisfyAllConditions(
            r => r.Kind.ShouldBe(PostRevision.Working),
            r => r.Action.ShouldBe("created"),
            r => r.Title.ShouldBe("A title"),
            r => r.By.ShouldBe(PostBuilder.Owner));
        post.RevisionKey.ShouldNotBeNull();
    }

    [Fact]
    public void AnEditOfTheTitleOrRootTakesARevisionAndAStepDoesNot()
    {
        var post = WithId(PostBuilder.Draft(Now), 3);

        post.EditByOwner(PostBuilder.Owner, "Another title", "A body", Now.AddMinutes(1), Window);
        post.Submit(PostBuilder.Owner, Now.AddMinutes(2));

        post.Revisions.Select(r => (r.Revision, r.Action, r.Title)).ShouldBe([(1, "created", "A title"), (2, "edited", "Another title")]);
    }

    [Fact]
    public void APublicationIsARevisionOfItsOwnAndTheLiveOne()
    {
        var post = WithId(PostBuilder.Approved(Now), 4);
        var before = post.Revision;

        post.Publish(PostBuilder.Desk, Now.AddMinutes(1));

        var published = post.Revisions.Last();
        published.Kind.ShouldBe(PostRevision.Published);
        published.Revision.ShouldBe(before + 1);
        published.State.ShouldBe(PostState.Published);
        post.PublishedRevision.ShouldBe(published.Revision);
        published.DocumentJson.ShouldBe(post.PublishedDocumentJson);
    }

    [Fact]
    public void ARestoreIsANewRevisionThatSaysWhereItCameFrom()
    {
        var post = WithId(PostBuilder.Draft(Now), 5);
        post.EditByOwner(PostBuilder.Owner, "Second", "A body", Now.AddMinutes(1), Window);

        post.Edit(PostEditor.Owner, PostBuilder.Owner, Now.AddMinutes(2), Window, new PostChange(Title: "A title") { RestoredFrom = 1 });

        post.Revisions.Last().Action.ShouldBe("restored");
        post.Revisions.Last().Revision.ShouldBe(3);
        post.History.Last().Detail.ShouldBe("restored from revision 1");
        post.Revisions.Count.ShouldBe(3); // nothing was rewritten
    }

    [Fact]
    public void ARestoreOfARevisionItDoesNotHaveIsRefused() =>
        Should.Throw<DomainException>(() => PostBuilder.Draft(Now)
            .Edit(PostEditor.Owner, PostBuilder.Owner, Now, Window, new PostChange(Title: "x") { RestoredFrom = 9 }));

    [Fact]
    public void APostKeptBeforeRevisionsGetsItsOldStateAsTheFirstRevisionWhenItChanges()
    {
        var post = WithId(PostBuilder.Draft(Now), 6);
        Set(post, nameof(Post.Revision), 0);
        Set(post, nameof(Post.RevisionKey), null);
        ((List<PostRevision>)typeof(Post).GetField("_revisions", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(post)!).Clear();

        post.EditByOwner(PostBuilder.Owner, "Changed", "A body", Now.AddMinutes(1), Window);

        post.Revisions.Select(r => (r.Revision, r.Action, r.Title)).ShouldBe([(1, "baseline", "A title"), (2, "edited", "Changed")]);
    }

    private static void Set(Post post, string property, object? value) =>
        typeof(Post).GetProperty(property)!.SetValue(post, value);
}

public class ContentRestoreTests
{
    private static readonly DateTimeOffset Now = TestClock.Start;

    [Fact]
    public void ARestoreIsANewRevisionAndTheHistorySaysFromWhich()
    {
        var content = Item("First");
        content.Edit(PostBuilder.Owner, Paragraph("", "Second"), Stage(content), Now.AddMinutes(1));

        content.Restore(PostBuilder.Owner, content.Revisions[0].Node, 1, Stage(content), Now.AddMinutes(2)).ShouldBeTrue();

        content.Revision.ShouldBe(3);
        content.Node.Content.GetProperty("text").GetString().ShouldBe("First");
        content.History.First(h => h.Action == "restored" && h.Detail!.StartsWith("revision", StringComparison.Ordinal)).Detail
            .ShouldBe("revision 3 from revision 1");
        content.Revisions.Select(r => r.Revision).ShouldBe([1, 2, 3]);
    }

    [Fact]
    public void RestoringTheCurrentValuesChangesNothing()
    {
        var content = Item("Same");

        content.Restore(PostBuilder.Owner, content.Node, 1, Stage(content), Now).ShouldBeFalse();
        content.Revision.ShouldBe(1);
    }

    [Fact]
    public void ARevisionItDoesNotHaveCannotBeRestored() =>
        Should.Throw<DomainException>(() => Item().Restore(PostBuilder.Owner, Paragraph("", "x"), 4, Stage(Item()), Now));

    [Fact]
    public void ARestoreFromAPostRevisionNamesThePost()
    {
        var content = Item("First");

        content.RestoreFromPost(PostBuilder.Owner, Paragraph("", "Older"), 12, 3, Stage(content), Now);

        content.History.First(h => h.Action == "restored" && h.Detail!.StartsWith("revision", StringComparison.Ordinal)).Detail
            .ShouldBe("revision 2 from post 12 revision 3");
    }
}
