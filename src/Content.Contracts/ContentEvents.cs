namespace soft.square.net.Content.Contracts;

/// <summary>
/// The integration events Content publishes (envelope source <c>content</c>; data camelCase JSON). The subject is
/// <c>post:{id}</c> for a post's events, <c>content:{id}</c> for a content's, and the work item's reference
/// (<see cref="ContentWorkItems.RefOf"/>) for the work-item events. The envelope's unit path is the post's or the content's.
/// Every event is written to the outbox in the save that makes the change, so none is sent for a change that was rolled back.
/// </summary>
public static class ContentEventTypes
{
    public const string Source = "content";

    // Posts.
    /// <summary><see cref="PostCreated"/>: a new post (a draft).</summary>
    public const string PostCreated = "content.post-created.v1";
    /// <summary><see cref="ContentFeedEvent"/> of feed type <c>post.changed</c>: its own values, the order of its contents or its slugs.</summary>
    public const string PostChanged = "content.post-changed.v1";
    /// <summary><see cref="ContentFeedEvent"/> of feed type <c>post.state-changed</c>: another workflow state (<c>PostState</c>).</summary>
    public const string PostStateChanged = "content.post-state-changed.v1";
    /// <summary><see cref="ContentFeedEvent"/> of feed type <c>content.attached</c>: a post now uses a content.</summary>
    public const string ContentAttached = "content.content-attached.v1";
    /// <summary><see cref="ContentFeedEvent"/> of feed type <c>content.detached</c>: a post no longer uses a content.</summary>
    public const string ContentDetached = "content.content-detached.v1";
    /// <summary><see cref="PostCategoriesChanged"/>.</summary>
    public const string PostCategoriesChanged = "content.post-categories-changed.v1";
    /// <summary><see cref="PostUnitChanged"/>.</summary>
    public const string PostUnitChanged = "content.post-unit-changed.v1";

    // What readers get (additive; the events above are unchanged). Only published data.
    /// <summary><see cref="PostPublication"/>: a post that had no live version has one now.</summary>
    public const string PostPublished = "content.post-published.v1";
    /// <summary><see cref="PostPublication"/>: the live version changed (see <see cref="PostPublication.Change"/>).</summary>
    public const string PostUpdated = "content.post-updated.v1";
    /// <summary><see cref="PostUnpublished"/>: the live version was taken down; every address it had is gone.</summary>
    public const string PostUnpublished = "content.post-unpublished.v1";

    /// <summary><see cref="AuthorChanged"/>: a public author record was published, changed or withdrawn.</summary>
    public const string AuthorChanged = "content.author-changed.v1";

    // Contents of the shared library.
    /// <summary><see cref="ContentFeedEvent"/> of feed type <c>content.created</c>.</summary>
    public const string ContentCreated = "content.content-created.v1";
    /// <summary><see cref="ContentFeedEvent"/> of feed type <c>content.changed</c>: a new revision of its values.</summary>
    public const string ContentChanged = "content.content-changed.v1";
    /// <summary><see cref="ContentFeedEvent"/> of feed type <c>content.state-changed</c>: another pipeline stage.</summary>
    public const string ContentStateChanged = "content.content-state-changed.v1";
    /// <summary><see cref="ContentFeedEvent"/> of feed type <c>content.assigned</c>: another section, unit or assignee.</summary>
    public const string ContentAssigned = "content.content-assigned.v1";
    /// <summary><see cref="ContentFeedEvent"/> of feed type <c>content.archived</c>.</summary>
    public const string ContentArchived = "content.content-archived.v1";
    /// <summary>
    /// <see cref="ContentFeedEvent"/> of feed type <c>content.lock-changed</c>: a content was locked or unlocked for a
    /// workflow run (its detail says which, and why). Refreshing a lock raises nothing.
    /// </summary>
    public const string ContentLockChanged = "content.content-lock-changed.v1";

    /// <summary><see cref="ContentFeedEvent"/> of feed type <c>content.deleted</c>.</summary>
    public const string ContentDeleted = "content.content-deleted.v1";
    /// <summary><see cref="ContentValidationFailed"/>: DynamicFields refused a content or a post (the action was refused with 422).</summary>
    public const string ValidationFailed = "content.validation-failed.v1";

    // Work items (the platform's WorkItemAssigned / WorkItemStateChanged records, WorkItemSnapshot inside).
    /// <summary>The platform's <c>WorkItemAssigned</c>: a content got an assignee.</summary>
    public const string WorkItemAssigned = "content.work-item-assigned.v1";
    /// <summary>The platform's <c>WorkItemStateChanged</c>: a content moved to another stage (state = stage key).</summary>
    public const string WorkItemStateChanged = "content.work-item-state-changed.v1";
    /// <summary>The platform's <c>WorkItemRemoved</c>: a content was archived or deleted (its reason says which).</summary>
    public const string WorkItemRemoved = "content.work-item-removed.v1";

    /// <summary>
    /// The integration type of each feed type (<c>GET /events</c>' <c>type</c>): the feed rows are mapped one to one onto the
    /// outbox, with <see cref="ContentFeedEvent"/> as their data. <c>content.validation-failed</c> is not in the map: it has
    /// its own record (<see cref="ValidationFailed"/>).
    /// </summary>
    public static IReadOnlyDictionary<string, string> OfFeedType { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["content.created"] = ContentCreated,
        ["content.changed"] = ContentChanged,
        ["content.state-changed"] = ContentStateChanged,
        ["content.assigned"] = ContentAssigned,
        ["content.archived"] = ContentArchived,
        ["content.deleted"] = ContentDeleted,
        ["content.lock-changed"] = ContentLockChanged,
        ["content.attached"] = ContentAttached,
        ["content.detached"] = ContentDetached,
        ["post.changed"] = PostChanged,
        ["post.state-changed"] = PostStateChanged
    };

    /// <summary>Every type Content publishes.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        PostCreated, PostChanged, PostStateChanged, ContentAttached, ContentDetached, PostCategoriesChanged, PostUnitChanged,
        ContentCreated, ContentChanged, ContentStateChanged, ContentAssigned, ContentArchived, ContentDeleted, ValidationFailed,
        ContentLockChanged,
        WorkItemAssigned, WorkItemStateChanged, WorkItemRemoved, PostPublished, PostUpdated, PostUnpublished, AuthorChanged
    ];

    /// <summary><c>post:{postId}</c>.</summary>
    public static string PostSubject(int postId) => $"post:{postId.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    /// <summary><c>content:{contentId}</c>.</summary>
    public static string ContentSubject(Guid contentId) => $"content:{contentId:D}";

    /// <summary><c>author:{slug}</c>.</summary>
    public static string AuthorSubject(string slug) => $"author:{slug}";
}

/// <summary>
/// Data of <c>content.post-created.v1</c>: the new post (a draft) and how it is filed. <see cref="TermIds"/>: the Taxonomies
/// terms of its categories (the primary one's first; a category that is no term has none), as Organization's Sections list them.
/// </summary>
public sealed record PostCreated(int PostId, string PublicId, int Version, string PostKind, string Title, string OwnerId, string State,
    string PressId, string PrimaryCategoryId, IReadOnlyList<string> Categories, IReadOnlyList<Guid> Contents, Guid? UnitId, string? UnitPath,
    DateTimeOffset CreatedAt, IReadOnlyList<int>? TermIds = null);

/// <summary>Data of <c>content.post-categories-changed.v1</c>: the post's categories now (primary first) and before, and the terms of the new ones.</summary>
public sealed record PostCategoriesChanged(int PostId, string PublicId, int Version, string PressId, string PrimaryCategoryId,
    IReadOnlyList<string> Categories, IReadOnlyList<string> PreviousCategories, Guid? UnitId, string? UnitPath, IReadOnlyList<int>? TermIds = null);

/// <summary>Data of <c>content.post-unit-changed.v1</c>: the post's unit now (null: none) and before.</summary>
public sealed record PostUnitChanged(int PostId, string PublicId, int Version, string PressId, string PrimaryCategoryId,
    IReadOnlyList<string> Categories, Guid? UnitId, string? UnitPath, Guid? PreviousUnitId, IReadOnlyList<int>? TermIds = null);

/// <summary>
/// Data of the events mapped from the feed (<see cref="ContentEventTypes.OfFeedType"/>): the feed row as <c>GET /events</c>
/// serves it, without its id. <see cref="FeedType"/> is the row's type; <see cref="Version"/> the version of the post or
/// content after the change.
/// </summary>
public sealed record ContentFeedEvent(string FeedType, int? PostId, Guid? ContentId, int Version, int? Revision, string? Stage,
    string? PostState, string By, DateTimeOffset At, string? Detail);

/// <summary>A public address of a post: <c>/{prefix}/{slug}</c> in one culture; no culture for a post without slugs.</summary>
public sealed record PostAddressRef(string? Culture, string Path);

/// <summary>
/// Data of <c>content.author-changed.v1</c>: a public author record as it is after the change, by its address only. Read what
/// readers get with <c>GET /public/authors/{language}/{slug}</c>. A record that is not public, and was not, raises nothing.
/// </summary>
/// <param name="Slug">The record's address.</param>
/// <param name="PreviousSlug">The address it had until now, when that was public and is another one.</param>
/// <param name="Published">False: the record was withdrawn, and that route answers 404.</param>
public sealed record AuthorChanged(string Slug, string? PreviousSlug, bool Published);

/// <summary>What <see cref="PostPublication.Change"/> says.</summary>
public static class PostPublicationChanges
{
    /// <summary>It went live (<c>content.post-published.v1</c>).</summary>
    public const string Published = "published";
    /// <summary>A new version replaced the live one.</summary>
    public const string Republished = "republished";
    /// <summary>A translation of the live version changed.</summary>
    public const string Translations = "translations";
    /// <summary>The categories or the unit changed.</summary>
    public const string Filing = "filing";
    /// <summary>A withdrawn file became a placeholder in the live version (a system correction, MD3).</summary>
    public const string AssetWithdrawn = "asset-withdrawn";
}

/// <summary>
/// Data of <c>content.post-published.v1</c> and <c>content.post-updated.v1</c>: the live version as it is after the change.
/// Read its text with <c>GET /public/{publicId}?culture=</c>; nothing of a draft is in here.
/// </summary>
/// <param name="PostId">The post's id in its tenant.</param>
/// <param name="PublicId">The post's permanent public id.</param>
/// <param name="Version">The post's version after the change; it only grows, so an older event can be dropped.</param>
/// <param name="Change">What happened (<see cref="PostPublicationChanges"/>).</param>
/// <param name="PostKind">The post's kind, such as <c>post.news</c>.</param>
/// <param name="Title">The published title.</param>
/// <param name="PressId">The press the post belongs to.</param>
/// <param name="PrimaryCategoryId">The primary category.</param>
/// <param name="UnitId">The post's Organization unit (its section); null when it has none.</param>
/// <param name="UnitPath">The unit's path in the organization tree; null when the post has no unit.</param>
/// <param name="UrlPrefix">The URL prefix the live version was published under; null when it has none.</param>
/// <param name="PublishedAt">When the live version was published.</param>
/// <param name="UpdatedAt">When what readers get last changed.</param>
/// <param name="By">The id of the user who made the change; it must not reach readers.</param>
/// <param name="Permalink">The canonical path, made by the kind's URL pattern when it was published (<c>/{urlPrefix}/{slug}</c>,
/// or <c>/news/2026/12/02/{publicId}</c> for dated news); null when the post has no URL prefix.</param>
/// <param name="PublicPath">The permanent API path, <c>/api/content/public/{publicId}</c>.</param>
/// <param name="Addresses">Every address of the live version: one per culture it has a slug in, or one without a culture
/// (for every language) when its kind's pattern ends with the public id or it has no slug.</param>
/// <param name="RedirectsFrom">Earlier addresses that answer with a redirect to this post now. One that another post has
/// since taken is not listed; when another post takes one later, that post's own event lists it in
/// <see cref="Addresses"/>, which wins.</param>
/// <param name="Languages">The languages the live version is translated into (its own language is not among them).</param>
/// <param name="Categories">The categories, the primary one first.</param>
/// <param name="OwnerId">Authors are user ids, for services to resolve; they must not reach readers as they are.</param>
/// <param name="WriterIds">Who made the contents of the live version, and who wrote the revisions it shows.</param>
public sealed record PostPublication(int PostId, string PublicId, int Version, string Change, string PostKind, string Title,
    string PressId, string PrimaryCategoryId, IReadOnlyList<string> Categories, Guid? UnitId, string? UnitPath,
    string PublicPath, string? Permalink, string? UrlPrefix, IReadOnlyList<PostAddressRef> Addresses,
    IReadOnlyList<PostAddressRef> RedirectsFrom, IReadOnlyList<string> Languages, string OwnerId, IReadOnlyList<string> WriterIds,
    DateTimeOffset PublishedAt, DateTimeOffset UpdatedAt, string By);

/// <summary>Data of <c>content.post-unpublished.v1</c>.</summary>
/// <param name="PostId">The post's id in its tenant.</param>
/// <param name="PublicId">The post's permanent public id.</param>
/// <param name="Version">The post's version after the removal; it only grows, so an older event can be dropped.</param>
/// <param name="Reason">Why it came down (<see cref="PostRemovalReason"/>).</param>
/// <param name="PostKind">The post's kind, such as <c>post.news</c>.</param>
/// <param name="PressId">The press the post belongs to.</param>
/// <param name="PrimaryCategoryId">The primary category.</param>
/// <param name="Categories">The categories, the primary one first.</param>
/// <param name="UnitId">The post's Organization unit (its section); null when it has none.</param>
/// <param name="UnitPath">The unit's path in the organization tree; null when the post has no unit.</param>
/// <param name="PublicPath">The permanent API path, <c>/api/content/public/{publicId}</c>.</param>
/// <param name="Permalink">The canonical path it had.</param>
/// <param name="Addresses">Every address that answers "gone" now: the ones it had live and its earlier ones, without those
/// another post holds.</param>
/// <param name="Languages">The languages the removed version was translated into.</param>
/// <param name="OwnerId">The owner's user id; it must not reach readers.</param>
/// <param name="WriterIds">The user ids of who made and wrote the removed version's contents; they must not reach readers.</param>
/// <param name="At">When it was taken down.</param>
/// <param name="By">The id of the user who took it down; it must not reach readers.</param>
public sealed record PostUnpublished(int PostId, string PublicId, int Version, string Reason, string PostKind, string PressId,
    string PrimaryCategoryId, IReadOnlyList<string> Categories, Guid? UnitId, string? UnitPath, string PublicPath, string? Permalink,
    IReadOnlyList<PostAddressRef> Addresses, IReadOnlyList<string> Languages, string OwnerId, IReadOnlyList<string> WriterIds,
    DateTimeOffset At, string By);

/// <summary>Why a post stopped being published.</summary>
public static class PostRemovalReason
{
    public const string Unpublished = "unpublished";
    public const string Takedown = "takedown";
    /// <summary>Reserved: nothing deletes a post today.</summary>
    public const string Deleted = "deleted";
}

/// <summary>
/// One problem DynamicFields found: a JSON Pointer into what was checked, its message (in the language of the request that
/// was refused), and the node it is in. <see cref="Code"/> and <see cref="Args"/> are DynamicFields' stable issue code
/// (<c>required</c>, <c>max-length</c>, …) and the values its text names, so a reader can show its own text; null when the
/// problem has none (an older DynamicFields).
/// </summary>
public sealed record ContentProblem(string Path, string Message, string? NodeId, string? Code = null,
    IReadOnlyDictionary<string, string>? Args = null);

/// <summary>
/// Data of <c>content.validation-failed.v1</c>. <see cref="Check"/> is <c>node</c> (a content's action into a review or
/// accepted stage: DynamicFields' <c>validate-node</c>) or <c>post</c> (a post's approve, schedule or publish: <c>validate</c>).
/// <see cref="Action"/> is the pipeline action or the post step that was refused.
/// </summary>
public sealed record ContentValidationFailed(string Check, string Action, Guid? ContentId, int? PostId, int Version,
    IReadOnlyList<ContentProblem> Problems, string By, DateTimeOffset At)
{
    public const string NodeCheck = "node";
    public const string PostCheck = "post";
}
