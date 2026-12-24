using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Data;

namespace soft.square.net.WebApi.Modules.Content.MigrationTests;

/// <summary>
/// The upgrade of a database migrated before the squash (<see cref="SquashedMigrations"/>): its tables are the baseline's
/// (checked with <see cref="SchemaDump"/>), so here the baseline makes them and the history is set back to the old chain's
/// rows — the chain's first, a middle and its last migration of this engine.
/// </summary>
public abstract partial class MigrationHarness
{
    /// <summary>The old chain's InitialContent, PostListings and FieldMigrationRuns ids of this engine.</summary>
    private string[] OldChain => Provider switch
    {
        DatabaseProvider.PostgreSql => ["20261112054530_InitialContent", "20261204130820_PostListings", "20261208111858_FieldMigrationRuns"],
        DatabaseProvider.SqlServer => ["20261112054534_InitialContent", "20261204130831_PostListings", "20261208111903_FieldMigrationRuns"],
        DatabaseProvider.MySql => ["20261112054539_InitialContent", "20261204130837_PostListings", "20261208111908_FieldMigrationRuns"],
        DatabaseProvider.Oracle => ["20261112054543_InitialContent", "20261204130844_PostListings", "20261208111913_FieldMigrationRuns"],
        _ => throw new ArgumentOutOfRangeException()
    };

    [Fact]
    public async Task ANewDatabaseGetsTheBaseline()
    {
        await using var container = await StartAsync();
        await using var context = Context(ConnectionString(container));

        var outcome = await SquashedMigrations.UpgradeHistoryAsync(context, "acme", Ct);
        outcome.Rewritten.ShouldBeFalse();
        await context.Database.MigrateAsync(Ct);
        (await context.Database.GetAppliedMigrationsAsync(Ct)).ShouldBe(context.Database.GetMigrations()); // the baseline, then the later ones
        context.Database.GetMigrations().First().ShouldBe(outcome.BaselineId);

        // Again, on the baseline: nothing to do.
        (await SquashedMigrations.UpgradeHistoryAsync(context, "acme", Ct)).Rewritten.ShouldBeFalse();
    }

    [Fact]
    public async Task ADatabaseAtTheLastOldMigrationIsRecordedAsTheBaseline()
    {
        await using var container = await StartAsync();
        var connection = ConnectionString(container);
        string baseline;
        await using (var context = Context(connection))
        {
            baseline = context.Database.GetMigrations().First();
            await context.Database.MigrateAsync(Ct);
        }
        await SeedAsync(connection); // writes today's model, so on today's schema
        await using (var context = Context(connection))
            await context.GetService<IMigrator>().MigrateAsync(baseline, Ct); // back to the schema the old chain left
        await SetHistoryAsync(connection, OldChain);
        SquashedMigrations.LastBeforeSquash.ShouldContain(OldChain[^1]);

        await using (var context = Context(connection))
        {
            (await context.Database.GetPendingMigrationsAsync(Ct)).First().ShouldBe(baseline); // without the rewrite it would run

            var outcome = await SquashedMigrations.UpgradeHistoryAsync(context, "acme", Ct);
            outcome.BaselineId.ShouldBe(baseline);
            outcome.Removed.ShouldBe(OldChain, ignoreOrder: true);
            (await context.Database.GetAppliedMigrationsAsync(Ct)).ShouldBe([baseline]);
            (await context.Database.GetPendingMigrationsAsync(Ct)).ShouldBe(context.Database.GetMigrations().Skip(1));
            await context.Database.MigrateAsync(Ct); // only what came after the squash
        }
        await using (var context = Context(connection))
        {
            (await context.Posts.AsNoTracking().SingleAsync(Ct)).Title.ShouldBe("A title"); // the data is untouched
            (await SquashedMigrations.UpgradeHistoryAsync(context, "acme", Ct)).Rewritten.ShouldBeFalse(); // once
        }
    }

    [Fact]
    public async Task ADatabaseOnAnOlderMigrationStopsWithAClearError()
    {
        await using var container = await StartAsync();
        var connection = ConnectionString(container);
        await using (var context = Context(connection))
            await context.Database.MigrateAsync(Ct);
        var older = OldChain[..2]; // up to PostListings: FieldMigrationRuns and others never ran
        await SetHistoryAsync(connection, older);

        await using (var context = Context(connection))
        {
            var error = await Should.ThrowAsync<InvalidOperationException>(() => SquashedMigrations.UpgradeHistoryAsync(context, "acme", Ct));
            error.Message.ShouldContain("Tenant acme");
            error.Message.ShouldContain(older[1]);
            error.Message.ShouldContain("FieldMigrationRuns");
            error.Message.ShouldContain("from before the squash");
            (await context.Database.GetAppliedMigrationsAsync(Ct)).ShouldBe(older); // nothing changed
        }
    }

    /// <summary>Replaces the history's rows with <paramref name="ids"/> (as the old chain would have left them).</summary>
    private async Task SetHistoryAsync(string connection, IEnumerable<string> ids)
    {
        await using var context = Context(connection);
        var history = context.GetService<IHistoryRepository>();
        var scripts = (await history.GetAppliedMigrationsAsync(Ct)).Select(row => history.GetDeleteScript(row.MigrationId))
            .Concat(ids.Select(id => history.GetInsertScript(new HistoryRow(id, "10.0.0"))));
        foreach (var script in scripts) await context.Database.ExecuteSqlRawAsync(script.Trim().TrimEnd(';'), Ct);
    }
}
