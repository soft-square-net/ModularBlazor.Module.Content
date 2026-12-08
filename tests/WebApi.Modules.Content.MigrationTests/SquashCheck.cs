using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Data;

namespace soft.square.net.WebApi.Modules.Content.MigrationTests;

/// <summary>
/// A manual check of a migration squash against databases you start yourself (skipped unless asked): it brings the
/// database named by <c>CONTENT_SQUASH_CHECK_&lt;Provider&gt;</c> (a connection string) up to date the way the module does
/// (<see cref="SquashedMigrations"/>, then every pending migration) and writes its <see cref="SchemaDump"/>, its applied
/// migrations and its post titles to <c>CONTENT_SQUASH_CHECK_DIR/&lt;provider&gt;-&lt;CONTENT_SQUASH_CHECK_LABEL&gt;.txt</c>.
/// <c>CONTENT_SQUASH_CHECK_SEED=1</c> also seeds a post first. Run it on a database migrated by the old chain (from a
/// checkout before the squash) and on an empty one; the schema sections must be equal.
/// </summary>
public abstract partial class MigrationHarness
{
    [Fact]
    public async Task SquashCheckDumpsTheSchemaWhenAsked()
    {
        var connection = Environment.GetEnvironmentVariable($"CONTENT_SQUASH_CHECK_{Provider}");
        var directory = Environment.GetEnvironmentVariable("CONTENT_SQUASH_CHECK_DIR");
        if (string.IsNullOrEmpty(connection) || string.IsNullOrEmpty(directory))
            Assert.Skip($"Set CONTENT_SQUASH_CHECK_{Provider} and CONTENT_SQUASH_CHECK_DIR to run it.");
        var label = Environment.GetEnvironmentVariable("CONTENT_SQUASH_CHECK_LABEL") ?? "check";

        var report = new List<string>();
        await using (var context = Context(connection))
        {
            var outcome = await SquashedMigrations.UpgradeHistoryAsync(context, "acme", Ct);
            report.Add($"# history rewrite: {(outcome.Rewritten ? $"{outcome.Removed.Count} rows -> {outcome.BaselineId}" : "none")}");
            await context.Database.MigrateAsync(Ct);
            (await context.Database.GetPendingMigrationsAsync(Ct)).ShouldBeEmpty();
        }
        if (Environment.GetEnvironmentVariable("CONTENT_SQUASH_CHECK_SEED") == "1") await SeedAsync(connection);

        await using (var context = Context(connection))
        {
            report.Add("# applied: " + string.Join(", ", await context.Database.GetAppliedMigrationsAsync(Ct)));
            var titles = await context.Posts.IgnoreQueryFilters().AsNoTracking().Select(p => p.Title).ToListAsync(Ct);
            report.Add("# posts: " + string.Join(", ", titles.Order(StringComparer.Ordinal)));
            report.Add("# schema");
            report.Add(await SchemaDump.DumpAsync(context, Provider, Ct));
        }
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, $"{Provider}-{label}.txt"), string.Join('\n', report), Ct);
    }
}
