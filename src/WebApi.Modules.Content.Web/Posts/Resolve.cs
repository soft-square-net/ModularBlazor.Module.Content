using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Resolve;

namespace soft.square.net.WebApi.Modules.Content.Web.Posts;

/// <summary>GET /public/resolve?prefix=&amp;slug=&amp;culture=: what is at a public address. Anonymous, like
/// <see cref="GetPublished"/>. 200 with <c>status</c> found, moved or gone; 404 when no post ever had the address.</summary>
public sealed class Resolve : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/public/resolve", HandleAsync)
            .AllowAnonymous()
            .WithName("Content_ResolveAddress")
            .WithSummary("Resolve /{prefix}/{slug}: the published snapshot (found), a permanent redirect (moved), or gone.");

    private static async Task<Results<Ok<ResolvedAddress>, ProblemHttpResult>> HandleAsync(string prefix, string slug, string? culture,
        ISender sender, CancellationToken ct) =>
        (await sender.Send(new ResolveAddressQuery(prefix, slug, culture), ct)).ToOkResult();
}
