using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.FeedAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PipelineAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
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

    public Task<IReadOnlyList<Post>> PostsUsingAsync(Guid contentId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Post>>(Posts.Where(p => p.ContentLinks.Any(c => c.ContentId == contentId)).ToList());

    public Task<IReadOnlyList<(Guid ContentId, int PostId)>> PostIdsUsingAsync(IReadOnlyCollection<Guid> contentIds, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<(Guid ContentId, int PostId)>>(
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
