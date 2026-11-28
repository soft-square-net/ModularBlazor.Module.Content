using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Unpublish;

namespace soft.square.net.WebApi.Modules.Content.Web.Posts;

/// <summary>POST /posts/{id}/unpublish: take the live version down; its addresses answer "gone".</summary>
public sealed class Unpublish : IPostEndpoint
{
    public static string Name => "UnpublishPost";

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder posts, string resourceSegment) =>
        posts.MapPost("/{id:int}/unpublish", HandleAsync)
            .RequirePermission(ContentPermissions.Publish)
            .WithSummary("Take the published version down (reason: unpublished or takedown).");

    private static async Task<Results<Ok<PostDetail>, ProblemHttpResult>> HandleAsync(int id, UnpublishRequest r, ISender sender, CancellationToken ct) =>
        (await sender.Send(new UnpublishPostCommand(id, r.Version, r.Reason, r.Note), ct)).ToOkResult();
}
