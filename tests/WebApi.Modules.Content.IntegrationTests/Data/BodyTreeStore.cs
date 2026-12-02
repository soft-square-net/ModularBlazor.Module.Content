using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PressAggregate;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Data;

namespace soft.square.net.WebApi.Modules.Content.IntegrationTests.Data;

/// <summary>The body tree's columns and the body migration's runner, per tenant, on a real database.</summary>
public sealed class BodyTreeStore : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);

    /// <summary>Every kind has its version with the body: v2, taking block.body v1 (the starter body upgrade).</summary>
    private static readonly Func<string, Task<BodyMigration.Target?>> BodyKinds = _ => Task.FromResult<BodyMigration.Target?>(new(2, 1));
    private readonly ContentDatabase _database = new();
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static PostNode Node(string id, string key, string? text = null) =>
        new(id, PostKinds.News, key, 1, text is null ? Json("{}") : Json($$"""{ "text": "{{text}}" }"""), Json("{}"), []);

    private async Task<int> SeedAsync(string tenant, string body)
    {
        await using var context = _database.For(tenant);
        var category = Category.Create("politics", "daily", "Politics");
        if (tenant == "acme") // press and category ids are unique in the database
        {
            await new EfRepository<Press>(context).AddAsync(Press.Create("daily", "Daily"), Ct);
            await new EfRepository<Category>(context).AddAsync(category, Ct);
        }
        var a = ContentItem.Create("owner-1", "daily", "politics", null, Node("p1", "block.paragraph", "One"), "assigned", Now);
        var aside = ContentItem.Create("owner-1", "daily", "politics", null, Node("q1", "block.quote", "Aside"), "assigned", Now);
        var items = new[] { a, aside }.ToDictionary(c => c.Id);
        ContentRef[] refs = [new(a.Id), new(aside.Id, InTray: true)];
        var root = new PostDocument(PostKinds.News, 1, Json("""{ "headline": "H" }"""), Json("{}"), []);
        var post = Post.Create("owner-1", category, "H", body, Now, PostKinds.News, PostComposition.Working(root, refs, items), refs);
        context.Contents.AddRange(a, aside);
        context.Posts.Add(post);
        await context.SaveChangesAsync(Ct);
        return post.Id;
    }

    [Fact]
    public async Task TheTrayAndTheParentsAreStoredAndTheMigrationKeepsToItsTenant()
    {
        var acme = await SeedAsync("acme", "Old text");
        var globex = await SeedAsync("globex", "");

        await using (var context = _database.For("acme"))
        {
            (await BodyMigrationRunner.MigrateAsync(context, BodyKinds, Now, dryRun: true, Ct)).Posts.ShouldBe([acme]);
            (await BodyMigrationRunner.MigrateAsync(context, BodyKinds, Now, dryRun: false, Ct)).Posts.ShouldBe([acme]);
        }
        await using (var context = _database.For("acme"))
        {
            var post = await context.Posts.AsNoTracking().Include(p => p.ContentLinks).SingleAsync(Ct);
            var links = post.Contents;
            links.Count.ShouldBe(4); // body, its text, the paragraph, and the tray's quote
            links[^1].InTray.ShouldBeTrue();
            links[^1].ParentId.ShouldBeNull();
            links.Skip(1).Take(2).ShouldAllBe(l => l.ParentId == links[0].ContentId);
            post.Working.Children.ShouldHaveSingleItem().Children.Count.ShouldBe(2); // the tray stays out of the document
            post.SchemaVersion.ShouldBe(2); // the kind's version with the body
        }
        await using (var context = _database.For("globex"))
        {
            (await context.PostBodyBackups.CountAsync(Ct)).ShouldBe(0);
            var post = await context.Posts.AsNoTracking().Include(p => p.ContentLinks).SingleAsync(p => p.Id == globex, Ct);
            post.Contents.Count.ShouldBe(2);
        }
    }

    [Fact]
    public async Task APostWhoseKindHasNoBodyYetIsLeftAndListed()
    {
        var acme = await SeedAsync("acme", "Old text");

        await using (var context = _database.For("acme"))
        {
            var report = await BodyMigrationRunner.MigrateAsync(context, _ => Task.FromResult<BodyMigration.Target?>(null), Now,
                dryRun: false, Ct);
            report.Changed.ShouldBe(0);
            report.LeftPosts.ShouldBe([acme]);
        }
        await using (var context = _database.For("acme"))
        {
            (await context.PostBodyBackups.CountAsync(Ct)).ShouldBe(0);
            var post = await context.Posts.AsNoTracking().SingleAsync(Ct);
            post.Body.ShouldBe("Old text");
            post.SchemaVersion.ShouldBe(1);
        }
    }
}
