using soft.square.net.WebApi.Modules.Content.Core.Revisions;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Revisions;

namespace soft.square.net.WebApi.Modules.Content.Web.Contents;

/// <summary>
/// The body of <see cref="RestoreRevision"/>: the version the caller saw, the revision to bring back, and optionally one
/// node of it (<c>nodeId</c>) or one value of that node (<c>nodeId</c> + <c>key</c>).
/// </summary>
public sealed record ContentRestore(int Version, int Revision, string? NodeId = null, string? Key = null);

/// <summary>GET /contents/{id}/revisions: the content's revisions, newest first (who, when, stage, accepted and live markers).</summary>
public sealed class ListRevisions : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/contents/{id:guid}/revisions", async (Guid id, ISender sender, CancellationToken ct) =>
            (await sender.Send(new ListContentRevisionsQuery(id), ct)).ToOkResult())
            .WithName("Content_ListContentRevisions")
            .WithSummary("The content's revisions, newest first: who wrote each, when, its stage, and whether it is accepted, current or live in posts.");
}

/// <summary>GET /contents/{id}/diff?from=&amp;to=: the structured diff between two revisions.</summary>
public sealed class DiffRevisions : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/contents/{id:guid}/diff", async Task<Results<Ok<RevisionDiff>, ProblemHttpResult>> (Guid id, string? from, string? to, ISender sender,
                CancellationToken ct) =>
            (await sender.Send(new DiffContentRevisionsQuery(id, from, to), ct)).ToOkResult())
            .WithName("Content_DiffContentRevisions")
            .WithSummary("What changed between two revisions of a content, by node and value.")
            .WithDescription("`from` and `to` are revision numbers, `working` (the current revision) or `accepted` (the Desk's). " +
                             "Defaults: from the accepted revision (else the one before the current), to the current one. " +
                             "Nodes are matched by node id (changed, added, removed, moved); text and rich text carry word-level changes, " +
                             "assets their file id, pinned file version, caption, alt and credit; style changes are listed apart. " +
                             "Labels come from DynamicFields' field versions (`fieldsKnown` false when it could not answer).");
}

/// <summary>POST /contents/{id}/restore: an earlier revision, or one node or value of it, as a new revision.</summary>
public sealed class RestoreRevision : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPost("/contents/{id:guid}/restore", async (Guid id, ContentRestore r, ISender sender, CancellationToken ct) =>
            (await sender.Send(new RestoreContentRevisionCommand(id, r.Version, r.Revision, r.NodeId, r.Key), ct)).ToOkResult())
            .WithName("Content_RestoreContentRevision")
            .WithSummary("Bring back an earlier revision (or one node or value of it) as a new revision, by the stage's editors; 409 when the version changed.");
}
