using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using soft.square.net.DynamicFields.Contracts;
using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.MigrationAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Content.UseCases.Fields;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data;

/// <summary>
/// <see cref="IFieldMigrations"/> on the current tenant's database (proposal #22), with the specs DynamicFields publishes
/// (<see cref="IFieldVersionSource"/>). Done in C#, a batch per save, as the body migration is
/// (<see cref="BodyMigrationRunner"/>):
/// <list type="number">
/// <item>a dry run: every step checked and tried by DynamicFields on up to <see cref="SamplesPerStep"/> real values of the
/// tenant (a post's root, a content's node); any problem stops the run before anything is changed;</item>
/// <item>every shared content, then every post (each post's working document holds its contents as assembled, so both
/// move), through <see cref="FieldVersionMigration"/>; the run's row (<see cref="FieldMigrationRun"/>) is saved with each
/// batch, so a run that stops half way goes on from its place when started again.</item>
/// </list>
/// </summary>
public sealed class TenantFieldMigrations(ContentDbContext db, IFieldVersionSource versions, TimeProvider clock) : IFieldMigrations
{
    /// <summary>The most samples DynamicFields takes in one dry run.</summary>
    public const int SamplesPerStep = 50;

    private const int Batch = 100;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<FieldInUse>> ListAsync(CancellationToken ct)
    {
        var uses = await UsesAsync(null, ct);
        var runs = await db.FieldMigrationRuns.AsNoTracking().OrderByDescending(r => r.Id).ToListAsync(ct);
        List<FieldInUse> fields = [];
        foreach (var (field, byVersion) in uses.OrderBy(u => u.Key, StringComparer.Ordinal))
        {
            int? latest;
            try
            {
                latest = await versions.LatestVersionAsync(field, ct);
            }
            catch (PostKindCatalogUnavailableException)
            {
                latest = null;
            }
            var stored = byVersion.OrderBy(v => v.Key).Select(v => new FieldVersionUse(v.Key, v.Value.Posts, v.Value.Contents)).ToList();
            var last = runs.FirstOrDefault(r => r.FieldKey == field);
            fields.Add(new FieldInUse(field, latest, stored, latest is { } l && stored.Any(v => v.Version < l), last is null ? null : Report(last)));
        }
        return fields;
    }

    public async Task<FieldMigrationDryRunReport?> DryRunAsync(string field, CancellationToken ct)
    {
        var uses = await UsesAsync(field, ct);
        if (!uses.TryGetValue(field, out var byVersion)) return null;
        var latest = await versions.LatestVersionAsync(field, ct)
                     ?? throw new PostKindCatalogUnavailableException($"DynamicFields has no published field '{field}'");
        var steps = await versions.StepsAsync(field, latest, ct);
        return await DryRunAsync(field, latest, steps, byVersion, ct);
    }

    public async Task<FieldMigrationRunReport?> RunAsync(string field, string actor, CancellationToken ct)
    {
        var uses = await UsesAsync(field, ct);
        if (!uses.TryGetValue(field, out var byVersion)) return null;
        var latest = await versions.LatestVersionAsync(field, ct)
                     ?? throw new PostKindCatalogUnavailableException($"DynamicFields has no published field '{field}'");
        var steps = await versions.StepsAsync(field, latest, ct);
        var now = clock.GetUtcNow();

        // A run of the same migration that stopped half way goes on; anything else starts a new one.
        var run = await db.FieldMigrationRuns.Where(r => r.FieldKey == field).OrderByDescending(r => r.Id).FirstOrDefaultAsync(ct);
        if (run is not { State: FieldMigrationRun.Running } || run.ToVersion != latest)
        {
            run = FieldMigrationRun.Start(field, latest, actor, now);
            db.FieldMigrationRuns.Add(run);
        }

        var dryRun = await DryRunAsync(field, latest, steps, byVersion, ct);
        run.NoteDryRun(JsonSerializer.Serialize(dryRun, Json));
        if (!dryRun.Ok)
        {
            run.Stop("The dry run found problems: nothing was changed.", clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
            return Report(run);
        }
        await db.SaveChangesAsync(ct);

        var warnings = JsonSerializer.Deserialize<List<FieldMigrationProblem>>(run.WarningsJson, Json) ?? [];
        void Warn(IReadOnlyList<ContentIssue> found, string subject)
        {
            if (found.Count == 0) return;
            var room = FieldMigrationRun.MaxWarnings - warnings.Count;
            if (room > 0) warnings.AddRange(found.Take(room).Select(w => Problem(w, subject)));
            run.Warn(found.Count, room > 0 ? JsonSerializer.Serialize(warnings, Json) : null);
        }

        if (run.Phase == FieldMigrationRun.ContentsPhase)
        {
            while (true)
            {
                var contents = await db.Contents.OrderBy(c => c.Id).Skip(run.ContentsDone).Take(Batch).ToListAsync(ct);
                if (contents.Count == 0) break;
                var changed = 0;
                foreach (var content in contents)
                {
                    var outcome = FieldVersionMigration.MigrateContent(content, field, steps, clock.GetUtcNow());
                    if (outcome.Nodes > 0) changed++;
                    Warn(outcome.Warnings, $"content {content.Id:D}");
                }
                run.ContentsBatch(contents.Count, changed);
                await db.SaveChangesAsync(ct);
                db.ChangeTracker.Clear();
                db.Attach(run);
            }
            run.ContentsFinished();
            await db.SaveChangesAsync(ct);
        }

        while (true)
        {
            var after = run.LastPostId;
            var posts = await db.Posts.Where(p => p.Id > after).Include(p => p.ContentLinks).OrderBy(p => p.Id).Take(Batch).ToListAsync(ct);
            if (posts.Count == 0) break;
            var changed = 0;
            foreach (var post in posts)
            {
                var outcome = FieldVersionMigration.MigratePost(post, field, steps, clock.GetUtcNow());
                if (outcome.Nodes > 0) changed++;
                Warn(outcome.Warnings, $"post {post.Id.ToString(CultureInfo.InvariantCulture)}");
            }
            run.PostsBatch(posts[^1].Id, posts.Count, changed);
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
            db.Attach(run);
        }

        run.Complete(clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return Report(run);
    }

    /// <summary>
    /// The dry run of <paramref name="steps"/> on this tenant's values: per step (oldest first), DynamicFields' check and its
    /// try of real values stored at the version the step starts from, and of the values an earlier step migrated.
    /// </summary>
    private async Task<FieldMigrationDryRunReport> DryRunAsync(string field, int latest, IReadOnlyList<FieldMigrationStep> steps,
        IReadOnlyDictionary<int, (int Posts, int Contents)> byVersion, CancellationToken ct)
    {
        var all = FieldVersionMigration.ByFrom(steps);
        var applicable = FieldVersionMigration.ByFrom(FieldVersionMigration.Applicable(steps));
        int posts = 0, contents = 0, waiting = 0;
        foreach (var (version, count) in byVersion)
        {
            var chain = FieldVersionMigration.Chain(all, version);
            if (chain.Count == 0) continue;
            if (FieldVersionMigration.Wraps(chain[0])) waiting += count.Posts + count.Contents;
            else if (applicable.ContainsKey(version))
            {
                posts += count.Posts;
                contents += count.Contents;
            }
        }

        List<FieldMigrationStepReport> reports = [];
        var carried = new List<(ContentNode Node, string Subject)>();
        foreach (var step in all.Values.OrderBy(s => s.Version))
        {
            if (FieldVersionMigration.Wraps(step))
            {
                reports.Add(new FieldMigrationStepReport(step.Version, step.Spec.FromVersion, step.Spec.Ops.Count, Wrap: true, Valid: true, 0, [],
                    [new FieldMigrationProblem("", Texts.T("This version wraps children in a new node: the body migration moves these values."),
                        Subject: "spec")]));
                carried.Clear();
                continue;
            }
            var samples = carried.Where(c => c.Node.FieldVersion == step.Spec.FromVersion).Take(SamplesPerStep).ToList();
            samples.AddRange(await SamplesAsync(field, step.Spec.FromVersion, SamplesPerStep - samples.Count, ct));
            var answer = await versions.DryRunAsync(field, step.Version, new MigrationDryRun(step.Spec, samples.Count == 0 ? null : [.. samples.Select(s => s.Node)]), ct);

            List<FieldMigrationProblem> problems = [];
            List<FieldMigrationProblem> warnings = [];
            if (!answer.Check.Valid)
            {
                problems.AddRange((answer.Check.Issues ?? []).Select(i => Problem(i, "spec")));
                if (problems.Count == 0) problems.Add(new FieldMigrationProblem("", Texts.T("DynamicFields found the migration spec invalid."), Subject: "spec"));
            }
            warnings.AddRange((answer.Check.Warnings ?? []).Select(i => Problem(i, "spec")));
            carried.Clear();
            var tried = answer.Samples ?? [];
            for (var i = 0; i < tried.Count; i++)
            {
                var subject = i < samples.Count ? samples[i].Subject : "sample";
                problems.AddRange((tried[i].Issues ?? []).Select(p => Problem(p, subject)));
                warnings.AddRange((tried[i].Report?.Warnings ?? []).Concat(tried[i].Warnings ?? []).Select(p => Problem(p, subject)));
                if (i < samples.Count && tried[i].Node is { } node) carried.Add((node, subject));
            }
            reports.Add(new FieldMigrationStepReport(step.Version, step.Spec.FromVersion, step.Spec.Ops.Count, Wrap: false,
                Valid: answer.Check.Valid, samples.Count, problems, warnings));
        }
        var ok = reports.All(r => r.Valid && r.Problems.Count == 0);
        return new FieldMigrationDryRunReport(field, latest, ok, reports, posts, contents, waiting);
    }

    /// <summary>Real values stored at <paramref name="version"/>: contents' nodes, then posts' roots (without their contents).</summary>
    private async Task<List<(ContentNode Node, string Subject)>> SamplesAsync(string field, int version, int count, CancellationToken ct)
    {
        List<(ContentNode, string)> samples = [];
        if (count <= 0) return samples;
        var contents = await db.Contents.AsNoTracking().Where(c => c.FieldKey == field && c.FieldVersion == version)
            .OrderBy(c => c.Id).Take(count).ToListAsync(ct);
        samples.AddRange(contents.Select(c => (FieldVersionMigration.Wire(c.Node) with { Children = [] }, $"content {c.Id:D}")));
        if (samples.Count < count)
        {
            var posts = await db.Posts.AsNoTracking().Where(p => p.SchemaId == field && p.SchemaVersion == version)
                .OrderBy(p => p.Id).Take(count - samples.Count).ToListAsync(ct);
            samples.AddRange(posts.Select(p => (DynamicFieldsContentValidator.Tree(p.Root) with { Children = [] },
                $"post {p.Id.ToString(CultureInfo.InvariantCulture)}")));
        }
        return samples;
    }

    /// <summary>The fields stored at the top of posts (their kind) and contents, with the count per version.</summary>
    private async Task<Dictionary<string, Dictionary<int, (int Posts, int Contents)>>> UsesAsync(string? field, CancellationToken ct)
    {
        var posts = await db.Posts.AsNoTracking()
            .Where(p => p.SchemaId != PostDocument.LegacySchemaId && (field == null || p.SchemaId == field))
            .GroupBy(p => new { p.SchemaId, p.SchemaVersion }).Select(g => new { g.Key.SchemaId, g.Key.SchemaVersion, Count = g.Count() })
            .ToListAsync(ct);
        var contents = await db.Contents.AsNoTracking()
            .Where(c => field == null || c.FieldKey == field)
            .GroupBy(c => new { c.FieldKey, c.FieldVersion }).Select(g => new { g.Key.FieldKey, g.Key.FieldVersion, Count = g.Count() })
            .ToListAsync(ct);
        var uses = new Dictionary<string, Dictionary<int, (int Posts, int Contents)>>(StringComparer.Ordinal);
        foreach (var p in posts)
        {
            var byVersion = uses.TryGetValue(p.SchemaId, out var v) ? v : uses[p.SchemaId] = [];
            var was = byVersion.GetValueOrDefault(p.SchemaVersion);
            byVersion[p.SchemaVersion] = (was.Posts + p.Count, was.Contents);
        }
        foreach (var c in contents)
        {
            var byVersion = uses.TryGetValue(c.FieldKey, out var v) ? v : uses[c.FieldKey] = [];
            var was = byVersion.GetValueOrDefault(c.FieldVersion);
            byVersion[c.FieldVersion] = (was.Posts, was.Contents + c.Count);
        }
        return uses;
    }

    private static FieldMigrationProblem Problem(ContentIssue issue, string subject) =>
        new(issue.Path ?? "", issue.Message ?? "", issue.Code, issue.Args, subject);

    private static FieldMigrationRunReport Report(FieldMigrationRun run) =>
        new(run.Id, run.FieldKey, run.ToVersion, run.State, run.StartedBy, run.StartedAt, run.FinishedAt, run.Reason,
            run.PostsScanned, run.PostsChanged, run.ContentsScanned, run.ContentsChanged, run.WarningCount,
            JsonSerializer.Deserialize<List<FieldMigrationProblem>>(run.WarningsJson, Json) ?? [],
            run.DryRunJson is { } dry ? JsonSerializer.Deserialize<FieldMigrationDryRunReport>(dry, Json) : null);
}
