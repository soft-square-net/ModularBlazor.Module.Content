using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds;

namespace soft.square.net.WebApi.Modules.Content.Web.Posts;

/// <summary>GET /kinds/settings: the content type settings the tenant has set, by kind.</summary>
public sealed class ListKindSettings : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/kinds/settings", HandleAsync)
            .WithName("Content_ListPostKindSettings")
            .WithSummary("The content type settings of post kinds: list page, names, presses.");

    private static async Task<Results<Ok<IReadOnlyList<PostKindSettingsDto>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListPostKindSettingsQuery(), ct)).ToOkResult();
}

/// <summary>The body of <see cref="SetKindSettings"/>: every setting; no press means every press.</summary>
public sealed record KindSettings(bool ListPage, Dictionary<string, string>? Names, List<string>? PressIds);

/// <summary>PUT /kinds/{kind}/settings: a post kind's content type settings (content.manage for the whole tenant).</summary>
public sealed class SetKindSettings : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPut("/kinds/{kind}/settings", HandleAsync)
            .WithName("Content_SetPostKindSettings")
            .WithSummary("Set a post kind's list page, names by language and presses (none: every press).");

    private static async Task<Results<Ok<PostKindSettingsDto>, ProblemHttpResult>> HandleAsync(string kind, KindSettings body,
        ISender sender, CancellationToken ct) =>
        (await sender.Send(new SetPostKindSettingsCommand(kind, body.ListPage, body.Names, body.PressIds), ct)).ToOkResult();
}

/// <summary>GET /public/kinds (anonymous): the kinds that have a list page, for the site.</summary>
public sealed class ListPublicKinds : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/public/kinds", HandleAsync)
            .AllowAnonymous()
            .WithName("Content_ListPublicPostKinds")
            .WithSummary("The post kinds with a list page: key, URL prefix and names.");

    private static async Task<Results<Ok<IReadOnlyList<PublicPostKind>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListPublicPostKindsQuery(), ct)).ToOkResult();
}
