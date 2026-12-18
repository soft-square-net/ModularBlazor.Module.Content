using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.FeedAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PipelineAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.WithdrawalAggregate;
using soft.square.net.WebApi.Modules.Content.Core.WorkflowAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data;

/// <summary><see cref="IContentStore"/> on the request's <see cref="ContentDbContext"/> (the current tenant's database).</summary>
public sealed class ContentStore(ContentDbContext db) : IContentStore
{
    public void Add(ContentItem content) => db.Contents.Add(content);

    public void Remove(ContentItem content) => db.Contents.Remove(content);

    public void Add(FeedEntry entry) => db.Events.Add(entry);

    public void Add(Pipeline pipeline) => db.Pipelines.Add(pipeline);

    public async Task<IReadOnlyList<ContentItem>> ContentsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        // Contents added to this save are not in the database yet.
        var local = db.Contents.Local.Where(c => ids.Contains(c.Id)).ToList();
        var rest = ids.Except(local.Select(c => c.Id)).ToList();
        if (rest.Count == 0) return local;
        return [.. local, .. await db.Contents.Where(c => rest.Contains(c.Id)).ToListAsync(ct)];
    }

    public async Task<PostNode?> RevisionAsync(Guid contentId, int revision, CancellationToken ct)
    {
        var json = await db.ContentRevisions.Where(r => r.ContentId == contentId && r.Revision == revision).Select(r => r.ValuesJson)
            .FirstOrDefaultAsync(ct);
        return json is null ? null : ContentItem.ReadNode(json);
    }

    public async Task<IReadOnlyList<PostRevisionInfo>> PostRevisionsAsync(int postId, CancellationToken ct) =>
        await db.PostRevisions.Where(r => r.PostId == postId).OrderBy(r => r.Revision)
            .Select(r => new PostRevisionInfo(r.Revision, r.Kind, r.By, r.Action, r.State, r.At, r.Title, r.SchemaId, r.SchemaVersion))
            .AsNoTracking().ToListAsync(ct);

    public async Task<PostRevision?> PostRevisionAsync(int postId, int revision, CancellationToken ct) =>
        await db.PostRevisions.Where(r => r.PostId == postId && r.Revision == revision).AsNoTracking().FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<Post>> PostsUsingAsync(Guid contentId, CancellationToken ct) =>
        await db.Posts.Where(p => p.ContentLinks.Any(c => c.ContentId == contentId)).Include(p => p.ContentLinks).ToListAsync(ct);

    public async Task<IReadOnlyList<(Guid ContentId, int PostId)>> PostIdsUsingAsync(IReadOnlyCollection<Guid> contentIds, CancellationToken ct)
    {
        if (contentIds.Count == 0) return [];
        var rows = await db.PostContents.Where(c => contentIds.Contains(c.ContentId)).Select(c => new { c.ContentId, c.PostId })
            .Distinct().AsNoTracking().ToListAsync(ct);
        return rows.Select(r => (r.ContentId, r.PostId)).ToList();
    }

    public async Task<IReadOnlyCollection<string>?> PostScopesAsync(int postId, CancellationToken ct)
    {
        var post = await db.Posts.Where(p => p.Id == postId)
            .Select(p => new { p.PressId, p.PrimaryCategoryId, p.UnitPath, Categories = p.CategoryLinks.Select(c => c.CategoryId).ToList(),
                Terms = p.CategoryLinks.Select(c => c.TermId).ToList() })
            .AsNoTracking().FirstOrDefaultAsync(ct);
        return post is null ? null
            : [.. Post.ScopesOf(post.PressId, Post.KeysOf([post.PrimaryCategoryId, .. post.Categories], post.Terms), post.UnitPath), Post.OwnScope(postId)];
    }

    public async Task<IReadOnlyList<ContentItem>> ContentsInSectionAsync(string sectionId, CancellationToken ct) =>
        await db.Contents.Where(c => c.SectionId == sectionId && c.UnitId == null).ToListAsync(ct);

    public async Task<IReadOnlyList<Post>> PostsInUnitTreeAsync(string path, CancellationToken ct)
    {
        var below = path + "/";
        return await db.Posts.Where(p => p.UnitPath == path || p.UnitPath!.StartsWith(below)).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<ContentItem>> ContentsInUnitTreeAsync(string path, CancellationToken ct)
    {
        var below = path + "/";
        return await db.Contents.Where(c => c.UnitPath == path || c.UnitPath!.StartsWith(below)).ToListAsync(ct);
    }

    public Task<bool> IsUsedAsync(Guid contentId, CancellationToken ct) => db.PostContents.AnyAsync(c => c.ContentId == contentId, ct);

    public Task<Pipeline?> PipelineAsync(CancellationToken ct) => db.Pipelines.OrderBy(p => p.Id).FirstOrDefaultAsync(ct);

    public async Task<int?> SlugOwnerAsync(string culture, string slug, int exceptPostId, CancellationToken ct)
    {
        var owner = await db.PostSlugs.Where(s => s.Culture == culture && s.Slug == slug && s.PostId != exceptPostId).Select(s => (int?)s.PostId)
            .FirstOrDefaultAsync(ct);
        // Also one another post's live version still has, though its working slugs have moved on.
        return owner ?? await db.PostAddresses.Where(a => a.Culture == culture && a.Slug == slug && a.PostId != exceptPostId && a.IsLive)
            .Join(db.Posts, a => a.PostId, p => p.Id, (a, p) => (int?)p.Id)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyList<PostAddress>> AddressesWithSlugsAsync(IReadOnlyCollection<string> slugs, CancellationToken ct)
    {
        if (slugs.Count == 0) return [];
        // Joined to the posts, which carry the tenant filter.
        return await db.PostAddresses.Where(a => slugs.Contains(a.Slug) && db.Posts.Any(p => p.Id == a.PostId)).AsNoTracking().ToListAsync(ct);
    }

    public async Task<IReadOnlyList<string>> WritersAsync(IReadOnlyList<PublishedPin> pins, CancellationToken ct)
    {
        if (pins.Count == 0) return [];
        var ids = pins.Select(p => p.ContentId).ToList();
        var creators = await db.Contents.Where(c => ids.Contains(c.Id)).Select(c => c.CreatedBy).ToListAsync(ct);
        var revisions = await db.ContentRevisions.Where(r => ids.Contains(r.ContentId)).Select(r => new { r.ContentId, r.Revision, r.By })
            .ToListAsync(ct);
        return creators.Concat(revisions.Where(r => pins.Any(p => p.ContentId == r.ContentId && p.Revision == r.Revision)).Select(r => r.By))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
    }

    public async Task<IReadOnlyList<FeedEntry>> FeedAsync(long after, DateTimeOffset notAfter, int take, int? postId, CancellationToken ct)
    {
        var events = db.Events.Where(e => e.Id > after && e.At <= notAfter);
        if (postId is { } id)
        {
            var contents = db.PostContents.Where(c => c.PostId == id).Select(c => (Guid?)c.ContentId);
            events = events.Where(e => e.PostId == id || contents.Contains(e.ContentId));
        }
        return await events.OrderBy(e => e.Id).Take(take).AsNoTracking().ToListAsync(ct);
    }

    public Task<Post?> TrackedPostAsync(int postId, CancellationToken ct) => db.Posts.FirstOrDefaultAsync(p => p.Id == postId, ct);

    public Task<Post?> PostForCorrectionAsync(int postId, CancellationToken ct) =>
        db.Posts.Include(p => p.ContentLinks).Include(p => p.Slugs).FirstOrDefaultAsync(p => p.Id == postId, ct);

    public ValueTask<Post?> SavedPostAsync(int postId, CancellationToken ct) => db.Posts.FindAsync([postId], ct);

    public void Add(AssetWithdrawal withdrawal) => db.AssetWithdrawals.Add(withdrawal);

    public Task<AssetWithdrawal?> WithdrawalAsync(Guid id, CancellationToken ct) => db.AssetWithdrawals.FirstOrDefaultAsync(w => w.Id == id, ct);

    // ClosedAt narrows in the query; the state decides (one closed in this save has no ClosedAt in the database yet).
    public async Task<IReadOnlyList<AssetWithdrawal>> OpenWithdrawalsAsync(int postId, CancellationToken ct) =>
        (await db.AssetWithdrawals.Where(w => w.PostId == postId && w.ClosedAt == null).ToListAsync(ct)).Where(w => !w.IsClosed).ToList();

    public async Task<IReadOnlyList<AssetWithdrawal>> OpenWithdrawalsOfAsync(Guid itemId, CancellationToken ct) =>
        (await db.AssetWithdrawals.Where(w => w.ItemId == itemId && w.ClosedAt == null).ToListAsync(ct)).Where(w => !w.IsClosed).ToList();

    public Task<bool> IsWorkflowContentAsync(Guid contentId, string? originPostId, CancellationToken ct) =>
        db.Posts.AnyAsync(p => p.WorkflowProjectId != null && !p.WorkflowProjectEnded
            && (p.ContentLinks.Any(c => c.ContentId == contentId) || (originPostId != null && p.PublicId == originPostId)), ct);

    public async Task<(int PostId, string OwnerId)?> CreateKeyAsync(string keyHash, CancellationToken ct)
    {
        var found = await db.PostCreateKeys.AsNoTracking().Where(k => k.KeyHash == keyHash)
            .Select(k => new { k.PostId, k.OwnerId }).FirstOrDefaultAsync(ct);
        return found is null ? null : (found.PostId, found.OwnerId);
    }

    public void Add(PostCreateKey key) => db.PostCreateKeys.Add(key);

    public async Task<bool> TryCreateOnceAsync(string keyHash, Func<Task> work, CancellationToken ct)
    {
        try
        {
            await InTransactionAsync(work, ct);
            return true;
        }
        catch (DbUpdateException)
        {
            // Rolled back. If the key is there now, another request won the race; otherwise the failure is a real one.
            db.ChangeTracker.Clear();
            if (await CreateKeyAsync(keyHash, ct) is null) throw;
            return false;
        }
    }

    public Task<WorkflowSettings?> WorkflowSettingsAsync(CancellationToken ct) =>
        db.WorkflowSettings.OrderBy(s => s.Id).FirstOrDefaultAsync(ct);

    public void Add(WorkflowSettings settings) => db.WorkflowSettings.Add(settings);

    public async Task<IReadOnlyList<PostKindUrl>> PostKindUrlsAsync(CancellationToken ct) =>
        await db.PostKindUrls.OrderBy(r => r.Kind).ToListAsync(ct);

    public async Task<IReadOnlyList<PostKindSettings>> PostKindSettingsAsync(CancellationToken ct) =>
        await db.PostKindSettings.OrderBy(r => r.Kind).ToListAsync(ct);

    public void Add(PostKindSettings row) => db.PostKindSettings.Add(row);

    public void Add(PostKindUrl row) => db.PostKindUrls.Add(row);

    public void Remove(PostKindUrl row) => db.PostKindUrls.Remove(row);

    public Task<WorkflowCommandRecord?> CommandAsync(int postId, string commandKey, CancellationToken ct) =>
        db.WorkflowCommands.AsNoTracking().FirstOrDefaultAsync(c => c.PostId == postId && c.CommandKey == commandKey, ct);

    public async Task<bool> SaveCommandAsync(WorkflowCommandRecord record, CancellationToken ct)
    {
        db.WorkflowCommands.Add(record);
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException e) when (e is not DbUpdateConcurrencyException)
        {
            // Nothing was written. If the record is there now, another request carried the command out first.
            db.ChangeTracker.Clear();
            if (await CommandAsync(record.PostId, record.CommandKey, ct) is null) throw;
            return false;
        }
    }

    public Task<string?> LockingRunAsync(Guid contentId, string? originPostId, int? postId, CancellationToken ct) =>
        db.Posts.Where(p => p.RunId != null && p.RunKilledAt == null && (postId == null || p.Id == postId)
                // A run whose project is over (published) locks nothing any more.
                && !(p.WorkflowProjectEnded && p.WorkflowProjectId == p.RunProjectId)
                && (p.ContentLinks.Any(c => c.ContentId == contentId) || (originPostId != null && p.PublicId == originPostId)))
            .OrderByDescending(p => p.Id).Select(p => p.RunId).FirstOrDefaultAsync(ct);

    public Task<bool> IsRunContentAsync(Guid contentId, string? originPostId, CancellationToken ct) =>
        db.Posts.AnyAsync(p => p.RunId != null
            && (p.ContentLinks.Any(c => c.ContentId == contentId) || (originPostId != null && p.PublicId == originPostId)), ct);

    public async Task<IReadOnlyList<ContentItem>> LockedByAsync(string userId, CancellationToken ct) =>
        await db.Contents.Where(c => c.LockedBy == userId).ToListAsync(ct);

    public async Task<IReadOnlyList<ContentItem>> LockedByRunAsync(string runId, CancellationToken ct) =>
        await db.Contents.Where(c => c.LockRunId == runId).ToListAsync(ct);

    public async Task<IReadOnlyList<ContentItem>> LockedAsync(CancellationToken ct) =>
        await db.Contents.Where(c => c.LockedBy != null).ToListAsync(ct);

    public async Task<IReadOnlyList<Guid>> ExpiredLockIdsAsync(DateTimeOffset now, int take, CancellationToken ct) =>
        await db.Contents.Where(c => c.LockExpiresAt != null && c.LockExpiresAt <= now).OrderBy(c => c.Id).Select(c => c.Id)
            .Take(take).ToListAsync(ct);

    public async Task<IReadOnlyList<SectionProcessingTime>> SectionTimesAsync(string pressId, CancellationToken ct) =>
        await db.SectionProcessingTimes.Where(t => t.PressId == pressId).ToListAsync(ct);

    public void Add(SectionProcessingTime time) => db.SectionProcessingTimes.Add(time);

    public void Remove(SectionProcessingTime time) => db.SectionProcessingTimes.Remove(time);

    public Task SaveChangesAsync(CancellationToken ct) => db.SaveChangesAsync(ct);

    // One UPDATE of the column (the tenant's filter applies), outside the change tracker: the tracked post keeps its
    // pending changes and its version, so the step's own save is the same as before.
    public Task NoteCheckedTreeAsync(int postId, string json, CancellationToken ct) =>
        db.Posts.Where(p => p.Id == postId).ExecuteUpdateAsync(s => s.SetProperty(p => p.CheckedTreeJson, json), ct);

    public async Task InTransactionAsync(Func<Task> work, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            await work();
            return;
        }
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await work();
            await transaction.CommitAsync(ct);
        });
    }
}
