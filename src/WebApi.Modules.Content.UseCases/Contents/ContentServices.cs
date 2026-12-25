using soft.square.net.WebApi.Modules.Content.Core;
using System.Text.Json;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PipelineAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Contents;

/// <summary>The tenant's pipeline: the published one, or the built-in default. Read once per request.</summary>
public sealed class ContentPipelines(IContentStore store)
{
    private PipelineDefinition? _current;

    public async Task<PipelineDefinition> CurrentAsync(CancellationToken ct) =>
        _current ??= (await store.PipelineAsync(ct))?.Definition ?? PipelineDefinition.Default;

    /// <summary>The stage a content is in; a stage a newer definition dropped counts as a work stage nobody may edit in.</summary>
    public static PipelineStage StageOf(PipelineDefinition pipeline, ContentItem content) =>
        pipeline.FindStage(content.Stage) ?? new PipelineStage(content.Stage, StageKind.Work, []);
}

/// <summary>Who may do what to a content: the pipeline's who tokens, and who may see it.</summary>
public sealed class ContentAccess(PostAccess access)
{
    public string Me => access.Me;
    public DateTimeOffset Now => access.Now;
    public PostAccess Posts => access;

    /// <summary>Whether the caller matches one of the tokens: assignee, creator, or a permission held on the content's scopes.</summary>
    public async Task<bool> MatchesAsync(ContentItem content, IReadOnlyList<string> who, CancellationToken ct)
    {
        foreach (var token in who)
        {
            if (content.Matches(token, Me)) return true;
            if (token is PipelineDefinition.Assignee or PipelineDefinition.Creator) continue;
            if (await access.HasAsync(token, content.Scopes, ct)) return true;
        }
        return false;
    }

    /// <summary>
    /// <see cref="MatchesAsync"/> for this user: the caller with their own rights, or another person (a workflow command's
    /// decider) with their grants.
    /// </summary>
    public async Task<bool> UserMatchesAsync(ContentItem content, IReadOnlyList<string> who, string userId, CancellationToken ct)
    {
        if (userId == Me) return await MatchesAsync(content, who, ct);
        foreach (var token in who)
        {
            if (content.Matches(token, userId)) return true;
            if (token is PipelineDefinition.Assignee or PipelineDefinition.Creator) continue;
            if (await access.UserHasAsync(userId, token, content.Scopes, ct)) return true;
        }
        return false;
    }

    public async Task<Result> RequireAsync(ContentItem content, IReadOnlyList<string> who, string what, CancellationToken ct) =>
        await MatchesAsync(content, who, ct) ? Result.Success() : Result.Forbidden(Texts.T("You may not {0} ({1}).", what, string.Join(" or ", who)));

    /// <summary>The creator, the assignee, or anyone holding a content permission on its press or category.</summary>
    public async Task<bool> SeesAsync(ContentItem content, CancellationToken ct) =>
        content.CreatedBy == Me || content.AssigneeId == Me || await access.SeesAsync(content.Scopes, ct)
        || await access.HasAsync(ContentPermissions.Author, content.Scopes, ct) || await access.HasAsync(ContentPermissions.Review, content.Scopes, ct);
}

/// <summary>
/// A post's contents: loading them, the working document, and the publication plan (the pinned revisions and the document
/// assembled from them).
/// </summary>
/// <para>MD2: with <see cref="AssetPinning"/> (the application's container), a publication's document pins the files it
/// shows (their versions and Media's texts): <see cref="PlanAsync"/> and <see cref="DueDocumentAsync"/>.</para>
/// <para>A post about to go live for the first time takes the tenant's default language
/// (<see cref="FollowDefaultLanguage"/>).</para>
public sealed class PostContents(IContentStore store, AssetPinning? pinning = null, ITenantContext? tenant = null,
    IOptions<ContentOptions>? options = null)
{
    /// <summary>
    /// <see cref="Post.FollowDefaultLanguage"/> with the tenant's default: every way to publish or schedule passes here
    /// (<see cref="PlanAsync"/>, <see cref="DueDocumentAsync"/>, a workflow's scheduled post).
    /// </summary>
    public void FollowDefaultLanguage(Post post) => post.FollowDefaultLanguage(options?.Value.LanguageOf(tenant?.TenantId));

    public async Task<Dictionary<Guid, ContentItem>> LoadAsync(Post post, CancellationToken ct) =>
        post.ContentLinks.Count == 0
            ? []
            : (await store.ContentsAsync(post.ContentLinks.Select(c => c.ContentId).ToList(), ct)).ToDictionary(c => c.Id);

    /// <summary>The working document of the post from its root and these contents, in this order.</summary>
    public static PostDocument Working(Post post, IEnumerable<Guid> order, IReadOnlyDictionary<Guid, ContentItem> contents) =>
        PostComposition.Working(post.Root, order, contents);

    /// <summary>The working document of the post from its root and these contents, as this tree.</summary>
    public static PostDocument Working(Post post, IEnumerable<ContentRef> tree, IReadOnlyDictionary<Guid, ContentItem> contents) =>
        PostComposition.Working(post.Root, tree, contents);

    /// <summary>
    /// Checks the tree against the contents' fields: only a body or a section (<see cref="BodyTree.IsContainer"/>) holds
    /// other contents.
    /// </summary>
    public static void RequireTree(IReadOnlyList<ContentRef> tree, IReadOnlyDictionary<Guid, ContentItem> contents) =>
        BodyTree.Validate(tree, id => contents.TryGetValue(id, out var c) && BodyTree.IsContainer(c.FieldKey));

    /// <summary>Refreshes the post's working document from its contents' current revisions.</summary>
    public async Task RecomposeAsync(Post post, CancellationToken ct)
    {
        var contents = await LoadAsync(post, ct);
        post.Recompose(Working(post, post.Contents.Select(c => c.ToRef()), contents));
    }

    /// <summary>The plan for publishing now: every content with an accepted revision, pinned to it.</summary>
    public async Task<PublishPlan> PlanAsync(Post post, IReadOnlyDictionary<Guid, ContentItem> contents, CancellationToken ct)
    {
        FollowDefaultLanguage(post); // before pinning, which reads Media's texts in the post's language
        var pins = PostComposition.AcceptedPins(post.Contents, contents);
        return new PublishPlan(pins, await PinAsync(post, await PublishedAsync(post, pins, contents, ct), requireAlts: true, ct));
    }

    /// <summary>
    /// The document a scheduled post whose time has come goes live with, pinned (<see cref="AssetPinning"/>): its contents
    /// at the revisions pinned when it was scheduled, or, without contents, its working document. Null for a post without
    /// contents when nothing is pinned (it goes live with its working document, as before). A required alt Media lacks
    /// does not stop the clock: it was checked when the post was scheduled.
    /// </summary>
    public async Task<PostDocument?> DueDocumentAsync(Post post, CancellationToken ct)
    {
        FollowDefaultLanguage(post);
        if (post.ContentLinks.Count > 0) return await PinAsync(post, await PinnedDocumentAsync(post, ct), requireAlts: false, ct);
        if (pinning is null) return null;
        var pinned = await PinAsync(post, post.Working, requireAlts: false, ct);
        return PostAssetPins.Any(pinned) ? pinned : null;
    }

    private async Task<PostDocument> PinAsync(Post post, PostDocument document, bool requireAlts, CancellationToken ct) =>
        pinning is null ? document : await pinning.PinAsync(document, Posts.SitePaths.Original(post, document), requireAlts, ct);

    /// <summary>The document of a scheduled post whose time has come: its contents at the revisions pinned when it was scheduled.</summary>
    public async Task<PostDocument> PinnedDocumentAsync(Post post, CancellationToken ct)
    {
        var pins = post.Contents.Where(c => c.PinnedRevision is not null).ToDictionary(c => c.ContentId, c => c.PinnedRevision!.Value);
        return await PublishedAsync(post, pins, await LoadAsync(post, ct), ct);
    }

    private async Task<PostDocument> PublishedAsync(Post post, IReadOnlyDictionary<Guid, int> pins, IReadOnlyDictionary<Guid, ContentItem> contents,
        CancellationToken ct)
    {
        var nodes = new Dictionary<Guid, PostNode>();
        foreach (var (id, revision) in pins)
            nodes[id] = contents.TryGetValue(id, out var content) && content.Revision == revision
                ? content.Node
                : await store.RevisionAsync(id, revision, ct) ?? throw new DomainException(Texts.T("Revision {0} of content {1} was not found.", revision, id));
        return PostComposition.Published(post.Root, post.Contents, pins, (id, _) => nodes[id]);
    }
}

/// <summary>
/// Who edits a post now, with the grants each role needs (the same rules as before contents were shared): the owner
/// (draft, returned, or submitted within the edit window), the assigned reviewer on shift, or Desk in the category.
/// </summary>
public sealed class PostEditors(PostAccess access, IOptions<ContentOptions> options)
{
    public TimeSpan EditWindow => options.Value.OwnerEditWindow;

    /// <summary>
    /// Whether the caller may edit the post's document now: a role whose grant they hold, and for the owner an edit window
    /// still open (what <see cref="Post.Edit"/> asks of them).
    /// </summary>
    public Task<Result> RequireEditAsync(Post post, CancellationToken ct) => RequireRoleAsync(post, "edit", ct);

    /// <summary>Whether the caller may change the post's categories now: whoever may edit it, or the workflow.</summary>
    public async Task<Result> RequireCategoryChangeAsync(Post post, CancellationToken ct) =>
        await access.HasAsync(ContentPermissions.UnitAssign, post.Scopes, ct)
            ? Result.Success()
            : await RequireRoleAsync(post, "change the categories of", ct);

    private async Task<Result> RequireRoleAsync(Post post, string what, CancellationToken ct)
    {
        var role = await RoleAsync(post, ct);
        if (!role.IsSuccess)
            return role.Status == ResultStatus.Forbidden ? Result.Forbidden([.. role.Errors]) : Result.Conflict([.. role.Errors]);
        return role.Value != PostEditor.Owner || post.OwnerMayEdit(access.Now, EditWindow)
            ? Result.Success()
            : Result.Conflict(Texts.T("The owner cannot {0} a Post that is {1}.", what, post.State));
    }

    public async Task<Result<PostEditor>> RoleAsync(Post post, CancellationToken ct)
    {
        var me = access.Me;
        switch (post.EditorRole(me, access.Now, EditWindow))
        {
            case PostEditor.Owner:
                return PostEditor.Owner;
            case PostEditor.Reviewer:
                var reviewer = await access.RequireAsync(ContentPermissions.Review, post.Scopes, "review in this category now (is your shift over?)", ct);
                return reviewer.IsSuccess ? PostEditor.Reviewer : reviewer.As<PostEditor>();
            case PostEditor.Desk:
                var desk = await access.RequireAsync(ContentPermissions.Publish, post.Scopes, "edit as Desk in this category", ct);
                return desk.IsSuccess ? PostEditor.Desk : desk.As<PostEditor>();
            default:
                // The owner gets the aggregate's explanation (the window closed, or the state); anyone else a refusal.
                if (post.OwnerId == me) return PostEditor.Owner;
                return Result<PostEditor>.Forbidden(Texts.T("You cannot edit this Post while it is {0}.", post.State));
        }
    }
}

/// <summary>
/// A whole-document edit of a post (today's editor, <c>PUT /posts/{id}</c>) made into shared contents: the root goes to the
/// post; each child is matched to the post's contents by node id. A changed one gets a new revision (only a content made for
/// this post: a shared one is edited in the library), a new one becomes a content of this post, a missing one is detached
/// (it stays in the library). A body or a section (<see cref="BodyTree"/>) is split too: each node it holds is a content
/// sitting in it. The tray is not part of the document and stays as it is.
/// </summary>
public sealed class PostDocumentSplit(IContentStore store, PostContents postContents, ContentPipelines pipelines)
{
    public async Task<PostChange> EditAsync(Post post, string actor, string title, string body, PostDocument? document, DateTimeOffset now,
        CancellationToken ct)
    {
        if (document is null) return new PostChange(title, body);
        var pipeline = await pipelines.CurrentAsync(ct);
        var existing = await postContents.LoadAsync(post, ct);
        var links = post.Contents.ToDictionary(c => c.ContentId);
        var byNode = existing.Values.GroupBy(c => c.NodeId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var contents = new Dictionary<Guid, ContentItem>(existing);
        var order = new List<ContentRef>();

        void Walk(IEnumerable<PostNode> nodes, Guid? parent)
        {
            foreach (var child in nodes)
            {
                // A body or a section is split: what it holds becomes contents of their own, sitting in it.
                var container = BodyTree.IsContainer(child.SchemaId);
                var own = container ? child with { Children = [] } : child;
                Guid id;
                if (child.NodeId is { Length: > 0 } nodeId && byNode.TryGetValue(nodeId, out var content))
                {
                    if (Changed(content, own))
                    {
                        if (content.OriginPostId != post.StablePublicId)
                            throw new DomainException(Texts.T("Content '{0}' is shared from another post or the library: edit it in the library.", nodeId));
                        content.Edit(actor, own, ContentPipelines.StageOf(pipeline, content), now);
                    }
                    id = content.Id;
                    order.Add(new ContentRef(id, links.TryGetValue(id, out var link) ? link.Required : true, parent));
                }
                else
                {
                    var created = ContentItem.Create(actor, post.PressId, post.PrimaryCategoryId, post.StablePublicId, own, pipeline.StartStage, now,
                        categoryTermId: post.PrimaryTermId);
                    store.Add(created);
                    contents[created.Id] = created;
                    id = created.Id;
                    order.Add(new ContentRef(id, Parent: parent));
                }
                if (container) Walk(child.Children ?? [], id);
            }
        }
        Walk(document.Children ?? [], null);
        // The tray is not in the document: it stays as it is, unless the document now places one of its contents.
        var placed = order.Select(o => o.ContentId).ToHashSet();
        order.AddRange(post.Contents.Where(c => c.InTray && !placed.Contains(c.ContentId)).Select(c => c.ToRef()));
        PostContents.RequireTree(order, contents);
        PostComposition.RequireUniqueNodes(order.Select(o => contents[o.ContentId]));
        var root = document with { Children = [] };
        return new PostChange(title, body, PostComposition.Working(root, order, contents), order);
    }

    /// <summary>For a new post: every child of its document becomes one of its contents.</summary>
    public async Task<(PostDocument? Document, IReadOnlyList<ContentRef>? Contents, IReadOnlyList<ContentItem> Created)> CreateAsync(
        string actor, string pressId, string categoryId, string postPublicId, PostDocument? document, DateTimeOffset now, CancellationToken ct,
        int? categoryTermId = null)
    {
        if (document is not { Children.Count: > 0 }) return (document, null, []);
        var pipeline = await pipelines.CurrentAsync(ct);
        var created = new List<ContentItem>();
        var order = new List<ContentRef>();
        void Walk(IEnumerable<PostNode> nodes, Guid? parent)
        {
            foreach (var child in nodes)
            {
                var container = BodyTree.IsContainer(child.SchemaId);
                var content = ContentItem.Create(actor, pressId, categoryId, postPublicId, container ? child with { Children = [] } : child,
                    pipeline.StartStage, now, categoryTermId: categoryTermId);
                created.Add(content);
                order.Add(new ContentRef(content.Id, Parent: parent));
                if (container) Walk(child.Children ?? [], content.Id);
            }
        }
        Walk(document.Children, null);
        PostComposition.RequireUniqueNodes(created);
        var contents = created.ToDictionary(c => c.Id);
        PostContents.RequireTree(order, contents);
        var root = document with { Children = [] };
        return (PostComposition.Working(root, order, contents), order, created);
    }

    private static bool Changed(ContentItem content, PostNode node) =>
        JsonSerializer.Serialize(node with { NodeId = content.NodeId }, ContentJson.Options) != content.ValuesJson;
}

internal static class ContentJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}
