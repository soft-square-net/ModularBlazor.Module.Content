using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.FeedAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PipelineAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.WithdrawalAggregate;
using soft.square.net.WebApi.Modules.Content.Core.WorkflowAggregate;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Contents;

/// <summary>
/// The module's unit of work for changes that span posts and contents (one save, all or nothing), and the reads the
/// repositories' specifications cannot express. Implemented over the module's DbContext; everything tracked is written by
/// <see cref="SaveChangesAsync"/> (or by a repository's Update, which saves the same context).
/// </summary>
public interface IContentStore
{
    /// <summary>Adds a new content to the save (no write yet).</summary>
    void Add(ContentItem content);

    /// <summary>Removes a content in the save (the caller has checked that no post uses it).</summary>
    void Remove(ContentItem content);

    /// <summary>Adds an outbox row to the save (the feed writer; never called by use cases).</summary>
    void Add(FeedEntry entry);

    void Add(Pipeline pipeline);

    /// <summary>The contents with these ids, tracked (including ones added to this save but not written yet).</summary>
    Task<IReadOnlyList<ContentItem>> ContentsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct);

    /// <summary>The values of one revision of a content.</summary>
    Task<PostNode?> RevisionAsync(Guid contentId, int revision, CancellationToken ct);

    /// <summary>A post's revisions, oldest first, without their documents (untracked).</summary>
    Task<IReadOnlyList<PostRevisionInfo>> PostRevisionsAsync(int postId, CancellationToken ct);

    /// <summary>One revision of a post with its document (untracked); null when it has none of that number.</summary>
    Task<PostRevision?> PostRevisionAsync(int postId, int revision, CancellationToken ct);

    /// <summary>The posts that use this content, tracked with their contents.</summary>
    Task<IReadOnlyList<Post>> PostsUsingAsync(Guid contentId, CancellationToken ct);

    /// <summary>The ids of the posts that use these contents, untracked (the live fan-out of a content's feed rows).</summary>
    Task<IReadOnlyList<(Guid ContentId, int PostId)>> PostIdsUsingAsync(IReadOnlyCollection<Guid> contentIds, CancellationToken ct);

    /// <summary>A post's grant scopes (press, categories, unit and its ancestors), untracked; null when there is no such post in the tenant.</summary>
    Task<IReadOnlyCollection<string>?> PostScopesAsync(int postId, CancellationToken ct);

    /// <summary>The contents still given to this Shifts section (no unit yet), tracked.</summary>
    Task<IReadOnlyList<ContentItem>> ContentsInSectionAsync(string sectionId, CancellationToken ct);

    /// <summary>The posts whose unit is the unit at <paramref name="path"/> or below it, tracked.</summary>
    Task<IReadOnlyList<Post>> PostsInUnitTreeAsync(string path, CancellationToken ct);

    /// <summary>The contents whose unit is the unit at <paramref name="path"/> or below it, tracked.</summary>
    Task<IReadOnlyList<ContentItem>> ContentsInUnitTreeAsync(string path, CancellationToken ct);

    /// <summary>Whether any post uses this content.</summary>
    Task<bool> IsUsedAsync(Guid contentId, CancellationToken ct);

    /// <summary>The tenant's published pipeline, tracked; null when it uses the default.</summary>
    Task<Pipeline?> PipelineAsync(CancellationToken ct);

    /// <summary>The id of another post that has this slug in this culture, if any.</summary>
    Task<int?> SlugOwnerAsync(string culture, string slug, int exceptPostId, CancellationToken ct);
    /// <summary>Every post's address rows with one of these slugs (any prefix, live or retired), as stored.</summary>
    Task<IReadOnlyList<PostAddress>> AddressesWithSlugsAsync(IReadOnlyCollection<string> slugs, CancellationToken ct);
    /// <summary>Who made these contents, and who wrote these revisions of them.</summary>
    Task<IReadOnlyList<string>> WritersAsync(IReadOnlyList<PublishedPin> pins, CancellationToken ct);

    /// <summary>
    /// Feed rows after <paramref name="after"/> and no newer than <paramref name="notAfter"/>, oldest first: all of the tenant's,
    /// or (with <paramref name="postId"/>) the post's own and those of the contents it uses.
    /// </summary>
    Task<IReadOnlyList<FeedEntry>> FeedAsync(long after, DateTimeOffset notAfter, int take, int? postId, CancellationToken ct);

    /// <summary>One post, tracked (for a change that is saved by someone else, such as the inbox); null when unknown.</summary>
    Task<Post?> TrackedPostAsync(int postId, CancellationToken ct);

    /// <summary>One post as a correction of its live version needs it (its contents and slugs loaded), tracked.</summary>
    Task<Post?> PostForCorrectionAsync(int postId, CancellationToken ct);

    /// <summary>A post this unit of work already tracks, without asking the database (read only when it does not).</summary>
    ValueTask<Post?> SavedPostAsync(int postId, CancellationToken ct);

    /// <summary>Adds a withdrawn file's work item to the save.</summary>
    void Add(AssetWithdrawal withdrawal);

    /// <summary>One withdrawal, tracked; null when unknown.</summary>
    Task<AssetWithdrawal?> WithdrawalAsync(Guid id, CancellationToken ct);

    /// <summary>A post's withdrawals that are not closed, tracked.</summary>
    Task<IReadOnlyList<AssetWithdrawal>> OpenWithdrawalsAsync(int postId, CancellationToken ct);

    /// <summary>The withdrawals of a file that are not closed, tracked.</summary>
    Task<IReadOnlyList<AssetWithdrawal>> OpenWithdrawalsOfAsync(Guid itemId, CancellationToken ct);

    /// <summary>Whether a post the newsroom workflow is working on uses this content, or the content was made for it.</summary>
    Task<bool> IsWorkflowContentAsync(Guid contentId, string? originPostId, CancellationToken ct);

    /// <summary>The post created with this idempotency key (<see cref="PostCreateKey.Hash"/>) and its owner, if any.</summary>
    Task<(int PostId, string OwnerId)?> CreateKeyAsync(string keyHash, CancellationToken ct);

    void Add(PostCreateKey key);

    /// <summary>
    /// <see cref="InTransactionAsync"/> for work that writes the key with this hash: false when another request wrote the
    /// same key first (nothing of this work is kept then).
    /// </summary>
    Task<bool> TryCreateOnceAsync(string keyHash, Func<Task> work, CancellationToken ct);

    /// <summary>The tenant's workflow switch, tracked; null while it was never set.</summary>
    Task<WorkflowSettings?> WorkflowSettingsAsync(CancellationToken ct);

    void Add(WorkflowSettings settings);

    /// <summary>The tenant's own URL patterns of post kinds, tracked (a kind without a row has its default pattern).</summary>
    Task<IReadOnlyList<PostKindUrl>> PostKindUrlsAsync(CancellationToken ct);

    void Add(PostKindUrl row);

    void Remove(PostKindUrl row);

    /// <summary>The tenant's content type settings of post kinds, tracked (a kind without a row has none).</summary>
    Task<IReadOnlyList<PostKindSettings>> PostKindSettingsAsync(CancellationToken ct);

    void Add(PostKindSettings row);

    /// <summary>The command this post already carried out under this key (the hash of its id), if any.</summary>
    Task<WorkflowCommandRecord?> CommandAsync(int postId, string commandKey, CancellationToken ct);

    /// <summary>
    /// Saves everything tracked with this command's record, in one save: false when another request recorded the same
    /// command first (nothing is kept then).
    /// </summary>
    Task<bool> SaveCommandAsync(WorkflowCommandRecord record, CancellationToken ct);

    /// <summary>
    /// The run that locks this content: that of a post bound to a run whose project was not killed, which uses it or which it
    /// was made for. With <paramref name="postId"/>, that post's only. Null when there is none.
    /// </summary>
    Task<string?> LockingRunAsync(Guid contentId, string? originPostId, int? postId, CancellationToken ct);

    /// <summary>Whether a post bound to a run (killed or not) uses this content, or the content was made for it.</summary>
    Task<bool> IsRunContentAsync(Guid contentId, string? originPostId, CancellationToken ct);

    /// <summary>The contents this user holds a lock of (expired ones included), tracked.</summary>
    Task<IReadOnlyList<ContentItem>> LockedByAsync(string userId, CancellationToken ct);

    /// <summary>The contents locked for this run (expired ones included), tracked.</summary>
    Task<IReadOnlyList<ContentItem>> LockedByRunAsync(string runId, CancellationToken ct);

    /// <summary>Every content with a lock, tracked.</summary>
    Task<IReadOnlyList<ContentItem>> LockedAsync(CancellationToken ct);

    /// <summary>Contents whose lock expired by <paramref name="now"/>, at most <paramref name="take"/>.</summary>
    Task<IReadOnlyList<Guid>> ExpiredLockIdsAsync(DateTimeOffset now, int take, CancellationToken ct);

    /// <summary>The processing times of a press's sections, tracked.</summary>
    Task<IReadOnlyList<SectionProcessingTime>> SectionTimesAsync(string pressId, CancellationToken ct);

    void Add(SectionProcessingTime time);

    void Remove(SectionProcessingTime time);

    Task SaveChangesAsync(CancellationToken ct);

    /// <summary>
    /// Records what DynamicFields last checked of a post's tree (<see cref="Post.CheckedTreeJson"/>) at once and on its own:
    /// it neither saves the pending changes nor counts the post's version up, so a check's refusal and a step's save stay
    /// as they were.
    /// </summary>
    Task NoteCheckedTreeAsync(int postId, string json, CancellationToken ct);

    /// <summary>
    /// Runs <paramref name="work"/> (which saves, maybe several times) in one transaction: all of it commits or none
    /// (inside an open transaction it simply joins it). For a change whose event needs an id the first save gives.
    /// </summary>
    Task InTransactionAsync(Func<Task> work, CancellationToken ct);
}

/// <summary>A post revision without its document (<see cref="PostRevision"/>).</summary>
public sealed record PostRevisionInfo(int Revision, string Kind, string By, string Action, PostState State, DateTimeOffset At, string Title,
    string SchemaId, int SchemaVersion);
