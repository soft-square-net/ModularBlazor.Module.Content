using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Body;

namespace soft.square.net.WebApi.Modules.Content.Web.Posts;

/// <summary>
/// POST /body-migration?dryRun=: wraps the tenant's posts into one body each (content.manage, tenant-wide). The old plain
/// body text becomes the body's first paragraph; a backup row per post makes it revertible.
/// </summary>
public sealed class MigratePostBodies : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPost("/body-migration", HandleAsync)
            .WithName("Content_MigratePostBodies")
            .WithSummary("Wrap each post's top-level contents in one block.body (the old body text first). dryRun=true only reports.");

    private static async Task<Results<Ok<BodyMigrationReport>, ProblemHttpResult>> HandleAsync(bool? dryRun, ISender sender, CancellationToken ct) =>
        (await sender.Send(new MigratePostBodiesCommand(dryRun ?? false), ct)).ToOkResult();
}

/// <summary>POST /body-migration/revert: puts the wrapped posts back from their backups (content.manage, tenant-wide).</summary>
public sealed class RevertPostBodies : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPost("/body-migration/revert", HandleAsync)
            .WithName("Content_RevertPostBodies")
            .WithSummary("Revert the body migration for every wrapped post nobody changed since.");

    private static async Task<Results<Ok<BodyMigrationReport>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new RevertPostBodiesCommand(), ct)).ToOkResult();
}
