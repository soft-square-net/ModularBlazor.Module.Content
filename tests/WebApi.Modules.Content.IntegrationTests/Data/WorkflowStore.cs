using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PressAggregate;
using soft.square.net.WebApi.Modules.Content.Core.WorkflowAggregate;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Data;

namespace soft.square.net.WebApi.Modules.Content.IntegrationTests.Data;

/// <summary>Runs, content locks, workflow commands and processing times on a real database.</summary>
public sealed class WorkflowStore : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);
    private readonly ContentDatabase _database = new();
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static ContentItem Content() =>
        ContentItem.Create("owner-1", "daily", "politics", null,
            new PostNode("p1", PostKinds.Article, "block.paragraph", 1, Json("""{ "text": "One" }"""), Json("{}"), []), "assigned", Now);

    private async Task<Category> SeedCategoryAsync()
    {
        await using var context = _database.For("acme");
        var category = Category.Create("politics", "daily", "Politics");
        await new EfRepository<Press>(context).AddAsync(Press.Create("daily", "Daily"), Ct);
        await new EfRepository<Category>(context).AddAsync(category, Ct);
        return category;
    }

    /// <summary>A post using these contents, bound to <paramref name="runId"/> (or to no run).</summary>
    private async Task<(int PostId, Guid ProjectId)> SeedPostAsync(Category category, string? runId, params ContentItem[] contents)
    {
        await using var context = _database.For("acme");
        var post = Post.Create("owner-1", category, "A title", "", Now, contents: [.. contents.Select(c => new ContentRef(c.Id))]);
        var project = Guid.NewGuid();
        post.FollowWorkflowProject(project, ended: false);
        if (runId is not null) post.BindRun("elsa-workflows", runId, project, Now);
        context.Posts.Add(post);
        await context.SaveChangesAsync(Ct);
        return (post.Id, project);
    }

    private async Task<ContentItem> SeedContentAsync()
    {
        await using var context = _database.For("acme");
        var content = Content();
        context.Contents.Add(content);
        await context.SaveChangesAsync(Ct);
        return content;
    }

    private async Task<ContentItem> LoadAsync(ContentDbContext context, Guid id) =>
        (await new ContentStore(context).ContentsAsync([id], Ct)).Single();

    [Fact]
    public async Task OfTwoRacingTakesOneLoses()
    {
        var seeded = await SeedContentAsync();
        await using var first = _database.For("acme");
        await using var second = _database.For("acme");
        var a = await LoadAsync(first, seeded.Id);
        var b = await LoadAsync(second, seeded.Id);

        a.TakeLock("writer-a", "run-1", Now, Lifetime);
        b.TakeLock("writer-b", "run-1", Now, Lifetime);
        await first.SaveChangesAsync(Ct);

        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync(Ct));
        await using var check = _database.For("acme");
        (await LoadAsync(check, seeded.Id)).LockedBy.ShouldBe("writer-a");
    }

    [Fact]
    public async Task AnEditThatRacesATakeLoses()
    {
        var seeded = await SeedContentAsync();
        await using var editing = _database.For("acme");
        await using var locking = _database.For("acme");
        // Both read it unlocked; the lock is saved first, so the edit, checked against the unlocked row, must not land.
        var edited = await LoadAsync(editing, seeded.Id);
        var locked = await LoadAsync(locking, seeded.Id);
        locked.TakeLock("writer-a", "run-1", Now, Lifetime);
        await locking.SaveChangesAsync(Ct);

        edited.Assign("chief", null, "writer-b", Now);

        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => editing.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task TheLocksQueriesFindByHolderRunAndExpiry()
    {
        var seeded = await SeedContentAsync();
        await using (var context = _database.For("acme"))
        {
            (await LoadAsync(context, seeded.Id)).TakeLock("writer-a", "run-1", Now, Lifetime);
            await context.SaveChangesAsync(Ct);
        }
        await using var read = _database.For("acme");
        var store = new ContentStore(read);

        (await store.LockedByAsync("writer-a", Ct)).ShouldHaveSingleItem();
        (await store.LockedByRunAsync("run-1", Ct)).ShouldHaveSingleItem();
        (await store.LockedAsync(Ct)).ShouldHaveSingleItem();
        (await store.ExpiredLockIdsAsync(Now.AddMinutes(29), 10, Ct)).ShouldBeEmpty();
        (await store.ExpiredLockIdsAsync(Now.AddMinutes(31), 10, Ct)).ShouldBe([seeded.Id]);
        await using var other = _database.For("beta");
        (await new ContentStore(other).LockedAsync(Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task OnlyALiveRunsPostLocksAContent()
    {
        var category = await SeedCategoryAsync();
        var content = await SeedContentAsync();
        var (plain, _) = await SeedPostAsync(category, null, content);
        await using (var context = _database.For("acme"))
        {
            var store = new ContentStore(context);
            (await store.LockingRunAsync(content.Id, content.OriginPostId, null, Ct)).ShouldBeNull();
            (await store.IsRunContentAsync(content.Id, content.OriginPostId, Ct)).ShouldBeFalse();
        }
        var (bound, project) = await SeedPostAsync(category, "run-1", content);
        await using (var context = _database.For("acme"))
        {
            var store = new ContentStore(context);
            (await store.LockingRunAsync(content.Id, content.OriginPostId, null, Ct)).ShouldBe("run-1");
            (await store.LockingRunAsync(content.Id, content.OriginPostId, plain, Ct)).ShouldBeNull();
            (await store.LockingRunAsync(Guid.NewGuid(), null, null, Ct)).ShouldBeNull();
            (await store.IsRunContentAsync(content.Id, content.OriginPostId, Ct)).ShouldBeTrue();
            (await store.TrackedPostAsync(bound, Ct))!.FollowWorkflowProject(project, ended: true);
            await context.SaveChangesAsync(Ct);
        }
        await using var after = _database.For("acme");
        (await new ContentStore(after).LockingRunAsync(content.Id, content.OriginPostId, null, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task ARunBelongsToOnePost()
    {
        var category = await SeedCategoryAsync();
        // Posts without a run do not collide.
        await SeedPostAsync(category, null);
        await SeedPostAsync(category, null);
        await SeedPostAsync(category, "run-1");

        await Should.ThrowAsync<DbUpdateException>(() => SeedPostAsync(category, "run-1"));
    }

    [Fact]
    public async Task ACommandIsRecordedOnceAndTheSecondSaveChangesNothing()
    {
        var category = await SeedCategoryAsync();
        var (postId, _) = await SeedPostAsync(category, "run-1");
        WorkflowCommandRecord Record() => new(postId, "cmd-1", "hash", "run-1", "mark-processed", null, "elsa-workflows", null, null, Now);
        await using (var context = _database.For("acme"))
            (await new ContentStore(context).SaveCommandAsync(Record(), Ct)).ShouldBeTrue();

        await using (var context = _database.For("acme"))
        {
            var store = new ContentStore(context);
            (await store.TrackedPostAsync(postId, Ct))!.MarkProcessed("elsa-workflows", Now);
            (await store.SaveCommandAsync(Record(), Ct)).ShouldBeFalse();
        }

        await using var read = _database.For("acme");
        (await new ContentStore(read).TrackedPostAsync(postId, Ct))!.State.ShouldBe(PostState.Draft);
        (await new ContentStore(read).CommandAsync(postId, WorkflowCommandRecord.Hash("cmd-1"), Ct)).ShouldNotBeNull();
    }

    [Fact]
    public async Task TheSwitchAndProcessingTimesAreKeptPerTenant()
    {
        var unit = Guid.NewGuid();
        await using (var context = _database.For("acme"))
        {
            var store = new ContentStore(context);
            store.Add(WorkflowSettings.Create(true, "admin", Now));
            store.Add(SectionProcessingTime.Create("daily", unit, 90, "chief", Now));
            await store.SaveChangesAsync(Ct);
        }

        await using var read = _database.For("acme");
        (await new ContentStore(read).WorkflowSettingsAsync(Ct))!.CommandsOnly.ShouldBeTrue();
        (await new ContentStore(read).SectionTimesAsync("daily", Ct)).ShouldHaveSingleItem().Minutes.ShouldBe(90);
        await using var other = _database.For("beta");
        (await new ContentStore(other).WorkflowSettingsAsync(Ct)).ShouldBeNull();
        (await new ContentStore(other).SectionTimesAsync("daily", Ct)).ShouldBeEmpty();
    }
}
