using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Lists;

namespace soft.square.net.WebApi.Modules.Content.Web.Posts;

/// <summary>
/// The public lists, anonymous (the tenant from the host name or <c>X-Tenant</c>), for the site's home, section and tag pages,
/// sitemaps and feeds: the posts live in a language, newest first, <c>?page=</c> (from 1) and <c>?pageSize=</c> (at most
/// 100, 20 by default). <c>?display=card</c> (<c>teaser</c>, <c>list-item</c>, or a tenant's own list display) adds each
/// item's HTML, its title a heading at <c>?heading=</c> (2 to 6, 2 by default), through the display's tree for
/// <c>?device=</c> (<c>mobile</c>, <c>tablet</c>, <c>desktop</c>, <c>amp</c>). <c>?post={publicId}</c> lists that one post.
/// See <see cref="ListPublicPostsQuery"/>.
/// <list type="bullet">
/// <item><c>GET /public/lists/{language}</c>: every post; with <c>?kind={key}</c> those of one post kind.</item>
/// <item><c>GET /public/lists/{language}/terms/{term}</c>: those filed under a section term (a Taxonomies id or slug), with
/// the term's name, slug and description.</item>
/// <item><c>GET /public/lists/{language}/concepts/{concept}</c>: those naming a Keywords concept (id or slug), with the
/// concept's.</item>
/// </list>
/// 404 for a term or concept that does not exist; 503 when Taxonomies or Keywords cannot be asked.
/// </summary>
public sealed class ListPublic : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/public/lists/{language}/terms/{term}", TermAsync)
            .AllowAnonymous()
            .WithName("Content_ListPublicPostsByTerm")
            .WithSummary("The published posts in a language filed under a section term, newest first, with the term in that language.");
        app.MapGet("/public/lists/{language}/concepts/{concept}", ConceptAsync)
            .AllowAnonymous()
            .WithName("Content_ListPublicPostsByConcept")
            .WithSummary("The published posts in a language that name a concept, newest first, with the concept in that language.");
        app.MapGet("/public/lists/{language}/authors/{author}", AuthorAsync)
            .AllowAnonymous()
            .WithName("Content_ListPublicPostsByAuthor")
            .WithSummary("The published posts in a language by a published author, newest first, with the author in that language.");
        return app.MapGet("/public/lists/{language}", AllAsync)
            .AllowAnonymous()
            .WithName("Content_ListPublicPosts")
            .WithSummary("The published posts in a language, newest first, a page at a time, optionally with each one's HTML in a list display.");
    }

    private static async Task<Results<Ok<PublicList>, ProblemHttpResult>> AllAsync(string language, int? page, int? pageSize,
        string? display, int? heading, string? device, string? post, string? kind, ISender sender, CancellationToken ct) =>
        (await sender.Send(Query(language, page, pageSize, display, heading, device) with { Post = post, Kind = kind }, ct)).ToOkResult();

    private static async Task<Results<Ok<PublicList>, ProblemHttpResult>> TermAsync(string language, string term, int? page, int? pageSize,
        string? display, int? heading, string? device, ISender sender, CancellationToken ct) =>
        (await sender.Send(Query(language, page, pageSize, display, heading, device) with { Term = term }, ct)).ToOkResult();

    private static async Task<Results<Ok<PublicList>, ProblemHttpResult>> ConceptAsync(string language, string concept, int? page, int? pageSize,
        string? display, int? heading, string? device, ISender sender, CancellationToken ct) =>
        (await sender.Send(Query(language, page, pageSize, display, heading, device) with { Concept = concept }, ct)).ToOkResult();

    private static async Task<Results<Ok<PublicList>, ProblemHttpResult>> AuthorAsync(string language, string author, int? page, int? pageSize,
        string? display, int? heading, string? device, ISender sender, CancellationToken ct) =>
        (await sender.Send(Query(language, page, pageSize, display, heading, device) with { Author = author }, ct)).ToOkResult();

    private static ListPublicPostsQuery Query(string language, int? page, int? pageSize, string? display, int? heading, string? device) =>
        new(language, page ?? 1, pageSize ?? ListPublicPostsQuery.DefaultPageSize, Display: display,
            HeadingLevel: heading ?? ListPublicPostsQuery.DefaultHeadingLevel, Device: device);
}
