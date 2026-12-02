using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds;

namespace soft.square.net.WebApi.Modules.Content.Web.Posts;

/// <summary>GET /kinds: the kinds a new post can be of (the published DynamicFields root post fields); 503 when they cannot be read.</summary>
public sealed class ListKinds : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/kinds", HandleAsync)
            .WithName("Content_ListPostKinds")
            .WithSummary("The post kinds: the published DynamicFields root post fields.");

    private static async Task<Results<Ok<IReadOnlyList<PostKindInfo>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListPostKindsQuery(), ct)).ToOkResult();
}

/// <summary>The body of <see cref="SetKindUrlPattern"/>: the pattern, or null (blank) for the kind's default.</summary>
public sealed record KindUrlPatternSetting(string? UrlPattern);

/// <summary>
/// PUT /kinds/{kind}/url-pattern: a post kind's URL pattern in the tenant (content.manage for the whole tenant). Tokens
/// <c>{urlPrefix}</c>, <c>{year}</c>, <c>{month}</c>, <c>{day}</c>, <c>{slug}</c>, <c>{publicId}</c>; the last segment is
/// <c>{slug}</c> or <c>{publicId}</c>. 400 with the reason when it is not a pattern; a blank one restores the default.
/// </summary>
public sealed class SetKindUrlPattern : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPut("/kinds/{kind}/url-pattern", HandleAsync)
            .WithName("Content_SetPostKindUrlPattern")
            .WithSummary("Set a post kind's URL pattern (blank: the kind's default; news is dated). Reaches posts when they are next published.");

    private static async Task<Results<Ok<PostKindUrlPatternDto>, ProblemHttpResult>> HandleAsync(string kind, KindUrlPatternSetting body,
        ISender sender, CancellationToken ct) =>
        (await sender.Send(new SetPostKindUrlPatternCommand(kind, body.UrlPattern), ct)).ToOkResult();
}
