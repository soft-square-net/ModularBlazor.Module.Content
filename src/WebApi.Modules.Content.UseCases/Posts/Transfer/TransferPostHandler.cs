namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Transfer;

public sealed class TransferPostHandler(PostChanges changes, PostAccess access, AssignmentRights rights, WorkflowSwitch workflow)
    : ICommandHandler<TransferPostCommand, Result<PostDetail>>
{
    public async ValueTask<Result<PostDetail>> Handle(TransferPostCommand command, CancellationToken ct) =>
        await changes.ChangeAsync(command.Id, command.Version, async post =>
        {
            var allowed = await rights.RequireAsync(post,
                () => access.RequireAsync(ContentPermissions.Transfer, post.Scopes, "hand over work in this category now", ct), ct);
            if (!allowed.IsSuccess) return allowed;
            var manual = await workflow.RequireManualAsync(post, "hand over", ct);
            if (!manual.IsSuccess) return manual;
            post.Transfer(access.Me, command.FromShift, access.Now);
            return Result.Success();
        }, ct);
}
