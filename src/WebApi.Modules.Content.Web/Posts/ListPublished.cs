using soft.square.net.WebApi.Modules.Content.UseCases.Posts.ListPublished;

namespace soft.square.net.WebApi.Modules.Content.Web.Posts;

/// <summary>GET /public?page=&amp;pageSize=&amp;prefix=: the published posts, a page at a time (a sitemap). Anonymous.</summary>
public sealed class ListPublished : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/public", HandleAsync)
            .AllowAnonymous()
            .WithName("Content_ListPublishedPosts")
            .WithSummary("The published posts and their addresses, a page at a time.");

    private static async Task<Results<Ok<PublishedPage>, ProblemHttpResult>> HandleAsync(int? page, int? pageSize, string? prefix,
        ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListPublishedQuery(page ?? 1, pageSize ?? ListPublishedQuery.DefaultPageSize, prefix), ct)).ToOkResult();
}
