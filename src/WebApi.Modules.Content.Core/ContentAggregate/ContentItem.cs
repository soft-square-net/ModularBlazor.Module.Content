using soft.square.net.WebApi.Modules.Content.Core;
using System.Text.Json;
using soft.square.net.WebApi.Modules.Content.Core.Common;
using soft.square.net.WebApi.Modules.Content.Core.FeedAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PipelineAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;

/// <summary>
/// One content of the shared library (aggregate root): a paragraph, heading, image, video, gallery, quote, ... of a
/// DynamicFields block field (<see cref="FieldKey"/> + <see cref="FieldVersion"/>). Several posts can use it; each post pins
/// the Desk-accepted revision it publishes.
/// <list type="bullet">
/// <item><see cref="Revision"/> counts its values (every edit adds one to <see cref="Revisions"/>, the version history);
/// <see cref="Version"/> counts every change, values or not, and is the optimistic concurrency token callers send back.</item>
/// <item><see cref="Stage"/> is a key of the tenant's pipeline (data, published by Elsa), never an enum: the pipeline says
/// which actions move it and who may take them; the caller checks the who, this aggregate the rest.</item>
/// <item>An Organization unit (<see cref="UnitId"/>, set by the workflow) or, before Shifts moved its sections to
/// Organization, a Shifts section (<see cref="SectionId"/>, remapped to the unit by <c>shifts.section-moved.v1</c>) and an
/// assignee work on it; the Desk reviews it: accept (pins <see cref="AcceptedRevision"/>),
/// reject with a note, or edit as Desk.</item>
/// </list>
/// Its values are one node (<see cref="PostNode"/>): nested nodes (a gallery's images) stay inside it.
/// </summary>
public sealed class ContentItem : AggregateRoot<Guid>, ITenantOwned
{
    public const int NodeIdLength = 64;
    public const int StageLength = PipelineDefinition.MaxKeyLength;
    public const int NoteLength = 1000;
    public const int TitleLength = 120;

    private readonly List<ContentRevision> _revisions = [];
    private readonly List<ContentHistoryEntry> _history = [];

    private ContentItem() { } // EF Core

    public string TenantId { get; set; } = "";
    /// <summary>The node id it has in every assembled document (translations are keyed by it). Never changes.</summary>
    public string NodeId { get; private set; } = "";
    public string FieldKey { get; private set; } = "";
    public int FieldVersion { get; private set; }
    /// <summary>The kind of the post it was made for (a root field key, <see cref="PostKinds"/>), from its node.</summary>
    public string PostKind { get; private set; } = PostKinds.Article;
    /// <summary>The current values: the node (<see cref="PostNode"/>) as JSON.</summary>
    public string ValuesJson { get; private set; } = "{}";
    public int Revision { get; private set; }
    public int Version { get; private set; }

    public string PressId { get; private set; } = "";
    public string CategoryId { get; private set; } = "";
    /// <summary>The Taxonomies term of its category (a copy: a category's term does not change); null when it is no term.</summary>
    public int? CategoryTermId { get; private set; }
    /// <summary>The public id of the post it was made for, if any: only that post's whole-document edit may change it.</summary>
    public string? OriginPostId { get; private set; }
    /// <summary>The Shifts section it was given to (legacy): remapped to <see cref="UnitId"/> when the section moves to Organization.</summary>
    public string? SectionId { get; private set; }
    /// <summary>The Organization unit that works on it; null when none.</summary>
    public Guid? UnitId { get; private set; }
    /// <summary>The unit's path (<c>/{root}/.../{unit}</c>, N-form ids), kept in step with <c>org.unit-moved</c>.</summary>
    public string? UnitPath { get; private set; }
    public string? AssigneeId { get; private set; }
    public string CreatedBy { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public string Stage { get; private set; } = "";
    /// <summary>The revision the Desk accepted last; null until then. Posts publish this one.</summary>
    public int? AcceptedRevision { get; private set; }
    /// <summary>The Desk's note with the last rejection (cleared by the next accept).</summary>
    public string? ReviewNote { get; private set; }
    public DateTimeOffset? ArchivedAt { get; private set; }
    public bool IsArchived => ArchivedAt is not null;

    /// <summary>When the task of its assignee is due, as the workflow set it; null when it has no deadline.</summary>
    public DateTimeOffset? DueAt { get; private set; }

    /// <summary>
    /// The lock (<see cref="TakeLock"/>): its holder, the run it was taken for, since when, and when it expires without
    /// activity. An expired lock counts as none: read it through <see cref="ActiveLock"/>.
    /// </summary>
    public string? LockedBy { get; private set; }
    public string? LockRunId { get; private set; }
    public DateTimeOffset? LockedAt { get; private set; }
    public DateTimeOffset? LockExpiresAt { get; private set; }
    /// <summary>
    /// Counts every change of the lock. A second concurrency token, so that a save made while the lock changed loses. The lock
    /// itself changes no <see cref="Version"/>: an editor's token stays good while the lock is taken and refreshed.
    /// </summary>
    public int LockStamp { get; private set; }

    public IReadOnlyList<ContentRevision> Revisions => _revisions;
    public IReadOnlyList<ContentHistoryEntry> History => _history;

    /// <summary>The scope of one content: <c>content:{id}</c> (the id in the dashed form).</summary>
    public static string OwnScope(Guid contentId) => $"content:{contentId:D}";

    /// <summary>
    /// Its grant scopes: the press and category it was made in (and the category's term); its unit and the unit's ancestors (<c>unit:{id}</c>) with
    /// <c>section:{unit id}</c> (a department rota's grant); or, while it still has a Shifts section, <c>section:{section id}</c>.
    /// And its own, <c>content:{id}</c>, for a grant that reaches this content and no other.
    /// </summary>
    public IReadOnlyCollection<string> Scopes =>
    [
        OwnScope(Id), $"press:{PressId}", $"category:{CategoryId}",
        .. CategoryTermId is { } term ? new[] { $"category:{term.ToString(System.Globalization.CultureInfo.InvariantCulture)}" } : [],
        .. UnitPathRules.Scopes(UnitPath),
        .. UnitId is { } unit ? new[] { $"section:{UnitPathRules.Id(unit)}" } : SectionId is { } section ? new[] { $"section:{section}" } : []
    ];

    /// <summary>
    /// A short title for lists ("My work"): the first text value of its node named title, heading, caption, alt or text
    /// (or the first text value at all), at most <see cref="TitleLength"/> characters; else its field and node id.
    /// </summary>
    public string Title => ContentTitles.Of(Node, FieldKey, NodeId, TitleLength);

    /// <summary>The current values as a document node.</summary>
    public PostNode Node => ReadNode(ValuesJson);

    /// <summary>The values of one of its revisions held in memory (a content made in this unit of work), or null.</summary>
    public PostNode? RevisionNode(int revision) =>
        _revisions.FirstOrDefault(r => r.Revision == revision) is { } kept ? ReadNode(kept.ValuesJson) : null;

    public static PostNode ReadNode(string json) =>
        JsonSerializer.Deserialize<PostNode>(json, PostJson.Options) ?? throw new DomainException(Texts.T("A content has invalid values."));

    /// <summary>A new content at revision 1, in the pipeline's start stage. The node's own id is kept when given (a post's node).</summary>
    public static ContentItem Create(string actor, string pressId, string categoryId, string? originPostId, PostNode values, string startStage,
        DateTimeOffset now, string? sectionId = null, string? assigneeId = null, int? categoryTermId = null)
    {
        var content = new ContentItem
        {
            Id = Guid.NewGuid(),
            PressId = Require(pressId, "a press"),
            CategoryId = Require(categoryId, "a category"),
            CategoryTermId = categoryTermId,
            OriginPostId = originPostId,
            CreatedBy = Require(actor, "a creator"),
            CreatedAt = now,
            UpdatedAt = now,
            Stage = Require(startStage, "a stage"),
            SectionId = Optional(sectionId),
            AssigneeId = Optional(assigneeId)
        };
        content.NodeId = string.IsNullOrWhiteSpace(values.NodeId) ? $"c-{content.Id:N}"[..14] : values.NodeId.Trim();
        content.SetValues(actor, values, now);
        content.Record(actor, "created", now, null);
        content.Emit(FeedEventTypes.ContentCreated, actor, now);
        if (content.AssigneeId is not null) content.RaiseWorkItem(ContentWorkItemChange.Assigned, content.Stage, null);
        return content;
    }

    /// <summary>
    /// A content split from an existing post by the migration: revision 1 in the given stage, accepted (and so pinnable)
    /// when <paramref name="accepted"/>. Raises nothing: the migration is not news for the feed.
    /// </summary>
    public static ContentItem Migrate(Post post, PostNode node, string stage, bool accepted, DateTimeOffset now)
    {
        var content = new ContentItem
        {
            Id = Guid.NewGuid(),
            NodeId = node.NodeId,
            PressId = post.PressId,
            CategoryId = post.PrimaryCategoryId,
            CategoryTermId = post.PrimaryTermId,
            OriginPostId = post.StablePublicId,
            CreatedBy = post.OwnerId,
            CreatedAt = post.CreatedAt,
            UpdatedAt = now,
            Stage = stage
        };
        content.SetValues(post.OwnerId, node, now);
        if (accepted) content.AcceptedRevision = content.Revision;
        content.Record("system", "migrated", now, $"from post {post.Id}");
        content.TakeEvents();
        return content;
    }

    /// <summary>
    /// The body migration's second revision of a content it made (<see cref="BodyMigration"/>): the working text when it
    /// differs from the live one. The stage, the accepted revision and the feed do not change.
    /// </summary>
    internal void MigrateRevision(PostNode values, DateTimeOffset now)
    {
        SetValues(CreatedBy, values, now);
        Record("system", "migrated", now, $"revision {Revision}");
        TakeEvents();
    }

    /// <summary>
    /// A field-version migration (proposal #22) moved its values to newer versions of their fields: a new revision, which
    /// is also the accepted one when the revision before was (the values mean the same; a pinned post keeps its pin). The
    /// stage, the lock and the feed do not change. False when the values are already these.
    /// </summary>
    public bool MigrateFields(PostNode values, string detail, DateTimeOffset now)
    {
        var node = values with { NodeId = NodeId };
        if (JsonSerializer.Serialize(node, PostJson.Options) == ValuesJson) return false;
        var accepted = AcceptedRevision == Revision;
        SetValues("system", node, now);
        if (accepted) AcceptedRevision = Revision;
        UpdatedAt = now;
        Version++;
        Record("system", "values migrated", now, $"revision {Revision}: {detail}");
        TakeEvents();
        return true;
    }

    /// <summary>
    /// New values (a new revision), unless they are the same as now (false). In a stage with an <c>OnEdit</c> stage the content
    /// moves there (an accepted content goes back to the Desk; the accepted revision stays pinned until accepted again).
    /// Who may edit in the current stage is the caller's check (<see cref="PipelineStage.Editors"/>).
    /// </summary>
    public bool Edit(string actor, PostNode values, PipelineStage current, DateTimeOffset now) =>
        Edit(actor, values, current, now, "edited", null);

    /// <summary>
    /// Brings back values of an earlier revision (all of them, or the node built from one of its values by the caller) as a
    /// new revision: the same rules as <see cref="Edit(string, PostNode, PipelineStage, DateTimeOffset)"/>, and the history
    /// says which revision it came from. History is never rewritten. False when the values are already the current ones.
    /// </summary>
    public bool Restore(string actor, PostNode values, int fromRevision, PipelineStage current, DateTimeOffset now)
    {
        if (fromRevision < 1 || fromRevision > Revision) throw new DomainException(Texts.T("This content has no revision {0}.", fromRevision));
        return Edit(actor, values, current, now, "restored", $"from revision {fromRevision}");
    }

    /// <summary>The same restore, of values a post revision held (<paramref name="postRevision"/> of post <paramref name="postId"/>).</summary>
    public bool RestoreFromPost(string actor, PostNode values, int postId, int postRevision, PipelineStage current, DateTimeOffset now) =>
        Edit(actor, values, current, now, "restored", $"from post {postId} revision {postRevision}");

    private bool Edit(string actor, PostNode values, PipelineStage current, DateTimeOffset now, string action, string? from)
    {
        RequireActive("edit");
        if (current.Key != Stage) throw new DomainException(Texts.T("The content is in stage '{0}', not '{1}'.", Stage, current.Key));
        var node = values with { NodeId = NodeId };
        if (JsonSerializer.Serialize(node, PostJson.Options) == ValuesJson) return false;
        RequireUnlocked(actor, now);
        SetValues(actor, node, now);
        Change(actor, action, now, from is null ? $"revision {Revision}" : $"revision {Revision} {from}");
        Emit(FeedEventTypes.ContentChanged, actor, now);
        if (current.OnEdit is { } next && next != Stage) MoveTo(actor, action, next, null, now);
        return true;
    }

    /// <summary>
    /// Takes a pipeline action: it must start from the current stage, and have its note when it needs one. A pinning action
    /// accepts the current revision. Who may take it is the caller's check (<see cref="PipelineAction.Who"/>).
    /// </summary>
    public void Act(string actor, PipelineAction action, string? note, DateTimeOffset now)
    {
        RequireActive(action.Key);
        RequireUnlocked(actor, now);
        if (!action.From.Contains(Stage)) throw new DomainException(Texts.T("Cannot {0} a content in stage '{1}'.", action.Key, Stage));
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (action.RequiresNote && note is null) throw new DomainException(Texts.T("'{0}' needs a note.", action.Key));
        if (note is { Length: > NoteLength }) throw new DomainException(Texts.T("A note has at most {0} characters.", NoteLength));
        if (action.Pins)
        {
            AcceptedRevision = Revision;
            ReviewNote = null;
        }
        else if (action.RequiresNote) ReviewNote = note;
        MoveTo(actor, action.Key, action.To, note, now);
    }

    public void Assign(string actor, string? sectionId, string? assigneeId, DateTimeOffset now, DateTimeOffset? dueAt = null)
    {
        RequireActive("assign");
        RequireUnlocked(actor, now);
        if (dueAt is not null) DueAt = dueAt.Value.ToUniversalTime();
        // A content of a unit has no section any more (the unit replaced it): a legacy section id given with it is dropped.
        var previous = AssigneeId;
        SectionId = UnitId is null ? Optional(sectionId) : null;
        AssigneeId = Optional(assigneeId);
        var detail = $"{SectionId}/{AssigneeId}";
        Change(actor, "assigned", now, detail);
        Emit(FeedEventTypes.ContentAssigned, actor, now, detail);
        RaiseWorkItem(ContentWorkItemChange.Assigned, Stage, previous);
    }

    /// <summary>
    /// A workflow's task: the assignee (the section stays) and when it is due, as one change whose work-item event carries
    /// the deadline.
    /// </summary>
    public void AssignTask(string actor, string? assigneeId, DateTimeOffset? dueAt, DateTimeOffset now)
    {
        RequireActive("assign");
        RequireUnlocked(actor, now);
        DueAt = dueAt?.ToUniversalTime();
        Assign(actor, SectionId, assigneeId, now);
    }

    /// <summary>
    /// Gives it to an Organization unit (<paramref name="unitPath"/> ends with the unit's id), or to none. Clears a legacy
    /// section. False when nothing changes. Only the workflow may (the caller checks <c>content.unit.assign</c> and that the
    /// unit's categories cover the content's).
    /// </summary>
    public bool ChangeUnit(string actor, Guid? unitId, string? unitPath, DateTimeOffset now)
    {
        RequireActive("give to a unit");
        var path = UnitPathRules.Require(unitId, unitPath);
        if (unitId == UnitId && path == UnitPath && (unitId is null || SectionId is null)) return false;
        RequireUnlocked(actor, now);
        var detail = unitId is null ? null : UnitPathRules.Id(unitId.Value);
        Change(actor, unitId is null ? "unit removed" : "unit set", now, detail, () =>
        {
            UnitId = unitId;
            UnitPath = path;
            if (unitId is not null) SectionId = null;
        });
        Emit(FeedEventTypes.ContentAssigned, actor, now, detail);
        return true;
    }

    /// <summary>
    /// Its Shifts section moved to Organization (<c>shifts.section-moved.v1</c>): the section becomes that unit. False when it
    /// is not in that section (or already has a unit). A system change: a new version, no feed event.
    /// </summary>
    public bool RemapSection(string sectionId, Guid unitId, string unitPath, DateTimeOffset now)
    {
        if (SectionId != sectionId || UnitId is not null) return false;
        var path = UnitPathRules.Require(unitId, unitPath);
        Change("system", "section moved to unit", now, $"section {sectionId} → unit {UnitPathRules.Id(unitId)}", () =>
        {
            UnitId = unitId;
            UnitPath = path;
            SectionId = null;
        });
        return true;
    }

    /// <summary>The unit, or one above it, moved in Organization: its path is rebased (not a change: no version, no history).</summary>
    public bool RebaseUnit(string oldPath, string newPath)
    {
        if (UnitPathRules.Rebase(UnitPath, oldPath, newPath) is not { } rebased) return false;
        UnitPath = rebased;
        return true;
    }

    /// <summary>The lock that holds now, if any.</summary>
    public ContentLock? ActiveLock(DateTimeOffset now) =>
        LockedBy is { } holder && LockExpiresAt is { } expires && expires > now
            ? new ContentLock(holder, LockRunId ?? "", LockedAt ?? now, expires)
            : null;

    /// <summary>Refuses a change by anyone but the holder while it is locked.</summary>
    public void RequireUnlocked(string actor, DateTimeOffset now)
    {
        if (ActiveLock(now) is { } held && held.HolderId != actor) throw new DomainException(LockedMessage(held));
    }

    public static string LockedMessage(ContentLock held) =>
        Texts.T("This content is locked by {0} until {1}.", held.HolderId,
            held.ExpiresAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>
    /// Locks it for <paramref name="holder"/> and the run, for <paramref name="lifetime"/> without activity. Taking it again
    /// refreshes it. Refused while someone else holds it. Who may is the caller's check.
    /// </summary>
    public void TakeLock(string holder, string runId, DateTimeOffset now, TimeSpan lifetime)
    {
        RequireActive("lock");
        holder = Require(holder, "a lock holder");
        runId = Require(runId, "a run");
        RequireUnlocked(holder, now);
        if (ActiveLock(now) is { } held && held.RunId == runId)
        {
            RefreshLock(holder, now, lifetime);
            return;
        }
        // A lock that expired and was not swept yet ends in the history before the new one starts.
        if (LockedBy is not null) ReleaseLock("system", "expired", now);
        LockedBy = holder;
        LockRunId = runId;
        LockedAt = now;
        LockExpiresAt = now + lifetime;
        LockStamp++;
        Record(holder, "locked", now, $"run {runId}");
        Emit(FeedEventTypes.ContentLockChanged, holder, now, "locked");
    }

    /// <summary>The holder is still working: the lock lasts <paramref name="lifetime"/> from now. Raises nothing.</summary>
    public void RefreshLock(string holder, DateTimeOffset now, TimeSpan lifetime)
    {
        if (ActiveLock(now) is not { } held || held.HolderId != holder)
            throw new DomainException(Texts.T("You no longer hold the lock of this content."));
        LockExpiresAt = now + lifetime;
        LockStamp++;
    }

    /// <summary>Releases the lock (expired or not), keeping why in the history. False when it had none.</summary>
    public bool ReleaseLock(string actor, string reason, DateTimeOffset now)
    {
        if (LockedBy is not { } holder) return false;
        LockedBy = null;
        LockRunId = null;
        LockedAt = null;
        LockExpiresAt = null;
        LockStamp++;
        Record(actor, "unlocked", now, $"{reason} (held by {holder})");
        Emit(FeedEventTypes.ContentLockChanged, actor, now, $"unlocked: {reason}");
        return true;
    }

    /// <summary>
    /// After a step of <paramref name="actor"/>: handing the content in (a stage that waits for review, or accepts it) ends
    /// their own lock.
    /// </summary>
    public void ReleaseIfHandedIn(string actor, PipelineDefinition pipeline, DateTimeOffset now)
    {
        if (LockedBy == actor && pipeline.FindStage(Stage)?.Kind is StageKind.Review or StageKind.Accepted)
            ReleaseLock(actor, "submitted", now);
    }

    /// <summary>
    /// Sets when the assignee's task is due (the workflow's deadline, or one set by hand), or none, and tells the lists of work
    /// items. False when
    /// nothing changes.
    /// </summary>
    public bool SetDue(string actor, DateTimeOffset? dueAt, DateTimeOffset now)
    {
        RequireActive("set the deadline of");
        var due = dueAt?.ToUniversalTime();
        if (due == DueAt) return false;
        RequireUnlocked(actor, now);
        Change(actor, "deadline set", now, due?.ToString("O"), () => DueAt = due);
        RaiseWorkItem(ContentWorkItemChange.Assigned, Stage, AssigneeId);
        return true;
    }

    /// <summary>Takes it out of the library: no new post can use it and nobody works on it; the posts that use it keep it.</summary>
    public void Archive(string actor, DateTimeOffset now)
    {
        RequireActive("archive");
        ReleaseLock(actor, "archived", now);
        Change(actor, "archived", now, null, () => ArchivedAt = now);
        Emit(FeedEventTypes.ContentArchived, actor, now);
        Raise(new ContentWorkItemRemoved(Id, "archived", UnitPath));
    }

    /// <summary>Records the removal in the feed; the caller has checked that no post references it, then removes it.</summary>
    public void Delete(string actor, DateTimeOffset now)
    {
        Emit(FeedEventTypes.ContentDeleted, actor, now);
        Raise(new ContentWorkItemRemoved(Id, "deleted", UnitPath));
    }

    /// <summary>Who may act or edit: the assignee (the creator while none), the creator, or a permission checked by the caller.</summary>
    public bool Matches(string token, string user) => token switch
    {
        PipelineDefinition.Assignee => (AssigneeId ?? CreatedBy) == user,
        PipelineDefinition.Creator => CreatedBy == user,
        _ => false
    };

    private void SetValues(string actor, PostNode node, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(node.SchemaId)) throw new DomainException(Texts.T("A content needs its field (schema id)."));
        node = node with { NodeId = NodeId };
        PostDocumentRules.Validate(node);
        FieldKey = node.SchemaId.Trim();
        FieldVersion = node.SchemaVersion;
        PostKind = node.PostKind;
        ValuesJson = JsonSerializer.Serialize(node, PostJson.Options);
        Revision++;
        _revisions.Add(new ContentRevision(Revision, FieldKey, FieldVersion, ValuesJson, actor, now));
    }

    private void MoveTo(string actor, string action, string stage, string? note, DateTimeOffset now)
    {
        var from = Stage;
        Change(actor, action, now, note is null ? $"{from} → {stage}" : $"{from} → {stage}: {note}", () => Stage = stage);
        Emit(FeedEventTypes.ContentStateChanged, actor, now, note is null ? action : $"{action}: {note}");
        if (from != stage) RaiseWorkItem(ContentWorkItemChange.StateChanged, from, AssigneeId);
    }

    /// <summary>The work item it is to other modules (its stage is the state): raised on a move and on an assignment.</summary>
    private void RaiseWorkItem(ContentWorkItemChange change, string previousStage, string? previousAssignee) =>
        Raise(new ContentWorkItemChanged(change, Id, Title, Stage, previousStage, AssigneeId, previousAssignee, UnitId, UnitPath, DueAt));

    private void RequireActive(string what)
    {
        if (IsArchived) throw new DomainException(Texts.T("Cannot {0} an archived content.", what));
    }

    private void Change(string actor, string action, DateTimeOffset now, string? detail, Action? apply = null)
    {
        apply?.Invoke();
        Version++;
        UpdatedAt = now;
        Record(actor, action, now, detail);
    }

    private void Record(string actor, string action, DateTimeOffset now, string? detail) =>
        _history.Add(new ContentHistoryEntry(now, actor, action, Stage, detail is { Length: > NoteLength + 100 } d ? d[..(NoteLength + 100)] : detail));

    private void Emit(string type, string actor, DateTimeOffset now, string? detail = null) =>
        Raise(new FeedEvent(type, null, Id, Version, Revision, Stage, null, actor, now, detail, UnitPath));

    private void TakeEvents() => ((IHasDomainEvents)this).TakeDomainEvents();

    private static string Require(string value, string what) =>
        !string.IsNullOrWhiteSpace(value) ? value.Trim() : throw new DomainException(Texts.T("A content needs {0}.", what));

    private static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>A content's lock as it holds now.</summary>
public sealed record ContentLock(string HolderId, string RunId, DateTimeOffset Since, DateTimeOffset ExpiresAt);

/// <summary>One revision of a content's values (the version history). Append-only.</summary>
public sealed class ContentRevision : EntityBase<int>
{
    private ContentRevision() { } // EF Core

    public ContentRevision(int revision, string fieldKey, int fieldVersion, string valuesJson, string by, DateTimeOffset at)
    {
        Revision = revision;
        FieldKey = fieldKey;
        FieldVersion = fieldVersion;
        ValuesJson = valuesJson;
        By = by;
        At = at;
    }

    public Guid ContentId { get; private set; }
    public int Revision { get; private set; }
    public string FieldKey { get; private set; } = "";
    public int FieldVersion { get; private set; }
    public string ValuesJson { get; private set; } = "{}";
    public string By { get; private set; } = "";
    public DateTimeOffset At { get; private set; }

    public PostNode Node => ContentItem.ReadNode(ValuesJson);
}

/// <summary>One entry of a content's audit trail: who did what, when, and the stage it led to.</summary>
public sealed class ContentHistoryEntry : EntityBase<int>
{
    private ContentHistoryEntry() { } // EF Core

    public ContentHistoryEntry(DateTimeOffset at, string actor, string action, string stage, string? detail)
    {
        At = at;
        Actor = actor;
        Action = action;
        Stage = stage;
        Detail = detail;
    }

    public DateTimeOffset At { get; private set; }
    public string Actor { get; private set; } = "";
    public string Action { get; private set; } = "";
    public string Stage { get; private set; } = "";
    public string? Detail { get; private set; }

    /// <summary>
    /// The real person when <see cref="Actor"/> was acted as (impersonation); null when the actor did it themselves. Set
    /// by the data layer when the entry is saved, from the request's acting token.
    /// </summary>
    public string? ActedBy { get; private set; }
}
