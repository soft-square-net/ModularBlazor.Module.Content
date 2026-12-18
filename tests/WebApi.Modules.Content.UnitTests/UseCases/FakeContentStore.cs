using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.FeedAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PipelineAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.WithdrawalAggregate;
using soft.square.net.WebApi.Modules.Content.Core.WorkflowAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases;

/// <summary>
/// <see cref="IContentStore"/> in memory. A save hands the raised feed events to the outbox, as the platform's
/// TenantDbContext does with the module's handlers.
/// </summary>
public sealed class FakeContentStore : IContentStore
{
    public List<ContentItem> Contents { get; } = [];
    public List<Post> Posts { get; } = [];
    public List<FeedEntry> Feed { get; } = [];
    public Pipeline? Pipeline { get; set; }
    public int Saves { get; private set; }
    /// <summary>When set, a save also hands its events to the integration publisher (as FeedEventsToOutbox and WorkItemsToOutbox do).</summary>
    public soft.square.net.WebApi.Modules.Content.UseCases.Events.ContentEventPublisher? Publisher { get; set; }

    public void Add(ContentItem content) => Contents.Add(content);
    /// <summary>Removed contents whose events the next save still has to hand on.</summary>
    private readonly List<ContentItem> _removed = [];
    public void Remove(ContentItem content)
    {
        Contents.Remove(content);
        _removed.Add(content);
    }
    public void Add(FeedEntry entry) => Feed.Add(entry);
    public void Add(Pipeline pipeline) => Pipeline = pipeline;

    public Task<IReadOnlyList<ContentItem>> ContentsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ContentItem>>(Contents.Where(c => ids.Contains(c.Id)).ToList());

    public Task<PostNode?> RevisionAsync(Guid contentId, int revision, CancellationToken ct) =>
        Task.FromResult(Contents.FirstOrDefault(c => c.Id == contentId)?.Revisions.FirstOrDefault(r => r.Revision == revision)?.Node);

    public Task<IReadOnlyList<PostRevisionInfo>> PostRevisionsAsync(int postId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PostRevisionInfo>>([.. (Posts.FirstOrDefault(p => p.Id == postId)?.Revisions ?? []).OrderBy(r => r.Revision)
            .Select(r => new PostRevisionInfo(r.Revision, r.Kind, r.By, r.Action, r.State, r.At, r.Title, r.SchemaId, r.SchemaVersion))]);

    public Task<PostRevision?> PostRevisionAsync(int postId, int revision, CancellationToken ct) =>
        Task.FromResult(Posts.FirstOrDefault(p => p.Id == postId)?.Revisions.FirstOrDefault(r => r.Revision == revision));

    public Task<IReadOnlyList<Post>> PostsUsingAsync(Guid contentId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Post>>(Posts.Where(p => p.ContentLinks.Any(c => c.ContentId == contentId)).ToList());

    /// <summary>When set, <see cref="PostIdsUsingAsync"/> throws it (a read that fails after the commit).</summary>
    public Exception? PostIdsUsingFails { get; set; }

    public Task<IReadOnlyList<(Guid ContentId, int PostId)>> PostIdsUsingAsync(IReadOnlyCollection<Guid> contentIds, CancellationToken ct) =>
        PostIdsUsingFails is { } fails ? Task.FromException<IReadOnlyList<(Guid ContentId, int PostId)>>(fails) : Task.FromResult<IReadOnlyList<(Guid ContentId, int PostId)>>(
            Posts.SelectMany(p => p.ContentLinks.Where(c => contentIds.Contains(c.ContentId)).Select(c => (c.ContentId, p.Id))).Distinct().ToList());

    public Task<IReadOnlyCollection<string>?> PostScopesAsync(int postId, CancellationToken ct) =>
        Task.FromResult(Posts.FirstOrDefault(p => p.Id == postId)?.Scopes);

    public Task<IReadOnlyList<ContentItem>> ContentsInSectionAsync(string sectionId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ContentItem>>(Contents.Where(c => c.SectionId == sectionId && c.UnitId == null).ToList());

    public Task<IReadOnlyList<Post>> PostsInUnitTreeAsync(string path, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Post>>(Posts.Where(p => p.UnitPath == path || (p.UnitPath?.StartsWith(path + "/") ?? false)).ToList());

    public Task<IReadOnlyList<ContentItem>> ContentsInUnitTreeAsync(string path, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ContentItem>>(Contents.Where(c => c.UnitPath == path || (c.UnitPath?.StartsWith(path + "/") ?? false)).ToList());

    public Task<bool> IsUsedAsync(Guid contentId, CancellationToken ct) => Task.FromResult(Posts.Any(p => p.ContentLinks.Any(c => c.ContentId == contentId)));

    public Task<Pipeline?> PipelineAsync(CancellationToken ct) => Task.FromResult(Pipeline);

    public Task<int?> SlugOwnerAsync(string culture, string slug, int exceptPostId, CancellationToken ct) =>
        Task.FromResult(Posts.Where(p => p.Id != exceptPostId && p.Slugs.Any(s => s.Culture == culture && s.Slug == slug)).Select(p => (int?)p.Id).FirstOrDefault());

    public Task<IReadOnlyList<PostAddress>> AddressesWithSlugsAsync(IReadOnlyCollection<string> slugs, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PostAddress>>(Posts.SelectMany(p => p.Addresses).Where(a => slugs.Contains(a.Slug)).ToList());

    public Task<IReadOnlyList<string>> WritersAsync(IReadOnlyList<PublishedPin> pins, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<string>>(Contents.Where(c => pins.Any(p => p.ContentId == c.Id))
            .SelectMany(c => c.Revisions.Where(r => pins.Any(p => p.ContentId == c.Id && p.Revision == r.Revision)).Select(r => r.By).Prepend(c.CreatedBy))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList());

    public Task<IReadOnlyList<FeedEntry>> FeedAsync(long after, DateTimeOffset notAfter, int take, int? postId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<FeedEntry>>(Feed.Take(take).ToList());

    public Task<Post?> TrackedPostAsync(int postId, CancellationToken ct) => Task.FromResult(Posts.FirstOrDefault(p => p.Id == postId));
    public Task<Post?> PostForCorrectionAsync(int postId, CancellationToken ct) => TrackedPostAsync(postId, ct);
    public ValueTask<Post?> SavedPostAsync(int postId, CancellationToken ct) => new(Posts.FirstOrDefault(p => p.Id == postId));
    public List<AssetWithdrawal> Withdrawals { get; } = [];
    public void Add(AssetWithdrawal withdrawal) => Withdrawals.Add(withdrawal);
    public Task<AssetWithdrawal?> WithdrawalAsync(Guid id, CancellationToken ct) => Task.FromResult(Withdrawals.FirstOrDefault(w => w.Id == id));
    public Task<IReadOnlyList<AssetWithdrawal>> OpenWithdrawalsAsync(int postId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<AssetWithdrawal>>([.. Withdrawals.Where(w => w.PostId == postId && !w.IsClosed)]);
    public Task<IReadOnlyList<AssetWithdrawal>> OpenWithdrawalsOfAsync(Guid itemId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<AssetWithdrawal>>([.. Withdrawals.Where(w => w.ItemId == itemId && !w.IsClosed)]);

    public Task<bool> IsWorkflowContentAsync(Guid contentId, string? originPostId, CancellationToken ct) =>
        Task.FromResult(Posts.Any(p => p.IsWorkflowManaged
            && (p.ContentLinks.Any(c => c.ContentId == contentId) || (originPostId != null && p.PublicId == originPostId))));

    public List<PostCreateKey> Keys { get; } = [];
    /// <summary>Another request that writes this key while the next create is writing it.</summary>
    public PostCreateKey? RacingKey { get; set; }

    public Task<(int PostId, string OwnerId)?> CreateKeyAsync(string keyHash, CancellationToken ct) =>
        Task.FromResult<(int PostId, string OwnerId)?>(
            Keys.FirstOrDefault(k => k.KeyHash == keyHash) is { } key ? (key.PostId, key.OwnerId) : null);

    public void Add(PostCreateKey key) => Keys.Add(key);

    public async Task<bool> TryCreateOnceAsync(string keyHash, Func<Task> work, CancellationToken ct)
    {
        var before = Keys.ToList();
        await InTransactionAsync(work, ct);
        if (RacingKey is not { } winner || winner.KeyHash != keyHash) return true;
        Keys.Clear();
        Keys.AddRange([.. before, winner]);
        return false;
    }

    public int Transactions { get; private set; }

    public async Task InTransactionAsync(Func<Task> work, CancellationToken ct)
    {
        Transactions++;
        await work();
    }

    public WorkflowSettings? Settings { get; set; }
    public List<WorkflowCommandRecord> Commands { get; } = [];
    public List<SectionProcessingTime> SectionTimes { get; } = [];

    /// <summary>Turns the tenant's workflow switch on.</summary>
    public void CommandsOn() => Settings = WorkflowSettings.Create(true, "admin", DateTimeOffset.UnixEpoch);

    public Task<WorkflowSettings?> WorkflowSettingsAsync(CancellationToken ct) => Task.FromResult(Settings);
    public void Add(WorkflowSettings settings) => Settings = settings;

    public List<PostKindUrl> KindUrls { get; } = [];
    public Task<IReadOnlyList<PostKindUrl>> PostKindUrlsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<PostKindUrl>>([.. KindUrls]);
    public void Add(PostKindUrl row) => KindUrls.Add(row);
    public List<PostKindSettings> KindSettings { get; } = [];
    public Task<IReadOnlyList<PostKindSettings>> PostKindSettingsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<PostKindSettings>>([.. KindSettings]);
    public void Add(PostKindSettings row) => KindSettings.Add(row);
    public void Remove(PostKindUrl row) => KindUrls.Remove(row);

    public Task<WorkflowCommandRecord?> CommandAsync(int postId, string commandKey, CancellationToken ct) =>
        Task.FromResult(Commands.FirstOrDefault(c => c.PostId == postId && c.CommandKey == commandKey));

    public async Task<bool> SaveCommandAsync(WorkflowCommandRecord record, CancellationToken ct)
    {
        if (Commands.Any(c => c.PostId == record.PostId && c.CommandKey == record.CommandKey)) return false;
        Commands.Add(record);
        await SaveChangesAsync(ct);
        return true;
    }

    private static bool Uses(Post post, Guid contentId, string? originPostId) =>
        post.ContentLinks.Any(c => c.ContentId == contentId) || (originPostId != null && post.PublicId == originPostId);

    public Task<string?> LockingRunAsync(Guid contentId, string? originPostId, int? postId, CancellationToken ct) =>
        Task.FromResult(Posts.Where(p => p.RunId != null && p.RunKilledAt == null && (postId == null || p.Id == postId)
                && !(p.WorkflowProjectEnded && p.WorkflowProjectId == p.RunProjectId) && Uses(p, contentId, originPostId))
            .Select(p => p.RunId).FirstOrDefault());

    public Task<bool> IsRunContentAsync(Guid contentId, string? originPostId, CancellationToken ct) =>
        Task.FromResult(Posts.Any(p => p.RunId != null && Uses(p, contentId, originPostId)));

    private Task<IReadOnlyList<ContentItem>> Where(Func<ContentItem, bool> match) =>
        Task.FromResult<IReadOnlyList<ContentItem>>(Contents.Where(match).ToList());

    public Task<IReadOnlyList<ContentItem>> LockedByAsync(string userId, CancellationToken ct) => Where(c => c.LockedBy == userId);
    public Task<IReadOnlyList<ContentItem>> LockedByRunAsync(string runId, CancellationToken ct) => Where(c => c.LockRunId == runId);
    public Task<IReadOnlyList<ContentItem>> LockedAsync(CancellationToken ct) => Where(c => c.LockedBy != null);

    public Task<IReadOnlyList<Guid>> ExpiredLockIdsAsync(DateTimeOffset now, int take, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Guid>>(Contents.Where(c => c.LockExpiresAt <= now).Select(c => c.Id).Take(take).ToList());

    public Task<IReadOnlyList<SectionProcessingTime>> SectionTimesAsync(string pressId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<SectionProcessingTime>>(SectionTimes.Where(t => t.PressId == pressId).ToList());

    public void Add(SectionProcessingTime time) => SectionTimes.Add(time);
    public void Remove(SectionProcessingTime time) => SectionTimes.Remove(time);

    /// <summary>The checked trees noted, by post (<see cref="NoteCheckedTreeAsync"/>), in order.</summary>
    public List<(int PostId, string Json)> CheckedTrees { get; } = [];

    public Task NoteCheckedTreeAsync(int postId, string json, CancellationToken ct)
    {
        CheckedTrees.Add((postId, json));
        Posts.FirstOrDefault(p => p.Id == postId)?.NoteCheckedTree(json);
        return Task.CompletedTask;
    }

    public Task SaveChangesAsync(CancellationToken ct)
    {
        Saves++;
        foreach (var owner in Contents.Concat(_removed).Cast<IHasDomainEvents>().Concat(Posts).ToList())
            foreach (var e in owner.TakeDomainEvents())
            {
                if (e is FeedEvent feed)
                {
                    Feed.Add(FeedEntry.From(feed));
                    Publisher?.Feed(feed);
                }
                else if (e is ContentWorkItemChanged change) Publisher?.WorkItem(change);
                else if (e is ContentWorkItemRemoved removed) Publisher?.WorkItemRemoved(removed);
            }
        _removed.Clear();
        return Task.CompletedTask;
    }
}
