using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data;

/// <summary>
/// The module's migrations were squashed before 1.0: each engine's chain (InitialContent … FieldMigrationRuns) became one
/// migration, <see cref="Baseline"/>, that creates the same schema. This runs for each tenant before the migrations do
/// (it is registered before <c>AddTenantDbContext</c>; tenant initializers run in registration order), under the same lock:
/// <list type="bullet">
/// <item>a new database, or one already on the baseline: nothing to do (the baseline runs, or nothing does);</item>
/// <item>a database whose history has the chain's last migration (<see cref="LastBeforeSquash"/>): its tables already are
/// the baseline's, so in one transaction the baseline is recorded as applied and the chain's rows are removed. No table
/// changes and no data is touched;</item>
/// <item>a database on an older part of the chain: it stops with an error. Running the baseline there would fail on its
/// existing tables, and the chain's later steps (with their data steps) no longer exist in this version: run a Module.Content
/// version from before the squash on that tenant first.</item>
/// </list>
/// </summary>
public sealed class SquashedMigrations(IServiceProvider services, TenantDatabases databases, ILogger<SquashedMigrations> log)
    : ITenantInitializer
{
    /// <summary>The name of the squashed migration (each engine's id is its timestamp, then this).</summary>
    public const string Baseline = "ContentBaseline";

    /// <summary>
    /// The last migration of the squashed chain, one id per engine (PostgreSQL, SQL Server, MySQL, Oracle). A history that
    /// has it has the baseline's schema.
    /// </summary>
    public static readonly IReadOnlySet<string> LastBeforeSquash = new HashSet<string>(StringComparer.Ordinal)
    {
        "20261208111858_FieldMigrationRuns",
        "20261208111903_FieldMigrationRuns",
        "20261208111908_FieldMigrationRuns",
        "20261208111913_FieldMigrationRuns",
    };

    public async Task InitializeAsync(TenantInfo tenant, CancellationToken ct)
    {
        await using var scope = services.CreateTenantScope(tenant);
        var db = scope.ServiceProvider.GetRequiredService<ContentDbContext>();

        // The lock the migrations take next, so another replica never migrates halfway through the rewrite.
        await using (await databases.LockAsync(tenant, $"migrate:{typeof(ContentDbContext).FullName}", ct))
        {
            var outcome = await UpgradeHistoryAsync(db, tenant.Id, ct);
            if (outcome.Rewritten)
                log.LogInformation("Content migrations of tenant {Tenant}: recorded {Baseline} for the squashed chain ({Count} rows)",
                    tenant.Id, outcome.BaselineId, outcome.Removed.Count);
        }
    }

    /// <summary>What <see cref="UpgradeHistoryAsync"/> did.</summary>
    /// <param name="BaselineId">This engine's baseline migration id.</param>
    /// <param name="Removed">The chain's history rows it replaced (none when it changed nothing).</param>
    public sealed record Outcome(string BaselineId, IReadOnlyList<string> Removed)
    {
        public bool Rewritten => Removed.Count > 0;
    }

    /// <summary>
    /// Replaces the squashed chain's history rows of the context's database with the baseline's (see the class). Throws
    /// <see cref="InvalidOperationException"/> for a history on an older part of the chain, and changes nothing then.
    /// </summary>
    public static async Task<Outcome> UpgradeHistoryAsync(ContentDbContext db, string tenantId, CancellationToken ct)
    {
        var known = db.Database.GetMigrations().ToList();
        var baseline = known.SingleOrDefault(id => id.EndsWith("_" + Baseline, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"The Content migrations of this engine have no {Baseline}.");

        var history = db.GetService<IHistoryRepository>();
        if (!await history.ExistsAsync(ct)) return new(baseline, []);
        var applied = (await history.GetAppliedMigrationsAsync(ct)).Select(row => row.MigrationId).ToList();
        if (applied.Count == 0 || applied.Contains(baseline, StringComparer.Ordinal)) return new(baseline, []);

        if (!applied.Any(LastBeforeSquash.Contains))
        {
            var latest = applied.Order(StringComparer.Ordinal).Last();
            throw new InvalidOperationException(
                $"Tenant {tenantId}: the Content tables are at migration {latest}, older than FieldMigrationRuns, " +
                $"the last migration before Module.Content squashed its migrations into {Baseline}. This version cannot upgrade them: " +
                "run a Module.Content version from before the squash (one that has the FieldMigrationRuns migration) on this " +
                "tenant first, then this version. Nothing was changed.");
        }

        // The chain's rows: every applied row this version does not know (the baseline is the only one it knows here).
        var removed = applied.Where(id => !known.Contains(id, StringComparer.Ordinal)).ToList();
        var productVersion = ProductInfo.GetVersion();
        var scripts = new List<string> { history.GetInsertScript(new HistoryRow(baseline, productVersion)) };
        scripts.AddRange(removed.Select(history.GetDeleteScript));

        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            foreach (var script in scripts) await db.Database.ExecuteSqlRawAsync(Statement(script), ct);
            await transaction.CommitAsync(ct);
        });
        return new(baseline, removed);
    }

    /// <summary>
    /// One history script as a single command: the scripts are written for a script file and end with the statement
    /// terminator, which a command must not carry on Oracle and MySQL (a PL/SQL block keeps its own).
    /// </summary>
    private static string Statement(string script)
    {
        var sql = script.Trim();
        if (sql.EndsWith("END;", StringComparison.OrdinalIgnoreCase)) return sql;
        return sql.TrimEnd(';').TrimEnd();
    }
}
