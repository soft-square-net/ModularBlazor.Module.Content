using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using soft.square.net.DynamicFields.Contracts;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.MigrationAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PressAggregate;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Http;

namespace soft.square.net.WebApi.Modules.Content.IntegrationTests.Data;

/// <summary>
/// Proposal #22, the per-tenant run on a real database (<see cref="TenantFieldMigrations"/>): the dry run stops a run
/// before anything changes, a stopped run goes on from its place, a second run changes nothing, and each tenant's values
/// are its own.
/// </summary>
public sealed class FieldMigrationStore : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);
    private const string Quote = "block.quote";

    private readonly ContentDatabase _database = new();
    private readonly FakeVersions _versions = new();
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    /// <summary>block.quote v2: saidBy is author.</summary>
    private static readonly FieldMigrationStep V2 = new(2, new FieldMigrationSpec(1, [new MigrationOp(MigrationOps.Rename, From: "saidBy", To: "author")]));

    private TenantFieldMigrations Migrations(ContentDbContext context) => new(context, _versions, new FixedClock(Now.AddHours(1)));

    /// <summary>A post holding one shared quote (v1) with a translation of its saidBy, in <paramref name="tenant"/>.</summary>
    private async Task<(int Post, Guid Content)> SeedAsync(string tenant, string id = "q1", bool firstOfTenant = true)
    {
        await using var context = _database.For(tenant);
        var category = Category.Create("politics", "daily", "Politics");
        if (tenant == "acme" && firstOfTenant)
        {
            await new EfRepository<Press>(context).AddAsync(Press.Create("daily", "Daily"), Ct);
            await new EfRepository<Category>(context).AddAsync(category, Ct);
        }
        var quote = ContentItem.Create("owner-1", "daily", "politics", null,
            new PostNode(id, PostKinds.News, Quote, 1, Json("""{ "text": "Ready", "saidBy": "The coach" }"""), Json("{}"), []), "assigned", Now);
        var items = new[] { quote }.ToDictionary(c => c.Id);
        ContentRef[] refs = [new(quote.Id)];
        var root = new PostDocument(PostKinds.News, 1, Json("""{ "headline": "H" }"""), Json("{}"), []);
        var post = Post.Create("owner-1", category, "H", "", Now, PostKinds.News, PostComposition.Working(root, refs, items), refs);
        post.Translate("owner-1", "en", new Dictionary<string, IReadOnlyDictionary<string, TranslatedText>>
        {
            [id] = new Dictionary<string, TranslatedText> { ["saidBy"] = new(Json("\"Coach\""), "h") }
        }, Now);
        context.Contents.Add(quote);
        context.Posts.Add(post);
        await context.SaveChangesAsync(Ct);
        return (post.Id, quote.Id);
    }

    [Fact]
    public async Task TheFieldsInUseAreListedWithWhatWaits()
    {
        await SeedAsync("acme");
        _versions.Steps[Quote] = [V2];

        await using var context = _database.For("acme");
        var fields = await Migrations(context).ListAsync(Ct);

        var quote = fields.Single(f => f.Field == Quote);
        quote.LatestVersion.ShouldBe(2);
        quote.Pending.ShouldBeTrue();
        quote.Versions.ShouldHaveSingleItem().ShouldBe(new UseCases.Fields.FieldVersionUse(1, 0, 1));
        fields.Single(f => f.Field == PostKinds.News).Versions.ShouldHaveSingleItem().Posts.ShouldBe(1);
    }

    [Fact]
    public async Task ADryRunWithAProblemStopsTheRunBeforeAnythingChanges()
    {
        var (postId, contentId) = await SeedAsync("acme");
        _versions.Steps[Quote] = [V2];
        _versions.Issues = [new ContentIssue("/content/author", "author is too short.", "too-short")];

        await using (var context = _database.For("acme"))
        {
            var dry = (await Migrations(context).DryRunAsync(Quote, Ct))!;
            dry.Ok.ShouldBeFalse();
            dry.Contents.ShouldBe(1);
            var step = dry.Steps.ShouldHaveSingleItem();
            step.Samples.ShouldBe(1);
            step.Problems.ShouldHaveSingleItem().Subject.ShouldBe($"content {contentId:D}");

            var run = (await Migrations(context).RunAsync(Quote, "admin-1", Ct))!;
            run.State.ShouldBe(FieldMigrationRun.Stopped);
            run.PostsChanged.ShouldBe(0);
            run.DryRun!.Ok.ShouldBeFalse();
        }

        await using var check = _database.For("acme");
        (await check.Contents.SingleAsync(c => c.Id == contentId, Ct)).FieldVersion.ShouldBe(1);
        (await check.Posts.SingleAsync(p => p.Id == postId, Ct)).Working.Children[0].SchemaVersion.ShouldBe(1);
        _versions.DryRuns.ShouldBe([2, 2]); // the dry run asked for, and the run's own
    }

    [Fact]
    public async Task ARunMigratesContentsAndPostsWithRevisionsAndASecondRunChangesNothing()
    {
        var (postId, contentId) = await SeedAsync("acme");
        _versions.Steps[Quote] = [V2];

        await using (var context = _database.For("acme"))
        {
            var run = (await Migrations(context).RunAsync(Quote, "admin-1", Ct))!;
            run.State.ShouldBe(FieldMigrationRun.Completed);
            (run.ContentsScanned, run.ContentsChanged, run.PostsScanned, run.PostsChanged).ShouldBe((1, 1, 1, 1));
            run.DryRun!.Ok.ShouldBeTrue();
        }

        int revisions;
        await using (var check = _database.For("acme"))
        {
            var content = await check.Contents.Include(c => c.Revisions).SingleAsync(c => c.Id == contentId, Ct);
            content.FieldVersion.ShouldBe(2);
            content.Node.Content.GetProperty("author").GetString().ShouldBe("The coach");
            content.Revisions.Count.ShouldBe(2);
            var post = await check.Posts.Include(p => p.Revisions).SingleAsync(p => p.Id == postId, Ct);
            post.Working.Children[0].SchemaVersion.ShouldBe(2);
            post.Translations.ShouldHaveSingleItem().Nodes["q1"].Keys.ShouldBe(["author"]);
            post.Revisions.Select(r => r.Action).TakeLast(2).ShouldBe([Post.BeforeMigrationAction, Post.FieldsMigratedAction]);
            revisions = post.Revisions.Count;
        }

        await using (var context = _database.For("acme"))
        {
            var again = (await Migrations(context).RunAsync(Quote, "admin-1", Ct))!;
            again.State.ShouldBe(FieldMigrationRun.Completed);
            (again.ContentsChanged, again.PostsChanged).ShouldBe((0, 0));
            (again.ContentsScanned, again.PostsScanned).ShouldBe((1, 1));
        }
        await using var after = _database.For("acme");
        (await after.Posts.Include(p => p.Revisions).SingleAsync(p => p.Id == postId, Ct)).Revisions.Count.ShouldBe(revisions);
        (await after.FieldMigrationRuns.CountAsync(Ct)).ShouldBe(2);
    }

    [Fact]
    public async Task AStoppedRunGoesOnFromItsPlace()
    {
        var (first, _) = await SeedAsync("acme");
        var (second, _) = await SeedAsync("acme", "q2", firstOfTenant: false);
        _versions.Steps[Quote] = [V2];

        // A run that went through the contents and the first post, then stopped (a crash, a timeout).
        int runId;
        await using (var context = _database.For("acme"))
        {
            var stopped = FieldMigrationRun.Start(Quote, 2, "admin-1", Now);
            stopped.ContentsBatch(2, 0);
            stopped.ContentsFinished();
            stopped.PostsBatch(first, 1, 1);
            context.FieldMigrationRuns.Add(stopped);
            await context.SaveChangesAsync(Ct);
            runId = stopped.Id;
        }

        await using (var context = _database.For("acme"))
        {
            var run = (await Migrations(context).RunAsync(Quote, "admin-2", Ct))!;
            run.Id.ShouldBe(runId);
            run.State.ShouldBe(FieldMigrationRun.Completed);
            run.StartedBy.ShouldBe("admin-1");
            (run.PostsScanned, run.PostsChanged, run.ContentsScanned).ShouldBe((2, 2, 2));
        }

        await using var check = _database.For("acme");
        // The first post was behind the run's place: it was left as it was; the second one moved.
        (await check.Posts.SingleAsync(p => p.Id == first, Ct)).Working.Children[0].SchemaVersion.ShouldBe(1);
        (await check.Posts.SingleAsync(p => p.Id == second, Ct)).Working.Children[0].SchemaVersion.ShouldBe(2);
        // The contents phase was done: the contents were not gone through again.
        (await check.Contents.Select(c => c.FieldVersion).ToListAsync(Ct)).ShouldAllBe(v => v == 1);
    }

    [Fact]
    public async Task EachTenantsValuesAreItsOwn()
    {
        var (acme, _) = await SeedAsync("acme");
        var (globex, _) = await SeedAsync("globex");
        _versions.Steps[Quote] = [V2];

        await using (var context = _database.For("acme"))
            (await Migrations(context).RunAsync(Quote, "admin-1", Ct))!.PostsChanged.ShouldBe(1);

        await using var check = _database.For("globex");
        (await check.Posts.SingleAsync(p => p.Id == globex, Ct)).Working.Children[0].SchemaVersion.ShouldBe(1);
        (await check.FieldMigrationRuns.CountAsync(Ct)).ShouldBe(0);
    }

    [Fact]
    public async Task AFieldTheTenantDoesNotStoreIsNotFound()
    {
        await SeedAsync("acme");
        await using var context = _database.For("acme");
        (await Migrations(context).DryRunAsync("block.video", Ct)).ShouldBeNull();
        (await Migrations(context).RunAsync("block.video", "admin-1", Ct)).ShouldBeNull();
    }

    /// <summary>DynamicFields, faked: each field's steps; a dry run applies the spec and reports <see cref="Issues"/> per sample.</summary>
    private sealed class FakeVersions : IFieldVersionSource
    {
        public Dictionary<string, IReadOnlyList<FieldMigrationStep>> Steps { get; } = [];
        public IReadOnlyList<ContentIssue> Issues { get; set; } = [];
        public List<int> DryRuns { get; } = [];

        public Task<int?> LatestVersionAsync(string field, CancellationToken ct) =>
            Task.FromResult<int?>(Steps.TryGetValue(field, out var steps) && steps.Count > 0 ? steps.Max(s => s.Version) : 1);

        public Task<IReadOnlyList<FieldMigrationStep>> StepsAsync(string field, int latest, CancellationToken ct) =>
            Task.FromResult(Steps.GetValueOrDefault(field) ?? []);

        public Task<MigrationDryRunReport> DryRunAsync(string field, int toVersion, MigrationDryRun request, CancellationToken ct)
        {
            DryRuns.Add(toVersion);
            var samples = (request.Samples ?? []).Select(s =>
            {
                var migrated = FieldMigration.ApplyNode(request.Spec, toVersion, s);
                return new MigratedSample(migrated.Node, migrated.Report, Issues, []);
            }).ToList();
            return Task.FromResult(new MigrationDryRunReport(new ContentReport(true, [], []), samples));
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
