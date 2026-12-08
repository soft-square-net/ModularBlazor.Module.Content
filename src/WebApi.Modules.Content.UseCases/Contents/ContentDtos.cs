using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Contents;

/// <summary>A content in a list (the library, a post's contents tray).</summary>
public sealed record ContentSummary(Guid Id, string NodeId, string FieldKey, int FieldVersion, string PostKind, string PressId, string CategoryId,
    string? SectionId, string? AssigneeId, string CreatedBy, string Stage, int Revision, int? AcceptedRevision, int Version,
    DateTimeOffset UpdatedAt, bool Archived, Guid? UnitId, string Title, DateTimeOffset? DueAt, ContentLockDto? Lock)
{
    public static ContentSummary From(ContentItem c, ContentLockDto? held = null) => new(c.Id, c.NodeId, c.FieldKey, c.FieldVersion,
        c.PostKind, c.PressId, c.CategoryId, c.SectionId, c.AssigneeId, c.CreatedBy, c.Stage, c.Revision, c.AcceptedRevision, c.Version,
        c.UpdatedAt, c.IsArchived, c.UnitId, c.Title, c.DueAt, held);
}

/// <summary>
/// One content with its values, revisions and history. <see cref="Actions"/>: the pipeline actions the caller may take now;
/// <see cref="CanEdit"/>: whether the caller may change its values now; <see cref="CanAssign"/>: whether they may give it to
/// someone (<c>POST /contents/{id}/assign</c>). All three are hints: each step is checked again when it is taken, and may
/// still be refused (values DynamicFields finds invalid, a change made meanwhile). <see cref="UnitId"/>/<see cref="UnitPath"/>:
/// the Organization unit that works on it (set by the workflow), else <see cref="SectionId"/> (a Shifts section, legacy).
/// <see cref="Lock"/>: who works on it for a workflow run now; while it is someone else, nothing may be changed, which the
/// three hints say. <see cref="DueAt"/>: when the assignee's task is due.
/// </summary>
public sealed record ContentDetail(Guid Id, string NodeId, string FieldKey, int FieldVersion, string PostKind, PostNode Values,
    string PressId, string CategoryId, string? OriginPostId, string? SectionId, string? AssigneeId, string CreatedBy,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string Stage, int Revision, int? AcceptedRevision, string? ReviewNote,
    DateTimeOffset? ArchivedAt, int Version, IReadOnlyList<ContentRevisionInfo> Revisions, IReadOnlyList<ContentHistoryDto> History,
    IReadOnlyList<string> Actions, bool CanEdit, Guid? UnitId, string? UnitPath, bool CanAssign, string Title, DateTimeOffset? DueAt,
    ContentLockDto? Lock,
    // What the caller may do to the content's rich text now: none, basic or full (content.richtext.*).
    string RichText = "none")
{
    /// <summary>A factbox's count of facts, a correction's kind and date (<see cref="BlockSummaries"/>); null for other blocks.</summary>
    public BlockSummary? Summary { get; init; }
}

/// <summary>One revision of a content, without its values (<c>GET /contents/{id}/revisions/{revision}</c> has them).</summary>
public sealed record ContentRevisionInfo(int Revision, string FieldKey, int FieldVersion, string By, DateTimeOffset At);

/// <summary>One revision of a content with its values.</summary>
public sealed record ContentRevisionDetail(Guid ContentId, int Revision, string FieldKey, int FieldVersion, PostNode Values, string By, DateTimeOffset At);

/// <summary>One entry of a content's audit trail.</summary>
/// <summary>One entry of a content's history. <c>ActedBy</c>: the real person when <c>Actor</c> was acted as (impersonation).</summary>
public sealed record ContentHistoryDto(DateTimeOffset At, string Actor, string Action, string Stage, string? Detail)
{
    public string? ActedBy { get; init; }
}

/// <summary>
/// One content of a post, in reading order: the reference (required, pinned revision) and the content's state.
/// <see cref="Drift"/>: the Desk has accepted a newer revision than the one the post went live with.
/// </summary>
public sealed record PostContentDto(Guid ContentId, int Order, bool Required, int? PinnedRevision, string NodeId, string FieldKey,
    int FieldVersion, string Stage, string? SectionId, string? AssigneeId, int Revision, int? AcceptedRevision, string? ReviewNote,
    int Version, bool Archived, bool Drift, Guid? UnitId, string Title, DateTimeOffset? DueAt, ContentLockDto? Lock)
{
    /// <summary>The body or section of the post it sits in (a content id); null at the top of the post or in the tray.</summary>
    public Guid? Parent { get; init; }

    /// <summary>In the post's tray: used by the post, not placed in its body (left out of its documents).</summary>
    public bool InTray { get; init; }

    /// <summary>
    /// What the caller may do to this content's rich text now: <c>none</c>, <c>basic</c> or <c>full</c> (as
    /// <c>GET /contents/{id}</c> says). Only <c>GET /posts/{id}</c> and the answers of a change to a post fill it in.
    /// </summary>
    public string RichText { get; init; } = "none";

    /// <summary>A factbox's count of facts, a correction's kind and date (<see cref="BlockSummaries"/>); null for other blocks.</summary>
    public BlockSummary? Summary { get; init; }
}
