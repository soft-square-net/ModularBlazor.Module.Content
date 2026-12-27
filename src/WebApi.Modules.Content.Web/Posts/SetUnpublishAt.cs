using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.UnpublishAt;

namespace soft.square.net.WebApi.Modules.Content.Web.Posts;

/// <summary>The body of <see cref="SetUnpublishAt"/>. Its name is the OpenAPI schema name: keep it stable.</summary>
public sealed record SetUnpublishAtRequest(int Version, DateTimeOffset? UnpublishAt);

/// <summary>PUT /posts/{id}/unpublish-at: set, or with null clear, when the clock takes the live version down.</summary>
public sealed class SetUnpublishAt : IPostEndpoint
{
    public static string Name => "SetPostUnpublishAt";

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder posts, string resourceSegment) =>
        posts.MapPut("/{id:int}/unpublish-at", HandleAsync)
            .RequirePermission(ContentPermissions.Publish)
            .WithSummary("Set or clear the time the clock takes the published version down.");

    private static async Task<Results<Ok<PostDetail>, ProblemHttpResult>> HandleAsync(int id, SetUnpublishAtRequest r, ISender sender, CancellationToken ct) =>
        (await sender.Send(new SetUnpublishAtCommand(id, r.Version, r.UnpublishAt), ct)).ToOkResult();
}
