namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Return;

public sealed class ReturnPostHandler(PostChanges changes, PostAccess access, AssignmentRights rights, WorkflowSwitch workflow)
    : ICommandHandler<ReturnPostCommand, Result<PostDetail>>
{
    public async ValueTask<Result<PostDetail>> Handle(ReturnPostCommand command, CancellationToken ct) =>
        await changes.ChangeAsync(command.Id, command.Version, async post =>
        {
            var allowed = await rights.RequireReturnAsync(post, ct);
            if (!allowed.IsSuccess) return allowed;
            var manual = await workflow.RequireManualAsync(post, "return", ct);
            if (!manual.IsSuccess) return manual;
            post.Return(access.Me, command.Reason, access.Now);
            return Result.Success();
            // A reviewer who returns a post no longer sees it afterwards: still answer with what they did.
        }, ct, showResult: true);
}
