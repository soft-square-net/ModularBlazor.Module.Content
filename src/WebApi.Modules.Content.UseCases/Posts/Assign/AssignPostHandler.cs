using soft.square.net.WebApi.Modules.Content.Core;
namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Assign;

public sealed class AssignPostHandler(PostChanges changes, PostAccess access, AssignmentRights rights, ReviewShifts shifts, WorkflowSwitch workflow)
    : ICommandHandler<AssignPostCommand, Result<PostDetail>>
{
    public async ValueTask<Result<PostDetail>> Handle(AssignPostCommand command, CancellationToken ct) =>
        await changes.ChangeAsync(command.Id, command.Version, async post =>
        {
            var manager = await rights.RequireAssignAsync(post, ct);
            if (!manager.IsSuccess) return manager;
            var manual = await workflow.RequireManualAsync(post, "assign", ct);
            if (!manual.IsSuccess) return manual;
            if (string.IsNullOrWhiteSpace(command.AssigneeId)) return Result.Invalid(new ValidationError(nameof(command.AssigneeId), Texts.T("Name a reviewer.")));
            if (!await access.UserHasAsync(command.AssigneeId, ContentPermissions.Review, post.Scopes, ct))
                return Result.Conflict(Texts.T("'{0}' does not hold the review right for this post now (is their shift running?).", command.AssigneeId));
            post.Assign(access.Me, command.AssigneeId, access.Now,
                await shifts.OfReviewAsync(command.AssigneeId, post.Scopes, post.AcceptedShiftId, ct));
            return Result.Success();
        }, ct);
}
