using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PipelineAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.Core.PressAggregate;
using soft.square.net.WebApi.Modules.Content.Core.Revisions;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Data;

namespace soft.square.net.WebApi.Modules.Content.IntegrationTests.Data;

/// <summary>Post revisions and restores on a real database: rows written with the post, read back without it.</summary>
public sealed class PostRevisionsStore : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
    private readonly ContentDatabase _database = new();
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    private static PostNode Paragraph(string id, string text) =>
        new(id, PostKinds.News, "block.paragraph", 1, JsonSerializer.SerializeToElement(new { text }), JsonSerializer.SerializeToElement(new { }), []);

    private async Task<(int PostId, Guid ContentId)> SeedAsync()
    {
        await using var context = _database.For("acme");
        var category = Category.Create("politics", "daily", "Politics");
        await new EfRepository<Press>(context).AddAsync(Press.Create("daily", "Daily"), Ct);
        await new EfRepository<Category>(context).AddAsync(category, Ct);
        var a = ContentItem.Create("owner-1", "daily", "politics", null, Paragraph("p1", "One"), "assigned", Now);
        var root = PostDocument.NewRoot(PostKinds.News, 1, hasHeadline: true, "First");
        var post = Post.Create("owner-1", category, "First", "", Now, PostKinds.News,
            PostComposition.Working(root, [a.Id], new Dictionary<Guid, ContentItem> { [a.Id] = a }), [new ContentRef(a.Id)]);
        context.Contents.Add(a);
        context.Posts.Add(post);
        await context.SaveChangesAsync(Ct);
        return (post.Id, a.Id);
    }

    [Fact]
    public async Task WhatDynamicFieldsCheckedIsWrittenOnItsOwn()
    {
        // Proposal #24: the checked tree is one UPDATE beside a step's changes: the tracked post's pending change, its version
        // and revisions are the step's own save, as before; another tenant's post of that id is never touched.
        const string Checked = """{"schemaVersion":1,"hashes":["a"]}""";
        var (postId, _) = await SeedAsync();
        await using (var context = _database.For("acme"))
        {
            var post = await new EfRepository<Post>(context).FirstOrDefaultAsync(new PostByIdSpec(postId), Ct);
            var (version, revision) = (post!.Version, post.Revision);
            post.EditByOwner("owner-1", "Second", "", Now.AddMinutes(1), Window);

            await new ContentStore(context).NoteCheckedTreeAsync(postId, Checked, Ct);
            await context.SaveChangesAsync(Ct); // the step's save after the check: no concurrency conflict with the note

            post.Version.ShouldBe(version + 1);
            post.Revision.ShouldBe(revision + 1);
        }
        await using (var context = _database.For("acme"))
        {
            var post = await context.Posts.AsNoTracking().SingleAsync(p => p.Id == postId, Ct);
            post.CheckedTreeJson.ShouldBe(Checked);
            post.Title.ShouldBe("Second");
        }
        await using (var other = _database.For("globex"))
            await new ContentStore(other).NoteCheckedTreeAsync(postId, "{}", Ct);
        await using (var context = _database.For("acme"))
            (await context.Posts.AsNoTracking().SingleAsync(p => p.Id == postId, Ct)).CheckedTreeJson.ShouldBe(Checked);
    }

    [Fact]
    public async Task RevisionsAreListedWithoutTheirDocumentsAndReadOneByOne()
    {
        var (postId, _) = await SeedAsync();
        await using (var context = _database.For("acme"))
        {
            var post = await new EfRepository<Post>(context).FirstOrDefaultAsync(new PostByIdSpec(postId), Ct);
            post!.EditByOwner("owner-1", "Second", "", Now.AddMinutes(1), Window);
            await context.SaveChangesAsync(Ct);
        }

        await using (var context = _database.For("acme"))
        {
            var store = new ContentStore(context);
            var list = await store.PostRevisionsAsync(postId, Ct);
            list.Select(r => (r.Revision, r.Action, r.Title)).ShouldBe([(1, "created", "First"), (2, "edited", "Second")]);
            var first = await store.PostRevisionAsync(postId, 1, Ct);
            first!.Document.RootText(PostDocument.HeadlineKey).ShouldBe("First");
            (await store.PostRevisionAsync(postId, 3, Ct)).ShouldBeNull();
            (await store.PostRevisionAsync(postId + 1, 1, Ct)).ShouldBeNull();
        }
    }

    [Fact]
    public async Task AContentRestoreIsSavedAsANewRevisionAndTheDiffShowsIt()
    {
        var (_, contentId) = await SeedAsync();
        await using (var context = _database.For("acme"))
        {
            var content = await context.Contents.SingleAsync(c => c.Id == contentId, Ct);
            content.Edit("owner-1", Paragraph("", "Two"), PipelineDefinition.Default.Stage(content.Stage), Now.AddMinutes(1));
            await context.SaveChangesAsync(Ct);
        }
        await using (var context = _database.For("acme"))
        {
            var content = await context.Contents.SingleAsync(c => c.Id == contentId, Ct);
            var earlier = await new ContentStore(context).RevisionAsync(contentId, 1, Ct);
            content.Restore("owner-1", earlier!, 1, PipelineDefinition.Default.Stage(content.Stage), Now.AddMinutes(2)).ShouldBeTrue();
            await context.SaveChangesAsync(Ct);
        }

        await using (var context = _database.For("acme"))
        {
            var store = new ContentStore(context);
            var revisions = await context.ContentRevisions.AsNoTracking().Where(r => r.ContentId == contentId).OrderBy(r => r.Revision).ToListAsync(Ct);
            revisions.Select(r => r.Node.Content.GetProperty("text").GetString()).ShouldBe(["One", "Two", "One"]);
            var side = new RevisionSide(null, "revision", null, null, null, "block.paragraph", 1);
            var diff = RevisionDiffer.Compare("content", contentId.ToString(), side, (await store.RevisionAsync(contentId, 2, Ct))!, side,
                (await store.RevisionAsync(contentId, 3, Ct))!, (_, _) => null);
            diff.Nodes.Single().Values.Single().Texts!.Single().Words.Select(w => (w.Op, w.Text))
                .ShouldBe([(WordChange.Delete, "Two"), (WordChange.Insert, "One")]);
        }
    }
}
