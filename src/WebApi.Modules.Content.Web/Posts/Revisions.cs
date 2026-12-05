using soft.square.net.WebApi.Modules.Content.Core.Revisions;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Revisions;

namespace soft.square.net.WebApi.Modules.Content.Web.Posts;

/// <summary>
/// The body of <see cref="RestoreRevision"/>: the version the caller saw, the post revision to bring back, and optionally
/// one node of it (<c>$root</c> for the post's root, else a node of one of its contents) or one value (<c>key</c>).
/// </summary>
public sealed record PostRestore(int Version, int Revision, string? NodeId = null, string? Key = null);

/// <summary>GET /posts/{id}/revisions: the post's revisions, newest first.</summary>
public sealed class ListRevisions : IPostEndpoint
{
    public static string Name => "ListPostRevisions";

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder posts, string resourceSegment) =>
        posts.MapGet("/{id:int}/revisions", async (int id, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ListPostRevisionsQuery(id), ct)).ToOkResult())
            .WithSummary("The post's revisions, newest first: working ones (title, root values or contents' arrangement changed) and publications, with the live one marked.");
}

/// <summary>GET /posts/{id}/diff?from=&amp;to=: the structured diff between two sides of a post.</summary>
public sealed class DiffRevisions : IPostEndpoint
{
    public static string Name => "DiffPostRevisions";

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder posts, string resourceSegment) =>
        posts.MapGet("/{id:int}/diff", async Task<Results<Ok<RevisionDiff>, ProblemHttpResult>> (int id, string? from, string? to, ISender sender,
                    CancellationToken ct) =>
                (await sender.Send(new DiffPostRevisionsQuery(id, from, to), ct)).ToOkResult())
            .WithSummary("What changed between two sides of a post (root and contents as one tree), by node and value.")
            .WithDescription("`from` and `to` are post revision numbers, `working` (the post now, its contents at their current revisions) " +
                             "or `published` (what readers get). Defaults: from `published` (else the revision before the last), to `working`. " +
                             "Each node of a content names the content (`contentId`), where a restore of it goes.");
}

/// <summary>GET /posts/{id}/tree?side=: one side of a post as the tree the diff compares, for a raw JSON view.</summary>
public sealed class RevisionTreeEndpoint : IPostEndpoint
{
    public static string Name => "PostRevisionTree";

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder posts, string resourceSegment) =>
        posts.MapGet("/{id:int}/tree", async Task<Results<Ok<RevisionTree>, ProblemHttpResult>> (int id, string? side, ISender sender,
                    CancellationToken ct) =>
                (await sender.Send(new PostRevisionTreeQuery(id, side), ct)).ToOkResult())
            .WithSummary("One side of a post (a revision number, `working` or `published`) as the tree the diff compares: the root and every content with its values and style.")
            .WithDescription("For a raw JSON view beside the structured diff (ContentDesigner's diff window). `side` defaults to `working`. " +
                             "Readable by whoever may see the post.");
}

/// <summary>POST /posts/{id}/restore: an earlier post revision, one root value, or one node or value of a content, as new revisions.</summary>
public sealed class RestoreRevision : IPostEndpoint
{
    public static string Name => "RestorePostRevision";

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder posts, string resourceSegment) =>
        posts.MapPost("/{id:int}/restore", async Task<Results<Ok<PostDetail>, ProblemHttpResult>> (int id, PostRestore r, ISender sender,
                    CancellationToken ct) =>
                (await sender.Send(new RestorePostRevisionCommand(id, r.Version, r.Revision, r.NodeId, r.Key), ct)).ToOkResult())
            .WithSummary("Bring back an earlier revision of the post (whole, one root value, or one node or value of a content) as new revisions, through the normal edit rights; 409 when the version changed.");
}
