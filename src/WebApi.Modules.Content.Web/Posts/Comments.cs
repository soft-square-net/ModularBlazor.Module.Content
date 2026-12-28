using soft.square.net.WebApi.Modules.Content.UseCases.Comments;

namespace soft.square.net.WebApi.Modules.Content.Web.Posts;

public sealed record AddPostCommentRequest(string NodeId, string Text, Guid? ParentId);

public sealed record ResolvePostCommentRequest(bool Resolved);

/// <summary>GET /posts/{id}/comments: the comments on the post's blocks, oldest first. For callers who see the post; readers never get them.</summary>
public sealed class ListPostComments : IPostEndpoint
{
    public static string Name => "ListPostComments";

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder posts, string resourceSegment) =>
        posts.MapGet("/{id:int}/comments", async Task<Results<Ok<IReadOnlyList<PostCommentDto>>, ProblemHttpResult>> (int id, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ListPostCommentsQuery(id), ct)).ToOkResult())
            .WithSummary("The comments on the post's blocks, oldest first (a thread is its first comment and the replies that point at it).");
}

/// <summary>POST /posts/{id}/comments { nodeId, text, parentId? }: starts a thread on a block, or replies to one. Does not change the post's version.</summary>
public sealed class AddPostComment : IPostEndpoint
{
    public static string Name => "AddPostComment";

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder posts, string resourceSegment) =>
        posts.MapPost("/{id:int}/comments", async Task<Results<Ok<PostCommentDto>, ProblemHttpResult>> (int id, AddPostCommentRequest request, ISender sender, CancellationToken ct) =>
                (await sender.Send(new AddPostCommentCommand(id, request.NodeId, request.Text, request.ParentId), ct)).ToOkResult())
            .WithSummary("Comment on a block of the post (`$root` for its own values), or reply to a thread with `parentId`.");
}

/// <summary>POST /posts/{id}/comments/{commentId}/resolve { resolved }: resolves a thread (its first comment) or reopens it.</summary>
public sealed class ResolvePostComment : IPostEndpoint
{
    public static string Name => "ResolvePostComment";

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder posts, string resourceSegment) =>
        posts.MapPost("/{id:int}/comments/{commentId:guid}/resolve", async Task<Results<Ok<PostCommentDto>, ProblemHttpResult>> (int id, Guid commentId, ResolvePostCommentRequest request, ISender sender, CancellationToken ct) =>
                (await sender.Send(new SetPostCommentResolvedCommand(id, commentId, request.Resolved), ct)).ToOkResult())
            .WithSummary("Resolve a thread, or reopen it.");
}
