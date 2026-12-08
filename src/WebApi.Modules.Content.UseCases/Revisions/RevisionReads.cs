using soft.square.net.WebApi.Modules.Content.Core;
using System.Globalization;
using Microsoft.Extensions.Logging;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.Core.Revisions;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Revisions;

/// <summary>One revision of a content in its list: who wrote it, when, the stage it was in, and where it is accepted or live.</summary>
/// <param name="Stage">The content's stage right after the revision was written (from its history).</param>
/// <param name="Accepted">It is the revision the Desk accepted last (what posts publish).</param>
/// <param name="Current">It is the content's current revision.</param>
/// <param name="LiveIn">The posts whose live version shows this revision.</param>
/// <param name="PinnedIn">The posts pinned to this revision now (scheduled or published with it).</param>
public sealed record ContentRevisionEntry(int Revision, string FieldKey, int FieldVersion, string By, DateTimeOffset At, string Stage,
    bool Accepted, bool Current, IReadOnlyList<int> LiveIn, IReadOnlyList<int> PinnedIn);

/// <summary>A content's revisions, newest first, with what the caller may do (<see cref="CanRestore"/>: edit it now).</summary>
public sealed record ContentRevisionList(Guid ContentId, int Revision, int? AcceptedRevision, int Version, bool CanRestore,
    IReadOnlyList<ContentRevisionEntry> Revisions);

/// <summary>
/// One revision of a post: <c>working</c> (taken when its title, root values or the arrangement of its contents changed)
/// or <c>published</c> (what readers got from a publication). <see cref="Live"/>: the publication readers get now.
/// </summary>
public sealed record PostRevisionEntry(int Revision, string Kind, string Action, string By, DateTimeOffset At, string State, string Title,
    string SchemaId, int SchemaVersion, bool Live, bool Latest);

/// <summary>
/// A post's revisions, newest first. A post kept before revisions existed has none until it changes; <c>working</c> (the
/// post as it is now, its contents at their current revisions) and, when <see cref="HasLive"/>, <c>published</c> can
/// always be compared. <see cref="CanRestore"/>: the caller may edit the post now (restoring a content's value also needs
/// the content's own edit right).
/// </summary>
public sealed record PostRevisionList(int PostId, int Version, int Revision, int? PublishedRevision, bool HasLive, bool CanRestore,
    IReadOnlyList<PostRevisionEntry> Revisions);

/// <summary>
/// The field titles, labels and kinds a diff is written with: DynamicFields' published field versions (the renderer's
/// catalog source, cached per tenant). When DynamicFields cannot answer, the diff goes on with keys for labels.
/// </summary>
public sealed class RevisionFields(IRenderCatalogSource catalog, ILogger<RevisionFields> log)
{
    public async Task<(Func<string, int, DiffField?> Lookup, bool Known)> ForAsync(IEnumerable<PostNode> trees, CancellationToken ct)
    {
        var wanted = trees.SelectMany(Walk).Select(n => (n.SchemaId, n.SchemaVersion)).Distinct().ToList();
        var found = new Dictionary<(string, int), DiffField>();
        var known = true;
        foreach (var (key, version) in wanted)
        {
            try
            {
                if (await catalog.FieldAsync(key, version, ct) is { } field)
                    found[(key, version)] = new DiffField(field.Title, field.Properties
                        .GroupBy(p => p.Key, StringComparer.Ordinal)
                        .ToDictionary(g => g.Key, g => new DiffValueInfo(g.First().Label, g.First().Kind.ToString(), g.First().Multiple), StringComparer.Ordinal));
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                known = false;
                log.LogWarning(e, "DynamicFields did not answer field {Field} version {Version}; the diff uses the value keys", key, version);
                break; // one failure is enough: the rest would fail the same way
            }
        }
        return ((k, v) => found.GetValueOrDefault((k, v)), known);
    }

    private static IEnumerable<PostNode> Walk(PostNode node) => (node.Children ?? []).SelectMany(Walk).Prepend(node);
}

/// <summary>
/// Which side of a diff the caller named: a revision number, or <c>working</c> (now), <c>published</c> (a post's live
/// version) or <c>accepted</c> (a content's accepted revision).
/// </summary>
public static class RevisionNames
{
    public const string Working = "working", Published = "published", Accepted = "accepted";

    public static Result<(int? Number, string Label)> Parse(string? side, string fallback)
    {
        var value = string.IsNullOrWhiteSpace(side) ? fallback : side.Trim().ToLowerInvariant();
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0) return (number, "revision");
        return value switch
        {
            Working or "current" => ((int?)null, Working),
            Published or "live" => ((int?)null, Published),
            Accepted => ((int?)null, Accepted),
            _ => Result<(int?, string)>.Invalid(new ValidationError("revision",
                Texts.T("'{0}' is no revision: a revision number, '{1}', '{2}' or '{3}'.", side, Working, Published, Accepted)))
        };
    }
}

/// <summary>A content's revisions (who, when, stage, accepted and live markers), newest first.</summary>
public sealed record ListContentRevisionsQuery(Guid Id) : IQuery<Result<ContentRevisionList>>;

public sealed class ListContentRevisionsHandler(IReadRepository<ContentItem> reader, IContentStore store, ContentAccess access, ContentPipelines pipelines)
    : IQueryHandler<ListContentRevisionsQuery, Result<ContentRevisionList>>
{
    public async ValueTask<Result<ContentRevisionList>> Handle(ListContentRevisionsQuery query, CancellationToken ct)
    {
        var content = await reader.FirstOrDefaultAsync(new ContentDetailSpec(query.Id), ct);
        if (content is null || !await access.SeesAsync(content, ct)) return Result<ContentRevisionList>.NotFound(Texts.T("Content {0} was not found.", query.Id));
        var posts = await store.PostsUsingAsync(content.Id, ct);
        var history = content.History.OrderBy(h => h.At).ThenBy(h => h.Id).ToList();
        var entries = content.Revisions.OrderByDescending(r => r.Revision).Select(r => new ContentRevisionEntry(
            r.Revision, r.FieldKey, r.FieldVersion, r.By, r.At,
            history.LastOrDefault(h => h.At <= r.At)?.Stage ?? content.Stage,
            content.AcceptedRevision == r.Revision, content.Revision == r.Revision,
            [.. posts.Where(p => p.PublishedPins.Any(pin => pin.ContentId == content.Id && pin.Revision == r.Revision)).Select(p => p.Id).Order()],
            [.. posts.Where(p => p.ContentLinks.Any(l => l.ContentId == content.Id && l.PinnedRevision == r.Revision)).Select(p => p.Id).Order()]))
            .ToList();
        var stage = ContentPipelines.StageOf(await pipelines.CurrentAsync(ct), content);
        var held = content.ActiveLock(access.Now);
        var canRestore = !content.IsArchived && (held is null || held.HolderId == access.Me) && await access.MatchesAsync(content, stage.Editors, ct);
        return new ContentRevisionList(content.Id, content.Revision, content.AcceptedRevision, content.Version, canRestore, entries);
    }
}

/// <summary>
/// The structured diff between two revisions of a content (<see cref="RevisionDiff"/>). <c>from</c> defaults to the
/// accepted revision (else the one before the current), <c>to</c> to the current one.
/// </summary>
public sealed record DiffContentRevisionsQuery(Guid Id, string? From, string? To) : IQuery<Result<RevisionDiff>>;

public sealed class DiffContentRevisionsHandler(IReadRepository<ContentItem> reader, IContentStore store, ContentAccess access, RevisionFields fields)
    : IQueryHandler<DiffContentRevisionsQuery, Result<RevisionDiff>>
{
    public async ValueTask<Result<RevisionDiff>> Handle(DiffContentRevisionsQuery query, CancellationToken ct)
    {
        var content = await reader.FirstOrDefaultAsync(new ContentDetailSpec(query.Id), ct);
        if (content is null || !await access.SeesAsync(content, ct)) return Result<RevisionDiff>.NotFound(Texts.T("Content {0} was not found.", query.Id));
        var fallback = content.AcceptedRevision is { } accepted && accepted != content.Revision
            ? RevisionNames.Accepted
            : Math.Max(1, content.Revision - 1).ToString(CultureInfo.InvariantCulture);
        var from = await SideAsync(content, query.From, fallback, ct);
        if (!from.IsSuccess) return from.As<RevisionDiff>();
        var to = await SideAsync(content, query.To, RevisionNames.Working, ct);
        if (!to.IsSuccess) return to.As<RevisionDiff>();
        var (lookup, known) = await fields.ForAsync([from.Value.Node, to.Value.Node], ct);
        return RevisionDiffer.Compare("content", content.Id.ToString("D"), from.Value.Side, from.Value.Node, to.Value.Side, to.Value.Node,
            lookup, null, known);
    }

    private async Task<Result<(RevisionSide Side, PostNode Node)>> SideAsync(ContentItem content, string? name, string fallback, CancellationToken ct)
    {
        var parsed = RevisionNames.Parse(name, fallback);
        if (!parsed.IsSuccess) return parsed.As<(RevisionSide, PostNode)>();
        var number = parsed.Value.Label switch
        {
            RevisionNames.Working => content.Revision,
            RevisionNames.Accepted => content.AcceptedRevision,
            RevisionNames.Published => null,
            _ => parsed.Value.Number
        };
        if (number is null)
            return Result<(RevisionSide, PostNode)>.Invalid(new ValidationError("revision", parsed.Value.Label == RevisionNames.Accepted
                ? Texts.T("This content has no accepted revision yet.") : Texts.T("A content has no published side: name a revision of it.")));
        var revision = content.Revisions.FirstOrDefault(r => r.Revision == number);
        var node = revision?.Node ?? await store.RevisionAsync(content.Id, number.Value, ct);
        if (node is null) return Result<(RevisionSide, PostNode)>.NotFound(Texts.T("Content {0} has no revision {1}.", content.Id, number));
        var stage = revision is null ? null : content.History.OrderBy(h => h.At).ThenBy(h => h.Id).LastOrDefault(h => h.At <= revision.At)?.Stage;
        return (new RevisionSide(number, parsed.Value.Label, revision?.By, revision?.At, stage, node.SchemaId, node.SchemaVersion), node);
    }
}

/// <summary>A post's revisions (who, when, which state, working or published, the live one), newest first.</summary>
public sealed record ListPostRevisionsQuery(int Id) : IQuery<Result<PostRevisionList>>;

public sealed class ListPostRevisionsHandler(IReadRepository<Post> reader, IContentStore store, PostDetails details, PostEditors editors)
    : IQueryHandler<ListPostRevisionsQuery, Result<PostRevisionList>>
{
    public async ValueTask<Result<PostRevisionList>> Handle(ListPostRevisionsQuery query, CancellationToken ct)
    {
        var post = await reader.FirstOrDefaultAsync(new PostByIdReadSpec(query.Id), ct);
        if (post is null || !await details.SeesAsync(post, ct)) return Result<PostRevisionList>.NotFound(Texts.T("Post {0} was not found.", query.Id));
        var revisions = await store.PostRevisionsAsync(post.Id, ct);
        var latest = revisions.Where(r => r.Kind == PostRevision.Working).Select(r => (int?)r.Revision).Max();
        var live = post.State == PostState.Published ? post.PublishedRevision : null;
        var canRestore = (await editors.RequireEditAsync(post, ct)).IsSuccess;
        return new PostRevisionList(post.Id, post.Version, post.Revision, post.PublishedRevision, post.PublishedDocumentJson is not null, canRestore,
            [.. revisions.OrderByDescending(r => r.Revision).Select(r => new PostRevisionEntry(r.Revision, r.Kind, r.Action, r.By, r.At,
                r.State.ToString(), r.Title, r.SchemaId, r.SchemaVersion, r.Revision == live, r.Revision == latest))]);
    }
}

/// <summary>
/// The structured diff between two sides of a post: revisions, <c>working</c> (now) or <c>published</c> (live). The
/// document's root and every content are compared as one tree; each node of a content says which content holds it.
/// <c>from</c> defaults to <c>published</c> (else the newest revision before now), <c>to</c> to <c>working</c>.
/// </summary>
public sealed record DiffPostRevisionsQuery(int Id, string? From, string? To) : IQuery<Result<RevisionDiff>>;

public sealed class DiffPostRevisionsHandler(IReadRepository<Post> reader, IContentStore store, PostDetails details, RevisionFields fields)
    : IQueryHandler<DiffPostRevisionsQuery, Result<RevisionDiff>>
{
    public async ValueTask<Result<RevisionDiff>> Handle(DiffPostRevisionsQuery query, CancellationToken ct)
    {
        var post = await reader.FirstOrDefaultAsync(new PostWithContentsReadSpec(query.Id), ct);
        if (post is null || !await details.SeesAsync(post, ct)) return Result<RevisionDiff>.NotFound(Texts.T("Post {0} was not found.", query.Id));
        var fallback = post.PublishedDocumentJson is not null ? RevisionNames.Published
            : post.Revision > 1 ? (post.Revision - 1).ToString(CultureInfo.InvariantCulture) : RevisionNames.Working;
        var from = await SideAsync(store, post, query.From, fallback, ct);
        if (!from.IsSuccess) return from.As<RevisionDiff>();
        var to = await SideAsync(store, post, query.To, RevisionNames.Working, ct);
        if (!to.IsSuccess) return to.As<RevisionDiff>();

        var ids = post.ContentLinks.Select(l => l.ContentId).Concat(from.Value.Refs).Concat(to.Value.Refs).Distinct().ToList();
        var nodes = ids.Count == 0 ? new Dictionary<string, Guid>()
            : (await store.ContentsAsync(ids, ct)).GroupBy(c => c.NodeId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Id, StringComparer.Ordinal);
        var a = RevisionDiffer.RootOf(from.Value.Document, post.PostKind);
        var b = RevisionDiffer.RootOf(to.Value.Document, post.PostKind);
        var (lookup, known) = await fields.ForAsync([a, b], ct);
        return RevisionDiffer.Compare("post", post.Id.ToString(CultureInfo.InvariantCulture), from.Value.Side, a, to.Value.Side, b, lookup, nodes, known);
    }

    /// <summary>One side of a post by name (a revision number, <c>working</c> or <c>published</c>): its document and the contents it refers to.</summary>
    internal static async Task<Result<(RevisionSide Side, PostDocument Document, IReadOnlyList<Guid> Refs)>> SideAsync(IContentStore store, Post post,
        string? name, string fallback, CancellationToken ct)
    {
        var parsed = RevisionNames.Parse(name, fallback);
        if (!parsed.IsSuccess) return parsed.As<(RevisionSide, PostDocument, IReadOnlyList<Guid>)>();
        switch (parsed.Value.Label)
        {
            case RevisionNames.Working:
                var working = post.Working;
                return (new RevisionSide(null, RevisionNames.Working, null, post.UpdatedAt, post.State.ToString(), working.SchemaId, working.SchemaVersion),
                    working, []);
            case RevisionNames.Published:
                if (post.PublishedDocumentJson is null)
                    return Result<(RevisionSide, PostDocument, IReadOnlyList<Guid>)>.Invalid(new ValidationError("revision", Texts.T("This post was never published.")));
                var live = PostDetails.ReadDocument(post.PublishedDocumentJson, post.PublishedTitle ?? post.Title, post.PublishedBody ?? "",
                    "The published document is not valid.");
                return (new RevisionSide(post.PublishedRevision, RevisionNames.Published, post.PublishedBy, post.PublishedAt, post.State.ToString(),
                    live.SchemaId, live.SchemaVersion), live, [.. post.PublishedPins.Select(p => p.ContentId)]);
            case RevisionNames.Accepted:
                return Result<(RevisionSide, PostDocument, IReadOnlyList<Guid>)>.Invalid(new ValidationError("revision",
                    Texts.T("A post has no accepted side: name a revision, 'working' or 'published'.")));
        }
        var revision = await store.PostRevisionAsync(post.Id, parsed.Value.Number!.Value, ct);
        if (revision is null) return Result<(RevisionSide, PostDocument, IReadOnlyList<Guid>)>.NotFound(Texts.T("Post {0} has no revision {1}.", post.Id, parsed.Value.Number));
        var document = revision.Document;
        return (new RevisionSide(revision.Revision, "revision", revision.By, revision.At, revision.State.ToString(), document.SchemaId, document.SchemaVersion),
            document, [.. (revision.Contents ?? []).Select(c => c.ContentId)]);
    }
}

/// <summary>
/// One side of a post as the tree the diff compares (<see cref="PostNode"/>: the root and every content with its values and
/// style), for a raw JSON view beside the structured diff (ContentDesigner's diff window, R3).
/// </summary>
public sealed record RevisionTree(RevisionSide Side, PostNode Root);

/// <summary>A post's tree at one side: a revision number, <c>working</c> (the default) or <c>published</c>.</summary>
public sealed record PostRevisionTreeQuery(int Id, string? Side) : IQuery<Result<RevisionTree>>;

public sealed class PostRevisionTreeHandler(IReadRepository<Post> reader, IContentStore store, PostDetails details)
    : IQueryHandler<PostRevisionTreeQuery, Result<RevisionTree>>
{
    public async ValueTask<Result<RevisionTree>> Handle(PostRevisionTreeQuery query, CancellationToken ct)
    {
        var post = await reader.FirstOrDefaultAsync(new PostWithContentsReadSpec(query.Id), ct);
        if (post is null || !await details.SeesAsync(post, ct)) return Result<RevisionTree>.NotFound(Texts.T("Post {0} was not found.", query.Id));
        var side = await DiffPostRevisionsHandler.SideAsync(store, post, query.Side, RevisionNames.Working, ct);
        if (!side.IsSuccess) return side.As<RevisionTree>();
        return new RevisionTree(side.Value.Side, RevisionDiffer.RootOf(side.Value.Document, post.PostKind));
    }
}
