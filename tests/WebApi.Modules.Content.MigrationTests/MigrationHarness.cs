using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PipelineAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.Core.PressAggregate;
using soft.square.net.WebApi.Modules.Content.Core.WorkflowAggregate;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.ListPublished;

namespace soft.square.net.WebApi.Modules.Content.MigrationTests;

/// <summary>
/// One engine's migration set against a real database of that engine in Docker:
/// <list type="number">
/// <item>its model snapshot matches the model (no pending model changes; no database needed);</item>
/// <item>every migration applies to an empty database, in order;</item>
/// <item>a post with an empty body saves and reads back with an empty body (Oracle stores '' as NULL);</item>
/// <item>a post with a body longer than 2000 characters saves and reads back whole (Oracle's NVARCHAR2 limit);</item>
/// <item>the data step of <c>PostKindsAsFieldKeys</c> works both ways: down to the enum names, up to the field keys,
/// in the kind columns and in the stored JSON;</item>
/// <item>the data step of <c>UnitsAndCategories</c>: posts and contents keep their unit, a post its categories; down and
/// up again, a post's single category (<c>articles.CategoryId</c>) becomes its <c>post_categories</c> row and each category's
/// Arabic name starts as its English one;</item>
/// <item>the data step of <c>WorkItemStages</c>: down, a content in a stage that did not exist (in-progress) goes back to the
/// old start stage (draft); up, the old keys become the work-item states, in the contents and in a published pipeline
/// (rejected → returned in both);</item>
/// <item>the newsroom cutover: its queries translate, a create key is written once, and the clock's try-lock is held by
/// one at a time;</item>
/// <item>runs, content locks (racing changes of one lock), the workflow commands and the processing times: their
/// queries translate on this engine, a run belongs to one post and a command is recorded once;</item>
/// <item>the integration outbox and inbox tables exist (Content publishes and subscribes);</item>
/// <item>the data step of <c>ExistingNewsKeepSlugs</c>: a tenant that already published news gets an explicit
/// <c>{urlPrefix}/{slug}</c> pattern for news, a tenant with only unpublished news (or other kinds) gets none; down removes
/// only the seeded row an admin did not change;</item>
/// <item>the body migration (<c>BodyTree</c>'s data step, run by <see cref="BodyMigrationRunner"/>): a post's top contents
/// and its old body text go into one new body, its contents become a tree on this engine; a second run changes nothing;
/// the revert puts the post back and removes the contents it made;</item>
/// <item>every migration's Down runs (down to an empty schema), and every Up again.</item>
/// </list>
/// Without Docker the database tests are skipped.
/// </summary>
public abstract partial class MigrationHarness
{
    private static readonly DateTimeOffset Now = new(2026, 11, 26, 9, 0, 0, TimeSpan.Zero);

    /// <summary>Every kind has its version with the body: v4 (the post below is made on v3), taking block.body v1.</summary>
    private static readonly Func<string, Task<BodyMigration.Target?>> BodyKinds = _ => Task.FromResult<BodyMigration.Target?>(new(4, 1));

    /// <summary>The migration that turns the kinds into field keys (its id ends with this name on every engine).</summary>
    private const string KindsMigration = "_PostKindsAsFieldKeys";

    /// <summary>The migration of the post categories, the category names and the units.</summary>
    private const string UnitsMigration = "_UnitsAndCategories";

    /// <summary>The migration of the stage keys to the work-item states.</summary>
    private const string StagesMigration = "_WorkItemStages";

    /// <summary>The migration that keeps slug addresses for tenants that already published news.</summary>
    private const string NewsSlugsMigration = "_ExistingNewsKeepSlugs";

    private static readonly Guid Root = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Desk = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static string DeskPath => $"/{Root:N}/{Desk:N}";

    protected abstract DatabaseProvider Provider { get; }

    /// <summary>The engine's container (not started).</summary>
    protected abstract IDatabaseContainer CreateContainer();

    /// <summary>The connection string of the started container, for the module's database.</summary>
    protected virtual string ConnectionString(IDatabaseContainer container) => container.GetConnectionString();

    /// <summary>A connection string that is never opened (the model check needs none).</summary>
    protected abstract string OfflineConnection { get; }

    /// <summary>A table of the module (<c>articles</c>), quoted, with its schema or prefix.</summary>
    protected abstract string Table(string name);

    /// <summary>A column or alias, quoted.</summary>
    protected abstract string Column(string name);

    /// <summary>Whether the container's user may take the platform's advisory lock.</summary>
    protected virtual bool CanLock => true;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void TheModelSnapshotMatchesTheModel()
    {
        using var context = Context(OfflineConnection);

        context.Database.HasPendingModelChanges().ShouldBeFalse($"{Provider}: the model has changes no migration has: add one.");
    }

    [Fact]
    public async Task AppliesEveryMigrationAndMapsTheKindsBothWays()
    {
        await using var container = await StartAsync();
        var connection = ConnectionString(container);

        // 1. Every migration, from an empty database.
        await using (var context = Context(connection))
        {
            var all = context.Database.GetMigrations().ToList();
            all.Count.ShouldBeGreaterThan(1);
            await context.Database.MigrateAsync(Ct);
            (await context.Database.GetAppliedMigrationsAsync(Ct)).ShouldBe(all);
            (await context.Database.GetPendingMigrationsAsync(Ct)).ShouldBeEmpty();
        }

        // 2. Posts and contents of the new kinds, in two categories and a unit; they read back through EF.
        await SeedAsync(connection);
        await using (var context = Context(connection))
        {
            var post = await context.Posts.AsNoTracking().SingleAsync(Ct);
            post.Body.ShouldBe("");
            post.Categories.ShouldBe(["politics", "economy"]);
            post.UnitId.ShouldBe(Desk);
            post.UnitPath.ShouldBe(DeskPath);
            post.Scopes.ShouldContain($"unit:{Root:N}");
            var content = await context.Contents.AsNoTracking().SingleAsync(Ct);
            content.UnitId.ShouldBe(Desk);
            content.Scopes.ShouldContain($"section:{Desk:N}");
            (await context.Categories.AsNoTracking().SingleAsync(c => c.Id == "politics", Ct)).NameAr.ShouldBe("السياسة");
            (await Count(context, "integration_outbox")).ShouldBe(0);
            (await Count(context, "integration_inbox")).ShouldBe(0);
        }

        // 2b. The stage keys: down to before WorkItemStages (in-progress is the old start stage, draft), up again (assigned).
        await using (var context = Context(connection))
        {
            (await Scalar(context, "contents", "Stage")).ShouldBe("in-progress");
            await context.GetService<IMigrator>().MigrateAsync(Before(context, StagesMigration), Ct);
            (await Scalar(context, "contents", "Stage")).ShouldBe("draft");
        }
        await using (var context = Context(connection))
        {
            await context.Database.MigrateAsync(Ct);
            (await Scalar(context, "contents", "Stage")).ShouldBe("assigned");
        }
        // ... and with a pipeline Elsa published with the old keys: both its definition and the content's stage are renamed.
        await using (var context = Context(connection))
        {
            await context.GetService<IMigrator>().MigrateAsync(Before(context, StagesMigration), Ct);
            context.Pipelines.Add(Pipeline.Create(LegacyPipeline, "elsa", Now));
            await context.SaveChangesAsync(Ct);
            var sql = $"UPDATE {Table("contents")} SET {Column("Stage")} = 'rejected'"; // names only, from this class
            await context.Database.ExecuteSqlRawAsync(sql, Ct);
        }
        await using (var context = Context(connection))
        {
            await context.Database.MigrateAsync(Ct);
            (await Scalar(context, "contents", "Stage")).ShouldBe("returned");
            var json = await Scalar(context, "pipelines", "DefinitionJson");
            json.ShouldNotContain("\"rejected\"");
            json.ShouldNotContain("\"draft\"");
            var pipeline = (await context.Pipelines.AsNoTracking().SingleAsync(Ct)).Definition;
            pipeline.StartStage.ShouldBe("assigned");
            pipeline.Stages.Select(s => s.Key).ShouldBe(["assigned", "submitted", "accepted", "returned"]);
            pipeline.Action("reject").To.ShouldBe("returned");
            pipeline.Validate();
        }

        // 3. Down to the step before the units migration, and up again: the primary category becomes the post's row of
        // post_categories (the others were in the dropped table), and the Arabic names start as the English ones.
        await using (var context = Context(connection))
        {
            var all = context.Database.GetMigrations().ToList();
            var units = all.FindIndex(m => m.EndsWith(UnitsMigration, StringComparison.Ordinal));
            units.ShouldBeGreaterThan(0, "the units migration exists");
            await context.GetService<IMigrator>().MigrateAsync(all[units - 1], Ct);
            (await Scalars(context, "categories", "Name")).Order().ShouldBe(["Economy", "Politics"]);
        }
        await using (var context = Context(connection))
        {
            await context.Database.MigrateAsync(Ct);
            (await Scalars(context, "post_categories", "CategoryId")).ShouldBe(["politics"]);
            (await Scalars(context, "categories", "NameAr")).Order().ShouldBe(["Economy", "Politics"]);
            var post = await context.Posts.AsNoTracking().SingleAsync(Ct);
            post.Categories.ShouldBe(["politics"]);
            post.PrimaryCategoryId.ShouldBe("politics");
            post.UnitId.ShouldBeNull();
            (await context.Categories.AsNoTracking().SingleAsync(c => c.Id == "politics", Ct)).NameEn.ShouldBe("Politics");
        }

        // 4. Down to the enum names (the step before the kinds migration).
        string previous;
        await using (var context = Context(connection))
        {
            var all = context.Database.GetMigrations().ToList();
            var kinds = all.FindIndex(m => m.EndsWith(KindsMigration, StringComparison.Ordinal));
            kinds.ShouldBeGreaterThan(0, "the kinds migration exists");
            previous = all[kinds - 1];
            await context.GetService<IMigrator>().MigrateAsync(previous, Ct);
        }
        await using (var context = Context(connection))
        {
            (await Scalar(context, "articles", "Type")).ShouldBe("Video");
            (await Scalar(context, "contents", "PostKind")).ShouldBe("PhotoStory");
            var document = await Scalar(context, "articles", "DocumentJson");
            document.ShouldContain("\"postKind\":\"PhotoStory\"");
            document.ShouldNotContain("post.photo-story");
            (await Scalar(context, "contents", "ValuesJson")).ShouldContain("\"postKind\":\"PhotoStory\"");
            (await Scalar(context, "content_revisions", "ValuesJson")).ShouldContain("\"postKind\":\"PhotoStory\"");
        }

        // 5. Up again: the enum names become field keys.
        await using (var context = Context(connection))
        {
            await context.Database.MigrateAsync(Ct);
            (await Scalar(context, "articles", "Type")).ShouldBe(PostKinds.Video);
            (await Scalar(context, "contents", "PostKind")).ShouldBe(PostKinds.PhotoStory);
            (await Scalar(context, "articles", "DocumentJson")).ShouldContain($"\"postKind\":\"{PostKinds.PhotoStory}\"");
            (await Scalar(context, "contents", "ValuesJson")).ShouldContain($"\"postKind\":\"{PostKinds.PhotoStory}\"");
            (await Scalar(context, "content_revisions", "ValuesJson")).ShouldContain($"\"postKind\":\"{PostKinds.PhotoStory}\"");

            var post = await context.Posts.AsNoTracking().SingleAsync(Ct);
            post.PostKind.ShouldBe(PostKinds.Video);
            post.Root.SchemaId.ShouldBe("post.video");
            var content = await context.Contents.AsNoTracking().SingleAsync(Ct);
            content.Node.PostKind.ShouldBe(PostKinds.PhotoStory);
        }

        // 5b. A long body (more than Oracle's 2000-character NVARCHAR2) saves and reads back whole; it stays for step 6.
        var longBody = string.Concat(Enumerable.Repeat("نص طويل ", 625)); // 5000 characters
        await using (var context = Context(connection))
        {
            var politics = await context.Categories.SingleAsync(c => c.Id == "politics", Ct);
            context.Add(Post.Create("owner-1", politics, "A long one", longBody, Now));
            await context.SaveChangesAsync(Ct);
        }
        await using (var context = Context(connection))
            (await context.Posts.AsNoTracking().SingleAsync(p => p.Title == "A long one", Ct)).Body.ShouldBe(longBody);

        // 5c. The newsroom cutover: its queries on this engine, a create key written once, and the clock's lock.
        await CutoverAsync(connection);

        // 5d. The public addresses: their queries translate on this engine, and the backfill records them.
        await AddressesAsync(connection);

        // 5e. Runs, content locks, the workflow commands and the processing times.
        await WorkflowAsync(connection);

        // 5f. Tenants that already published news keep their slug addresses (opt in to dated ones).
        await ExistingNewsAsync(connection);

        // 5g. The body migration: wrap, again (nothing), revert.
        await BodyTreeAsync(connection);
        await PostRevisionsAsync(connection);

        // 6. Every Down, then every Up again.
        await using (var context = Context(connection))
        {
            await context.GetService<IMigrator>().MigrateAsync(Migration.InitialDatabase, Ct);
            (await context.Database.GetAppliedMigrationsAsync(Ct)).ShouldBeEmpty();
            await context.Database.MigrateAsync(Ct);
            (await context.Database.GetPendingMigrationsAsync(Ct)).ShouldBeEmpty();
        }
    }

    /// <summary>
    /// Post revisions (R1): a working revision per change of the title, the root or the contents' shape, and one per
    /// publication; a large document (an NCLOB on Oracle) reads back whole, and the revision rows are never loaded with a post.
    /// </summary>
    private async Task PostRevisionsAsync(string connection)
    {
        const string tenant = "revisions";
        var window = TimeSpan.FromMinutes(10);
        int postId;
        var text = string.Concat(Enumerable.Repeat("كلمة word ", 900)); // well past 4000 characters
        await using (var context = Context(connection, tenant))
        {
            var politics = await context.Categories.IgnoreQueryFilters().AsNoTracking().FirstAsync(c => c.Id == "politics", Ct);
            var a = ContentItem.Create("owner-1", politics.PressId, politics.Id, null, new PostNode("p1", PostKinds.News, "block.paragraph", 1,
                JsonSerializer.SerializeToElement(new { text }), JsonSerializer.SerializeToElement(new { }), []), "assigned", Now);
            context.Contents.Add(a);
            var root = PostDocument.NewRoot(PostKinds.News, 3, hasHeadline: true, "First");
            var post = Post.Create("owner-1", politics, "First", "", Now, PostKinds.News,
                PostComposition.Working(root, [a.Id], new Dictionary<Guid, ContentItem> { [a.Id] = a }), [new ContentRef(a.Id)]);
            context.Add(post);
            await context.SaveChangesAsync(Ct);
            postId = post.Id;
        }
        await using (var context = Context(connection, tenant))
        {
            var post = await context.Posts.Include(p => p.ContentLinks).SingleAsync(p => p.Id == postId, Ct);
            post.Revisions.ShouldBeEmpty(); // not loaded with the post
            post.EditByOwner("owner-1", "Second", "", Now.AddMinutes(1), window);
            post.Submit("owner-1", Now.AddMinutes(2)); // a step: no revision
            await context.SaveChangesAsync(Ct);
        }
        await using (var context = Context(connection, tenant))
        {
            var rows = await context.PostRevisions.AsNoTracking().Where(r => r.PostId == postId).OrderBy(r => r.Revision).ToListAsync(Ct);
            rows.Select(r => (r.Revision, r.Action, r.Title, r.State)).ShouldBe([(1, "created", "First", PostState.Draft), (2, "edited", "Second", PostState.Draft)]);
            rows[0].Document.Children.Single().Content.GetProperty("text").GetString().ShouldBe(text);
            rows[0].Contents!.Single().ContentId.ShouldNotBe(Guid.Empty);
            var post = await context.Posts.AsNoTracking().SingleAsync(p => p.Id == postId, Ct);
            post.Revision.ShouldBe(2);
            post.RevisionKey.ShouldBe(PostRevision.KeyOf(rows[1].Title, rows[1].Document));
        }
    }

    private async Task BodyTreeAsync(string connection)
    {
        const string tenant = "bodies";
        int postId;
        Guid first, second;
        await using (var context = Context(connection, tenant))
        {
            var politics = await context.Categories.IgnoreQueryFilters().AsNoTracking().FirstAsync(c => c.Id == "politics", Ct);
            static PostNode Paragraph(string id, string text) => new(id, PostKinds.News, "block.paragraph", 1,
                JsonSerializer.SerializeToElement(new { text }), JsonSerializer.SerializeToElement(new { }), []);
            var a = ContentItem.Create("owner-1", politics.PressId, politics.Id, null, Paragraph("p1", "First"), "assigned", Now);
            var b = ContentItem.Create("owner-1", politics.PressId, politics.Id, null, Paragraph("p2", "Second"), "assigned", Now);
            context.Contents.AddRange(a, b);
            var root = PostDocument.NewRoot(PostKinds.News, 3, hasHeadline: true, "Wrapped");
            var document = PostComposition.Working(root, [a.Id, b.Id], new Dictionary<Guid, ContentItem> { [a.Id] = a, [b.Id] = b });
            var post = Post.Create("owner-1", politics, "Wrapped", "The old body", Now, PostKinds.News, document, [new ContentRef(a.Id), new ContentRef(b.Id)]);
            context.Add(post);
            await context.SaveChangesAsync(Ct);
            (postId, first, second) = (post.Id, a.Id, b.Id);
        }

        await using (var context = Context(connection, tenant))
        {
            var dry = await BodyMigrationRunner.MigrateAsync(context, BodyKinds, Now, dryRun: true, Ct);
            dry.Posts.ShouldBe([postId]);
            (await context.PostBodyBackups.CountAsync(Ct)).ShouldBe(0);
            (await BodyMigrationRunner.MigrateAsync(context, BodyKinds, Now, dryRun: false, Ct)).Posts.ShouldBe([postId]);
        }
        await using (var context = Context(connection, tenant))
        {
            var post = await context.Posts.AsNoTracking().Include(p => p.ContentLinks).SingleAsync(p => p.Id == postId, Ct);
            post.Body.ShouldBe("");
            var links = post.Contents;
            links.Count.ShouldBe(4);
            var body = links[0];
            body.ParentId.ShouldBeNull();
            links.Skip(1).ShouldAllBe(l => l.ParentId == body.ContentId);
            links.Select(l => l.ContentId).Skip(2).ShouldBe([first, second]);
            var made = await context.Contents.AsNoTracking().Where(c => c.Id == body.ContentId || c.Id == links[1].ContentId).ToListAsync(Ct);
            made.Single(c => c.Id == body.ContentId).FieldKey.ShouldBe("block.body");
            made.Single(c => c.Id == links[1].ContentId).Node.Content.GetProperty("text").GetString().ShouldBe("The old body");
            var working = post.Working;
            working.Children.ShouldHaveSingleItem().SchemaId.ShouldBe("block.body");
            working.Children[0].Children.Select(c => c.NodeId).ShouldBe(["body-text", "p1", "p2"]);
            post.SchemaVersion.ShouldBe(4); // the kind's version with the body
            working.SchemaVersion.ShouldBe(4);
            (await context.PostBodyBackups.AsNoTracking().SingleAsync(Ct)).PostId.ShouldBe(postId);
            // Again: nothing to do.
            (await BodyMigrationRunner.MigrateAsync(context, BodyKinds, Now, dryRun: false, Ct)).Changed.ShouldBe(0);
        }
        await using (var context = Context(connection, tenant))
            (await BodyMigrationRunner.RevertAsync(context, Now, Ct)).Posts.ShouldBe([postId]);
        await using (var context = Context(connection, tenant))
        {
            var post = await context.Posts.AsNoTracking().Include(p => p.ContentLinks).SingleAsync(p => p.Id == postId, Ct);
            post.Body.ShouldBe("The old body");
            post.Contents.Select(l => l.ContentId).ShouldBe([first, second]);
            post.Contents.ShouldAllBe(l => l.ParentId == null && !l.InTray);
            post.Working.Children.Select(c => c.NodeId).ShouldBe(["p1", "p2"]);
            post.SchemaVersion.ShouldBe(3);
            (await context.Contents.CountAsync(Ct)).ShouldBe(2);
            (await context.PostBodyBackups.AsNoTracking().SingleAsync(Ct)).RevertedAt.ShouldNotBeNull();
            // A reverted post is wrapped again by a later run (after a fix), and its new backup replaces the reverted one.
            (await BodyMigrationRunner.MigrateAsync(context, BodyKinds, Now, dryRun: false, Ct)).Posts.ShouldBe([postId]);
        }
        await using (var context = Context(connection, tenant))
        {
            var backup = await context.PostBodyBackups.AsNoTracking().SingleAsync(Ct);
            backup.RevertedAt.ShouldBeNull();
            (await context.Posts.AsNoTracking().SingleAsync(p => p.Id == postId, Ct)).Body.ShouldBe("");
            (await BodyMigrationRunner.MigrateAsync(context, BodyKinds, Now, dryRun: false, Ct)).Changed.ShouldBe(0);
        }
    }

    private async Task ExistingNewsAsync(string connection)
    {
        // The posts are made with today's model (so on today's schema), then the schema goes back to before the migration:
        // later migrations add columns that the model needs.
        await using (var context = Context(connection))
            await context.Database.MigrateAsync(Ct);

        // acme published news (its first publish date is all that says so); globex has only a draft of news; initech
        // published an article, not news.
        Category politics;
        await using (var context = Context(connection))
            politics = await context.Categories.AsNoTracking().SingleAsync(c => c.Id == "politics", Ct);
        async Task<int> AddAsync(string tenant, string title, string kind, bool published)
        {
            await using var context = Context(connection, tenant);
            var post = Post.Create("owner-1", politics, title, "A body", Now, kind);
            context.Add(post);
            await context.SaveChangesAsync(Ct);
            if (published)
                await context.Posts.Where(p => p.Id == post.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.FirstPublishedAt, (DateTimeOffset?)Now), Ct);
            return post.Id;
        }
        await AddAsync("acme", "Old news", PostKinds.News, published: true);
        await AddAsync("acme", "News draft", PostKinds.News, published: false);
        await AddAsync("globex", "Draft news", PostKinds.News, published: false);
        await AddAsync("initech", "An article", PostKinds.Article, published: true);
        await using (var context = Context(connection))
            await context.GetService<IMigrator>().MigrateAsync(Before(context, NewsSlugsMigration), Ct);

        await using (var context = Context(connection))
        {
            await context.Database.MigrateAsync(Ct);
            var row = (await context.PostKindUrls.IgnoreQueryFilters().AsNoTracking().ToListAsync(Ct)).ShouldHaveSingleItem();
            row.TenantId.ShouldBe("acme");
            row.Kind.ShouldBe(PostKinds.News);
            row.Pattern.ShouldBe(UrlPatterns.Default);
            row.Version.ShouldBe(1);
            row.UpdatedBy.ShouldBe("content:existing-news");
        }

        // Down removes the seeded row; up seeds it again. A row an admin changed since stays on the way down.
        await using (var context = Context(connection))
        {
            await context.GetService<IMigrator>().MigrateAsync(Before(context, NewsSlugsMigration), Ct);
            (await context.PostKindUrls.IgnoreQueryFilters().CountAsync(Ct)).ShouldBe(0);
            await context.Database.MigrateAsync(Ct);
        }
        await using (var context = Context(connection))
        {
            var row = await context.PostKindUrls.SingleAsync(Ct);
            row.Set(UrlPatterns.Dated, "admin", Now);
            await context.SaveChangesAsync(Ct);
            await context.GetService<IMigrator>().MigrateAsync(Before(context, NewsSlugsMigration), Ct);
        }
        await using (var context = Context(connection))
        {
            (await context.PostKindUrls.AsNoTracking().SingleAsync(Ct)).Pattern.ShouldBe(UrlPatterns.Dated);
            await context.Database.MigrateAsync(Ct); // the admin's row is there: nothing is seeded over it
            (await context.PostKindUrls.IgnoreQueryFilters().AsNoTracking().SingleAsync(Ct)).Pattern.ShouldBe(UrlPatterns.Dated);
        }
    }

    private async Task WorkflowAsync(string connection)
    {
        int postId;
        Guid contentId;
        var project = Guid.NewGuid();
        var lifetime = TimeSpan.FromMinutes(30);
        await using (var context = Context(connection))
        {
            // The earlier posts have no run: many nulls in the unique index.
            (await context.Posts.CountAsync(p => p.RunId == null, Ct)).ShouldBeGreaterThan(1);
            var content = await context.Contents.SingleAsync(Ct);
            contentId = content.Id;
            content.SetDue("elsa-workflows", Now.AddHours(4), Now);
            content.TakeLock("writer-1", "run-1", Now, lifetime);
            var category = await context.Categories.SingleAsync(c => c.Id == "politics", Ct);
            var post = Post.Create("owner-1", category, "A run's post", "", Now, contents: [new ContentRef(contentId)]);
            post.FollowWorkflowProject(project, ended: false);
            post.BindRun("elsa-workflows", "run-1", project, Now);
            context.Add(post);
            var store = new ContentStore(context);
            store.Add(WorkflowSettings.Create(true, "admin", Now));
            store.Add(SectionProcessingTime.Create("daily", Desk, 90, "chief", Now));
            await store.SaveChangesAsync(Ct);
            postId = post.Id;
        }
        await using (var context = Context(connection))
        {
            var store = new ContentStore(context);
            (await store.WorkflowSettingsAsync(Ct))!.CommandsOnly.ShouldBeTrue();
            (await store.SectionTimesAsync("daily", Ct)).ShouldHaveSingleItem().Minutes.ShouldBe(90);
            (await store.LockingRunAsync(contentId, null, null, Ct)).ShouldBe("run-1");
            (await store.IsRunContentAsync(contentId, null, Ct)).ShouldBeTrue();
            (await store.LockedByAsync("writer-1", Ct)).ShouldHaveSingleItem().DueAt.ShouldBe(Now.AddHours(4));
            (await store.LockedByRunAsync("run-1", Ct)).ShouldHaveSingleItem();
            (await store.LockedAsync(Ct)).ShouldHaveSingleItem();
            (await store.ExpiredLockIdsAsync(Now.AddMinutes(29), 10, Ct)).ShouldBeEmpty();
            (await store.ExpiredLockIdsAsync(Now.AddMinutes(31), 10, Ct)).ShouldBe([contentId]);
        }
        // Of two racing changes of one lock, one loses.
        await using (var first = Context(connection))
        await using (var second = Context(connection))
        {
            var a = await first.Contents.SingleAsync(Ct);
            var b = await second.Contents.SingleAsync(Ct);
            a.ReleaseLock("writer-1", "released", Now);
            b.RefreshLock("writer-1", Now.AddMinutes(1), lifetime);
            await first.SaveChangesAsync(Ct);
            await Should.ThrowAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync(Ct));
        }
        // A command is recorded once; a run belongs to one post.
        WorkflowCommandRecord Record() => new(postId, "cmd-1", "hash", "run-1", "mark-processed", null, "elsa-workflows", null, null, Now);
        await using (var context = Context(connection))
            (await new ContentStore(context).SaveCommandAsync(Record(), Ct)).ShouldBeTrue();
        await using (var context = Context(connection))
            (await new ContentStore(context).SaveCommandAsync(Record(), Ct)).ShouldBeFalse();
        await using (var context = Context(connection))
        {
            var otherProject = Guid.NewGuid();
            var category = await context.Categories.SingleAsync(c => c.Id == "politics", Ct);
            var twin = Post.Create("owner-1", category, "The same run", "", Now);
            twin.FollowWorkflowProject(otherProject, ended: false);
            twin.BindRun("elsa-workflows", "run-1", otherProject, Now);
            context.Add(twin);
            await Should.ThrowAsync<DbUpdateException>(() => context.SaveChangesAsync(Ct));
        }
        // A schedule a killed run left is kept, and neither due query returns it.
        await using (var context = Context(connection))
        {
            var post = await context.Posts.SingleAsync(p => p.Id == postId, Ct);
            post.Schedule("desk-1", Now.AddHours(1), Now, new Dictionary<Guid, int> { [contentId] = 1 }, "news", byRun: true);
            await context.SaveChangesAsync(Ct);
        }
        await using (var context = Context(connection))
        {
            var posts = new EfRepository<Post>(context);
            var later = Now.AddHours(2);
            (await posts.ListAsync(new DueScheduledSpec(later), Ct)).ShouldContain(p => p.Id == postId);
            (await posts.ListAsync(new DuePostIdsSpec(later, withPrefix: true, 0, 100), Ct)).ShouldContain(postId);
            var post = await context.Posts.SingleAsync(p => p.Id == postId, Ct);
            post.NoteRunKilled(Now);
            await context.SaveChangesAsync(Ct);
            (await posts.ListAsync(new DueScheduledSpec(later), Ct)).ShouldNotContain(p => p.Id == postId);
            (await posts.ListAsync(new DuePostIdsSpec(later, withPrefix: true, 0, 100), Ct)).ShouldNotContain(postId);
        }
    }

    private async Task AddressesAsync(string connection)
    {
        int id;
        await using (var context = Context(connection))
        {
            var category = await context.Categories.SingleAsync(c => c.Id == "politics", Ct);
            var post = Post.Create("owner-1", category, "Addressed", "A body", Now);
            post.Edit(PostEditor.Owner, "owner-1", Now, TimeSpan.Zero,
                new PostChange(Slugs: new Dictionary<string, string> { ["ar"] = "الميزانية", ["en"] = "budget" }));
            post.Submit("owner-1", Now);
            post.Assign("manager-1", "reviewer-1", Now);
            post.Approve("reviewer-1", Now);
            context.Add(post);
            await context.SaveChangesAsync(Ct);
            post.Publish("desk-1", Now, urlPrefix: "ar/news");
            await context.SaveChangesAsync(Ct);
            id = post.Id;
        }
        await using (var context = Context(connection))
        {
            var store = new ContentStore(context);
            (await store.AddressesWithSlugsAsync(["الميزانية", "budget"], Ct)).Select(a => a.Path).Order(StringComparer.Ordinal)
                .ShouldBe(["/ar/news/budget", "/ar/news/الميزانية"]);
            (await store.SlugOwnerAsync("ar", "الميزانية", exceptPostId: 0, Ct)).ShouldBe(id);
            (await store.WritersAsync([new PublishedPin(Guid.NewGuid(), 1)], Ct)).ShouldBeEmpty();
            var posts = new EfRepository<Post>(context);
            (await posts.CountAsync(new PublishedCountSpec("ar/news"), Ct)).ShouldBe(1);
            var page = await posts.ListAsync(new PublishedPageSpec("ar/news", 0, 10), Ct);
            page.ShouldHaveSingleItem().CanonicalPath(["en"]).ShouldBe("/ar/news/budget");
        }
        await using (var context = Context(connection))
            await context.PostAddresses.ExecuteDeleteAsync(Ct);
        await using (var context = Context(connection))
            (await ContentBackfill.RecordAddressesAsync(context, Ct)).ShouldBe(1);
        await using (var context = Context(connection))
            (await Count(context, "post_addresses")).ShouldBe(2);
    }

    private async Task CutoverAsync(string connection)
    {
        int postId;
        string publicId;
        await using (var context = Context(connection))
        {
            var post = await context.Posts.SingleAsync(p => p.Title == "A long one", Ct);
            (postId, publicId) = (post.Id, post.PublicId);
            post.FollowWorkflowProject(Guid.NewGuid(), ended: false).ShouldBeTrue();
            post.Submit("owner-1", Now);
            post.Assign("manager-1", "reviewer-1", Now);
            post.CheckReviewer("content:clock", holdsReviewRight: false, Now, TimeSpan.FromMinutes(10));
            var category = await context.Categories.SingleAsync(c => c.Id == "politics", Ct);
            foreach (var (title, prefix) in new[] { ("Kept prefix", (string?)"ar/news"), ("No prefix", null) })
            {
                var scheduled = Post.Create("owner-1", category, title, "A body", Now);
                scheduled.Submit("owner-1", Now);
                scheduled.Assign("manager-1", "reviewer-1", Now);
                scheduled.Approve("reviewer-1", Now);
                scheduled.Schedule("desk-1", Now.AddHours(1), Now, urlPrefix: prefix);
                context.Add(scheduled);
            }
            context.Add(new PostCreateKey("newsroom:7", "owner-1", post.Id, Now));
            await context.SaveChangesAsync(Ct);
        }
        await using (var context = Context(connection))
        {
            var store = new ContentStore(context);
            (await store.CreateKeyAsync(PostCreateKey.Hash("newsroom:7"), Ct))!.Value.ShouldBe((postId, "owner-1"));
            (await store.IsWorkflowContentAsync(Guid.NewGuid(), publicId, Ct)).ShouldBeTrue();
            (await store.IsWorkflowContentAsync(Guid.NewGuid(), null, Ct)).ShouldBeFalse();
            (await new EfRepository<Post>(context).ListAsync(new InReviewPostIdsSpec(0, 10), Ct)).ShouldBe([postId]);
            var kept = await context.Posts.AsNoTracking().SingleAsync(p => p.Title == "Kept prefix", Ct);
            var bare = await context.Posts.AsNoTracking().SingleAsync(p => p.Title == "No prefix", Ct);
            kept.ScheduledUrlPrefix.ShouldBe("ar/news");
            var posts = new EfRepository<Post>(context);
            (await posts.ListAsync(new DuePostIdsSpec(Now.AddHours(2), withPrefix: true, 0, 10), Ct)).ShouldBe([kept.Id]);
            (await posts.ListAsync(new DuePostIdsSpec(Now.AddHours(2), withPrefix: false, 0, 10), Ct)).ShouldBe([bare.Id]);
            (await posts.ListAsync(new DuePostIdsSpec(Now, withPrefix: true, 0, 10), Ct)).ShouldBeEmpty();
            var post = await context.Posts.AsNoTracking().SingleAsync(p => p.Id == postId, Ct);
            post.ReviewerAwaySince.ShouldBe(Now);
            post.IsWorkflowManaged.ShouldBeTrue();
        }
        await using (var context = Context(connection))
        {
            context.Add(new PostCreateKey("newsroom:7", "owner-2", postId, Now));
            await Should.ThrowAsync<DbUpdateException>(() => context.SaveChangesAsync(Ct));
        }

        if (!CanLock) return;
        var adapter = DatabaseProviderAdapter.For(Provider);
        var locking = adapter.LockConnectionString(connection, connection);
        await using (var held = await adapter.TryLockAsync(locking, "content_tests:content:clock", Ct))
        {
            held.ShouldNotBeNull();
            (await adapter.TryLockAsync(locking, "content_tests:content:clock", Ct)).ShouldBeNull("another replica holds the tick");
        }
        await using var again = await adapter.TryLockAsync(locking, "content_tests:content:clock", Ct);
        again.ShouldNotBeNull();
    }

    /// <summary>
    /// A post of kind post.video with an empty body, whose document has one photo-story node, and a content of that node
    /// (one row each); the post is in two categories of its press and in a unit, the content in the same unit.
    /// </summary>
    private async Task SeedAsync(string connection)
    {
        await using var context = Context(connection);
        var press = Press.Create("daily", "Daily");
        var category = Category.Create("politics", "daily", "Politics", "السياسة");
        var economy = Category.Create("economy", "daily", "Economy");
        var node = new PostNode("n1", PostKinds.PhotoStory, "block.paragraph", 1, Json("""{ "text": "One" }"""), Json("{}"), []);
        var content = ContentItem.Create("owner-1", "daily", "politics", null, node, "in-progress", Now);
        content.ChangeUnit("workflow", Desk, DeskPath, Now);
        var document = new PostDocument("post.video", 1, Json("""{ "headline": "A title" }"""), Json("{}"), [node]);
        // An empty body, as a document-only post has (Oracle stores it as NULL).
        var post = Post.Create("owner-1", category, "A title", "", Now, PostKinds.Video, document, otherCategories: [economy]);
        post.ChangeUnit("workflow", Desk, DeskPath, Now);
        context.AddRange(press, category, economy, content, post);
        await context.SaveChangesAsync(Ct);
    }

    /// <summary>The migration just before the one whose id ends with <paramref name="name"/>.</summary>
    private static string Before(ContentDbContext context, string name)
    {
        var all = context.Database.GetMigrations().ToList();
        var index = all.FindIndex(m => m.EndsWith(name, StringComparison.Ordinal));
        index.ShouldBeGreaterThan(0, $"the migration {name} exists");
        return all[index - 1];
    }

    /// <summary>The first built-in pipeline, as Elsa may have published it before the stages were renamed.</summary>
    private static PipelineDefinition LegacyPipeline { get; } = new("newsroom", "draft",
    [
        new("draft", StageKind.Work, ["assignee"]),
        new("desk", StageKind.Review, ["content.publish"]),
        new("accepted", StageKind.Accepted, ["content.publish"], OnEdit: "desk"),
        new("rejected", StageKind.Work, ["assignee"])
    ],
    [
        new("submit", ["draft", "rejected"], "desk", ["assignee"]),
        new("accept", ["desk"], "accepted", ["content.publish"], Pins: true),
        new("reject", ["desk", "accepted"], "rejected", ["content.publish", "content.return"], RequiresNote: true),
        new("reopen", ["accepted"], "desk", ["content.publish"])
    ]);

    /// <summary>The values of a column of a table, every row.</summary>
    private async Task<List<string>> Scalars(ContentDbContext context, string table, string column)
    {
        var sql = $"SELECT {Column(column)} AS {Column("Value")} FROM {Table(table)}"; // names only, from this class
        return await context.Database.SqlQueryRaw<string>(sql).ToListAsync(Ct);
    }

    /// <summary>The number of rows of a table.</summary>
    private Task<int> Count(ContentDbContext context, string table)
    {
        var sql = $"SELECT COUNT(*) AS {Column("Value")} FROM {Table(table)}"; // names only, from this class
        return context.Database.SqlQueryRaw<int>(sql).SingleAsync(Ct);
    }

    /// <summary>The value of a column of a table that holds one row (the seed's).</summary>
    private Task<string> Scalar(ContentDbContext context, string table, string column)
    {
        var sql = $"SELECT {Column(column)} AS {Column("Value")} FROM {Table(table)}"; // names only, from this class
        return context.Database.SqlQueryRaw<string>(sql).SingleAsync(Ct);
    }

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private async Task<IDatabaseContainer> StartAsync()
    {
        IDatabaseContainer container;
        try
        {
            container = CreateContainer();
            await container.StartAsync(Ct);
        }
        catch (Exception e) when (e is DockerUnavailableException || e.InnerException is DockerUnavailableException)
        {
            Assert.Skip($"{Provider}: Docker is not available ({e.Message}).");
            throw; // not reached
        }
        return container;
    }

    /// <summary>A context on <paramref name="connection"/> with this engine's migration set, as the platform builds it.</summary>
    private ContentDbContext Context(string connection, string tenant = "acme")
    {
        var services = new ServiceCollection();
        services.AddScoped<DomainEventDispatcher>();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        var provider = services.BuildServiceProvider().CreateScope().ServiceProvider;

        var options = new DbContextOptionsBuilder<ContentDbContext>();
        DatabaseProviderAdapter.For(Provider).Use(options, connection, "content_tests");
        options.ReplaceService<IMigrationsAssembly, ProviderMigrationsAssembly>();
        options.UseApplicationServiceProvider(provider);
        return new ContentDbContext(options.Options, new TestTenant(tenant));
    }

    private sealed class TestTenant(string id) : ITenantContext
    {
        public TenantInfo? Tenant { get; } = new(id, id, TenantStatus.Active, [], "", "content_tests");
        public string? ResolvedBy => "test";
    }
}
