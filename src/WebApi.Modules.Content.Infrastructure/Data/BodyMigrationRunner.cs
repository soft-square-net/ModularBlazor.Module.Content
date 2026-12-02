using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PipelineAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Body;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data;

/// <summary>
/// Runs the body migration (<see cref="BodyMigration"/>) over the context's tenant, a batch of posts per save, and its
/// revert from <c>post_body_backups</c>. Done in C#, not SQL, as the split of shared contents was: rewriting JSON documents
/// in four SQL dialects would be fragile. Idempotent: a post with a backup row (wrapped, or wrapped and reverted) is never
/// wrapped again, and a post that already has a body at its top is left as it is.
/// </summary>
public static class BodyMigrationRunner
{
    private const int Batch = 100;

    /// <summary>Wraps every post that qualifies (or, with <paramref name="dryRun"/>, only says which would be).</summary>
    public static async Task<BodyMigrationReport> MigrateAsync(ContentDbContext db, DateTimeOffset now, bool dryRun, CancellationToken ct)
    {
        var pipeline = (await db.Pipelines.OrderBy(p => p.Id).FirstOrDefaultAsync(ct))?.Definition ?? PipelineDefinition.Default;
        var wrapped = new List<int>();
        var skipped = 0;
        var after = 0;
        while (true)
        {
            var posts = await db.Posts
                .Where(p => p.Id > after && p.ContentsSplit && p.SchemaId != PostDocument.LegacySchemaId
                            && !db.PostBodyBackups.Any(b => b.PostId == p.Id))
                .Include(p => p.ContentLinks).OrderBy(p => p.Id).Take(Batch).ToListAsync(ct);
            if (posts.Count == 0) break;
            after = posts[^1].Id;
            var ids = posts.SelectMany(p => p.ContentLinks.Select(c => c.ContentId)).Distinct().ToList();
            var contents = ids.Count == 0 ? [] : await db.Contents.Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
            foreach (var post in posts)
            {
                var mine = post.ContentLinks.Where(l => contents.ContainsKey(l.ContentId)).ToDictionary(l => l.ContentId, l => contents[l.ContentId]);
                if (BodyMigration.Wrap(post, mine, pipeline, now) is not { } result)
                {
                    skipped++;
                    continue;
                }
                wrapped.Add(post.Id);
                if (dryRun) continue;
                result.Backup.MadeContents(result.Created.Select(c => c.Id));
                db.Contents.AddRange(result.Created);
                db.PostBodyBackups.Add(result.Backup);
            }
            if (!dryRun) await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }
        return new BodyMigrationReport(dryRun, wrapped.Count, skipped, wrapped, []);
    }

    /// <summary>
    /// Puts back every wrapped post nobody changed since (its version unchanged) and removes the contents the migration made
    /// for it, unless another post uses them now. A changed post is listed and left wrapped.
    /// </summary>
    public static async Task<BodyMigrationReport> RevertAsync(ContentDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var reverted = new List<int>();
        var changed = new List<int>();
        var after = 0;
        while (true)
        {
            var backups = await db.PostBodyBackups.Where(b => b.Id > after && b.RevertedAt == null).OrderBy(b => b.Id).Take(Batch).ToListAsync(ct);
            if (backups.Count == 0) break;
            after = backups[^1].Id;
            var postIds = backups.Select(b => b.PostId).ToList();
            var posts = await db.Posts.Where(p => postIds.Contains(p.Id)).Include(p => p.ContentLinks).ToDictionaryAsync(p => p.Id, ct);
            foreach (var backup in backups)
            {
                if (!posts.TryGetValue(backup.PostId, out var post) || post.Version != backup.PostVersion)
                {
                    changed.Add(backup.PostId);
                    continue;
                }
                backup.Restore(post, now);
                var made = backup.Created.ToList();
                var usedElsewhere = await db.PostContents.Where(l => made.Contains(l.ContentId) && l.PostId != post.Id)
                    .Select(l => l.ContentId).Distinct().ToListAsync(ct);
                var removable = made.Except(usedElsewhere).ToList();
                if (removable.Count > 0)
                    db.Contents.RemoveRange(await db.Contents.Where(c => removable.Contains(c.Id)).ToListAsync(ct));
                reverted.Add(post.Id);
            }
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }
        return new BodyMigrationReport(false, reverted.Count, changed.Count, reverted, changed);
    }
}

/// <summary><see cref="IBodyMigration"/> on the current tenant's database.</summary>
public sealed class TenantBodyMigration(ContentDbContext db, TimeProvider clock) : IBodyMigration
{
    public Task<BodyMigrationReport> MigrateAsync(bool dryRun, CancellationToken ct) =>
        BodyMigrationRunner.MigrateAsync(db, clock.GetUtcNow(), dryRun, ct);

    public Task<BodyMigrationReport> RevertAsync(CancellationToken ct) => BodyMigrationRunner.RevertAsync(db, clock.GetUtcNow(), ct);
}
