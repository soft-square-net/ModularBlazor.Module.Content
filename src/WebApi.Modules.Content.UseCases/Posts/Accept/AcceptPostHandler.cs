namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Accept;

public sealed class AcceptPostHandler(PostChanges changes, PostAccess access, AssignmentRights rights, WorkflowSwitch workflow)
    : ICommandHandler<AcceptPostCommand, Result<PostDetail>>
{
    public async ValueTask<Result<PostDetail>> Handle(AcceptPostCommand command, CancellationToken ct) =>
        await changes.ChangeAsync(command.Id, command.Version, async post =>
        {
            var manager = await rights.RequireAcceptAsync(post, ct);
            if (!manager.IsSuccess) return manager;
            var manual = await workflow.RequireManualAsync(post, "accept", ct);
            if (!manual.IsSuccess) return manual;
            post.Accept(access.Me, command.ShiftId, access.Now);
            return Result.Success();
        }, ct);
}
