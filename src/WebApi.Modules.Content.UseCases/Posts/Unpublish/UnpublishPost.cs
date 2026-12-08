using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Unpublish;

/// <summary>
/// Takes a post's live version down (unpublish, or a takedown). Needs the publish right on the post, like stopping a
/// schedule: no second pair of eyes (<see cref="PostAccess.RequirePublisherAsync"/>) to take something offline.
/// </summary>
/// <param name="Reason"><see cref="PostRemovalReasons.Unpublished"/> (the default) or <see cref="PostRemovalReasons.Takedown"/>.</param>
/// <param name="Note">Why, for the post's history.</param>
public sealed record UnpublishPostCommand(int Id, int Version, string? Reason = null, string? Note = null) : ICommand<Result<PostDetail>>;

public sealed class UnpublishPostHandler(PostChanges changes, PostAccess access) : ICommandHandler<UnpublishPostCommand, Result<PostDetail>>
{
    public async ValueTask<Result<PostDetail>> Handle(UnpublishPostCommand command, CancellationToken ct)
    {
        var reason = string.IsNullOrWhiteSpace(command.Reason) ? PostRemovalReasons.Unpublished : command.Reason.Trim();
        if (reason is not (PostRemovalReasons.Unpublished or PostRemovalReasons.Takedown))
            return Result<PostDetail>.Invalid(new ValidationError(
                Texts.T("The reason is '{0}' or '{1}'.", PostRemovalReasons.Unpublished, PostRemovalReasons.Takedown)));
        if (command.Note?.Trim().Length > Post.MaxNote)
            return Result<PostDetail>.Invalid(new ValidationError(Texts.T("A note is at most {0} characters.", Post.MaxNote)));

        return await changes.ChangeAsync(command.Id, command.Version, async post =>
        {
            var desk = await access.RequireAsync(ContentPermissions.Publish, post.Scopes, "unpublish in this category now", ct);
            if (!desk.IsSuccess) return desk;
            post.Unpublish(access.Me, reason, command.Note, access.Now);
            return Result.Success();
        }, ct);
    }
}
