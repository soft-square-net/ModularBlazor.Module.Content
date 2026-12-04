using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Resolve;

namespace soft.square.net.WebApi.Modules.Content.Web.Posts;

/// <summary>GET /public/resolve?prefix=&amp;slug=&amp;culture=: what is at a public address. Anonymous, like
/// <see cref="GetPublished"/>. The prefix starts with the language subfolder (<c>prefix=en/news&amp;slug=budget</c>); an
/// address without one, or another language asked with <c>culture</c> (the site's old <c>?lang=</c>), answers moved to the
/// subfolder address (<see cref="ResolveAddressHandler"/>). 200 with <c>status</c> found, moved or gone; 404 when no post
/// ever had the address or the post is not published in that language.</summary>
public sealed class Resolve : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/public/resolve", HandleAsync)
            .AllowAnonymous()
            .WithName("Content_ResolveAddress")
            .WithSummary("Resolve /{language}/{prefix}/{slug}: the published snapshot in that language (found), a permanent redirect (moved), or gone.");

    private static async Task<Results<Ok<ResolvedAddress>, ProblemHttpResult>> HandleAsync(string prefix, string slug, string? culture,
        ISender sender, CancellationToken ct) =>
        (await sender.Send(new ResolveAddressQuery(prefix, slug, culture), ct)).ToOkResult();
}
