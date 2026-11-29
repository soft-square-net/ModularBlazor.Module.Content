namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Submit;

public sealed class SubmitPostHandler(PostChanges changes, PostAccess access, WorkflowSwitch workflow)
    : ICommandHandler<SubmitPostCommand, Result<PostDetail>>
{
    public async ValueTask<Result<PostDetail>> Handle(SubmitPostCommand command, CancellationToken ct) =>
        await changes.ChangeAsync(command.Id, command.Version, async post =>
        {
            if (post.OwnerId == access.Me) // anyone else gets the aggregate's refusal
            {
                var manual = await workflow.RequireManualAsync(post, "submit", ct);
                if (!manual.IsSuccess) return manual;
            }
            post.Submit(access.Me, access.Now);
            return Result.Success();
        }, ct);
}
