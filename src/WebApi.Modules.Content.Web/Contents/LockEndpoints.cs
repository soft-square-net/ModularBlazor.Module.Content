using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.Web.Extensions;

namespace soft.square.net.WebApi.Modules.Content.Web.Contents;

/// <summary>The body of <see cref="Lock"/>: the post the work is for, when several use the content.</summary>
public sealed record ContentLockRequest(int? PostId = null);

/// <summary>The body of <see cref="ForceUnlock"/>.</summary>
public sealed record ForceContentUnlock(string Reason);

/// <summary>POST /contents/{id}/lock: take the content's lock when starting to work on it (409 while someone else holds it).</summary>
public sealed class Lock : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPost("/contents/{id:guid}/lock", async (Guid id, ContentLockRequest r, ISender sender, CancellationToken ct) =>
                (await sender.Send(new TakeContentLockCommand(id, r.PostId), ct)).ToOkResult())
            .WithName("Content_LockContent")
            .WithSummary("Take the content's lock to work on it. `applies` is false where no workflow run locks it.");
}

/// <summary>POST /contents/{id}/lock/refresh: the holder is still working (409 once the lock is lost).</summary>
public sealed class RefreshLock : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPost("/contents/{id:guid}/lock/refresh", async (Guid id, ISender sender, CancellationToken ct) =>
                (await sender.Send(new RefreshContentLockCommand(id), ct)).ToOkResult())
            .WithName("Content_RefreshContentLock");
}

/// <summary>DELETE /contents/{id}/lock: the holder gives the lock up.</summary>
public sealed class Unlock : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapDelete("/contents/{id:guid}/lock", async (Guid id, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ReleaseContentLockCommand(id), ct)).ToOkResult())
            .WithName("Content_UnlockContent");
}

/// <summary>POST /contents/{id}/lock/force: the unit's manager or a tenant admin takes the lock away, saying why.</summary>
public sealed class ForceUnlock : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPost("/contents/{id:guid}/lock/force", async (Guid id, ForceContentUnlock r, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ForceContentLockCommand(id, r.Reason), ct)).ToOkResult())
            .WithName("Content_ForceUnlockContent")
            .WithSummary("Take a content's lock away from its holder (the unit's manager or a tenant admin), with a reason.");
}
