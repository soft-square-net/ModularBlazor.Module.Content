using soft.square.net.WebApi.Modules.Content.Core;
using System.Text.Json;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Translate;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts;

/// <summary>Reads one Post as the caller may see it, and maps it to <see cref="PostDetail"/>.</summary>
public sealed class PostDetails(IReadRepository<Post> reader, IReadRepository<ContentItem> contents, PostAccess access, IOptions<ContentOptions> options,
    PostKindRules kinds, AssignmentRights rights, PostEditors editors, PostTranslators translators, WorkflowSwitch workflow,
    ContentLockViews locks, RichText.RichTextRights richText, ITenantContext? tenant = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The Post, if the caller owns it, reviews it, or holds a content permission on its scopes; otherwise not found.</summary>
    /// <param name="seen">The caller was already let at the Post (this answers their own change): do not check again.</param>
    public async Task<Result<PostDetail>> GetAsync(int id, CancellationToken ct, bool seen = false)
    {
        var post = await reader.FirstOrDefaultAsync(new PostDetailSpec(id), ct);
        if (post is null) return NotFound(id);
        if (!seen && !await SeesAsync(post, ct)) return NotFound(id);
        var ids = post.ContentLinks.Select(c => c.ContentId).ToList();
        var items = ids.Count == 0 ? [] : (await contents.ListAsync(new ContentsByIdsSpec(ids), ct) ?? []).ToDictionary(c => c.Id);
        var prefix = await kinds.UrlPrefixOrNullAsync(post.PostKind, ct) ?? post.PublishedUrlPrefix;
        var pattern = await kinds.UrlPatternAsync(post.PostKind, ct);
        var detail = ToDetail(post, items, await locks.ViewsAsync(items.Values, ct), prefix, await ActionsAsync(post, ct));
        var links = new List<PostContentDto>(detail.Contents.Count);
        foreach (var link in detail.Contents)
            links.Add(items.GetValueOrDefault(link.ContentId) is { } item
                ? link with { RichText = RichText.RichTextRights.Name(await richText.ForContentAsync(item, ct)) }
                : link);
        return detail with
        {
            Contents = links,
            RichText = RichText.RichTextRights.Name(await richText.ForPostAsync(post, ct)),
            UrlPattern = pattern,
            UnpublishAt = post.UnpublishAt,
            PreviewLinkExpiresAt = post.HasPreviewLink(access.Now) ? post.PreviewExpiresAt : null,
            PlannedPaths = post.PlannedPaths(prefix, pattern, access.Now),
            Language = SitePaths.Working(post, detail.Document, options.Value.LanguageOf(tenant?.TenantId)),
            MissingLanguages = Missing(options.Value.TranslateIntoOf(tenant?.TenantId),
                SitePaths.Working(post, detail.Document, options.Value.LanguageOf(tenant?.TenantId)), post.Translations.Select(t => t.Language))
        };
    }

    /// <summary>The wanted languages the post is neither written in nor translated into (compared by their first tag, as the site does).</summary>
    public static IReadOnlyList<string> Missing(IReadOnlyList<string> wanted, string written, IEnumerable<string> translated)
    {
        static string Base(string tag) => tag.Split('-')[0].ToLowerInvariant();
        var have = new HashSet<string>(translated.Select(Base)) { Base(written) };
        return [.. wanted.Where(w => !have.Contains(Base(w)))];
    }

    /// <summary>
    /// What the caller may do with the Post now: the checks the use cases make, and the aggregate's state rules. A hint for
    /// user interfaces; each step checks again when it is taken.
    /// </summary>
    private async Task<PostActions> ActionsAsync(Post post, CancellationToken ct)
    {
        // Publishing and scheduling ask the same of the same states.
        var publish = post.CanBePublished && (await access.RequirePublisherAsync(post, ct)).IsSuccess;
        var edit = (await editors.RequireEditAsync(post, ct)).IsSuccess;
        var actions = new PostActions(
            Accept: post.CanBeAccepted && (await rights.RequireAcceptAsync(post, ct)).IsSuccess,
            Assign: post.CanBeAssigned && (await rights.RequireAssignAsync(post, ct)).IsSuccess,
            Return: post.CanBeReturned && (await rights.RequireReturnAsync(post, ct)).IsSuccess,
            SaveCategories: (await editors.RequireCategoryChangeAsync(post, ct)).IsSuccess,
            EditValues: edit,
            Submit: post.CanBeSubmitted && post.OwnerId == access.Me,
            Approve: post.CanBeApprovedBy(access.Me) && await access.HasAsync(ContentPermissions.Review, post.Scopes, ct),
            Publish: publish,
            Schedule: publish,
            // Stopping a publication needs no second pair of eyes (UnschedulePostHandler).
            Unschedule: post.CanBeUnscheduled && await access.HasAsync(ContentPermissions.Publish, post.Scopes, ct),
            Translate: (await translators.MayTranslateAsync(post, ct)).IsSuccess,
            // CreateContentHandler's checks for a content made for this post (in its primary category, with no first assignee).
            AddContent: edit && await access.HasAsync(ContentPermissions.Author,
                Post.KeysOf([post.PrimaryCategoryId], [post.PrimaryTermId]).Select(AccessScope.Category).Prepend(AccessScope.Press(post.PressId)).ToArray(), ct),
            Unpublish: post.CanBeUnpublished && await access.HasAsync(ContentPermissions.Publish, post.Scopes, ct))
        {
            PublishOverride = publish && await access.HasAsync(ContentPermissions.PublishOverride, post.Scopes, ct),
            AskCorrection = !edit && post.CanAskCorrection(access.Me),
            AnswerCorrection = post.HasOpenCorrection && await access.HasAsync(ContentPermissions.Publish, post.Scopes, ct),
            Delete = post.CanBeDeleted && (post.OwnerId == access.Me || await access.HasAsync(ContentPermissions.Publish, post.Scopes, ct))
        };
        // A post of a run moves only through the run; taking it down stays.
        var ofRun = await workflow.OwnsAsync(post, ct);
        if (!ofRun && await MayApproveInOneAsync(post, actions, ct))
            actions = actions with { ApproveInOne = true, ApproveAndPublish = await MayPublishOwnReviewAsync(post, ct) };
        return ofRun
            ? actions with
            {
                Accept = false, Assign = false, Return = false, Submit = false, Approve = false, Publish = false, Schedule = false,
                Unschedule = false, PublishOverride = false, Delete = false, AskCorrection = false, AnswerCorrection = false
            }
            : actions;
    }

    /// <summary>
    /// Whether every step from here to the caller's own approval is theirs: accepting what was sent, assigning it to
    /// themselves (which asks for a review grant of their own, as <see cref="Assign.AssignPostHandler"/> does), approving. A post
    /// another reviewer has is not taken from them.
    /// </summary>
    private async Task<bool> MayApproveInOneAsync(Post post, PostActions actions, CancellationToken ct)
    {
        if (actions.Approve) return true;
        if (post.State is not (PostState.Submitted or PostState.Accepted)) return false;
        return (post.State != PostState.Submitted || actions.Accept)
            && (await rights.RequireAssignAsync(post, ct)).IsSuccess
            && await access.UserHasAsync(access.Me, ContentPermissions.Review, post.Scopes, ct);
    }

    /// <summary>The rule of <see cref="PostAccess.RequirePublisherAsync"/> for a post its publisher has reviewed.</summary>
    private async Task<bool> MayPublishOwnReviewAsync(Post post, CancellationToken ct) =>
        await access.HasAsync(ContentPermissions.Publish, post.Scopes, ct)
        && await access.HasAsync(ContentPermissions.Editor, [.. post.CategoryKeys.Select(AccessScope.Category)], ct);

    /// <summary>
    /// Whether the caller may see the post, as its pages decide it, and the post is bound to this run (the platform's
    /// run-record check).
    /// </summary>
    public async Task<bool> SeesRunAsync(int id, string runId, CancellationToken ct) =>
        await reader.FirstOrDefaultAsync(new PostByIdReadSpec(id), ct) is { } post && await SeesAsync(post, ct)
        && string.Equals(post.RunId, runId, StringComparison.Ordinal);

    /// <summary>Whether the caller may see the post (for its feed).</summary>
    public async Task<bool> SeesAsync(int id, CancellationToken ct) =>
        await reader.FirstOrDefaultAsync(new PostByIdReadSpec(id), ct) is { } post && await SeesAsync(post, ct);

    /// <summary>Whether the caller may see this post (its owner, its assignee, or a content permission on its scopes).</summary>
    public async Task<bool> SeesAsync(Post post, CancellationToken ct) =>
        post.OwnerId == access.Me || post.AssigneeId == access.Me || await access.SeesAsync(post.Scopes, ct);

    public static Result<PostDetail> NotFound(int id) => Result<PostDetail>.NotFound(Texts.T("Post {0} was not found.", id));

    public static string Permalink(string publicId) => $"/api/content/public/{Uri.EscapeDataString(publicId)}";

    /// <summary>A stored document, or the legacy title and body as one when none was stored.</summary>
    public static PostDocument ReadDocument(string? json, string title, string body, string invalidMessage) =>
        string.IsNullOrWhiteSpace(json) || json == "{}"
            ? PostDocument.FromLegacy(title, body)
            : JsonSerializer.Deserialize<PostDocument>(json, Json) ?? throw new InvalidOperationException(invalidMessage);

    private static PostContentDto ToDto(PostContent link, ContentItem? c, ContentLockDto? held) =>
        ToDtoCore(link, c, held) with { Parent = link.ParentId, InTray = link.InTray };

    private static PostContentDto ToDtoCore(PostContent link, ContentItem? c, ContentLockDto? held) => c is null
        ? new(link.ContentId, link.Order, link.Required, link.PinnedRevision, "", "", 0, "", null, null, 0, null, null, 0, true, false, null, "",
            null, null)
        : new(link.ContentId, link.Order, link.Required, link.PinnedRevision, c.NodeId, c.FieldKey, c.FieldVersion, c.Stage, c.SectionId,
            c.AssigneeId, c.Revision, c.AcceptedRevision, c.ReviewNote, c.Version, c.IsArchived,
            link.PinnedRevision is { } pinned && c.AcceptedRevision is { } accepted && accepted > pinned, c.UnitId, c.Title, c.DueAt, held)
        {
            Summary = BlockSummaries.Of(c.FieldKey, c.Node)
        };

    private PostDetail ToDetail(Post a, IReadOnlyDictionary<Guid, ContentItem> items, IReadOnlyDictionary<Guid, ContentLockDto> held,
        string? urlPrefix, PostActions actions)
    {
        var document = ReadDocument(a.DocumentJson, a.Title, a.Body, $"Post {a.Id} has an invalid document.");
        return new PostDetail(a.Id, a.PostKind, a.PressId, a.PrimaryCategoryId, a.Title, a.Body, a.OwnerId, a.State, a.Version,
        a.CreatedAt, a.UpdatedAt, a.SubmittedAt, a.OwnerMayEdit(access.Now, options.Value.OwnerEditWindow), a.AcceptedBy,
        a.AcceptedAt, a.AcceptedShiftId, a.AssigneeId,
        a.ReviewerId, a.ScheduledFor, a.ScheduledBy, a.PublishedAt, a.PublishedBy,
        a.PublishedTitle, a.PublishedTitle is null ? a.PublishedBody : a.PublishedBody ?? "", a.TransferredFromShift, // Oracle: '' is NULL
        a.History.OrderBy(e => e.At).ThenBy(e => e.Id).Select(e => new PostEventDto(e.At, e.Actor, e.Action, e.State, e.Detail) { ActedBy = e.ActedBy }).ToArray(),
        a.StablePublicId, Permalink(a.StablePublicId), a.SchemaId, a.SchemaVersion,
        document,
        a.Translations,
        a.Contents.Select(link => ToDto(link, items.GetValueOrDefault(link.ContentId), held.GetValueOrDefault(link.ContentId))).ToList(),
        a.Slugs.OrderBy(s => s.Culture).ToDictionary(s => s.Culture, s => s.Slug),
        urlPrefix, a.CanonicalPath(), a.Categories, a.UnitId, a.UnitPath, actions, a.RunId)
    {
        HeldTranslations = a.HeldTranslations,
        StaleTranslations = PostTranslationRules.StaleLanguages(document, a.Body, a.Translations),
        Correction = a.CorrectionAskedAt is { } asked ? new PostCorrectionDto(asked, a.CorrectionNote ?? "", a.CorrectionDeclinedAt, a.CorrectionAnswer) : null
    };
    }
}
