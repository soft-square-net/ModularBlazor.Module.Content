using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Modules.Content.Core.MigrationAggregate;

namespace soft.square.net.WebApi.Modules.Content.MigrationTests;

public abstract partial class MigrationHarness
{
    /// <summary>
    /// The post's checked tree (proposal #24) and the field-version migration runs (proposal #22) on this engine: a new
    /// post has no checked tree; the store's update writes a long one (an NCLOB on Oracle) that reads back whole; a run with
    /// long JSON reads back, and another tenant's run is not seen.
    /// </summary>
    [Fact]
    public async Task StoresALongCheckedTreeAndRuns()
    {
        await using var container = await StartAsync();
        var connection = ConnectionString(container);

        await using (var context = Context(connection))
            await context.Database.MigrateAsync(Ct);
        await SeedAsync(connection);

        var tree = JsonSerializer.Serialize(new { nodes = Enumerable.Range(0, 400).Select(i => new { id = $"n{i}", hash = $"كلمة-{i:D6}-ABCDEFGHIJ" }) });
        tree.Length.ShouldBeGreaterThan(8000);
        int postId;
        await using (var context = Context(connection))
        {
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
    }
}
