using soft.square.net.WebApi.Modules.Content.UseCases.Authors;

namespace soft.square.net.WebApi.Modules.Content.Web.Authors;

/// <summary>GET /authors: every author record (content.manage).</summary>
public sealed class List : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/authors", HandleAsync).RequirePermission(ContentPermissions.Manage).WithName("Content_ListAuthors");

    private static async Task<Results<Ok<List<AuthorDto>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListAuthorsQuery(), ct)).ToOkResult();
}

/// <summary>POST /authors: add an author record (content.manage for the whole tenant).</summary>
public sealed class Add : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPost("/authors", HandleAsync).RequirePermission(ContentPermissions.Manage).WithName("Content_AddAuthor");

    private static async Task<Results<Ok<AuthorDto>, ProblemHttpResult>> HandleAsync(AuthorDto author, ISender sender, CancellationToken ct) =>
        (await sender.Send(new SaveAuthorCommand(author with { Id = 0 }), ct)).ToOkResult();
}

/// <summary>PUT /authors/{id}: change an author record (content.manage for the whole tenant).</summary>
public sealed class Change : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPut("/authors/{id:int}", HandleAsync).RequirePermission(ContentPermissions.Manage).WithName("Content_ChangeAuthor");

    private static async Task<Results<Ok<AuthorDto>, ProblemHttpResult>> HandleAsync(int id, AuthorDto author, ISender sender, CancellationToken ct) =>
        (await sender.Send(new SaveAuthorCommand(author with { Id = id }), ct)).ToOkResult();
}

/// <summary>
/// The published author records, anonymous like the public lists: <c>GET /public/authors/{language}</c> (all) and
/// <c>/public/authors/{language}/{slug}</c> (one; 404 when there is none or it is not published).
/// </summary>
public sealed class ListPublic : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/public/authors/{language}/{slug}", OneAsync).AllowAnonymous().WithName("Content_GetPublicAuthor");
        return app.MapGet("/public/authors/{language}", AllAsync).AllowAnonymous().WithName("Content_ListPublicAuthors");
    }

    private static async Task<Results<Ok<List<PublicAuthor>>, ProblemHttpResult>> AllAsync(string language, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListPublicAuthorsQuery(language), ct)).ToOkResult();

    private static async Task<Results<Ok<List<PublicAuthor>>, ProblemHttpResult>> OneAsync(string language, string slug, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListPublicAuthorsQuery(language, slug), ct)).ToOkResult();
}
