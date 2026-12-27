using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Delete;

namespace soft.square.net.WebApi.Modules.Content.Web.Posts;

/// <summary>DELETE /posts/{id}?version=: remove a draft that never went out, for good (409 for any other post).</summary>
public sealed class DeletePost : IPostEndpoint
{
    public static string Name => "DeletePost";

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder posts, string resourceSegment) =>
        posts.MapDelete("/{id:int}", HandleAsync)
            .WithSummary("Delete a draft that was never published (its owner or the desk).");

    private static async Task<Results<NoContent, ProblemHttpResult>> HandleAsync(int id, int version, ISender sender, CancellationToken ct)
    {
        var result = await sender.Send(new DeletePostCommand(id, version), ct);
        return result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
    }
}
