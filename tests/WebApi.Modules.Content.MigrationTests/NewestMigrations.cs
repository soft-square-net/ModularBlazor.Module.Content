using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using soft.square.net.WebApi.Modules.Content.Core.MigrationAggregate;

namespace soft.square.net.WebApi.Modules.Content.MigrationTests;

public abstract partial class MigrationHarness
{
    /// <summary>The post's checked tree (proposal #24).</summary>
    private const string CheckedTreeMigration = "_PostCheckedTree";

    /// <summary>The field-version migration runs (proposal #22).</summary>
    private const string RunsMigration = "_FieldMigrationRuns";

    /// <summary>
    /// The upgrade path of the two newest migrations: a database with a post, at the schema before them, takes both;
    /// the post gets an empty checked tree that a long one (an NCLOB on Oracle) then fills; a run with long JSON reads
    /// back; Down with rows present, then Up again.
    /// </summary>
    [Fact]
    public async Task UpgradesAPopulatedDatabaseWithTheCheckedTreeAndTheRuns()
    {
        await using var container = await StartAsync();
        var connection = ConnectionString(container);

        await using (var context = Context(connection))
            await context.Database.MigrateAsync(Ct);
        await SeedAsync(connection);

        // Back to the schema before both (the previous release), with the post in place.
        await using (var context = Context(connection))
        {
            var before = Before(context, CheckedTreeMigration);
            await context.GetService<IMigrator>().MigrateAsync(before, Ct);
            (await context.Database.GetAppliedMigrationsAsync(Ct)).Last().ShouldBe(before);
            (await Count(context, "articles")).ShouldBe(1);
        }

        // Up: the existing post has no checked tree yet; the store's update writes a long one.
        var tree = JsonSerializer.Serialize(new { nodes = Enumerable.Range(0, 400).Select(i => new { id = $"n{i}", hash = $"كلمة-{i:D6}-ABCDEFGHIJ" }) });
        tree.Length.ShouldBeGreaterThan(8000);
        int postId;
        await using (var context = Context(connection))
        {
            await context.Database.MigrateAsync(Ct);
            (await context.Database.GetPendingMigrationsAsync(Ct)).ShouldBeEmpty();
            var post = await context.Posts.AsNoTracking().SingleAsync(Ct);
            post.CheckedTreeJson.ShouldBeNull();
            postId = post.Id;
            (await context.Posts.Where(p => p.Id == postId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.CheckedTreeJson, tree), Ct)).ShouldBe(1);
        }
        await using (var context = Context(connection))
            (await context.Posts.AsNoTracking().SingleAsync(p => p.Id == postId, Ct)).CheckedTreeJson.ShouldBe(tree);

        // A run with long JSON, then one of another tenant (not seen).
        var warnings = JsonSerializer.Serialize(Enumerable.Range(0, 100).Select(i => new { code = "field.migration.warning", path = $"/n{i}", message = "تحذير طويل بعض الشيء" }));
        warnings.Length.ShouldBeGreaterThan(4000);
        await using (var context = Context(connection))
        {
            var run = FieldMigrationRun.Start("block.factbox", 2, "admin-1", Now);
            run.NoteDryRun(warnings);
            run.ContentsBatch(10, 3);
            run.ContentsFinished();
            run.PostsBatch(postId, 1, 1);
            run.Warn(150, warnings);
            run.Complete(Now.AddMinutes(1));
            context.FieldMigrationRuns.Add(run);
            await context.SaveChangesAsync(Ct);
        }
        await using (var context = Context(connection, "other"))
        {
            context.FieldMigrationRuns.Add(FieldMigrationRun.Start("block.factbox", 2, "admin-2", Now));
            await context.SaveChangesAsync(Ct);
        }
        await using (var context = Context(connection))
        {
            var run = await context.FieldMigrationRuns.AsNoTracking().SingleAsync(Ct);
            run.TenantId.ShouldBe("acme");
            run.State.ShouldBe(FieldMigrationRun.Completed);
            run.DryRunJson.ShouldBe(warnings);
            run.WarningCount.ShouldBe(150);
            run.FinishedAt.ShouldBe(Now.AddMinutes(1));
            (await context.FieldMigrationRuns.AsNoTracking()
                .Where(r => r.FieldKey == "block.factbox").OrderByDescending(r => r.Id).FirstAsync(Ct)).Id.ShouldBe(run.Id);
            (await Count(context, "field_migration_runs")).ShouldBe(2);
        }

        // Down with rows present: first the runs, then the checked tree; the post stays. Up again.
        await using (var context = Context(connection))
        {
            await context.GetService<IMigrator>().MigrateAsync(Before(context, RunsMigration), Ct);
            await context.GetService<IMigrator>().MigrateAsync(Before(context, CheckedTreeMigration), Ct);
            (await Count(context, "articles")).ShouldBe(1);
        }
        await using (var context = Context(connection))
        {
            await context.Database.MigrateAsync(Ct);
            (await context.Database.GetPendingMigrationsAsync(Ct)).ShouldBeEmpty();
            (await context.Posts.AsNoTracking().SingleAsync(Ct)).CheckedTreeJson.ShouldBeNull();
            (await context.FieldMigrationRuns.IgnoreQueryFilters().CountAsync(Ct)).ShouldBe(0);
        }
    }
}
