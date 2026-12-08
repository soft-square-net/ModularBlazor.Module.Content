using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

namespace soft.square.net.WebApi.Modules.Content.Web.Posts;

/// <summary>
/// GET /posts/{id}/render?display=&amp;device=&amp;culture=&amp;displays=: the post's page rendered through its displays, as a
/// whole HTML document (head and body; the full AMP document for <c>device=amp</c> when the tenant has AMP on). The working
/// copy and its translations, drafts included, for callers who may see the post (otherwise 404). Never cached, never
/// indexed. <c>displays=draft</c> renders with the display drafts (the studio's check), for callers who may edit the post
/// (otherwise 403); the <c>X-Content-Displays</c> header says what was used: <c>draft</c>, or <c>published</c> when
/// DynamicFields did not give the drafts. A <c>display</c> other than <c>full</c> that the post's kind does not have (no
/// tenant display, no fitting starter display) is 404, not a generic page.
/// </summary>
public sealed class RenderPost : IPostEndpoint
{
    public static string Name => "RenderPost";

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder posts, string resourceSegment) =>
        posts.MapGet("/{id:int}/render", HandleAsync)
            .Produces<string>(StatusCodes.Status200OK, "text/html")
            .WithSummary("Render the post's page (its working copy) through its displays: a whole HTML document.");

    /// <summary>The response header naming the displays the page was rendered with.</summary>
    public const string DisplaysHeader = "X-Content-Displays";

    private static async Task<Results<ContentHttpResult, ProblemHttpResult>> HandleAsync(int id, string? display, string? device, string? culture,
        string? displays, HttpContext http, ISender sender, CancellationToken ct)
    {
        var result = await sender.Send(new RenderPostQuery(id, display, device, culture, displays), ct);
        if (!result.IsSuccess) return result.ToProblem();
        http.Response.Headers.CacheControl = "private, no-store";
        http.Response.Headers["X-Robots-Tag"] = "noindex";
        http.Response.Headers[DisplaysHeader] = result.Value.Displays;
        return RenderedPage.Of(result.Value, http);
    }
}

/// <summary>
/// GET /public/{publicId}/render?display=&amp;device=&amp;culture=: a published post's page by its permanent id, for anyone:
/// its live snapshot and published translations only. A <c>display</c> the kind does not have is 404, as above.
/// </summary>
public sealed class RenderPublishedPost : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/public/{publicId}/render", HandleAsync)
            .AllowAnonymous() // readers are not signed in; the tenant still comes from the host name or the X-Tenant header
            .WithName("Content_RenderPublishedPost")
            .Produces<string>(StatusCodes.Status200OK, "text/html")
            .WithSummary("Render a published post's page through its displays: a whole HTML document of its live version.");

    private static async Task<Results<ContentHttpResult, ProblemHttpResult>> HandleAsync(string publicId, string? display, string? device,
        string? culture, HttpContext http, ISender sender, CancellationToken ct)
    {
        var result = await sender.Send(new RenderPublishedPostQuery(publicId, display, device, culture), ct);
        return result.IsSuccess ? RenderedPage.Of(result.Value, http) : result.ToProblem();
    }
}

internal static class RenderedPage
{
    public static ContentHttpResult Of(RenderedPost page, HttpContext http)
    {
        http.Response.Headers.ContentLanguage = page.Culture;
        return TypedResults.Content(page.Html, "text/html; charset=utf-8");
    }
}
