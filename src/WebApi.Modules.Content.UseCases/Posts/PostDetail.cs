using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts;

/// <summary>
/// One Post with its whole history, as its owner, reviewer or Desk sees it. <see cref="Document"/> is the working document
/// (root values and the contents' current revisions); <see cref="Contents"/> the contents it uses, in reading order, with
/// their stage and pins; <see cref="Slugs"/> its URL slug per culture.
/// <para><see cref="PostKind"/> is a DynamicFields root post field key; <see cref="UrlPrefix"/> its static URL prefix now (null
/// while the kind has no published root field, or DynamicFields cannot answer: the post then cannot be published).
/// <see cref="CanonicalPath"/> is the live version's public path, made by the URL prefix and pattern it was published
/// under (<c>/{prefix}/{slug}</c>, <c>/news/2026/12/02/{publicId}</c>; null until it is published under one).</para>
/// <para><see cref="AcceptedShiftId"/> is the shift that holds the review work, when known: named at accept, then the one
/// whose grant gives the assigned reviewer the review; null once the post is returned or back in the queue.</para>
/// <para><see cref="CategoryId"/> is the primary category, the first of <see cref="Categories"/> (all of the post's press).
/// <see cref="UnitId"/>/<see cref="UnitPath"/>: the Organization unit the post belongs to, set by the workflow only (read-only
/// for everyone else); null when it has none.</para>
/// <para><see cref="RunId"/>: the workflow run the post is bound to, if any; while the run is live and the tenant's workflow commands are on,
/// only that run moves its state, and <see cref="Actions"/> says so.</para>
/// </summary>
public sealed record PostDetail(int Id, string PostKind, string PressId, string CategoryId, string Title, string Body, string OwnerId, PostState State,
    int Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? SubmittedAt, bool OwnerMayEdit, string? AcceptedBy,
    DateTimeOffset? AcceptedAt, string? AcceptedShiftId,
    string? AssigneeId, string? ReviewerId, DateTimeOffset? ScheduledFor, string? ScheduledBy,
    DateTimeOffset? PublishedAt, string? PublishedBy, string? PublishedTitle, string? PublishedBody,
    string? TransferredFromShift, IReadOnlyList<PostEventDto> History, string PublicId, string Permalink,
    string SchemaId, int SchemaVersion, PostDocument Document, IReadOnlyList<PostTranslation> Translations,
    IReadOnlyList<PostContentDto> Contents, IReadOnlyDictionary<string, string> Slugs, string? UrlPrefix, string? CanonicalPath,
    IReadOnlyList<string> Categories, Guid? UnitId, string? UnitPath, PostActions Actions, string? RunId)
{
    /// <summary>
    /// The languages whose translation is saved but not live yet: the publish checks of that language stopped it
    /// (<c>POST .../translations/{language}/publish</c> asks again, or overrides). Readers keep what they had in it.
    /// </summary>
    public IReadOnlyList<string> HeldTranslations { get; init; } = [];

    /// <summary>
    /// The languages with a translation made from text that has changed since (its saved source hash is not the text's hash
    /// now). Readers still get them; the post page tells the editors to check them.
    /// </summary>
    public IReadOnlyList<string> StaleTranslations { get; init; } = [];

    /// <summary>
    /// The languages the tenant wants posts translated into (<c>Content:TranslateInto</c>) that this post has no translation
    /// of, and is not written in. Empty when the tenant asks for none.
    /// </summary>
    public IReadOnlyList<string> MissingLanguages { get; init; } = [];

    /// <summary>
    /// What the caller may do now to the rich text of the post's own values and translations: <c>none</c>, <c>basic</c> or
    /// <c>full</c> (<c>content.richtext.*</c>, or their own post while they may edit it). Each content says its own.
    /// </summary>
    public string RichText { get; init; } = "none";

    /// <summary>
    /// The kind's URL pattern now (<c>{urlPrefix}/{slug}</c>, <c>{urlPrefix}/{year}/{month}/{day}/{publicId}</c>, ...):
    /// how the post's addresses are made when it is next published.
    /// </summary>
    public string? UrlPattern { get; init; }

    /// <summary>When the clock takes the live version down; null when nothing is set.</summary>
    public DateTimeOffset? UnpublishAt { get; init; }

    /// <summary>When the post's shareable preview link stops working; null when it has none (or it ended). The link itself is shown once, when made.</summary>
    public DateTimeOffset? PreviewLinkExpiresAt { get; init; }

    /// <summary>The correction the owner asked for on the published post, waiting or declined; null when none is.</summary>
    public PostCorrectionDto? Correction { get; init; }

    /// <summary>
    /// The paths the post would have if it were published now as it is, by <see cref="UrlPrefix"/> and
    /// <see cref="UrlPattern"/>: culture → path, or <c>und</c> → the one path of every language (a pattern that ends with
    /// the public id, or a post without slugs). A dated path has the first publish date, today's for a post never
    /// published. Empty while the kind has no prefix. What a page shows as the address before publishing.
    /// </summary>
    public IReadOnlyDictionary<string, string> PlannedPaths { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// The language the post is written in, which its document may not name: the root's <c>inLanguage</c>, else what its
    /// address or slug says, else the tenant's default language (the one it went live in, once published), else English.
    /// The language its pages are made in, so a client need not work it out from <see cref="Document"/>.
    /// </summary>
    public string Language { get; init; } = SitePaths.FallbackLanguage;
}

/// <summary>
/// What the caller may do with a Post now (<see cref="PostDetail.Actions"/>): its state allows the step and they hold the
/// right for it. A hint for user interfaces; each step is checked again when it is taken, and may still be refused (a
/// reviewer who cannot review, a category the caller may not file in, a kind without a URL prefix, values DynamicFields
/// finds invalid, a required content not accepted yet, a change made meanwhile).
/// <para><see cref="EditValues"/> covers every edit of the document (the kind's values, the title and body, the contents it
/// uses); <see cref="Translate"/> adding, changing and removing translations; <see cref="AddContent"/> making a new content
/// for the post (<c>POST /contents</c> with its id): they may edit the post's document now and hold the author right in its
/// primary category; <see cref="Unpublish"/> taking the live version down.</para>
/// </summary>
public sealed record PostActions(bool Accept, bool Assign, bool Return, bool SaveCategories, bool EditValues, bool Submit,
    bool Approve, bool Publish, bool Schedule, bool Unschedule, bool Translate, bool AddContent, bool Unpublish)
{
    /// <summary>
    /// The caller may publish or schedule it anyway when the publish checks stop it (<c>content.publish-override</c> on the
    /// post, as well as <see cref="Publish"/>).
    /// </summary>
    public bool PublishOverride { get; init; }

    /// <summary>
    /// The caller may take the post as its reviewer and approve it, every step to there being theirs to take now (accept,
    /// assign to themselves, approve): a page can offer them as one. Each step is still taken and checked on its own.
    /// </summary>
    public bool ApproveInOne { get; init; }

    /// <summary><see cref="ApproveInOne"/>, and the caller may then publish what they approved.</summary>
    public bool ApproveAndPublish { get; init; }

    /// <summary>The caller wrote the published post, may not edit it now, and may ask the desk for a correction.</summary>
    public bool AskCorrection { get; init; }

    /// <summary>A correction is asked for, and the caller (who may publish the post) may answer it.</summary>
    public bool AnswerCorrection { get; init; }

    /// <summary>The caller may delete the post for good: a draft that never went out (its owner, or the desk).</summary>
    public bool Delete { get; init; }
}

/// <summary>One entry of <see cref="PostDetail.History"/>.</summary>
/// <remarks><c>ActedBy</c>: the real person when <c>Actor</c> was acted as (impersonation).</remarks>
public sealed record PostEventDto(DateTimeOffset At, string Actor, string Action, PostState State, string? Detail)
{
    public string? ActedBy { get; init; }
}
