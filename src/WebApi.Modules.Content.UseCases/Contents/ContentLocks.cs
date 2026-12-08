using soft.square.net.WebApi.Modules.Content.Core;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Content.Core.Common;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Workflow;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Contents;

/// <summary>
/// A content's lock as the caller sees it: who holds it, for which run, since when, and until when without more activity.
/// <see cref="Mine"/>: the caller holds it; <see cref="CanForce"/>: they may take it away from its holder.
/// </summary>
public sealed record ContentLockDto(string HolderId, string RunId, DateTimeOffset Since, DateTimeOffset ExpiresAt, bool Mine, bool CanForce);

/// <summary>
/// The answer of the lock routes. <see cref="Applies"/>: the content is one a workflow run locks (the tenant's workflow
/// commands are on and a post of a live run uses it); <see cref="Lock"/>: the lock that holds now, if any.
/// </summary>
public sealed record ContentLockState(bool Applies, ContentLockDto? Lock);

/// <summary>Who manages an Organization unit: Organization gives its managers this right on the unit.</summary>
public static class UnitManagers
{
    public const string Permission = "org.units.manage";
}

/// <summary>The locks as the caller may see and force them. None while the tenant's workflow commands are off.</summary>
public sealed class ContentLockViews(PostAccess access, WorkflowSwitch workflow)
{
    public async Task<ContentLockDto?> ViewAsync(ContentItem content, CancellationToken ct)
    {
        if (content.ActiveLock(access.Now) is not { } held || !await workflow.OnAsync(ct)) return null;
        var mine = held.HolderId == access.Me;
        return new ContentLockDto(held.HolderId, held.RunId, held.Since, held.ExpiresAt, mine, !mine && await CanForceAsync(content, ct));
    }

    /// <summary>The views of the locked ones among these contents.</summary>
    public async Task<IReadOnlyDictionary<Guid, ContentLockDto>> ViewsAsync(IEnumerable<ContentItem> contents, CancellationToken ct)
    {
        var views = new Dictionary<Guid, ContentLockDto>();
        foreach (var content in contents)
            if (await ViewAsync(content, ct) is { } view) views[content.Id] = view;
        return views;
    }

    /// <summary>The manager of the content's unit (or of one above it), or a tenant admin.</summary>
    public async Task<bool> CanForceAsync(ContentItem content, CancellationToken ct)
    {
        string[] unit = [.. UnitPathRules.Scopes(content.UnitPath)];
        if (unit.Length > 0 && await access.HasAsync(UnitManagers.Permission, unit, ct)) return true;
        return (await access.RequireTenantWideAsync(PlatformPermissions.GrantsManage, Texts.T("tenant admin"), ct)).IsSuccess;
    }
}

/// <summary>
/// Take the lock of a content, when its assignee (or whoever the stage lets edit it) starts working on it: viewing takes
/// nothing. The run comes from the post, never from the caller. <see cref="PostId"/> names the post the work is for, when
/// several use the content.
/// </summary>
public sealed record TakeContentLockCommand(Guid Id, int? PostId = null) : ICommand<Result<ContentLockState>>;

public sealed class TakeContentLockHandler(IContentStore store, ContentAccess access, ContentPipelines pipelines, ContentLockViews views,
    WorkflowSwitch workflow, IOptions<ContentOptions> options) : ICommandHandler<TakeContentLockCommand, Result<ContentLockState>>
{
    public async ValueTask<Result<ContentLockState>> Handle(TakeContentLockCommand command, CancellationToken ct)
    {
        var content = (await store.ContentsAsync([command.Id], ct)).FirstOrDefault();
        if (content is null || !await access.SeesAsync(content, ct)) return Result<ContentLockState>.NotFound(Texts.T("Content {0} was not found.", command.Id));
        if (!await workflow.OnAsync(ct) || await store.LockingRunAsync(content.Id, content.OriginPostId, command.PostId, ct) is not { } runId)
            return new ContentLockState(false, null);
        var stage = ContentPipelines.StageOf(await pipelines.CurrentAsync(ct), content);
        var may = await access.RequireAsync(content, stage.Editors, $"work on this content in stage '{stage.Key}'", ct);
        if (!may.IsSuccess) return may.As<ContentLockState>();
        content.TakeLock(access.Me, runId, access.Now, options.Value.Locks.Timeout); // 409 while someone else holds it
        await store.SaveChangesAsync(ct); // the lock's stamp is a concurrency token: of two racing takes one gets 409
        return new ContentLockState(true, await views.ViewAsync(content, ct));
    }
}

/// <summary>The holder is still working: the lock lasts the full time again. 409 once it is lost.</summary>
public sealed record RefreshContentLockCommand(Guid Id) : ICommand<Result<ContentLockState>>;

public sealed class RefreshContentLockHandler(IContentStore store, ContentAccess access, ContentPipelines pipelines, ContentLockViews views,
    WorkflowSwitch workflow, IOptions<ContentOptions> options) : ICommandHandler<RefreshContentLockCommand, Result<ContentLockState>>
{
    public async ValueTask<Result<ContentLockState>> Handle(RefreshContentLockCommand command, CancellationToken ct)
    {
        var content = (await store.ContentsAsync([command.Id], ct)).FirstOrDefault();
        if (content is null || !await access.SeesAsync(content, ct)) return Result<ContentLockState>.NotFound(Texts.T("Content {0} was not found.", command.Id));
        if (!await workflow.OnAsync(ct)) return new ContentLockState(false, null);
        var stage = ContentPipelines.StageOf(await pipelines.CurrentAsync(ct), content);
        var may = await access.RequireAsync(content, stage.Editors, $"work on this content in stage '{stage.Key}'", ct);
        if (!may.IsSuccess) return may.As<ContentLockState>();
        content.RefreshLock(access.Me, access.Now, options.Value.Locks.Timeout);
        await store.SaveChangesAsync(ct);
        return new ContentLockState(true, await views.ViewAsync(content, ct));
    }
}

/// <summary>The holder gives the lock up. Fine when there is none.</summary>
public sealed record ReleaseContentLockCommand(Guid Id) : ICommand<Result<ContentLockState>>;

public sealed class ReleaseContentLockHandler(IContentStore store, ContentAccess access, ContentLockViews views, WorkflowSwitch workflow)
    : ICommandHandler<ReleaseContentLockCommand, Result<ContentLockState>>
{
    public async ValueTask<Result<ContentLockState>> Handle(ReleaseContentLockCommand command, CancellationToken ct)
    {
        var content = (await store.ContentsAsync([command.Id], ct)).FirstOrDefault();
        if (content is null || !await access.SeesAsync(content, ct)) return Result<ContentLockState>.NotFound(Texts.T("Content {0} was not found.", command.Id));
        if (content.ActiveLock(access.Now) is { } held)
        {
            if (held.HolderId != access.Me) return Result<ContentLockState>.Forbidden(Texts.T("Only the holder gives a lock up."));
            content.ReleaseLock(access.Me, "released", access.Now);
            await store.SaveChangesAsync(ct);
        }
        return new ContentLockState(await workflow.OnAsync(ct), await views.ViewAsync(content, ct));
    }
}

/// <summary>Take a lock away from its holder: the unit's manager or a tenant admin, with a reason kept in the history.</summary>
public sealed record ForceContentLockCommand(Guid Id, string? Reason) : ICommand<Result<ContentLockState>>;

public sealed class ForceContentLockHandler(IContentStore store, ContentAccess access, ContentLockViews views, WorkflowSwitch workflow)
    : ICommandHandler<ForceContentLockCommand, Result<ContentLockState>>
{
    public const int MaxReason = 500;

    public async ValueTask<Result<ContentLockState>> Handle(ForceContentLockCommand command, CancellationToken ct)
    {
        var reason = command.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > MaxReason)
            return Result<ContentLockState>.Invalid(new ValidationError(Texts.T("Say why (at most {0} characters).", MaxReason)));
        var content = (await store.ContentsAsync([command.Id], ct)).FirstOrDefault();
        if (content is null) return Result<ContentLockState>.NotFound(Texts.T("Content {0} was not found.", command.Id));
        if (!await views.CanForceAsync(content, ct))
            return await access.SeesAsync(content, ct)
                ? Result<ContentLockState>.Forbidden(Texts.T("Only the unit's manager or a tenant admin takes a lock away."))
                : Result<ContentLockState>.NotFound(Texts.T("Content {0} was not found.", command.Id));
        if (content.ActiveLock(access.Now) is null) return Result<ContentLockState>.Conflict(Texts.T("The content is not locked."));
        content.ReleaseLock(access.Me, $"forced: {reason}", access.Now);
        await store.SaveChangesAsync(ct);
        // The lock's state only: forcing a lock shows nothing of the content.
        return new ContentLockState(await workflow.OnAsync(ct), null);
    }
}
