using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using soft.square.net.WebApi.Contracts.Runs;
using soft.square.net.WebApi.Modules.Content.UseCases.Live;
using soft.square.net.WebApi.Modules.Content.UseCases.Workflow;
using soft.square.net.WebApi.Modules.Content.Web.Extensions;

namespace soft.square.net.WebApi.Modules.Content.Web.Workflow;

/// <summary>Who reads the workflow's settings: a holder of any content permission that works on posts, the engine among them.</summary>
internal static class WorkflowReaders
{
    public static readonly string[] Permissions = [.. PostLive.Permissions, ContentPermissions.Review];
}

/// <summary>The body of <see cref="SetSettings"/>.</summary>
public sealed record WorkflowSwitchSetting(bool CommandsOnly);

/// <summary>The body of the processing-time routes: whole minutes, or null to say nothing here.</summary>
public sealed record ProcessingTimeSetting(int? Minutes);

/// <summary>GET /workflow-settings: whether the tenant's posts of workflow runs move only through the workflow commands.</summary>
public sealed class GetSettings : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/workflow-settings", async (ISender sender, CancellationToken ct) =>
                (await sender.Send(new GetWorkflowSettingsQuery(), ct)).ToOkResult())
            .RequirePermission(WorkflowReaders.Permissions)
            .WithName("Content_GetWorkflowSettings");
}

/// <summary>PUT /workflow-settings: turn the workflow commands on or off (a tenant admin).</summary>
public sealed class SetSettings : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPut("/workflow-settings", async (WorkflowSwitchSetting r, ISender sender, CancellationToken ct) =>
                (await sender.Send(new SetWorkflowSettingsCommand(r.CommandsOnly), ct)).ToOkResult())
            .RequirePermission(PlatformPermissions.GrantsManage)
            .WithName("Content_SetWorkflowSettings")
            .WithSummary("Turn the workflow commands on or off (a tenant admin). Turning them off releases every content lock.");
}

/// <summary>POST /posts/{id}/workflow/commands: one command of the post's workflow run (the workflow engine only).</summary>
public sealed class RunCommand : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPost("/posts/{id:int}/workflow/commands", async (int id, WorkflowCommand command, ISender sender, CancellationToken ct) =>
                (await sender.Send(new RunWorkflowCommand(id, command), ct)).ToOkResult())
            .RequirePermission(ContentPermissions.UnitAssign)
            .WithName("Content_RunWorkflowCommand")
            .WithSummary("One command of the post's workflow run: idempotent by commandId, with the expected version.")
            .WithDescription("Only the workflow engine's service client. runId and pressId must be the post's. A command with a " +
                             "`decision` checks that person's right as if they took the step; set-state, schedule, unschedule and " +
                             "unpublish need one. 409 while the tenant's workflow commands are off or the version is old.")
            .ProducesValidationFailure();
}

/// <summary>GET /presses/{pressId}/processing-times: the press's processing time and its sections' own.</summary>
public sealed class GetProcessingTimes : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/presses/{pressId}/processing-times", async (string pressId, ISender sender, CancellationToken ct) =>
                (await sender.Send(new GetProcessingTimesQuery(pressId), ct)).ToOkResult())
            .RequirePermission(WorkflowReaders.Permissions)
            .WithName("Content_GetProcessingTimes");
}

/// <summary>PUT /presses/{pressId}/processing-time: set or clear the press's processing time (content.manage on the press).</summary>
public sealed class SetPressProcessingTime : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPut("/presses/{pressId}/processing-time",
                async Task<Results<NoContent, ProblemHttpResult>> (string pressId, ProcessingTimeSetting r, ISender sender, CancellationToken ct) =>
                {
                    var result = await sender.Send(new SetPressProcessingTimeCommand(pressId, r.Minutes), ct);
                    return result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
                })
            .RequirePermission(ContentPermissions.Manage)
            .WithName("Content_SetPressProcessingTime");
}

/// <summary>PUT /presses/{pressId}/sections/{unitId}/processing-time: a section's own time (the unit's manager).</summary>
public sealed class SetSectionProcessingTime : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPut("/presses/{pressId}/sections/{unitId:guid}/processing-time",
                async Task<Results<NoContent, ProblemHttpResult>> (string pressId, Guid unitId, ProcessingTimeSetting r, ISender sender,
                    CancellationToken ct) =>
                {
                    var result = await sender.Send(new SetSectionProcessingTimeCommand(pressId, unitId, r.Minutes), ct);
                    return result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
                })
            .WithName("Content_SetSectionProcessingTime")
            .WithSummary("Set or clear a section's own processing time on a press (the unit's manager: org.units.manage on it).");
}

/// <summary>GET /processing-times/resolve: how long a task of this press and section gets.</summary>
public sealed class ResolveProcessingTime : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/processing-times/resolve", async (string pressId, Guid? unitId, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ResolveProcessingTimeQuery(pressId, unitId), ct)).ToOkResult())
            .RequirePermission(WorkflowReaders.Permissions)
            .WithName("Content_ResolveProcessingTime")
            .WithSummary("The section's time on this press, else the press's, else the system default.");
}

/// <summary>
/// GET /run-records/{type}/{id}/runs/{runId}: the platform's run-record check (<see cref="IRunRecordAccess"/>). 204 only when
/// the caller may see the record as Content's pages decide it and the record's stored run is that one; else 404.
/// </summary>
public sealed class RunRecord : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/" + IRunRecordAccess.Route,
                async Task<Results<NoContent, NotFound>> (string type, string id, string runId, ISender sender, CancellationToken ct) =>
                    await sender.Send(new MayViewRunQuery(type, id, runId), ct) ? TypedResults.NoContent() : TypedResults.NotFound())
            .ExcludeFromDescription(); // the platform's check, not part of the module's client
}
