using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.PreviewLink;

namespace soft.square.net.WebApi.Modules.Content.Web.Posts;

public sealed record CreatePreviewLinkRequest(int Version, int? Hours);

/// <summary>POST /posts/{id}/preview-link { version, hours? }: makes (or replaces) the post's shareable preview link. The secret is in the answer once.</summary>
public sealed class CreatePreviewLink : IPostEndpoint
{
    public static string Name => "CreatePostPreviewLink";

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder posts, string resourceSegment) =>
        posts.MapPost("/{id:int}/preview-link", HandleAsync)
            .WithSummary("Make a shareable preview link of the post's working copy (72 hours by default, 14 days at most). Replaces the one it had.");

    private static async Task<Results<Ok<PreviewLinkMade>, ProblemHttpResult>> HandleAsync(int id, CreatePreviewLinkRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new CreatePreviewLinkCommand(id, request.Version, request.Hours), ct)).ToOkResult();
}

/// <summary>POST /posts/{id}/preview-link/revoke { version }: ends the post's preview link now.</summary>
public sealed class RevokePreviewLink : IPostEndpoint
{
    public static string Name => "RevokePostPreviewLink";

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder posts, string resourceSegment) =>
        posts.MapPost("/{id:int}/preview-link/revoke", HandleAsync).WithSummary("End the post's preview link now.");

    private static async Task<Results<Ok<PostDetail>, ProblemHttpResult>> HandleAsync(int id, VersionRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new RevokePreviewLinkCommand(id, request.Version), ct)).ToOkResult();
}

/// <summary>
/// GET /preview/{token}?display=&amp;device=&amp;culture=: the page of a preview link, for anyone who holds it: the post's working copy
/// through its displays, until the link ends (otherwise 404). Never cached, never indexed, no referrer sent on.
/// </summary>
public sealed class RenderPreview : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/preview/{token}", HandleAsync)
            .AllowAnonymous() // reviewers are not signed in; the tenant still comes from the host name or the X-Tenant header
            .WithName("Content_RenderPreview")
            .Produces<string>(StatusCodes.Status200OK, "text/html")
            .WithSummary("Render a post's working copy by its preview link: a whole HTML document.");

    private static async Task<Results<ContentHttpResult, ProblemHttpResult>> HandleAsync(string token, string? display, string? device, string? culture,
        HttpContext http, ISender sender, CancellationToken ct)
    {
        var result = await sender.Send(new RenderPreviewQuery(token, display, device, culture), ct);
        if (!result.IsSuccess) return result.ToProblem();
        http.Response.Headers.CacheControl = "private, no-store";
        http.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        http.Response.Headers["Referrer-Policy"] = "no-referrer";
        return RenderedPage.Of(result.Value, http);
    }
}
