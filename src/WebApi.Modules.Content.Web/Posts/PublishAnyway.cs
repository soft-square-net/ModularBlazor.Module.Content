using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Publish;

namespace soft.square.net.WebApi.Modules.Content.Web.Posts;

/// <summary>
/// POST /posts/{id}/publish-anyway: Desk publishes the current version now although the publish checks stop it, for a
/// reason that the post's history keeps with the findings overridden. Needs <c>content.publish-override</c> on the post as
/// well as the publish right. When nothing stops it, it is an ordinary publish and no override is recorded.
/// </summary>
public sealed class PublishAnyway : IPostEndpoint
{
    public static string Name => "PublishPostAnyway";

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder posts, string resourceSegment) =>
        posts.MapPost("/{id:int}/publish-anyway", HandleAsync)
            .RequirePermission(ContentPermissions.Publish)
            .ProducesValidationFailure();

    private static async Task<Results<Ok<PostDetail>, ProblemHttpResult>> HandleAsync(int id, OverrideRequest r, ISender sender, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(r.Reason)
            ? (Results<Ok<PostDetail>, ProblemHttpResult>)TypedResults.Problem(detail: "Say why it is published despite the publish checks (reason).", statusCode: StatusCodes.Status400BadRequest)
            : (await sender.Send(new PublishPostCommand(id, r.Version, r.Reason), ct)).ToOkResult();
}

/// <summary>The body of <see cref="PublishAnyway"/>. Its name is the OpenAPI schema name: keep it stable.</summary>
/// <param name="Reason">Why it goes out despite the checks (at most 300 characters); kept in the post's history.</param>
public sealed record OverrideRequest(int Version, string Reason);
