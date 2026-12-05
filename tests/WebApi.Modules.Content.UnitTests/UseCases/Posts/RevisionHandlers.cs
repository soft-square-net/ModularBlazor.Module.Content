using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.Revisions;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Create;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Edit;
using soft.square.net.WebApi.Modules.Content.UseCases.Revisions;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

/// <summary>Revision lists, diffs and restores through the handlers (R1).</summary>
public class RevisionHandlers
{
    private readonly PostFixture _fixture = new(PostBuilder.Owner);
    private readonly IRenderCatalogSource _catalog = Substitute.For<IRenderCatalogSource>();
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private RevisionFields Fields => new(_catalog, NullLogger<RevisionFields>.Instance);

    private async Task<Post> CreateAsync(params PostNode[] children)
    {
        var categories = Substitute.For<IReadRepository<Category>>();
        categories.GetByIdAsync("politics", Arg.Any<CancellationToken>()).Returns(PostBuilder.Category());
        _fixture.Allow(ContentPermissions.Author);
        Post? saved = null;
        _fixture.Posts.AddAsync(Arg.Any<Post>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            saved = WithId(call.Arg<Post>(), 1);
            _fixture.Stored(saved);
            return saved;
        });
        var handler = new CreatePostHandler(categories, _fixture.Posts, _fixture.Store, _fixture.Split, _fixture.PostAccess, _fixture.Details,
            _fixture.Kinds, _fixture.Publisher, _fixture.Guard);
        (await handler.Handle(new CreatePostCommand("politics", "A title", "", PostKinds.News, Document(children)), Ct)).IsSuccess.ShouldBeTrue();
        return saved!;
    }

    private async Task EditAsync(Post post, params PostNode[] children) =>
        (await new EditPostHandler(_fixture.Changes, _fixture.PostAccess, _fixture.Editors, _fixture.Split, _fixture.PostContents, _fixture.RichText, _fixture.Guard)
            .Handle(new EditPostCommand(post.Id, post.Version, post.Title, post.Body, Document(children)), Ct)).IsSuccess.ShouldBeTrue();

    private ContentItem Content(string nodeId) => _fixture.Store.Contents.Single(c => c.NodeId == nodeId);

    private RestorePostRevisionHandler Restore => new(_fixture.Changes, _fixture.Store, _fixture.PostContents, _fixture.Editors, _fixture.ContentAccess,
        _fixture.Pipelines, _fixture.RichText, _fixture.Guard);

    [Fact]
    public async Task ThePostsRevisionsAreListedNewestFirst()
    {
        var post = await CreateAsync(Paragraph("p1", "One"), Paragraph("p2", "Two"));
        await EditAsync(post, Paragraph("p1", "One"));

        var list = await new ListPostRevisionsHandler(_fixture.Reader, _fixture.Store, _fixture.Details, _fixture.Editors)
            .Handle(new ListPostRevisionsQuery(post.Id), Ct);

        list.IsSuccess.ShouldBeTrue();
        list.Value.Revisions.Select(r => r.Revision).ShouldBe([2, 1]);
        list.Value.Revisions[0].Latest.ShouldBeTrue();
        list.Value.HasLive.ShouldBeFalse();
        list.Value.CanRestore.ShouldBeTrue();
    }

    [Fact]
    public async Task TheDiffOfAPostFindsTheChangedAndRemovedContentsWithTheirLabels()
    {
        _catalog.FieldAsync("block.paragraph", 1, Arg.Any<CancellationToken>()).Returns(
            new RenderField("block.paragraph", 1, "Paragraph", "Thing", [new RenderProperty("text", "Text", PropertyKind.Text)]));
        var post = await CreateAsync(Paragraph("p1", "One"), Paragraph("p2", "Two"));
        await EditAsync(post, Paragraph("p1", "Uno"));

        var diff = await new DiffPostRevisionsHandler(_fixture.Reader, _fixture.Store, _fixture.Details, Fields)
            .Handle(new DiffPostRevisionsQuery(post.Id, "1", "working"), Ct);

        diff.IsSuccess.ShouldBeTrue();
        var p1 = diff.Value.Nodes.Single(n => n.NodeId == "p1");
        p1.Change.ShouldBe(DiffChange.Changed);
        p1.ContentId.ShouldBe(Content("p1").Id);
        p1.FieldTitle.ShouldBe("Paragraph");
        p1.Values.Single().Label.ShouldBe("Text");
        diff.Value.Nodes.Single(n => n.NodeId == "p2").Change.ShouldBe(DiffChange.Removed);
        diff.Value.FieldsKnown.ShouldBeTrue();
    }

    [Fact]
    public async Task ADiffGoesOnWithKeysWhenDynamicFieldsDoesNotAnswer()
    {
        _catalog.FieldAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns<RenderField?>(_ => throw new HttpRequestException("down"));
        var post = await CreateAsync(Paragraph("p1", "One"));
        await EditAsync(post, Paragraph("p1", "Uno"));

        var diff = await new DiffPostRevisionsHandler(_fixture.Reader, _fixture.Store, _fixture.Details, Fields)
            .Handle(new DiffPostRevisionsQuery(post.Id, "1", null), Ct);

        diff.Value.FieldsKnown.ShouldBeFalse();
        diff.Value.Nodes.Single(n => n.NodeId == "p1").Values.Single().Label.ShouldBe("text");
    }

    [Fact]
    public async Task ATreeGivesOneSideWithItsContentsValuesForTheRawView()
    {
        var post = await CreateAsync(Paragraph("p1", "One"), Paragraph("p2", "Two"));
        await EditAsync(post, Paragraph("p1", "Uno"));
        var handler = new PostRevisionTreeHandler(_fixture.Reader, _fixture.Store, _fixture.Details);

        var first = await handler.Handle(new PostRevisionTreeQuery(post.Id, "1"), Ct);
        var now = await handler.Handle(new PostRevisionTreeQuery(post.Id, null), Ct);

        first.IsSuccess.ShouldBeTrue();
        first.Value.Side.Revision.ShouldBe(1);
        first.Value.Root.NodeId.ShouldBe("$root");
        first.Value.Root.Children.Select(c => c.NodeId).ShouldBe(["p1", "p2"]);
        now.Value.Side.Label.ShouldBe(RevisionNames.Working);
        now.Value.Root.Children.Single().Content.GetRawText().ShouldContain("Uno");
    }

    [Fact]
    public async Task ATreeOfAnUnknownSideIsRefused()
    {
        var post = await CreateAsync(Paragraph("p1", "One"));
        var handler = new PostRevisionTreeHandler(_fixture.Reader, _fixture.Store, _fixture.Details);

        (await handler.Handle(new PostRevisionTreeQuery(post.Id, "published"), Ct)).Status.ShouldBe(ResultStatus.Invalid);
        (await handler.Handle(new PostRevisionTreeQuery(post.Id, "9"), Ct)).Status.ShouldBe(ResultStatus.NotFound);
    }

    [Fact]
    public async Task AnUnknownSideIsInvalid()
    {
        var post = await CreateAsync(Paragraph("p1", "One"));

        var diff = await new DiffPostRevisionsHandler(_fixture.Reader, _fixture.Store, _fixture.Details, Fields)
            .Handle(new DiffPostRevisionsQuery(post.Id, "yesterday", null), Ct);
        var missing = await new DiffPostRevisionsHandler(_fixture.Reader, _fixture.Store, _fixture.Details, Fields)
            .Handle(new DiffPostRevisionsQuery(post.Id, "9", null), Ct);
        var never = await new DiffPostRevisionsHandler(_fixture.Reader, _fixture.Store, _fixture.Details, Fields)
            .Handle(new DiffPostRevisionsQuery(post.Id, "published", null), Ct);

        diff.Status.ShouldBe(ResultStatus.Invalid);
        missing.Status.ShouldBe(ResultStatus.NotFound);
        never.Status.ShouldBe(ResultStatus.Invalid);
    }

    [Fact]
    public async Task AWholeRestoreBringsBackTheValuesAndTheArrangementAsNewRevisions()
    {
        var post = await CreateAsync(Paragraph("p1", "One"), Paragraph("p2", "Two"));
        await EditAsync(post, Paragraph("p1", "Uno"));
        var p1Revisions = Content("p1").Revision;

        var result = await Restore.Handle(new RestorePostRevisionCommand(post.Id, post.Version, 1), Ct);

        result.IsSuccess.ShouldBeTrue();
        post.Contents.Select(c => c.ContentId).ShouldBe([Content("p1").Id, Content("p2").Id]);
        Content("p1").Node.Content.GetProperty("text").GetString().ShouldBe("One");
        Content("p1").Revision.ShouldBe(p1Revisions + 1);
        post.Revisions.Last().Action.ShouldBe("restored");
        post.Working.Children.Select(c => c.NodeId).ShouldBe(["p1", "p2"]);
        post.History.Last().Detail.ShouldBe("restored from revision 1");
    }

    [Fact]
    public async Task OneValueOfAContentIsRestoredInThatContentOnly()
    {
        var post = await CreateAsync(Paragraph("p1", "One"), Paragraph("p2", "Two"));
        await EditAsync(post, Paragraph("p1", "Uno"), Paragraph("p2", "Dos"));
        var version = post.Version;

        var result = await Restore.Handle(new RestorePostRevisionCommand(post.Id, post.Version, 1, "p1", "text"), Ct);

        result.IsSuccess.ShouldBeTrue();
        Content("p1").Node.Content.GetProperty("text").GetString().ShouldBe("One");
        Content("p2").Node.Content.GetProperty("text").GetString().ShouldBe("Dos");
        post.Version.ShouldBe(version); // the post itself did not change
    }

    [Fact]
    public async Task ARestoreWithAnOldVersionIsAConflict()
    {
        var post = await CreateAsync(Paragraph("p1", "One"));
        await EditAsync(post, Paragraph("p1", "Uno"));

        (await Restore.Handle(new RestorePostRevisionCommand(post.Id, post.Version - 1, 1), Ct)).Status.ShouldBe(ResultStatus.Conflict);
    }

    [Fact]
    public async Task SomeoneWhoMayNotEditThePostCannotRestoreIt()
    {
        var post = await CreateAsync(Paragraph("p1", "One"));
        await EditAsync(post, Paragraph("p1", "Uno"));
        _fixture.SignIn("stranger");

        (await Restore.Handle(new RestorePostRevisionCommand(post.Id, post.Version, 1), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public async Task AContentRevisionIsRestoredByItsEditorsAndListedWithItsMarkers()
    {
        var post = await CreateAsync(Paragraph("p1", "One"));
        await EditAsync(post, Paragraph("p1", "Uno"));
        var content = Content("p1");
        _fixture.ContentReader.FirstOrDefaultAsync(Arg.Any<ContentDetailSpec>(), Arg.Any<CancellationToken>()).Returns(content);

        var restored = await new RestoreContentRevisionHandler(_fixture.ContentChanges, _fixture.Store, _fixture.ContentAccess, _fixture.Pipelines, _fixture.RichText, _fixture.Guard)
            .Handle(new RestoreContentRevisionCommand(content.Id, content.Version, 1), Ct);
        var list = await new ListContentRevisionsHandler(_fixture.ContentReader, _fixture.Store, _fixture.ContentAccess, _fixture.Pipelines)
            .Handle(new ListContentRevisionsQuery(content.Id), Ct);
        var diff = await new DiffContentRevisionsHandler(_fixture.ContentReader, _fixture.Store, _fixture.ContentAccess, Fields)
            .Handle(new DiffContentRevisionsQuery(content.Id, "2", "working"), Ct);

        restored.IsSuccess.ShouldBeTrue();
        content.Node.Content.GetProperty("text").GetString().ShouldBe("One");
        list.Value.Revisions.Select(r => r.Revision).ShouldBe([3, 2, 1]);
        list.Value.Revisions[0].Current.ShouldBeTrue();
        list.Value.CanRestore.ShouldBeTrue();
        diff.Value.Nodes.Single().Values.Single().Texts!.Single().Words.Select(w => w.Op).ShouldBe([WordChange.Delete, WordChange.Insert]);
    }

    [Fact]
    public async Task AStrangerCannotRestoreAContent()
    {
        var post = await CreateAsync(Paragraph("p1", "One"));
        await EditAsync(post, Paragraph("p1", "Uno"));
        var content = Content("p1");
        _fixture.SignIn("stranger");
        _fixture.Access.HasPermissionAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns(false);

        var result = await new RestoreContentRevisionHandler(_fixture.ContentChanges, _fixture.Store, _fixture.ContentAccess, _fixture.Pipelines, _fixture.RichText, _fixture.Guard)
            .Handle(new RestoreContentRevisionCommand(content.Id, content.Version, 1), Ct);

        result.Status.ShouldBeOneOf(ResultStatus.Forbidden, ResultStatus.NotFound);
        content.Node.Content.GetProperty("text").GetString().ShouldBe("Uno");
    }
}
