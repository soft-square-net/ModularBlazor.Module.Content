using System.Text.Json;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate;

/// <summary>The body tree: composition, the shape rules, where new contents go, and the one-time body migration.</summary>
public class PostBodyTree
{
    private static readonly DateTimeOffset Now = TestClock.Start;
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>The kind's version with the body (DynamicFields' starter body upgrade publishes v2 over v1), and its body.</summary>
    private static readonly BodyMigration.Target Target = new(KindVersion: 2, BodyVersion: 3);

    private static ContentItem Container(string key, string id) =>
        ContentItem.Create(PostBuilder.Owner, "daily", "politics", null,
            new PostNode(id, PostKinds.News, key, 1, Json("{}"), Json("{}"), []), Pipeline.StartStage, Now);

    private static PostDocument Read(string json) => JsonSerializer.Deserialize<PostDocument>(json, Web)!;

    [Fact]
    public void TheWorkingDocumentIsATreeAndLeavesTheTrayOut()
    {
        var body = Container("block.body", "body");
        var section = Container("block.section", "s1");
        var a = Item("A");
        var b = Item("B");
        var tray = Item("Kept aside");
        var contents = new[] { body, section, a, b, tray }.ToDictionary(c => c.Id);

        var document = PostComposition.Working(Document(), [
            new ContentRef(body.Id), new ContentRef(a.Id, Parent: body.Id), new ContentRef(section.Id, Parent: body.Id),
            new ContentRef(b.Id, Parent: section.Id), new ContentRef(tray.Id, InTray: true)], contents);

        var top = document.Children.ShouldHaveSingleItem();
        top.SchemaId.ShouldBe("block.body");
        top.Children.Select(c => c.NodeId).ShouldBe([a.NodeId, "s1"]);
        top.Children[1].Children.ShouldHaveSingleItem().NodeId.ShouldBe(b.NodeId);
        document.ToString().ShouldNotContain(tray.NodeId);
    }

    [Fact]
    public void OnlyABodyOrSectionHoldsContentsAndAParentComesFirst()
    {
        var body = Container("block.body.long", "body");
        var a = Item("A");
        var b = Item("B");
        var containers = new HashSet<Guid> { body.Id };

        BodyTree.Validate([new ContentRef(body.Id), new ContentRef(a.Id, Parent: body.Id)], containers.Contains);
        Should.Throw<DomainException>(() => BodyTree.Validate([new ContentRef(a.Id), new ContentRef(b.Id, Parent: a.Id)], containers.Contains))
            .Message.ShouldContain("Only a body or a section");
        Should.Throw<DomainException>(() => BodyTree.Validate([new ContentRef(a.Id, Parent: body.Id), new ContentRef(body.Id)], containers.Contains))
            .Message.ShouldContain("listed before it");
        Should.Throw<DomainException>(() => BodyTree.Validate([new ContentRef(body.Id, InTray: true), new ContentRef(a.Id, Parent: body.Id)], containers.Contains))
            .Message.ShouldContain("tray holds nothing");
        BodyTree.IsContainer("block.section-faq").ShouldBeTrue();
        BodyTree.IsContainer("block.bodytext").ShouldBeFalse();
    }

    [Fact]
    public void ATrayContentIsNeverRequiredToPublish()
    {
        var a = Item("A");
        var aside = Item("Aside");
        var contents = new[] { a, aside }.ToDictionary(c => c.Id);
        var refs = new[] { new ContentRef(a.Id), new ContentRef(aside.Id, Required: true, InTray: true) };
        var post = WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "T", "", Now, document: PostComposition.Working(Document(), refs, contents),
            contents: refs), 3);

        post.Contents.Single(c => c.ContentId == aside.Id).Required.ShouldBeFalse();
        PostComposition.AcceptedPins(post.Contents, contents).ShouldBeEmpty();
    }

    [Fact]
    public void ANewContentGoesAmongWhatItsContainerHolds()
    {
        var body = Guid.NewGuid();
        var section = Guid.NewGuid();
        var (a, b, c, aside) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        IReadOnlyList<ContentRef> order = [new(body), new(a, Parent: body), new(section, Parent: body), new(b, Parent: section), new(c), new(aside, InTray: true)];

        PostContentTree.InsertAt(order, body, null).ShouldBe(4); // after the section and what it holds
        PostContentTree.InsertAt(order, body, 1).ShouldBe(2); // before the section
        PostContentTree.InsertAt(order, section, null).ShouldBe(4);
        PostContentTree.InsertAt(order, null, null).ShouldBe(5); // the top's end, before the tray
        PostContentTree.InsertAt(order, null, 1).ShouldBe(4);
    }

    [Fact]
    public void TheMigrationWrapsTheTopContentsAndTheOldBodyText()
    {
        var a = Item("A");
        var b = Item("B");
        var contents = new[] { a, b }.ToDictionary(c => c.Id);
        var post = WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "A title", "The old body", Now, PostKinds.News,
            PostComposition.Working(Document(), [a.Id, b.Id], contents), [new ContentRef(a.Id), new ContentRef(b.Id)]), 9);
        var version = post.Version;

        var result = BodyMigration.Wrap(post, contents, Pipeline, Target, Now).ShouldNotBeNull();

        result.Created.Select(c => c.FieldKey).ShouldBe(["block.body", "block.paragraph"]);
        var (body, text) = (result.Created[0], result.Created[1]);
        text.Node.Content.GetProperty("text").GetString().ShouldBe("The old body");
        post.Body.ShouldBe("");
        post.Version.ShouldBe(version);
        post.Contents.Select(c => c.ContentId).ShouldBe([body.Id, text.Id, a.Id, b.Id]);
        post.Contents.Skip(1).ShouldAllBe(c => c.ParentId == body.Id);
        var document = Read(post.DocumentJson);
        var working = document.Children.ShouldHaveSingleItem();
        working.Children.Select(n => n.NodeId).ShouldBe([BodyMigration.TextNodeId, a.NodeId, b.NodeId]);

        // The post moves to its kind's version with the body, and the body is the version that one takes.
        document.SchemaVersion.ShouldBe(Target.KindVersion);
        post.SchemaVersion.ShouldBe(Target.KindVersion);
        working.SchemaVersion.ShouldBe(Target.BodyVersion);
        body.FieldVersion.ShouldBe(Target.BodyVersion);

        // Again: the post has a body now.
        var all = contents.Concat(result.Created.Select(c => KeyValuePair.Create(c.Id, c))).ToDictionary();
        BodyMigration.Wrap(post, all, Pipeline, Target, Now).ShouldBeNull();

        // The backup puts it all back.
        result.Backup.Restore(post, Now);
        post.Body.ShouldBe("The old body");
        post.Contents.Select(c => c.ContentId).ShouldBe([a.Id, b.Id]);
        Read(post.DocumentJson).Children.Select(n => n.NodeId).ShouldBe([a.NodeId, b.NodeId]);
        post.SchemaVersion.ShouldBe(1);
    }

    [Fact]
    public void APublishedPostKeepsItsLiveTextInsideTheBody()
    {
        var a = Item("A");
        a.Act(PostBuilder.Owner, Pipeline.Action("submit"), null, Now);
        a.Act(PostBuilder.Desk, Pipeline.Action("accept"), null, Now);
        var contents = new[] { a }.ToDictionary(c => c.Id);
        var post = WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "A title", "Live text", Now, PostKinds.News,
            PostComposition.Working(Document(), [a.Id], contents), [new ContentRef(a.Id)]), 11);
        post.Submit(PostBuilder.Owner, Now);
        post.Accept(PostBuilder.Manager, PostBuilder.Shift, Now);
        post.Assign(PostBuilder.Manager, PostBuilder.Reviewer, Now);
        post.Approve(PostBuilder.Reviewer, Now);
        var pins = PostComposition.AcceptedPins(post.Contents, contents);
        post.Publish(PostBuilder.Desk, Now, new PublishPlan(pins, PostComposition.Published(post.Root, post.Contents, pins, (id, _) => contents[id].Node)));

        var result = BodyMigration.Wrap(post, contents, Pipeline, Target, Now).ShouldNotBeNull();

        result.Created.ShouldAllBe(c => c.AcceptedRevision == 1);
        post.Contents.ShouldAllBe(c => c.PinnedRevision == 1);
        post.PublishedPins.Count.ShouldBe(3);
        Read(post.PublishedDocumentJson!).SchemaVersion.ShouldBe(Target.KindVersion);
        var live = Read(post.PublishedDocumentJson!).Children.ShouldHaveSingleItem();
        live.SchemaId.ShouldBe("block.body");
        live.Children[0].Content.GetProperty("text").GetString().ShouldBe("Live text");
        live.Children[1].NodeId.ShouldBe(a.NodeId);
    }

    [Fact]
    public void ALegacyPostOrOneWithABodyIsLeftAsItIs()
    {
        var legacy = WithId(PostBuilder.Draft(Now), 4);
        BodyMigration.Wrap(legacy, new Dictionary<Guid, ContentItem>(), Pipeline, Target, Now).ShouldBeNull();

        var body = Container("block.body", "body");
        var contents = new[] { body }.ToDictionary(c => c.Id);
        var post = WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "T", "", Now, PostKinds.News,
            PostComposition.Working(Document(), [body.Id], contents), [new ContentRef(body.Id)]), 5);
        BodyMigration.Wrap(post, contents, Pipeline, Target, Now).ShouldBeNull();
    }
}
