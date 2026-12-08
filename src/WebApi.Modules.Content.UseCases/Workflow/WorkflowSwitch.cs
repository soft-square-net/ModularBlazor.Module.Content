using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.WorkflowAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Workflow;

/// <summary>
/// The tenant's workflow switch, read once per scope. While it is on, a post whose run is live belongs to the run: its state
/// moves only through the workflow commands (<see cref="RunWorkflowCommandHandler"/>), except taking its live version down.
/// Once the run is over (<see cref="Post.IsRunOver"/>), and while the switch is off, a post keeps the manual rules. While it
/// is off there are no commands and no locks.
/// </summary>
public sealed class WorkflowSwitch(IContentStore store)
{
    private bool? _on;

    public async Task<bool> OnAsync(CancellationToken ct) =>
        _on ??= (await store.WorkflowSettingsAsync(ct))?.CommandsOnly ?? false;

    /// <summary>Whether the post's workflow run alone moves it now.</summary>
    public async Task<bool> OwnsAsync(Post post, CancellationToken ct) => post.RunId is not null && !post.IsRunOver && await OnAsync(ct);

    /// <summary>The refusal of a manual step on a post its run owns; success on any other post.</summary>
    public async Task<Result> RequireManualAsync(Post post, string what, CancellationToken ct) =>
        await OwnsAsync(post, ct)
            ? Result.Conflict(Texts.T("Post {0} belongs to a workflow run: only the workflow may {1} it ", post.Id, what) +
                              Texts.T("(a published post can still be taken down with unpublish)."))
            : Result.Success();
}

/// <summary>The workflow switch as it is.</summary>
public sealed record WorkflowSettingsDto(bool CommandsOnly, string? UpdatedBy, DateTimeOffset? UpdatedAt);

public sealed record GetWorkflowSettingsQuery : IQuery<Result<WorkflowSettingsDto>>;

public sealed class GetWorkflowSettingsHandler(IContentStore store) : IQueryHandler<GetWorkflowSettingsQuery, Result<WorkflowSettingsDto>>
{
    public async ValueTask<Result<WorkflowSettingsDto>> Handle(GetWorkflowSettingsQuery query, CancellationToken ct) =>
        await store.WorkflowSettingsAsync(ct) is { } s
            ? new WorkflowSettingsDto(s.CommandsOnly, s.UpdatedBy, s.UpdatedAt)
            : new WorkflowSettingsDto(false, null, null);
}

/// <summary>
/// Turns the workflow switch on or off (a tenant admin). It is turned on once the workflows that send the commands are
/// installed. Turning it off releases every lock and gives the posts of runs back to the manual rules.
/// </summary>
public sealed record SetWorkflowSettingsCommand(bool CommandsOnly) : ICommand<Result<WorkflowSettingsDto>>;

public sealed class SetWorkflowSettingsHandler(IContentStore store, PostAccess access)
    : ICommandHandler<SetWorkflowSettingsCommand, Result<WorkflowSettingsDto>>
{
    public async ValueTask<Result<WorkflowSettingsDto>> Handle(SetWorkflowSettingsCommand command, CancellationToken ct)
    {
        var admin = await access.RequireTenantWideAsync(PlatformPermissions.GrantsManage,
            Texts.T("Only a tenant admin turns the workflow commands on or off."), ct);
        if (!admin.IsSuccess) return admin.As<WorkflowSettingsDto>();
        var settings = await store.WorkflowSettingsAsync(ct);
        if (settings is null) store.Add(settings = WorkflowSettings.Create(command.CommandsOnly, access.Me, access.Now));
        else settings.Set(command.CommandsOnly, access.Me, access.Now);
        if (!command.CommandsOnly)
            foreach (var content in await store.LockedAsync(ct))
                content.ReleaseLock(access.Me, "the workflow commands were switched off", access.Now);
        await store.SaveChangesAsync(ct);
        return new WorkflowSettingsDto(settings.CommandsOnly, settings.UpdatedBy, settings.UpdatedAt);
    }
}
