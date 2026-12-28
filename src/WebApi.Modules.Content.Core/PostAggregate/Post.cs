using soft.square.net.WebApi.Modules.Content.Core;
using System.Text.Json;
using soft.square.net.WebApi.Modules.Content.Core.Common;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.FeedAggregate;

namespace soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

/// <summary>
/// A Post of one press, in one or more of its categories (one of them primary), and optionally of one Organization unit
/// (aggregate root): a document with a URL. The aggregate enforces the state rules; who
/// may call each operation (grants, scopes, shifts) is decided in the application layer. Every change bumps
/// <see cref="Version"/> (optimistic concurrency: the second of two racing assignments gets a conflict) and is recorded in
/// <see cref="History"/>.
/// <para>Its kind is <see cref="SchemaId"/>/<see cref="SchemaVersion"/> (a DynamicFields root field). It holds its root values
/// and the ordered references to shared contents (<see cref="Contents"/>, <c>ContentItem</c> aggregates), each pinned to the
/// Desk-accepted revision it went live with. <see cref="DocumentJson"/> is the working document assembled from the root
/// values and the contents' current revisions (kept up to date by the application layer, <see cref="Recompose"/>);
/// <see cref="PublishedDocumentJson"/> is assembled from the pinned revisions at publication.</para>
/// </summary>
public sealed class Post : AggregateRoot<int>, ITenantOwned
{
    private readonly List<PostEvent> _history = [];
    private readonly List<PostContent> _contents = [];
    private readonly List<PostSlug> _slugs = [];
    private readonly List<PostCategory> _categories = [];
    private readonly List<PostAddress> _addresses = [];
    private PostLiveChanged? _live; // what the change in progress does to the live version (raised by Change)
    private readonly List<(string Type, Guid? ContentId, string? Detail)> _feed = [];
    private string? _body = ""; // EF Core reads the column into it (see Body)
    private readonly List<PostRevision> _revisions = [];
    private string? _publication; // the pins of a publication in progress (a published revision is taken by Change)
    private string? _revisionAction; // the action a working revision is recorded with, when not the history's (a restore)

    private Post() { } // EF Core

    public string TenantId { get; set; } = "";
    /// <summary>Stable identifier used by the public permalink; never changes when the title or slug changes.</summary>
    public string PublicId { get; private set; } = "";
    public string StablePublicId => string.IsNullOrWhiteSpace(PublicId) ? $"legacy-{Id}" : PublicId;
    public string PressId { get; private set; } = "";
    /// <summary>The primary category (stored in the column <c>CategoryId</c>); always one of <see cref="Categories"/>.</summary>
    public string PrimaryCategoryId { get; private set; } = "";
    public string Title { get; private set; } = "";
    /// <summary>The plain body; empty for a document-only post (Oracle stores that as NULL, read back here as "").</summary>
    public string Body { get => _body ?? ""; private set => _body = value; }
    /// <summary>Authoring document; schema ID/version are retained so edits can use the original field contract.</summary>
    public string SchemaId { get; private set; } = "legacy.basic";
    public int SchemaVersion { get; private set; } = 1;
    public string DocumentJson { get; private set; } = "{}";
    /// <summary>The post's kind: a DynamicFields root post field key (<see cref="PostKinds"/>), such as <c>post.news</c>.</summary>
    public string PostKind { get; private set; } = PostKinds.Article;
    public string OwnerId { get; private set; } = "";
    public PostState State { get; private set; }
    public int Version { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? SubmittedAt { get; private set; }
    public string? AcceptedBy { get; private set; }
    public DateTimeOffset? AcceptedAt { get; private set; }
    /// <summary>
    /// The shift that holds the review work, when one is known: the one <see cref="Accept"/> named, then the one whose grant
    /// gives the assigned reviewer the review (<see cref="Assign"/>). Cleared when the work leaves that shift: a return to
    /// the author, or back to the queue (transfer, or the clock's handover).
    /// </summary>
    public string? AcceptedShiftId { get; private set; }
    public string? AssigneeId { get; private set; }
    /// <summary>
    /// Since when the assigned reviewer has been found without the review right on this Post (their shift is over, say);
    /// null while they hold it. Written by the module's clock, which hands the review back once this is old enough.
    /// </summary>
    public DateTimeOffset? ReviewerAwaySince { get; private set; }
    /// <summary>The NewsRoom project the Post is the draft of, as NewsRoom's events told it; null when it knows of none.</summary>
    public Guid? WorkflowProjectId { get; private set; }
    /// <summary>That project is final (killed or published): the newsroom workflow is done with the Post.</summary>
    public bool WorkflowProjectEnded { get; private set; }
    /// <summary>
    /// The newsroom workflow is working on the Post: it has a NewsRoom project that is not final. While the workflow owns
    /// assignment (<c>Content:Newsroom:WorkflowOwnsAssignment</c>), only these Posts are the workflow's alone to assign.
    /// </summary>
    public bool IsWorkflowManaged => WorkflowProjectId is not null && !WorkflowProjectEnded;
    /// <summary>
    /// The workflow run that decides this Post's process (<see cref="BindRun"/>, accepted once); null for a Post without one,
    /// which keeps the manual rules.
    /// </summary>
    public string? RunId { get; private set; }
    /// <summary>The NewsRoom project the run was started for.</summary>
    public Guid? RunProjectId { get; private set; }
    /// <summary>When Content heard that the run's project was killed.</summary>
    public DateTimeOffset? RunKilledAt { get; private set; }
    /// <summary>
    /// The run is over: its NewsRoom project was killed or finished. From then on the Post follows the manual rules again, and
    /// the run may only take things back. A run that stops without NewsRoom ending the project is not known to be over.
    /// </summary>
    public bool IsRunOver => RunId is not null && (RunKilledAt is not null || (WorkflowProjectEnded && WorkflowProjectId == RunProjectId));

    public string? ReviewerId { get; private set; }
    public int? ApprovedVersion { get; private set; }
    public DateTimeOffset? ScheduledFor { get; private set; }
    public string? ScheduledBy { get; private set; }
    public int? ScheduledVersion { get; private set; }
    /// <summary>The schedule was made by the Post's workflow run, not by hand. Cleared with the schedule.</summary>
    public bool ScheduledByRun { get; private set; }
    /// <summary>
    /// The schedule is a killed run's: nothing publishes it on its own (neither the clock nor <c>publish-due</c>) until a
    /// person schedules the Post again or publishes it.
    /// </summary>
    public bool IsScheduleHeld => State == PostState.Scheduled && ScheduledByRun && RunKilledAt is not null;
    /// <summary>
    /// The kind's URL prefix when the Post was scheduled: the module's clock publishes under it, without asking
    /// DynamicFields again. Cleared with the schedule; null for Posts scheduled before the prefix was kept.
    /// </summary>
    public string? ScheduledUrlPrefix { get; private set; }
    /// <summary>The kind's URL pattern when the Post was scheduled (<see cref="UrlPatterns"/>); cleared with the schedule.</summary>
    public string? ScheduledUrlPattern { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }
    public string? PublishedBy { get; private set; }
    /// <summary>Snapshot of the live version, retained when a later edit waits for Desk approval.</summary>
    public string? PublishedTitle { get; private set; }
    public string? PublishedBody { get; private set; }
    /// <summary>Immutable document snapshot for the currently published version.</summary>
    public string? PublishedDocumentJson { get; private set; }
    /// <summary>
    /// The URL prefix of the kind when the live version was published (its DynamicFields root field's), so the public read
    /// needs no call to DynamicFields: the canonical path is <c>/{prefix}/{slug}</c>. Null for posts published before kinds
    /// had prefixes, until they are published again.
    /// </summary>
    public string? PublishedUrlPrefix { get; private set; }
    /// <summary>
    /// The kind's URL pattern when the live version was published (<see cref="UrlPatterns"/>), kept with it like
    /// <see cref="PublishedUrlPrefix"/>. Null for posts published before patterns existed: theirs was <see cref="UrlPatterns.Default"/>.
    /// </summary>
    public string? PublishedUrlPattern { get; private set; }
    /// <summary>
    /// When the Post first went live. It never changes after that (not when it is published again, nor after it was taken
    /// down), so a dated address (<c>/news/2026/12/02/{publicId}</c>) stays the same for good.
    /// </summary>
    public DateTimeOffset? FirstPublishedAt { get; private set; }
    /// <summary>
    /// The language the Post is written in where neither its root (<c>inLanguage</c>) nor a slug says: the tenant's default
    /// when it first went live. It never changes after that, so the language subfolder of its addresses stays the same when
    /// the tenant's default changes. Null: the tenant had no default then (or the Post went live before this was kept).
    /// </summary>
    public string? Language { get; private set; }
    /// <summary>Whether the Post was ever live: its <see cref="Language"/> is fixed.</summary>
    public bool WasPublished => PublishedAt is not null || FirstPublishedAt is not null;
    /// <summary>When what readers get last changed (a publication, a live translation or filing); null until published.</summary>
    public DateTimeOffset? PublishedUpdatedAt { get; private set; }
    /// <summary>The contents of the live version and their revisions (<see cref="PublishedPin"/> list, JSON).</summary>
    public string? PublishedPinsJson { get; private set; }
    /// <summary>The document's translations (<see cref="PostTranslation"/> list, JSON): overlays of its text, one per language.</summary>
    public string TranslationsJson { get; private set; } = "[]";
    /// <summary>The translations of the published document, taken with it when it is published.</summary>
    public string? PublishedTranslationsJson { get; private set; }
    /// <summary>Set when unfinished work moved to the next shift's queue at check-out.</summary>
    public string? TransferredFromShift { get; private set; }

    /// <summary>False until the migration has made shared contents of the stored document's children.</summary>
    public bool ContentsSplit { get; private set; } = true;

    /// <summary>
    /// What DynamicFields last checked of its working tree (JSON the content validator writes and reads: the root field
    /// version and the content hash of every subtree), so the next whole-tree check sends only what changed. A hint only:
    /// a wrong or stale one costs a full check, never a different answer. Null before the first check. The store writes it
    /// on its own (<c>NoteCheckedTreeAsync</c>), never with the post's changes, so it never counts the version up.
    /// </summary>
    public string? CheckedTreeJson { get; private set; }

    /// <summary>Sets <see cref="CheckedTreeJson"/> in memory (what the store writes on its own).</summary>
    public void NoteCheckedTree(string? json) => CheckedTreeJson = json;

    public IReadOnlyList<PostEvent> History => _history;

    /// <summary>When the owner asked for a correction of the live version (<see cref="AskCorrection"/>); null when nothing is asked.</summary>
    public DateTimeOffset? CorrectionAskedAt { get; private set; }
    /// <summary>What is wrong, in the owner's words.</summary>
    public string? CorrectionNote { get; private set; }
    /// <summary>When the desk declined it. The request and the answer stay until it is asked again, published or sent back.</summary>
    public DateTimeOffset? CorrectionDeclinedAt { get; private set; }
    /// <summary>Why it was declined.</summary>
    public string? CorrectionAnswer { get; private set; }
    /// <summary>Whether a correction is asked for and not answered yet.</summary>
    /// <summary>When the clock takes the live version down (<see cref="SetUnpublishAt"/>); null: it stays until someone does.</summary>
    public DateTimeOffset? UnpublishAt { get; private set; }

    /// <summary>SHA-256 (hex) of the secret in the post's shareable preview link; null: no link. The secret itself is never stored.</summary>
    public string? PreviewTokenHash { get; private set; }

    /// <summary>When the preview link stops working.</summary>
    public DateTimeOffset? PreviewExpiresAt { get; private set; }

    public bool HasOpenCorrection => CorrectionAskedAt is not null && CorrectionDeclinedAt is null;

    /// <summary>
    /// Counts its revisions (<see cref="PostRevision"/>): a working one each time its title, root values or the arrangement
    /// of its contents change, and one per publication. 0 for a post stored before revisions were kept, until it changes.
    /// </summary>
    public int Revision { get; private set; }
    /// <summary>What its last working revision was taken for (<see cref="PostRevision.KeyOf"/>); null before the first.</summary>
    public string? RevisionKey { get; private set; }
    /// <summary>The revision of its current publication (a <see cref="PostRevision.Published"/> one); null when none was kept.</summary>
    public int? PublishedRevision { get; private set; }
    /// <summary>
    /// Its revisions, when loaded (only the revision reads load them); a change adds its new ones here, so they are saved
    /// with it either way.
    /// </summary>
    public IReadOnlyList<PostRevision> Revisions => _revisions;

    /// <summary>The most contents one post uses.</summary>
    public const int MaxContents = 500;
    /// <summary>The contents it uses, in reading order.</summary>
    public IReadOnlyList<PostContent> Contents => _contents.OrderBy(c => c.Order).ToList();
    /// <summary>The same references as stored (the mapped navigation; unordered).</summary>
    public IReadOnlyList<PostContent> ContentLinks => _contents;
    public IReadOnlyList<PostSlug> Slugs => _slugs;
    /// <summary>The addresses the live version has or had (unlike <see cref="Slugs"/>, which are the working ones).</summary>
    public IReadOnlyList<PostAddress> Addresses => _addresses;
    public IReadOnlyList<PublishedPin> PublishedPins =>
        string.IsNullOrWhiteSpace(PublishedPinsJson) ? [] : JsonSerializer.Deserialize<List<PublishedPin>>(PublishedPinsJson, PostJson.Options) ?? [];
    /// <summary>The category rows as stored (the mapped navigation; unordered).</summary>
    public IReadOnlyList<PostCategory> CategoryLinks => _categories;

    /// <summary>The most categories one post is in.</summary>
    public const int MaxCategories = 20;

    /// <summary>The post's categories, all of its press: the primary one first, then the others in ordinal order.</summary>
    public IReadOnlyList<string> Categories =>
        [PrimaryCategoryId, .. _categories.Select(c => c.CategoryId).Where(c => c != PrimaryCategoryId).Distinct().Order(StringComparer.Ordinal)];

    /// <summary>
    /// The Taxonomies term of its primary category, as Organization's Sections list terms; null when that category is no term.
    /// </summary>
    public int? PrimaryTermId => _categories.FirstOrDefault(c => c.CategoryId == PrimaryCategoryId)?.TermId;

    /// <summary>The terms of all its categories (see <see cref="PrimaryTermId"/>), the primary one's first.</summary>
    public IReadOnlyList<int> TermIds =>
        [.. Categories.Select(id => _categories.FirstOrDefault(c => c.CategoryId == id)?.TermId).OfType<int>().Distinct()];

    /// <summary>
    /// What a Section's categories or a <c>category:</c> grant may name to cover this post: its category ids and their term
    /// ids (as text).
    /// </summary>
    public IReadOnlyList<string> CategoryKeys => KeysOf(Categories, TermIds.Select(t => (int?)t));

    /// <summary>Category ids and term ids (as text) together: what a Section or a <c>category:</c> grant may name.</summary>
    public static IReadOnlyList<string> KeysOf(IEnumerable<string> categories, IEnumerable<int?> termIds) =>
        [.. categories.Concat(termIds.OfType<int>().Select(t => t.ToString(System.Globalization.CultureInfo.InvariantCulture))).Distinct()];

    /// <summary>The term ids among category keys (those that are numbers), for filters on <see cref="PostCategory.TermId"/>.</summary>
    public static int?[] TermIdsIn(IEnumerable<string> keys) =>
        [.. keys.Select(k => int.TryParse(k, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var t) ? t : (int?)null)
            .Where(t => t is not null)];

    /// <summary>
    /// The Organization unit the post belongs to (set by the workflow, <c>content.unit.assign</c>); null when it has none.
    /// </summary>
    public Guid? UnitId { get; private set; }
    /// <summary>The unit's path when it was set (<c>/{root}/.../{unit}</c>, N-form ids), kept in step with <c>org.unit-moved</c>.</summary>
    public string? UnitPath { get; private set; }

    /// <summary>
    /// The grant scopes of this Post: its press, every category and every term of one (<c>category:{termId}</c>, as Shifts
    /// grants a Section's categories), and its unit with all its ancestors (<c>unit:{id}</c>), so
    /// a grant on any of them covers it. A saved post also has its own scope (<see cref="OwnScope"/>), for a grant that
    /// reaches this post and no other.
    /// </summary>
    public IReadOnlyCollection<string> Scopes =>
        Id > 0 ? [.. ScopesOf(PressId, CategoryKeys, UnitPath), OwnScope(Id)] : ScopesOf(PressId, CategoryKeys, UnitPath);

    /// <summary>The scope of one post: <c>post:{id}</c>.</summary>
    public static string OwnScope(int postId) => $"post:{postId.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    /// <summary>The scopes of a post of this press, in these categories (ids and term ids: <see cref="KeysOf"/>), of the unit at this path (see <see cref="Scopes"/>).</summary>
    public static IReadOnlyCollection<string> ScopesOf(string pressId, IEnumerable<string> categories, string? unitPath) =>
        [$"press:{pressId}", .. categories.Distinct().Select(c => $"category:{c}"), .. UnitPathRules.Scopes(unitPath)];

    /// <summary>A new public id (a new post's contents are made before it, and name it as their origin).</summary>
    public static string NewPublicId() => Guid.NewGuid().ToString("N");

    /// <param name="otherCategories">More categories of the same press (D4); the primary one is <paramref name="category"/>.</param>
    public static Post Create(string ownerId, Category category, string title, string body, DateTimeOffset now, string postKind = PostKinds.Article,
        PostDocument? document = null, IReadOnlyList<ContentRef>? contents = null, string? publicId = null,
        IReadOnlyList<Category>? otherCategories = null)
    {
        var kind = PostKinds.Require(postKind);
        var post = new Post
        {
            OwnerId = Require(ownerId, "an owner"),
            PublicId = publicId ?? NewPublicId(),
            PressId = category.PressId,
            PostKind = kind,
            State = PostState.Draft,
            CreatedAt = now,
            UpdatedAt = now
        };
        post.SetCategories(category, otherCategories ?? []);
        post.SetText(title, body);
        if (contents is not null) post.SetContents(contents);
        post.SetDocument(document ?? PostDocument.FromLegacy(title, body));
        post.Record(ownerId, "created", now, $"{category.PressId}/{category.Id}");
        post.TakeRevision(ownerId, "created", now, null);
        // A new post has no id until it is saved, so it raises no feed events: its contents' "created" events carry it.
        post._feed.Clear();
        return post;
    }

    /// <summary>The owner may edit a draft or a returned Post, and a submitted one within the edit window until it is accepted or assigned.</summary>
    public bool OwnerMayEdit(DateTimeOffset now, TimeSpan editWindow) =>
        State is PostState.Draft or PostState.Returned
        || (State == PostState.Submitted && SubmittedAt is { } submitted && now < submitted + editWindow);

    public void EditByOwner(string actor, string title, string body, DateTimeOffset now, TimeSpan editWindow, PostDocument? document = null) =>
        Edit(PostEditor.Owner, actor, now, editWindow, new PostChange(title, body, document));

    /// <summary>The assigned reviewer edits during review (the caller has checked the reviewer's shift grant).</summary>
    public void EditInReview(string actor, string title, string body, DateTimeOffset now, PostDocument? document = null) =>
        Edit(PostEditor.Reviewer, actor, now, TimeSpan.Zero, new PostChange(title, body, document));

    /// <summary>Desk edits an approved or scheduled Post: any schedule is cancelled and Desk must re-approve.</summary>
    public void EditByDesk(string actor, string title, string body, DateTimeOffset now, PostDocument? document = null) =>
        Edit(PostEditor.Desk, actor, now, TimeSpan.Zero, new PostChange(title, body, document));

    /// <summary>The editor role the post's state gives <paramref name="actor"/> now, if any (the caller checks the grants).</summary>
    public PostEditor? EditorRole(string actor, DateTimeOffset now, TimeSpan editWindow) =>
        actor == OwnerId && OwnerMayEdit(now, editWindow) ? PostEditor.Owner
        : State == PostState.InReview && AssigneeId == actor ? PostEditor.Reviewer
        : State is PostState.Approved or PostState.Scheduled or PostState.AwaitingDeskReapproval or PostState.Published ? PostEditor.Desk
        : null;

    /// <summary>
    /// Edits the post as its owner (draft, returned, or submitted within the edit window), its assigned reviewer (in review)
    /// or Desk (approved, scheduled, awaiting re-approval or published: any schedule is cancelled and Desk must re-approve;
    /// the live snapshot stays). The edit may change the text, the document (root values and assembled contents), the
    /// contents and their order, and the slugs.
    /// </summary>
    public void Edit(PostEditor editor, string actor, DateTimeOffset now, TimeSpan editWindow, PostChange edit)
    {
        string action;
        switch (editor)
        {
            case PostEditor.Owner:
                if (actor != OwnerId) throw new DomainException(Texts.T("Only the owner edits through this path."));
                if (!OwnerMayEdit(now, editWindow))
                    throw new DomainException(State == PostState.Submitted
                        ? Texts.T("The edit window after submission has closed; the Post is locked until review sends it back.")
                        : Texts.T("The owner cannot edit a Post that is {0}.", State));
                action = "edited";
                break;
            case PostEditor.Reviewer:
                if (State != PostState.InReview || AssigneeId != actor) throw new DomainException(Texts.T("Only the assigned reviewer edits a Post in review."));
                action = "edited in review";
                break;
            case PostEditor.Desk:
                if (State is not (PostState.Approved or PostState.Scheduled or PostState.AwaitingDeskReapproval or PostState.Published))
                    throw new DomainException(Texts.T("Desk edits approved or scheduled Posts, not {0} ones.", State));
                action = State == PostState.Scheduled ? "edited; schedule cancelled" : State == PostState.Published
                    ? "edited after publication; live version retained" : "edited by desk";
                break;
            default:
                throw new DomainException(Texts.T("Unknown editor '{0}'.", editor));
        }
        if (edit.RestoredFrom is { } from && (from < 1 || from > Revision)) throw new DomainException(Texts.T("This post has no revision {0}.", from));
        _revisionAction = edit.RestoredFrom is null ? null : "restored";
        Change(actor, action, now, () =>
        {
            var oldTitle = Title;
            var oldBody = Body;
            if (edit.Title is not null) SetText(edit.Title, edit.Body ?? Body);
            else if (edit.Body is not null) Body = edit.Body;
            if (edit.Contents is not null) SetContents(edit.Contents);
            if (edit.Slugs is not null) SetSlugs(edit.Slugs);
            if (edit.Translations is not null) TranslationsJson = JsonSerializer.Serialize(edit.Translations, PostJson.Options);
            if (edit.Document is not null) SetDocument(edit.Document);
            else if (Title != oldTitle) FollowTitle(oldTitle);
            if (Body != oldBody) PruneTranslations(ReadDocument()); // an emptied body keeps no translation
            if (editor == PostEditor.Desk)
            {
                ClearSchedule();
                State = PostState.AwaitingDeskReapproval;
            }
            _feed.Add((FeedEventTypes.PostChanged, null, action));
        }, edit.RestoredFrom is { } restored ? $"restored from revision {restored}" : null);
    }

    /// <summary>
    /// Replaces the root values and style of the document with those of <see cref="PostKind"/>'s field at
    /// <paramref name="fieldVersion"/>, by whoever may edit the post now. The contents, the title and the body stay.
    /// <para>This is also how a post made from a title and a body only (<see cref="PostDocument.LegacySchemaId"/>) gets a
    /// root of its kind. Nothing of it may be lost: its text stays in <see cref="Title"/> and <see cref="Body"/>, its
    /// translated title moves to the headline, its translated body stays as the plain body's when that is the very same
    /// text, and a root that holds anything else (or a translation with nowhere to go) is refused.</para>
    /// </summary>
    public void ChangeRoot(PostEditor editor, string actor, int fieldVersion, JsonElement content, JsonElement style, DateTimeOffset now,
        TimeSpan editWindow)
    {
        var current = Working;
        var next = current with { SchemaId = PostKind, SchemaVersion = fieldVersion, Content = content, Style = style };
        PostDocumentRules.Validate(next);
        var translations = Translations;
        string? body = null;
        if (current.SchemaId == PostDocument.LegacySchemaId)
        {
            var other = current.Content.ValueKind == JsonValueKind.Object
                ? current.Content.EnumerateObject().Select(p => p.Name).FirstOrDefault(n => n is not ("title" or "body"))
                : null;
            if (other is not null)
                throw new DomainException(Texts.T("This post's old root holds '{0}', which a '{1}' root would drop; edit its whole document instead.", other, PostKind));
            var rootBody = current.RootText(PostTranslationRules.BodyKey);
            if (string.IsNullOrWhiteSpace(Body) && !string.IsNullOrWhiteSpace(rootBody)) body = rootBody;
            // The old root's translated body stays only as the translation of the very same text.
            var plainBody = string.IsNullOrWhiteSpace(rootBody) || (body ?? Body) == rootBody ? body ?? Body : null;
            translations = translations.Select(TitleToHeadline).ToList();
            foreach (var translation in translations)
            {
                if (!translation.Nodes.TryGetValue(PostTranslationRules.RootId, out var values)) continue;
                var kept = PostTranslationRules.Prune(next, translation, plainBody)?.Nodes.GetValueOrDefault(PostTranslationRules.RootId);
                if (values.Keys.FirstOrDefault(k => kept?.ContainsKey(k) != true) is { } lost)
                    throw new DomainException(
                        Texts.T("The '{0}' translation of the old '{1}' would be lost: remove that translation first (copy its text if you need it).", translation.Language, lost));
            }
        }
        Edit(editor, actor, now, editWindow, new PostChange(Body: body, Document: next) { Translations = translations });
    }

    private static PostTranslation TitleToHeadline(PostTranslation translation)
    {
        if (!translation.Nodes.TryGetValue(PostTranslationRules.RootId, out var root) || !root.TryGetValue("title", out var title)
            || root.ContainsKey(PostDocument.HeadlineKey)) return translation;
        var values = root.Where(v => v.Key != "title").ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);
        values[PostDocument.HeadlineKey] = title;
        var nodes = translation.Nodes.ToDictionary(n => n.Key, n => n.Value, StringComparer.Ordinal);
        nodes[PostTranslationRules.RootId] = values;
        return translation with { Nodes = nodes };
    }

    /// <summary>A headline that was the title follows a changed one; a headline set to something else stays as it is.</summary>
    private void FollowTitle(string oldTitle)
    {
        var document = ReadDocument();
        if (document.SchemaId == PostDocument.LegacySchemaId || document.RootText(PostDocument.HeadlineKey) != oldTitle) return;
        var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(document.Content.GetRawText(), PostJson.Options)!;
        values[PostDocument.HeadlineKey] = JsonSerializer.SerializeToElement(Title, PostJson.Options);
        SetDocument(document with { Content = JsonSerializer.SerializeToElement(values) });
    }

    /// <summary>
    /// Refreshes the working document after one of its contents changed (no new version: the post itself did not change).
    /// The document's children must be the post's contents, in order.
    /// </summary>
    public void Recompose(PostDocument working) => SetDocument(working);

    /// <summary>The root of the working document: kind and root values, without the contents.</summary>
    public PostDocument Root => ReadDocument() with { Children = [] };

    /// <summary>The working document: the root with its contents at their current revisions.</summary>
    public PostDocument Working => ReadDocument();

    /// <summary>
    /// The migration's split of a stored document: the post now uses these contents (made from its children, in order,
    /// pinned to their first revision when <paramref name="pinned"/>). No new version and no feed events.
    /// </summary>
    public void CompleteSplit(IReadOnlyList<Guid> contents, bool pinned)
    {
        if (ContentsSplit) return;
        _contents.Clear();
        for (var i = 0; i < contents.Count; i++)
            _contents.Add(new PostContent(contents[i], i, required: true) { PinnedRevision = pinned ? 1 : null });
        ContentsSplit = true;
    }

    /// <summary>
    /// The body migration (<c>BodyMigration</c>): the post now uses <paramref name="contents"/> as given (a new body first,
    /// holding what was at the top), its documents are the ones assembled from them, and its old plain body text, now the
    /// body's first paragraph, is cleared. No new version and no feed events: readers get the same text.
    /// </summary>
    public void WrapBody(IReadOnlyList<ContentRef> contents, IReadOnlyDictionary<Guid, int> pins, PostDocument working,
        PostDocument? published, IReadOnlyList<PublishedPin>? publishedPins, IReadOnlyList<PostTranslation> translations,
        IReadOnlyList<PostTranslation> publishedTranslations)
    {
        BodyTree.Validate(contents, _ => true);
        KeepLinks(contents.Select((c, i) => new PostBodyBackup.Link(c.ContentId, i, c.Required && !c.InTray,
            pins.TryGetValue(c.ContentId, out var pin) ? pin : null, c.Parent, c.InTray)).ToList());
        SetDocument(working);
        if (published is not null) PublishedDocumentJson = JsonSerializer.Serialize(published, PostJson.Options);
        if (publishedPins is not null) PublishedPinsJson = JsonSerializer.Serialize(publishedPins, PostJson.Options);
        _body = "";
        if (PublishedBody is not null) PublishedBody = "";
        TranslationsJson = JsonSerializer.Serialize(translations, PostJson.Options);
        if (PublishedTranslationsJson is not null) PublishedTranslationsJson = JsonSerializer.Serialize(publishedTranslations, PostJson.Options);
    }

    /// <summary>The body migration's revert: the post's contents, documents and plain body as they were before it.</summary>
    public void RestoreBeforeBody(IReadOnlyList<PostBodyBackup.Link> contents, string documentJson, string? publishedDocumentJson,
        string? publishedPinsJson, string body, string? publishedBody, string translationsJson, string? publishedTranslationsJson)
    {
        TranslationsJson = translationsJson;
        PublishedTranslationsJson = publishedTranslationsJson;
        KeepLinks(contents);
        DocumentJson = documentJson;
        // The migration moved the post to its kind's version with the body: back to the version its document names.
        if (JsonSerializer.Deserialize<PostDocument>(documentJson, PostJson.Options) is { } document) SchemaVersion = document.SchemaVersion;
        PublishedDocumentJson = publishedDocumentJson;
        PublishedPinsJson = publishedPinsJson;
        _body = body;
        PublishedBody = publishedBody;
    }

    /// <summary>The post's content rows become exactly these (rows of the same content are updated in place).</summary>
    private void KeepLinks(IReadOnlyList<PostBodyBackup.Link> links)
    {
        foreach (var gone in _contents.Where(c => links.All(l => l.ContentId != c.ContentId)).ToList()) _contents.Remove(gone);
        foreach (var link in links)
        {
            var row = _contents.FirstOrDefault(c => c.ContentId == link.ContentId);
            if (row is null) _contents.Add(row = new PostContent(link.ContentId, link.Order, link.Required));
            row.Order = link.Order;
            row.Required = link.Required;
            row.PinnedRevision = link.PinnedRevision;
            row.ParentId = link.ParentId;
            row.InTray = link.InTray;
        }
    }

    /// <summary>The history action and revision action of a field-version migration (<see cref="MigrateFields"/>).</summary>
    public const string FieldsMigratedAction = "values migrated";

    /// <summary>
    /// A field-version migration (proposal #22) moved values of the working document to newer versions of their fields:
    /// <paramref name="working"/> is the migrated document and <paramref name="translations"/> the working translations
    /// with their keys moved the same way. Two working revisions are stored: the state before (<see cref="BeforeMigrationAction"/>,
    /// so it can be restored; a revision key covers the root and the shape only, and a migration may change a content's
    /// values alone) and the migrated one. The version counts up, so an editor still holding the old values cannot save
    /// them over the migrated ones. The live version, the state, the schedule and the feed do not change: readers get the
    /// migrated values with the next publication.
    /// </summary>
    public void MigrateFields(PostDocument working, IReadOnlyList<PostTranslation> translations, string detail, DateTimeOffset now)
    {
        const string actor = "system";
        var before = ReadDocument();
        _revisions.Add(new PostRevision(++Revision, PostRevision.Working, actor, BeforeMigrationAction, State, UpdatedAt, Title, before,
            ContentsSnapshot(), null));
        TranslationsJson = JsonSerializer.Serialize(translations, PostJson.Options);
        SetDocument(working);
        Version++;
        UpdatedAt = now;
        Record(actor, FieldsMigratedAction, now, detail.Length > MaxHistoryDetail ? detail[..MaxHistoryDetail] : detail);
        RevisionKey = PostRevision.KeyOf(Title, working);
        _revisions.Add(new PostRevision(++Revision, PostRevision.Working, actor, FieldsMigratedAction, State, now, Title, ReadDocument(),
            ContentsSnapshot(), null));
    }

    /// <summary>The action of the revision a field-version migration keeps of the state before it.</summary>
    public const string BeforeMigrationAction = "before migration";

    /// <summary>For the migration's tests and fixtures: marks a post as stored before the split.</summary>
    public void MarkUnsplit() => ContentsSplit = false;

    public IReadOnlyList<PostTranslation> Translations => ReadTranslations(TranslationsJson);
    public IReadOnlyList<PostTranslation> PublishedTranslations => ReadTranslations(PublishedTranslationsJson);

    /// <summary>
    /// Adds or replaces the document's translation into one language (who may is decided by the caller). The workflow
    /// state does not change: a translation is not an edit of the content. A published Post whose live version is the
    /// current one gets it live at once, unless <paramref name="hold"/>: then it waits for <see cref="ReleaseTranslation"/>
    /// (the publish checks of that language) and readers keep what they had in that language. Otherwise it goes live with
    /// the next publication.
    /// </summary>
    public void Translate(string actor, string language,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, TranslatedText>> nodes, DateTimeOffset now, bool hold = false,
        DateTimeOffset? releaseAt = null)
    {
        if (releaseAt is { } at)
        {
            if (!TranslationsGoLive)
                throw new DomainException(Texts.T("A release time needs a published post whose live version is the current one."));
            if (at <= now) throw new DomainException(Texts.T("The release time must be in the future."));
            hold = true;
        }
        var document = ReadDocument();
        PostTranslationRules.Validate(document, language, nodes, Body);
        var tag = language.Trim();
        var others = Translations.Where(t => !string.Equals(t.Language, tag, StringComparison.OrdinalIgnoreCase)).ToList();
        if (others.Count >= PostTranslationRules.MaxLanguages)
            throw new DomainException(Texts.T("A Post has at most {0} translations.", PostTranslationRules.MaxLanguages));
        var translation = new PostTranslation(tag, nodes, now, actor, releaseAt);
        Change(actor, "translated", now, () => SetTranslations([.. others, translation], actor, now, hold ? tag : null), tag);
    }

    /// <summary>Whether the current version is the live one, so a translation would reach readers at once.</summary>
    public bool TranslationsGoLive => State == PostState.Published && PostAssetPins.SameIgnoringPins(PublishedDocumentJson, DocumentJson);

    /// <summary>
    /// The languages whose translation waits to go live (held by the publish checks): the live version is the current one,
    /// and the translation readers get in that language is not the current one (or there is none).
    /// </summary>
    public IReadOnlyList<string> HeldTranslations => TranslationsGoLive ? HeldIn(Translations) : [];

    private IReadOnlyList<string> HeldIn(IReadOnlyList<PostTranslation> working)
    {
        var live = PublishedTranslations.ToDictionary(t => t.Language, Serialized, StringComparer.OrdinalIgnoreCase);
        return [.. working.Where(t => !live.TryGetValue(t.Language, out var json) || json != Serialized(t)).Select(t => t.Language)];
    }

    private static string Serialized(PostTranslation translation) => JsonSerializer.Serialize(translation, PostJson.Options);

    /// <summary>The held languages whose release time has come.</summary>
    public IReadOnlyList<string> TranslationsDueForRelease(DateTimeOffset now)
    {
        var held = HeldTranslations;
        return [.. Translations.Where(t => t.ReleaseAt is { } at && at <= now && held.Contains(t.Language, StringComparer.OrdinalIgnoreCase))
            .Select(t => t.Language)];
    }

    /// <summary>
    /// Drops a release time that no longer holds anything back (the translation went live with a publication, or the live
    /// version moved on). Quietly: nothing readers get changes. Whether it changed anything.
    /// </summary>
    public bool TidyReleaseTimes()
    {
        var held = HeldTranslations;
        var all = Translations;
        if (!all.Any(t => t.ReleaseAt is not null && !held.Contains(t.Language, StringComparer.OrdinalIgnoreCase))) return false;
        TranslationsJson = JsonSerializer.Serialize<List<PostTranslation>>(
            [.. all.Select(t => t.ReleaseAt is not null && !held.Contains(t.Language, StringComparer.OrdinalIgnoreCase) ? t with { ReleaseAt = null } : t)],
            PostJson.Options);
        return true;
    }

    /// <summary>A held translation goes live (its publish checks passed, or the desk overrode them).</summary>
    public void ReleaseTranslation(string actor, string language, DateTimeOffset now)
    {
        var tag = language?.Trim() ?? "";
        if (!TranslationsGoLive) throw new DomainException(Texts.T("Only a published Post whose live version is the current one releases a translation."));
        if (!HeldTranslations.Contains(tag, StringComparer.OrdinalIgnoreCase))
            throw new DomainException(Texts.T("The Post's '{0}' translation is not waiting to go live.", tag));
        var working = Translations.First(t => string.Equals(t.Language, tag, StringComparison.OrdinalIgnoreCase)) with { ReleaseAt = null };
        Change(actor, "translation published", now, () =>
        {
            TranslationsJson = JsonSerializer.Serialize<List<PostTranslation>>(
                [.. Translations.Select(t => string.Equals(t.Language, tag, StringComparison.OrdinalIgnoreCase) ? working : t)], PostJson.Options);
            PublishedTranslationsJson = JsonSerializer.Serialize<List<PostTranslation>>(
                [.. PublishedTranslations.Where(t => !string.Equals(t.Language, tag, StringComparison.OrdinalIgnoreCase)), working], PostJson.Options);
            LiveChanged(PostLiveChange.Translations, actor, now);
        }, working.Language);
    }

    /// <summary>Removes the translation into one language (live at once when the published version is the current one).</summary>
    public void RemoveTranslation(string actor, string language, DateTimeOffset now)
    {
        var translations = Translations;
        var kept = translations.Where(t => !string.Equals(t.Language, language?.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        if (kept.Count == translations.Count) throw new DomainException(Texts.T("The Post has no '{0}' translation.", language));
        Change(actor, "translation removed", now, () => SetTranslations(kept, actor, now), language.Trim());
    }

    /// <summary>
    /// The working translations; on a Post whose live version is the current one, also what readers get: every language
    /// but the held ones (<paramref name="hold"/>, and those already waiting), which keep their live translation, if any.
    /// </summary>
    private void SetTranslations(IReadOnlyList<PostTranslation> translations, string actor, DateTimeOffset now, string? hold = null)
    {
        var held = new HashSet<string>(HeldTranslations, StringComparer.OrdinalIgnoreCase);
        if (hold is not null) held.Add(hold);
        var before = PublishedTranslations;
        TranslationsJson = JsonSerializer.Serialize(translations, PostJson.Options);
        if (!TranslationsGoLive) return;
        // In the working order; a held language keeps the translation readers had (none: it is not live yet).
        var live = translations.Select(t => held.Contains(t.Language)
                ? before.FirstOrDefault(b => string.Equals(b.Language, t.Language, StringComparison.OrdinalIgnoreCase))
                : t)
            .OfType<PostTranslation>().ToList();
        var json = JsonSerializer.Serialize(live, PostJson.Options);
        if (hold is not null && json == JsonSerializer.Serialize(before, PostJson.Options)) return; // only the held language changed: nothing reaches readers
        PublishedTranslationsJson = json;
        LiveChanged(PostLiveChange.Translations, actor, now);
    }

    /// <summary>Notes that the change in progress changes what readers get.</summary>
    private void LiveChanged(PostLiveChange change, string actor, DateTimeOffset now)
    {
        PublishedUpdatedAt = now;
        _live = new PostLiveChanged(this, change, 0, actor, now);
    }

    private PostDocument ReadDocument() => ReadDocument(DocumentJson);

    private PostDocument ReadDocument(string? documentJson) =>
        documentJson is { Length: > 2 } json
            ? JsonSerializer.Deserialize<PostDocument>(json, PostJson.Options) ?? PostDocument.FromLegacy(Title, Body)
            : PostDocument.FromLegacy(Title, Body);

    private static IReadOnlyList<PostTranslation> ReadTranslations(string? json) =>
        string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<PostTranslation>>(json, PostJson.Options) ?? [];

    /// <summary>
    /// Sets the post's categories: <paramref name="primary"/> and <paramref name="categories"/> (which may repeat it), all of
    /// the post's press (D4), at most <see cref="MaxCategories"/>. False when they are the ones it has. Who may, and whether
    /// the post's unit still serves them, is the caller's check. A schedule or an approval stays valid: the document did not change.
    /// </summary>
    public bool ChangeCategories(string actor, Category primary, IReadOnlyList<Category> categories, DateTimeOffset now)
    {
        var wanted = Normalize(primary, categories);
        if (wanted.Primary == PrimaryCategoryId && wanted.All.SequenceEqual(Categories)) return false;
        ChangeMetadata(actor, "categories changed", now, () => SetCategories(primary, categories), string.Join(",", wanted.All));
        return true;
    }

    /// <summary>
    /// Puts the post in an Organization unit (<paramref name="unitPath"/> is its path, ending with its id), or takes it out of
    /// any (null). False when nothing changes. Only the workflow may (the caller checks <c>content.unit.assign</c> and that
    /// the unit's categories cover one of the post's). A schedule or an approval stays valid.
    /// </summary>
    public bool ChangeUnit(string actor, Guid? unitId, string? unitPath, DateTimeOffset now)
    {
        var path = UnitPathRules.Require(unitId, unitPath);
        if (unitId == UnitId && path == UnitPath) return false;
        ChangeMetadata(actor, unitId is null ? "unit removed" : "unit set", now, () =>
        {
            UnitId = unitId;
            UnitPath = path;
        }, unitId is null ? null : UnitPathRules.Id(unitId.Value));
        return true;
    }

    /// <summary>
    /// The unit, or one above it, moved in Organization (<c>org.unit-moved.v1</c>): its path is rebased. Not a change of the post
    /// (no version, no history). False when the post's unit is not at or below <paramref name="oldPath"/>.
    /// </summary>
    public bool RebaseUnit(string oldPath, string newPath)
    {
        if (UnitPathRules.Rebase(UnitPath, oldPath, newPath) is not { } rebased) return false;
        UnitPath = rebased;
        return true;
    }

    private void SetCategories(Category primary, IReadOnlyList<Category> categories)
    {
        var (primaryId, all) = Normalize(primary, categories);
        var terms = new[] { primary }.Concat(categories).GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First().TermId);
        PrimaryCategoryId = primaryId;
        _categories.RemoveAll(c => !all.Contains(c.CategoryId));
        foreach (var id in all.Where(id => _categories.All(c => c.CategoryId != id))) _categories.Add(new PostCategory(id, terms[id]));
    }

    private (string Primary, IReadOnlyList<string> All) Normalize(Category primary, IReadOnlyList<Category> categories)
    {
        var press = string.IsNullOrEmpty(PressId) ? primary.PressId : PressId;
        IReadOnlyList<Category> every = [primary, .. categories];
        foreach (var category in every)
            if (category.PressId != press)
                throw new DomainException(Texts.T("Category '{0}' is of press '{1}', not of the post's press '{2}': a post's categories are all of its press.", category.Id, category.PressId, press));
        var ids = every.Select(c => c.Id).Distinct().ToList();
        if (ids.Count > MaxCategories) throw new DomainException(Texts.T("A Post is in at most {0} categories.", MaxCategories));
        return (primary.Id, [primary.Id, .. ids.Where(id => id != primary.Id).Order(StringComparer.Ordinal)]);
    }

    /// <summary>A change of what the post is filed under, not of its document: an approved or scheduled version stays the one.</summary>
    private void ChangeMetadata(string actor, string action, DateTimeOffset now, Action apply, string? detail)
    {
        var scheduled = ScheduledVersion == Version;
        var approved = ApprovedVersion == Version;
        Change(actor, action, now, () =>
        {
            apply();
            if (PublishedAt is not null) LiveChanged(PostLiveChange.Filing, actor, now);
            _feed.Add((FeedEventTypes.PostChanged, null, action));
        }, detail);
        if (scheduled) ScheduledVersion = Version;
        if (approved) ApprovedVersion = Version;
    }

    // Processed is here too: such a Post is operated by hand when its tenant switches the workflow commands off.
    private static readonly PostState[] AcceptableStates = [PostState.Submitted, PostState.Processed];
    private static readonly PostState[] AssignableStates = [PostState.Submitted, PostState.Accepted, PostState.Processed];
    private static readonly PostState[] ReturnableStates = [PostState.Submitted, PostState.Accepted, PostState.InReview,
        PostState.Approved, PostState.Scheduled, PostState.AwaitingDeskReapproval, PostState.Processed];

    private static readonly PostState[] SubmittableStates = [PostState.Draft, PostState.Returned];
    private static readonly PostState[] PublishableStates = [PostState.Approved, PostState.AwaitingDeskReapproval, PostState.Scheduled];

    // The steps of a Post's workflow run. The workflow decides their order, so these lists only keep a step from undoing what
    // someone else decided: nothing takes a scheduled Post off its schedule but a return or an unschedule.
    private static readonly PostState[] RunSubmittableStates = [PostState.Draft, PostState.Returned, PostState.Processed];
    private static readonly PostState[] RunAcceptableStates = [PostState.Draft, PostState.Submitted, PostState.Returned, PostState.Processed];
    // No draft: nobody assigns one by hand either, and it would take the post from its owner, who submits it first.
    // A post in review is here for a decided replacement only, which the application layer holds to the transfer right.
    private static readonly PostState[] RunAssignableStates =
        [PostState.Submitted, PostState.Accepted, PostState.InReview, PostState.Processed];
    private static readonly PostState[] RunProcessableStates = [PostState.Draft, PostState.Submitted, PostState.Returned];
    private static readonly PostState[] RunPublishableStates = [.. Enum.GetValues<PostState>().Where(s => s != PostState.Published)];

    /// <summary>Whether the state lets <see cref="Submit"/> happen (only the owner submits).</summary>
    public bool CanBeSubmitted => SubmittableStates.Contains(State);
    /// <summary>Whether <see cref="Approve"/> takes it from <paramref name="actor"/>: the assigned reviewer of a Post in review.</summary>
    public bool CanBeApprovedBy(string actor) => State == PostState.InReview && AssigneeId == actor;
    /// <summary>Whether the state lets Desk <see cref="Publish"/> or <see cref="Schedule"/> it (who may is the application layer's check).</summary>
    public bool CanBePublished => PublishableStates.Contains(State);
    /// <summary>Whether the state lets <see cref="Unschedule"/> happen.</summary>
    public bool CanBeUnscheduled => State == PostState.Scheduled;

    /// <summary>Whether the state lets <see cref="Accept"/> happen (who may is the application layer's check).</summary>
    public bool CanBeAccepted => AcceptableStates.Contains(State);
    /// <summary>Whether the state lets <see cref="Assign"/> happen.</summary>
    public bool CanBeAssigned => AssignableStates.Contains(State);
    /// <summary>Whether the state lets <see cref="Return"/> happen.</summary>
    public bool CanBeReturned => ReturnableStates.Contains(State);

    /// <summary>
    /// Gives the Post to a workflow run, once: only a draft that was never published, and only the draft of the NewsRoom
    /// project the run was started for, which that project's events have named. False when it already is this run's.
    /// </summary>
    public bool BindRun(string actor, string runId, Guid projectId, DateTimeOffset now)
    {
        var run = Require(runId, "a run id");
        if (RunId is not null)
            return string.Equals(RunId, run, StringComparison.Ordinal) && RunProjectId == projectId
                ? false
                : throw new DomainException(Texts.T("This Post already belongs to a workflow run; a run is bound once."));
        if (projectId == Guid.Empty || WorkflowProjectId != projectId)
            throw new DomainException(Texts.T("This Post is not known as the draft of that NewsRoom project (yet); try again later."));
        if (WorkflowProjectEnded) throw new DomainException(Texts.T("That NewsRoom project is over."));
        if (State != PostState.Draft || PublishedAt is not null) throw new DomainException(Texts.T("Only a draft that was never published gets a workflow run."));
        ChangeMetadata(actor, "workflow run bound", now, () =>
        {
            RunId = run;
            RunProjectId = projectId;
        }, run);
        return true;
    }

    /// <summary>The run's NewsRoom project was killed. Not a change of the Post. False when it was already known.</summary>
    public bool NoteRunKilled(DateTimeOffset now)
    {
        if (RunId is null || RunKilledAt is not null) return false;
        RunKilledAt = now;
        return true;
    }

    /// <summary>The run reports that the Post's content tasks are done.</summary>
    public void MarkProcessed(string actor, DateTimeOffset now)
    {
        if (RunId is null) throw new DomainException(Texts.T("Only a Post of a workflow run is marked processed."));
        Expect("mark processed", RunProcessableStates);
        Change(actor, "processed", now, () =>
        {
            State = PostState.Processed;
            AssigneeId = null;
            AcceptedShiftId = null;
            ReviewerAwaySince = null;
        });
    }

    /// <param name="byRun">A step of the Post's workflow run, which decides the order of the states.</param>
    public void Submit(string actor, DateTimeOffset now, bool byRun = false)
    {
        if (actor != OwnerId) throw new DomainException(Texts.T("Only the owner submits a Post."));
        Expect("submit", byRun ? RunSubmittableStates : SubmittableStates);
        Change(actor, "submitted", now, () =>
        {
            State = PostState.Submitted;
            SubmittedAt = now;
        });
    }

    /// <summary>The submission is accepted into the review queue: the owner is locked out from now on.</summary>
    /// <param name="shiftId">The shift whose queue it joins, when the caller names one (recorded only).</param>
    public void Accept(string actor, string? shiftId, DateTimeOffset now, bool byRun = false)
    {
        Expect("accept", byRun ? RunAcceptableStates : AcceptableStates);
        Change(actor, "accepted", now, () =>
        {
            State = PostState.Accepted;
            AcceptedBy = actor;
            AcceptedAt = now;
            AcceptedShiftId = string.IsNullOrWhiteSpace(shiftId) ? null : shiftId.Trim();
        });
    }

    /// <summary>Assigns a reviewer (a manager, or the workflow after the manager's delay). Locks the owner out.</summary>
    /// <param name="reviewShiftId">The shift whose grant gives the reviewer the review, when one does: it holds the review
    /// from now on. Without one, the shift recorded at accept (if any) stays.</param>
    public void Assign(string actor, string assigneeId, DateTimeOffset now, string? reviewShiftId = null, bool byRun = false)
    {
        Expect("assign", byRun ? RunAssignableStates : AssignableStates);
        Change(actor, "assigned", now, () =>
        {
            State = PostState.InReview;
            AssigneeId = Require(assigneeId, "an assignee");
            if (!string.IsNullOrWhiteSpace(reviewShiftId)) AcceptedShiftId = reviewShiftId.Trim();
            ReviewerAwaySince = null;
            ReviewerId = null;
        }, $"to {assigneeId}");
    }

    public void Approve(string actor, DateTimeOffset now)
    {
        if (!CanBeApprovedBy(actor)) throw new DomainException(Texts.T("Only the assigned reviewer approves a Post in review."));
        Change(actor, "approved", now, () =>
        {
            State = PostState.Approved;
            ReviewerId = actor;
            ReviewerAwaySince = null;
            ApprovedVersion = Version + 1; // the version this change produces
        });
    }

    /// <summary>Back to the author (Manager, Desk or, on a workflow's Post, its reviewer). The owner can edit and submit again.</summary>
    public void Return(string actor, string? reason, DateTimeOffset now)
    {
        Expect("return", ReturnableStates);
        Change(actor, "returned", now, () =>
        {
            State = PostState.Returned;
            AssigneeId = null;
            AcceptedShiftId = null;
            ReviewerAwaySince = null;
            ClearSchedule();
            ClearCorrection();
        }, reason);
    }

    /// <summary>Whether <paramref name="actor"/> may ask for a correction now: the owner, of a published post nobody is changing.</summary>
    public bool CanAskCorrection(string actor) => actor == OwnerId && State == PostState.Published && !HasOpenCorrection;

    /// <summary>Whether <see cref="AcceptCorrection"/> can happen: one is asked for, and the post is published or could be returned.</summary>
    public bool CanAcceptCorrection => HasOpenCorrection && (State == PostState.Published || CanBeReturned);

    /// <summary>
    /// The owner, who cannot edit a published post, asks the desk for a correction. Nothing else changes: the post stays
    /// published, and readers keep what they have, until the desk answers.
    /// </summary>
    public void AskCorrection(string actor, string note, DateTimeOffset now)
    {
        if (actor != OwnerId) throw new DomainException(Texts.T("Only the owner asks for a correction."));
        if (HasOpenCorrection) throw new DomainException(Texts.T("A correction is asked for already; it waits for the desk."));
        if (State != PostState.Published) throw new DomainException(Texts.T("A correction is asked for on a published Post only."));
        var text = CorrectionText(note, Texts.T("Say what is wrong."));
        Change(actor, "correction asked for", now, () =>
        {
            CorrectionAskedAt = now;
            CorrectionNote = text;
            CorrectionDeclinedAt = null;
            CorrectionAnswer = null;
            _feed.Add((FeedEventTypes.PostChanged, null, "correction asked for"));
        }, text);
    }

    /// <summary>
    /// The desk gives the post back to its owner to correct (<see cref="PostState.Returned"/>). The live version stays with
    /// the readers until the corrected one is published, after the usual review.
    /// </summary>
    /// <param name="note">What the desk adds; without one the history repeats what the owner asked for.</param>
    public void AcceptCorrection(string actor, string? note, DateTimeOffset now)
    {
        RequireOpenCorrection();
        if (!CanAcceptCorrection) throw new DomainException(Texts.T("Cannot {0} a Post that is {1}.", "return", State));
        var text = string.IsNullOrWhiteSpace(note) ? CorrectionNote : CorrectionText(note, "");
        Change(actor, "returned for correction", now, () =>
        {
            State = PostState.Returned;
            AssigneeId = null;
            AcceptedShiftId = null;
            ReviewerAwaySince = null;
            ClearSchedule();
            ClearCorrection();
        }, text);
    }

    /// <summary>The desk leaves the post as it is and says why; the owner may ask again.</summary>
    public void DeclineCorrection(string actor, string reason, DateTimeOffset now)
    {
        RequireOpenCorrection();
        var text = CorrectionText(reason, Texts.T("Say why the correction is declined."));
        Change(actor, "correction declined", now, () =>
        {
            CorrectionDeclinedAt = now;
            CorrectionAnswer = text;
            _feed.Add((FeedEventTypes.PostChanged, null, "correction declined"));
        }, text);
    }

    private void RequireOpenCorrection()
    {
        if (!HasOpenCorrection) throw new DomainException(Texts.T("No correction is asked for on this Post."));
    }

    private static string CorrectionText(string? text, string missing)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new DomainException(missing);
        var trimmed = text.Trim();
        return trimmed.Length <= MaxNote ? trimmed : throw new DomainException(Texts.T("A note is at most {0} characters.", MaxNote));
    }

    private void ClearCorrection()
    {
        CorrectionAskedAt = null;
        CorrectionNote = null;
        CorrectionDeclinedAt = null;
        CorrectionAnswer = null;
    }

    /// <summary>Handover: unfinished review work goes back to the queue for the next shift.</summary>
    public void Transfer(string actor, string? fromShift, DateTimeOffset now) => BackToQueue(actor, "transferred", fromShift, now, fromShift);

    private void BackToQueue(string actor, string action, string? fromShift, DateTimeOffset now, string? detail)
    {
        Expect("transfer", PostState.InReview);
        Change(actor, action, now, () =>
        {
            TransferredFromShift = string.IsNullOrWhiteSpace(fromShift) ? null : fromShift;
            State = PostState.Accepted;
            AssigneeId = null;
            AcceptedShiftId = null; // the next reviewer's shift is not known yet
            ReviewerAwaySince = null;
        }, detail);
    }

    /// <summary>
    /// Notes whether the assigned reviewer of a Post in review holds the review right now, and hands the review back to the
    /// queue once they have been without it for <paramref name="grace"/> (their shift ended and nobody moved the review).
    /// Noting it is not a change of the Post (no version, no history); the handover is.
    /// </summary>
    public ReviewerCheck CheckReviewer(string actor, bool holdsReviewRight, DateTimeOffset now, TimeSpan grace)
    {
        if (State != PostState.InReview) return ReviewerCheck.Unchanged;
        if (holdsReviewRight)
        {
            if (ReviewerAwaySince is null) return ReviewerCheck.Unchanged;
            ReviewerAwaySince = null;
            return ReviewerCheck.Noted;
        }
        var since = ReviewerAwaySince ?? now;
        if (now - since >= grace)
        {
            var detail = $"{AssigneeId} no longer holds the review right";
            BackToQueue(actor, "handed over", null, now, detail.Length > 500 ? detail[..500] : detail);
            return ReviewerCheck.HandedOver;
        }
        if (ReviewerAwaySince is not null) return ReviewerCheck.Unchanged;
        ReviewerAwaySince = now;
        return ReviewerCheck.Noted;
    }

    /// <summary>
    /// Follows the Post's NewsRoom project (<c>newsroom.project-*.v1</c>): <paramref name="ended"/> when it is final. Events
    /// arrive in any order, so a final project stays final. Not a change of the Post (no version, no history). False when
    /// nothing changes.
    /// </summary>
    public bool FollowWorkflowProject(Guid projectId, bool ended)
    {
        if (projectId == Guid.Empty) return false;
        if (WorkflowProjectId == projectId && (WorkflowProjectEnded || !ended)) return false;
        // The end of another project says nothing about the one the Post follows.
        if (ended && IsWorkflowManaged && WorkflowProjectId != projectId) return false;
        WorkflowProjectId = projectId;
        WorkflowProjectEnded = ended;
        return true;
    }

    /// <summary>
    /// Desk schedules the current version; any later edit cancels the schedule. A post with contents pins each required
    /// one to its accepted revision (<paramref name="pins"/>); the due publication assembles the document from them.
    /// </summary>
    public void Schedule(string actor, DateTimeOffset publishAt, DateTimeOffset now, IReadOnlyDictionary<Guid, int>? pins = null,
        string? urlPrefix = null, bool byRun = false, string? urlPattern = null)
    {
        Expect("schedule", byRun ? RunPublishableStates : PublishableStates);
        if (publishAt <= now) throw new DomainException(Texts.T("A scheduled publish time must be in the future."));
        var pinned = RequirePins(pins);
        var prefix = UrlPrefixOrNull(urlPrefix); // refused now rather than when it falls due
        var pattern = UrlPatternOrNull(prefix, urlPattern);
        Change(actor, "scheduled", now, () =>
        {
            Pin(pinned);
            State = PostState.Scheduled;
            ScheduledFor = publishAt;
            ScheduledBy = actor;
            ScheduledVersion = Version + 1;
            ScheduledUrlPrefix = prefix;
            ScheduledUrlPattern = pattern;
            ScheduledByRun = byRun;
        }, publishAt.ToString("O"));
    }

    /// <summary>
    /// Takes a scheduled Post off the schedule (its project was killed, say): it is Approved again, at a new version, and is
    /// not published until Desk publishes or schedules it again. A version published earlier stays live.
    /// </summary>
    public void Unschedule(string actor, DateTimeOffset now)
    {
        Expect("unschedule", PostState.Scheduled);
        Change(actor, "unscheduled", now, () =>
        {
            ClearSchedule();
            State = PostState.Approved;
            ApprovedVersion = Version + 1; // the version this change produces
        });
    }

    /// <summary>
    /// Desk publishes now. A post with contents needs the <paramref name="plan"/>: every required content pinned to an accepted
    /// revision, and the document assembled from the pinned revisions.
    /// </summary>
    /// <param name="urlPrefix">The kind's URL prefix now (the application layer refuses to publish a kind without one).</param>
    /// <param name="urlPattern">The kind's URL pattern now (<see cref="UrlPatterns"/>); null: <see cref="UrlPatterns.Default"/>.</param>
    public void Publish(string actor, DateTimeOffset now, PublishPlan? plan = null, string? urlPrefix = null, bool byRun = false,
        string? urlPattern = null)
    {
        Expect("publish", byRun ? RunPublishableStates : PublishableStates);
        var pinned = RequirePins(plan?.Pins);
        var document = PublishedDocument(plan?.Document, now);
        var prefix = UrlPrefixOrNull(urlPrefix);
        var pattern = UrlPatternOrNull(prefix, urlPattern);
        Change(actor, "published", now, () => { Pin(pinned); MarkPublished(actor, now, document, prefix, pattern)(); });
    }

    /// <summary>The history action of a publish (or schedule) that went ahead although publish checks stopped it.</summary>
    public const string ChecksOverriddenAction = "publish checks overridden";

    /// <summary>
    /// Records, in the history only, that <paramref name="actor"/> publishes or schedules this version although publish
    /// checks stopped it (<paramref name="detail"/>: the reason and the findings overridden). It changes nothing else, not
    /// even the version: the publish or schedule that follows in the same save is the change.
    /// </summary>
    public void NoteChecksOverridden(string actor, DateTimeOffset now, string detail)
    {
        if (string.IsNullOrWhiteSpace(detail)) throw new DomainException(Texts.T("An override of the publish checks needs a reason."));
        Record(Require(actor, "an actor"), ChecksOverriddenAction, now, detail.Length > MaxHistoryDetail ? detail[..MaxHistoryDetail] : detail);
    }

    /// <summary>The history actions of <see cref="SetUnpublishAt"/>.</summary>
    public const string UnpublishAtSetAction = "unpublish time set", UnpublishAtClearedAction = "unpublish time cleared";

    /// <summary>
    /// Sets (or, with null, clears) the time the clock takes the live version down: an offer that ends. Only for a post that
    /// is online, or scheduled (then it must come after the publish time). It is a note on the post, not a change of it: the
    /// version stays, so a schedule stays valid. The history says who set it.
    /// </summary>
    public void SetUnpublishAt(string actor, DateTimeOffset? at, DateTimeOffset now)
    {
        Require(actor, "an actor");
        if (PublishedAt is null && State != PostState.Scheduled)
            throw new DomainException(Texts.T("Only a post that is online or scheduled can be taken down at a set time."));
        if (at is { } when_)
        {
            if (when_ <= now) throw new DomainException(Texts.T("The time to take it down must be in the future."));
            if (PublishedAt is null && ScheduledFor is { } publishAt && when_ <= publishAt)
                throw new DomainException(Texts.T("The time to take it down must come after the time it is published."));
        }
        UnpublishAt = at?.ToUniversalTime();
        Record(actor, at is null ? UnpublishAtClearedAction : UnpublishAtSetAction, now,
            at?.ToUniversalTime().ToString("u", System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>The history actions of the preview link.</summary>
    public const string PreviewLinkCreatedAction = "preview link created", PreviewLinkRevokedAction = "preview link revoked";

    /// <summary>The longest a preview link may live.</summary>
    public static readonly TimeSpan MaxPreviewLife = TimeSpan.FromDays(14);

    /// <summary>
    /// Gives the post a preview link that anyone holding it may open until <paramref name="expiresAt"/> (at most 14 days away),
    /// replacing the one it had. Only the hash of its secret is kept. A note on the post: its version does not change.
    /// </summary>
    public void CreatePreviewLink(string actor, string tokenHash, DateTimeOffset expiresAt, DateTimeOffset now)
    {
        Require(actor, "an actor");
        Require(tokenHash, "a link secret");
        if (expiresAt <= now) throw new DomainException(Texts.T("The preview link must end in the future."));
        if (expiresAt - now > MaxPreviewLife) throw new DomainException(Texts.T("A preview link can last 14 days at most."));
        PreviewTokenHash = tokenHash;
        PreviewExpiresAt = expiresAt.ToUniversalTime();
        Record(actor, PreviewLinkCreatedAction, now, PreviewExpiresAt.Value.ToString("u", System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>Ends the preview link now. Nothing happens when there is none.</summary>
    public void RevokePreviewLink(string actor, DateTimeOffset now)
    {
        Require(actor, "an actor");
        if (PreviewTokenHash is null) return;
        PreviewTokenHash = null;
        PreviewExpiresAt = null;
        Record(actor, PreviewLinkRevokedAction, now, null);
    }

    /// <summary>Whether a preview link works now.</summary>
    public bool HasPreviewLink(DateTimeOffset now) => PreviewTokenHash is not null && PreviewExpiresAt is { } end && end > now;

    /// <summary>Whether the clock should take the live version down now.</summary>
    public bool IsUnpublishDue(DateTimeOffset now) => PublishedAt is not null && UnpublishAt is { } at && at <= now;

    /// <summary>The history action of a due scheduled post the clock held back because publish checks now block it.</summary>
    public const string HeldByChecksAction = "publication held by checks";

    /// <summary>
    /// Records, in the history only, that the clock did not publish this due post because publish checks block its version
    /// now (<paramref name="detail"/>: what they found). It stays scheduled and is asked again on the next run; the note is
    /// written once for the same finding, so a held post does not fill its history. False when it was already noted.
    /// </summary>
    public bool NoteHeldByChecks(string actor, DateTimeOffset now, string detail)
    {
        var text = detail.Length > MaxHistoryDetail ? detail[..MaxHistoryDetail] : detail;
        var last = _history.LastOrDefault(e => e.Action == HeldByChecksAction);
        if (last is not null && last.Detail == text && _history.Last() == last) return false;
        Record(Require(actor, "an actor"), HeldByChecksAction, now, text);
        return true;
    }

    /// <summary>The longest <see cref="PostEvent.Detail"/> the store keeps.</summary>
    public const int MaxHistoryDetail = 500;

    /// <summary>
    /// Publishes a scheduled Post whose time has come, if it is still the version Desk scheduled (its right was
    /// checked when it was scheduled). False when nothing is due.
    /// </summary>
    public bool PublishIfDue(string actor, DateTimeOffset now, PostDocument? pinnedDocument = null, string? urlPrefix = null,
        string? urlPattern = null)
    {
        if (!IsDue(now)) return false;
        var document = PublishedDocument(pinnedDocument, now);
        var prefix = UrlPrefixOrNull(urlPrefix);
        var pattern = UrlPatternOrNull(prefix, urlPattern);
        Change(actor, "published (scheduled)", now, MarkPublished(ScheduledBy ?? actor, now, document, prefix, pattern),
            $"scheduled by {ScheduledBy}");
        return true;
    }

    /// <summary>Scheduled, due, unchanged since it was scheduled, and not a schedule a killed run left behind.</summary>
    public bool IsDue(DateTimeOffset now) =>
        State == PostState.Scheduled && ScheduledFor is { } due && due <= now && ScheduledVersion == Version && !IsScheduleHeld;

    /// <summary>
    /// The canonical path of the live version, by the URL pattern and prefix kept when it was published
    /// (<c>/{prefix}/{slug}</c>, or <c>/news/2026/12/02/{publicId}</c>); null until it is published under a prefix. Of the
    /// live addresses, the one in the first of <paramref name="cultures"/> it has, else in its first culture (ordinal order).
    /// </summary>
    public string? CanonicalPath(IEnumerable<string>? cultures = null)
    {
        if (PublishedAt is null || string.IsNullOrWhiteSpace(PublishedUrlPrefix)) return null;
        // The live addresses, not the working slugs: an edit that waits for the desk changes no public address.
        var live = _addresses.Where(a => a.IsLive).OrderBy(a => a.Culture, StringComparer.Ordinal).ToList();
        if (live.Count == 0) // published before addresses were kept
            return UrlPatterns.RenderPath(PublishedUrlPattern ?? UrlPatterns.Default, PublishedUrlPrefix,
                UrlPatterns.DateOf(FirstPublishedAt ?? PublishedAt.Value), PathSlug(cultures), StablePublicId);
        foreach (var culture in cultures ?? [])
            if (live.FirstOrDefault(a => string.Equals(a.Culture, culture, StringComparison.OrdinalIgnoreCase)) is { } match) return match.Path;
        return live[0].Path;
    }

    /// <summary>
    /// The addresses of the version going live, by the kind's pattern: one per slug (the public id without slugs) for a
    /// pattern that ends with <c>{slug}</c>; one with the public id, for every language, for one that ends with
    /// <c>{publicId}</c>. A dated pattern takes the first publish date. The ones it no longer has are retired (they redirect).
    /// </summary>
    private void TakeAddresses(string? urlPrefix, string? urlPattern, DateTimeOffset now)
    {
        var wanted = urlPrefix is null ? [] : AddressesFor(urlPrefix, urlPattern ?? UrlPatterns.Default, FirstPublishedAt ?? now);
        foreach (var address in _addresses.Where(a => !wanted.Any(w => a.Is(w.Culture, w.Prefix, w.Slug))).ToList()) address.Retire(now);
        foreach (var (culture, prefix, slug) in wanted)
        {
            if (_addresses.FirstOrDefault(a => a.Is(culture, prefix, slug)) is { } known) known.Revive(now);
            else _addresses.Add(new PostAddress(culture, prefix, slug, now));
        }
    }

    /// <summary>The addresses (culture, prefix, last segment) a publication under this prefix and pattern gives the Post.</summary>
    private List<(string Culture, string Prefix, string Slug)> AddressesFor(string urlPrefix, string urlPattern, DateTimeOffset firstPublished)
    {
        var prefix = UrlPatterns.RenderPrefix(urlPattern, urlPrefix, UrlPatterns.DateOf(firstPublished));
        if (!UrlPrefixes.IsValid(prefix))
            throw new DomainException(
                Texts.T("The address prefix '{0}' (URL pattern '{1}') is not valid or is longer than {2} characters.", prefix, urlPattern, UrlPrefixes.MaxLength));
        return UrlPatterns.UsesSlug(urlPattern) && _slugs.Count > 0
            ? [.. _slugs.OrderBy(s => s.Culture, StringComparer.Ordinal).Select(s => (s.Culture, prefix, s.Slug))]
            : [(PostAddress.NoCulture, prefix, StablePublicId)];
    }

    /// <summary>
    /// The paths the working version would have if it were published now under this prefix and pattern (culture → path;
    /// <see cref="PostAddress.NoCulture"/> for the one address of every language): what a page shows before publishing.
    /// A dated pattern takes the first publish date, or <paramref name="now"/> for a post never published. Empty without
    /// a prefix, or when the pattern cannot make an address.
    /// </summary>
    public IReadOnlyDictionary<string, string> PlannedPaths(string? urlPrefix, string? urlPattern, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(urlPrefix) || !UrlPrefixes.IsValid(urlPrefix.Trim())) return new Dictionary<string, string>();
        var pattern = UrlPatterns.IsValid(urlPattern) ? UrlPatterns.Normalize(urlPattern) : UrlPatterns.Default;
        try
        {
            return AddressesFor(urlPrefix.Trim(), pattern, FirstPublishedAt ?? now)
                .ToDictionary(a => a.Culture, a => $"/{a.Prefix}/{a.Slug}", StringComparer.Ordinal);
        }
        catch (DomainException)
        {
            return new Dictionary<string, string>();
        }
    }

    /// <summary>
    /// For a post published before addresses were kept: records the ones its live version has (its slugs now, which the
    /// public read has served as its canonical path). Not a change of the post. False when there is nothing to record.
    /// </summary>
    public bool RecordLiveAddresses()
    {
        if (PublishedAt is not { } publishedAt || string.IsNullOrWhiteSpace(PublishedUrlPrefix) || _addresses.Count > 0) return false;
        TakeAddresses(PublishedUrlPrefix, PublishedUrlPattern, publishedAt);
        return true;
    }

    /// <summary>A post that never went out and is not in review may be deleted: a draft, or one sent back for changes.</summary>
    public bool CanBeDeleted => State is PostState.Draft or PostState.Returned && !WasPublished && !IsWorkflowManaged;

    /// <summary>
    /// Records the removal in the change feed; the caller has checked the rights, then removes the post (its history, links,
    /// slugs and revisions go with it). Contents made for it stay: archive them in the contents list.
    /// </summary>
    public void Delete(string actor, DateTimeOffset now)
    {
        if (!CanBeDeleted) throw new DomainException(Texts.T("Only a draft that was never published can be deleted."));
        Raise(new FeedEvent(FeedEventTypes.PostStateChanged, Id, null, Version, null, null, "Deleted", actor, now, "deleted", UnitPath));
    }

    /// <summary>Whether there is a live version to take down.</summary>
    public bool CanBeUnpublished => PublishedAt is not null;

    /// <summary>The most characters of an unpublishing's note.</summary>
    public const int MaxNote = 500;

    /// <summary>
    /// Takes the live version down: readers get nothing, and every address it had answers "gone" until it is published
    /// again. Nothing of the working version is lost. A post that was published, approved or scheduled waits for the desk
    /// (<see cref="PostState.AwaitingDeskReapproval"/>) with its schedule cancelled, so that only a new decision of the desk
    /// puts it back: workflows publish approved posts, never ones waiting for the desk.
    /// </summary>
    /// <param name="reason"><see cref="PostRemovalReasons.Unpublished"/> or <see cref="PostRemovalReasons.Takedown"/>.</param>
    /// <param name="note">Why, for the post's history only; it is in no event.</param>
    public void Unpublish(string actor, string reason, string? note, DateTimeOffset now)
    {
        if (!CanBeUnpublished) throw new DomainException(Texts.T("This Post has no published version."));
        if (reason is not (PostRemovalReasons.Unpublished or PostRemovalReasons.Takedown))
            throw new DomainException(Texts.T("A Post is unpublished as '{0}' or '{1}'.", PostRemovalReasons.Unpublished, PostRemovalReasons.Takedown));
        var text = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (text is { Length: > MaxNote }) throw new DomainException(Texts.T("A note is at most {0} characters.", MaxNote));
        var action = reason == PostRemovalReasons.Takedown ? "taken down" : "unpublished";
        // What was live, read before it is cleared.
        var gone = new PostLiveChanged(this, PostLiveChange.Removed, 0, actor, now, reason, CanonicalPath(), PublishedPins,
            PublishedTranslations.Select(t => t.Language).ToList());
        Change(actor, action, now, () =>
        {
            if (State is PostState.Published or PostState.Approved or PostState.Scheduled)
            {
                ClearSchedule();
                State = PostState.AwaitingDeskReapproval;
                ApprovedVersion = null;
            }
            else _feed.Add((FeedEventTypes.PostChanged, null, action));
            ClearCorrection(); // nothing is live to correct
            foreach (var address in _addresses) address.Retire(now);
            PublishedAt = null;
            PublishedBy = null;
            UnpublishAt = null;
            PublishedUpdatedAt = null;
            PublishedTitle = null;
            PublishedBody = null;
            PublishedDocumentJson = null;
            PublishedTranslationsJson = null;
            PublishedPinsJson = null;
            PublishedUrlPrefix = null;
            PublishedUrlPattern = null; // FirstPublishedAt stays: a dated address is for good
            _live = gone;
        }, text);
    }

    public const string AssetWithdrawnAction = "asset withdrawn";
    public const string AssetPutBackAction = "asset put back";

    /// <summary>
    /// MD3: a system correction of the live version (a withdrawn file replaced, or put back): a new published revision
    /// outside the desk pipeline. The working document, the state, a schedule and an approval stay as they are.
    /// </summary>
    /// <param name="change"><see cref="PostLiveChange.AssetWithdrawn"/>, or <see cref="PostLiveChange.Republished"/> to put back.</param>
    /// <param name="detail">Why, for the history and the revision list.</param>
    public void CorrectLive(string actor, PostDocument live, IReadOnlyList<PostTranslation> translations, PostLiveChange change,
        DateTimeOffset now, string detail)
    {
        if (PublishedAt is not { } publishedAt || PublishedDocumentJson is not { } before)
            throw new DomainException(Texts.T("This Post has no published version."));
        var action = change == PostLiveChange.AssetWithdrawn ? AssetWithdrawnAction : AssetPutBackAction;
        var json = JsonSerializer.Serialize(live, PostJson.Options);
        // A publication from before revisions existed: keep what was live, so the correction has something to compare with.
        if (PublishedRevision is null)
        {
            _revisions.Add(new PostRevision(++Revision, PostRevision.Published, PublishedBy ?? "system", "baseline", State, publishedAt,
                PublishedTitle ?? Title, ReadDocument(before), ContentsSnapshot(), PublishedPinsJson ?? "[]"));
            PublishedRevision = Revision;
        }
        var scheduled = ScheduledVersion == Version;
        var approved = ApprovedVersion == Version;
        Change(actor, action, now, () =>
        {
            PublishedDocumentJson = json;
            if (PublishedTranslationsJson is not null) PublishedTranslationsJson = JsonSerializer.Serialize(translations, PostJson.Options);
            _publication = PublishedPinsJson ?? "[]";
            LiveChanged(change, actor, now);
            _feed.Add((FeedEventTypes.PostChanged, null, action));
        }, detail.Length > MaxHistoryDetail ? detail[..MaxHistoryDetail] : detail);
        if (scheduled) ScheduledVersion = Version;
        if (approved) ApprovedVersion = Version;
    }

    /// <summary>The last segment of the post's URL: its slug in the first matching culture, else its first slug, else its public id.</summary>
    public string PathSlug(IEnumerable<string>? cultures = null)
    {
        foreach (var culture in cultures ?? [])
            if (_slugs.FirstOrDefault(s => string.Equals(s.Culture, culture, StringComparison.OrdinalIgnoreCase)) is { } match) return match.Slug;
        return _slugs.OrderBy(s => s.Culture, StringComparer.Ordinal).FirstOrDefault()?.Slug ?? StablePublicId;
    }

    private static string? UrlPrefixOrNull(string? urlPrefix)
    {
        if (string.IsNullOrWhiteSpace(urlPrefix)) return null;
        var prefix = urlPrefix.Trim();
        return UrlPrefixes.IsValid(prefix) ? prefix : throw new DomainException(Texts.T("'{0}' is not a URL prefix such as news or ar/news.", urlPrefix));
    }

    /// <summary>
    /// Takes the tenant's default language (null: it has none) while the Post was never live; called before it is published
    /// or scheduled. Not a change of the post: no new version. Nothing happens to a Post that <see cref="WasPublished"/>.
    /// </summary>
    public void FollowDefaultLanguage(string? language)
    {
        if (!WasPublished) Language = PostTranslationRules.IsLanguage(language) ? language : null;
    }

    /// <summary>
    /// For a post published before the first publish date was kept: the earliest publication in its history, else its
    /// current one. Not a change of the post. False when there is nothing to record.
    /// </summary>
    public bool RecordFirstPublished()
    {
        if (FirstPublishedAt is not null) return false;
        FirstPublishedAt = EarliestPublication();
        return FirstPublishedAt is not null;
    }

    private static bool IsPublication(PostEvent e) => e.Action is "published" or "published (scheduled)";

    /// <summary>The earliest publication the history or the live version knows of; null when it was never published.</summary>
    private DateTimeOffset? EarliestPublication()
    {
        var first = _history.Where(IsPublication).Select(e => (DateTimeOffset?)e.At).Min();
        return first is { } f && (PublishedAt is not { } at || f < at) ? f : PublishedAt ?? first;
    }

    private static string? UrlPatternOrNull(string? prefix, string? urlPattern) =>
        prefix is null ? null : UrlPatterns.Require(string.IsNullOrWhiteSpace(urlPattern) ? UrlPatterns.Default : urlPattern);

    private Action MarkPublished(string publisher, DateTimeOffset now, string document, string? urlPrefix, string? urlPattern) => () =>
    {
        LiveChanged(PublishedAt is null ? PostLiveChange.Published : PostLiveChange.Republished, publisher, now);
        FirstPublishedAt ??= EarliestPublication() ?? now;
        TakeAddresses(urlPrefix, urlPattern, now);
        PublishedPinsJson = JsonSerializer.Serialize(
            Contents.Where(c => c.PinnedRevision is not null).Select(c => new PublishedPin(c.ContentId, c.PinnedRevision!.Value)).ToList(),
            PostJson.Options);
        _publication = PublishedPinsJson;
        PublishedUrlPrefix = urlPrefix;
        PublishedUrlPattern = urlPattern;
        State = PostState.Published;
        ClearCorrection(); // what was asked for is answered by the new version
        PublishedAt = now;
        PublishedBy = publisher;
        PublishedTitle = Title;
        PublishedBody = Body;
        PublishedDocumentJson = document;
        PublishedTranslationsJson = TranslationsJson;
    };

    /// <summary>
    /// The document a publication goes live with: assembled from the pinned revisions, or the working one without contents;
    /// its publish date is the first publication's while nobody chose another (<see cref="PostDocument.WithPublishDate"/>).
    /// </summary>
    private string PublishedDocument(PostDocument? assembled, DateTimeOffset now)
    {
        var first = FirstPublishedAt ?? EarliestPublication() ?? now;
        if (assembled is null)
        {
            if (_contents.Count > 0) throw new DomainException(Texts.T("A Post with contents is published from its accepted contents."));
            var working = Working;
            var dated = working.WithPublishDate(CreatedAt, first);
            return ReferenceEquals(dated, working) ? DocumentJson : JsonSerializer.Serialize(dated, PostJson.Options);
        }
        assembled = assembled.WithPublishDate(CreatedAt, first);
        PostDocumentRules.Validate(assembled);
        return JsonSerializer.Serialize(assembled, PostJson.Options);
    }

    /// <summary>Checks that every required content has an accepted revision to pin; optional ones without one are left out.</summary>
    private IReadOnlyDictionary<Guid, int> RequirePins(IReadOnlyDictionary<Guid, int>? pins)
    {
        pins ??= new Dictionary<Guid, int>();
        var missing = _contents.Count(c => c.Required && !c.InTray && !pins.ContainsKey(c.ContentId));
        if (missing > 0)
            throw new DomainException(missing == 1
                ? Texts.T("A required content of this Post is not accepted yet.")
                : Texts.T("{0} required contents of this Post are not accepted yet.", missing));
        return pins;
    }

    private void Pin(IReadOnlyDictionary<Guid, int> pins)
    {
        foreach (var content in _contents) content.PinnedRevision = pins.TryGetValue(content.ContentId, out var revision) ? revision : null;
    }

    private void ClearSchedule()
    {
        if (PublishedAt is null) UnpublishAt = null; // the unpublish time of a post that was only scheduled goes with the schedule
        ScheduledFor = null;
        ScheduledBy = null;
        ScheduledVersion = null;
        ScheduledUrlPrefix = null;
        ScheduledUrlPattern = null;
        ScheduledByRun = false;
    }

    private void SetContents(IReadOnlyList<ContentRef> contents)
    {
        if (contents.Select(c => c.ContentId).Distinct().Count() != contents.Count) throw new DomainException(Texts.T("A Post uses a content once."));
        if (contents.Count > MaxContents) throw new DomainException(Texts.T("A Post uses at most {0} contents.", MaxContents));
        // The tree's shape (which contents are containers is checked where the contents are loaded).
        BodyTree.Validate(contents, _ => true);
        foreach (var gone in _contents.Where(c => contents.All(n => n.ContentId != c.ContentId)).ToList())
        {
            _contents.Remove(gone);
            _feed.Add((FeedEventTypes.ContentDetached, gone.ContentId, null));
        }
        for (var i = 0; i < contents.Count; i++)
        {
            var wanted = contents[i];
            var existing = _contents.FirstOrDefault(c => c.ContentId == wanted.ContentId);
            if (existing is null)
            {
                _contents.Add(new PostContent(wanted.ContentId, i, wanted.Required && !wanted.InTray)
                    { ParentId = wanted.Parent, InTray = wanted.InTray });
                _feed.Add((FeedEventTypes.ContentAttached, wanted.ContentId, null));
            }
            else
            {
                existing.Order = i;
                existing.Required = wanted.Required && !wanted.InTray;
                existing.ParentId = wanted.Parent;
                existing.InTray = wanted.InTray;
            }
        }
    }

    private void SetSlugs(IReadOnlyDictionary<string, string> slugs)
    {
        if (slugs.Count > PostSlug.MaxCultures) throw new DomainException(Texts.T("A Post has slugs in at most {0} cultures.", PostSlug.MaxCultures));
        foreach (var (culture, slug) in slugs)
        {
            if (!PostTranslationRules.IsLanguage(culture)) throw new DomainException(Texts.T("'{0}' is not a culture such as ar, en or en-GB.", culture));
            if (!PostSlug.IsSlug(slug))
                throw new DomainException(Texts.T("'{0}' is not a slug: lowercase letters, digits and single '-' (at most {1}).", slug, PostSlug.MaxLength));
        }
        _slugs.RemoveAll(s => !slugs.Keys.Any(k => string.Equals(k.Trim(), s.Culture, StringComparison.OrdinalIgnoreCase)));
        foreach (var (culture, slug) in slugs)
        {
            if (_slugs.FirstOrDefault(s => string.Equals(s.Culture, culture.Trim(), StringComparison.OrdinalIgnoreCase)) is { } existing) existing.Slug = slug;
            else _slugs.Add(new PostSlug(culture.Trim(), slug));
        }
    }

    private void SetText(string title, string body)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 300) throw new DomainException(Texts.T("A Post needs a title (at most 300 characters)."));
        Title = title.Trim();
        Body = body ?? "";
    }

    private void SetDocument(PostDocument? document)
    {
        if (document is null) return;
        PostDocumentRules.Validate(document);
        SchemaId = document.SchemaId.Trim();
        SchemaVersion = document.SchemaVersion;
        DocumentJson = JsonSerializer.Serialize(document, PostJson.Options);
        PruneTranslations(document);
    }

    /// <summary>Translations follow the text: values of removed nodes or keys go (stale ones stay, flagged by their hash).</summary>
    private void PruneTranslations(PostDocument document)
    {
        var translations = Translations;
        if (translations.Count > 0)
            TranslationsJson = JsonSerializer.Serialize(
                translations.Select(t => PostTranslationRules.Prune(document, t, Body)).OfType<PostTranslation>().ToList(), PostJson.Options);
    }

    private void Expect(string action, params PostState[] states)
    {
        if (!states.Contains(State)) throw new DomainException(Texts.T("Cannot {0} a Post that is {1}.", action, State));
    }

    private void Change(string actor, string action, DateTimeOffset now, Action apply, string? detail = null)
    {
        var before = State;
        var reviewerBefore = State == PostState.InReview ? AssigneeId : null;
        var correctionBefore = HasOpenCorrection;
        // A post kept before revisions existed gets its state before this first change as its first revision.
        (string Title, string DocumentJson, string? Contents, PostState State, DateTimeOffset At) baseline =
            Revision == 0 && RevisionKey is null && Id != 0 ? (Title, DocumentJson, ContentsSnapshot(), State, UpdatedAt) : default;
        _feed.Clear();
        _live = null;
        _publication = null;
        apply();
        Version++;
        if (baseline.DocumentJson is not null && PostRevision.KeyOf(Title, ReadDocument()) != PostRevision.KeyOf(baseline.Title, ReadDocument(baseline.DocumentJson)))
            _revisions.Add(new PostRevision(++Revision, PostRevision.Working, OwnerId, "baseline", baseline.State, baseline.At, baseline.Title,
                ReadDocument(baseline.DocumentJson), baseline.Contents, null));
        UpdatedAt = now;
        Record(actor, action, now, detail);
        TakeRevision(actor, _revisionAction ?? action, now, _publication);
        _publication = null;
        _revisionAction = null;
        if (State != before) _feed.Add((FeedEventTypes.PostStateChanged, null, action));
        foreach (var (type, contentId, text) in Id == 0 ? [] : _feed)
            Raise(new FeedEvent(type, Id, contentId, Version, null, null, State.ToString(), actor, now, text, UnitPath));
        _feed.Clear();
        if (Id != 0 && _live is { } live) Raise(live with { Version = Version });
        _live = null;
        if (Id != 0) RaiseReview(before, reviewerBefore);
        if (Id != 0 && HasOpenCorrection != correctionBefore)
            Raise(new PostCorrectionChanged(HasOpenCorrection ? PostCorrectionStatus.Asked
                : CorrectionDeclinedAt is not null || State == PostState.Returned ? PostCorrectionStatus.Answered : PostCorrectionStatus.Closed,
                Id, Title, OwnerId, Scopes, UnitId, UnitPath));
    }

    /// <summary>
    /// The review as a work item to other modules: assigned when a reviewer gets it (or another one does), and closed, still
    /// under the reviewer who had it, when the post leaves review.
    /// </summary>
    private void RaiseReview(PostState before, string? reviewerBefore)
    {
        var reviewer = State == PostState.InReview ? AssigneeId : null;
        if (reviewer is not null && reviewer != reviewerBefore)
            Raise(new PostReviewChanged(true, Id, Title, State, before, reviewer, reviewerBefore, UnitId, UnitPath));
        else if (reviewer is null && reviewerBefore is not null)
            Raise(new PostReviewChanged(false, Id, Title, State, before, reviewerBefore, reviewerBefore, UnitId, UnitPath));
    }

    private void Record(string actor, string action, DateTimeOffset now, string? detail) =>
        _history.Add(new PostEvent(now, actor, action, State, detail));

    /// <summary>
    /// A working revision when the title, the root or the contents' shape changed since the last one; and, for a
    /// publication (<paramref name="pins"/>), a published revision of what readers now get.
    /// </summary>
    private void TakeRevision(string actor, string action, DateTimeOffset now, string? pins)
    {
        var document = ReadDocument();
        var key = PostRevision.KeyOf(Title, document);
        if (key != RevisionKey)
        {
            RevisionKey = key;
            _revisions.Add(new PostRevision(++Revision, PostRevision.Working, actor, action, State, now, Title, document, ContentsSnapshot(), null));
        }
        if (pins is not null && PublishedDocumentJson is { } published)
        {
            _revisions.Add(new PostRevision(++Revision, PostRevision.Published, actor, action, State, now, PublishedTitle ?? Title,
                ReadDocument(published), ContentsSnapshot(), pins));
            PublishedRevision = Revision;
        }
    }

    /// <summary>The content references as JSON, or null when they are not loaded (a document with contents, none here).</summary>
    private string? ContentsSnapshot() =>
        _contents.Count == 0 && (ReadDocument().Children?.Count ?? 0) > 0
            ? null
            : JsonSerializer.Serialize(Contents.Select(c => c.ToRef()).ToList(), PostJson.Options);

    private static string Require(string value, string what) =>
        !string.IsNullOrWhiteSpace(value) ? value : throw new DomainException(Texts.T("A Post needs {0}.", what));
}
