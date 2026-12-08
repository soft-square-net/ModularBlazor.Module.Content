using soft.square.net.WebApi.Modules.Content.UseCases.Fields;

namespace soft.square.net.WebApi.Modules.Content.Web.Fields;

/// <summary>
/// GET /field-migrations: the fields the tenant's posts and contents are made with, the versions stored, DynamicFields'
/// newest, and each field's last migration run (content.manage, tenant-wide).
/// </summary>
public sealed class ListFieldMigrations : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/field-migrations", HandleAsync)
            .WithName("Content_ListFieldMigrations")
            .WithSummary("The fields the tenant's values are made with, which wait for a migration to a newer version, and their last run.");

    private static async Task<Results<Ok<IReadOnlyList<FieldInUse>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListFieldMigrationsQuery(), ct)).ToOkResult();
}

/// <summary>
/// POST /field-migrations/{field}/dry-run: every published spec of the field checked and tried by DynamicFields on the
/// tenant's own values (content.manage, tenant-wide). Nothing is stored. 404 when the tenant stores nothing of the field.
/// </summary>
public sealed class DryRunFieldMigration : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPost("/field-migrations/{field}/dry-run", HandleAsync)
            .WithName("Content_DryRunFieldMigration")
            .WithSummary("Check and try a field's migration specs on the tenant's values; nothing is stored.");

    private static async Task<Results<Ok<FieldMigrationDryRunReport>, ProblemHttpResult>> HandleAsync(string field, ISender sender, CancellationToken ct) =>
        (await sender.Send(new DryRunFieldMigrationQuery(field), ct)).ToOkResult();
}

/// <summary>
/// POST /field-migrations/{field}/run: moves the tenant's values of the field to its newest version (content.manage,
/// tenant-wide). A dry run first: on any problem the run stops before changing anything (state <c>stopped</c>). A changed
/// post keeps a revision of before and after; a changed content gets a new revision. Started again, a run that stopped
/// half way goes on; a completed one changes nothing.
/// </summary>
public sealed class RunFieldMigration : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPost("/field-migrations/{field}/run", HandleAsync)
            .WithName("Content_RunFieldMigration")
            .WithSummary("Migrate the tenant's values of a field to its newest version (a dry run first; it stops on problems).");

    private static async Task<Results<Ok<FieldMigrationRunReport>, ProblemHttpResult>> HandleAsync(string field, ISender sender, CancellationToken ct) =>
        (await sender.Send(new RunFieldMigrationCommand(field), ct)).ToOkResult();
}
