using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.UnpublishAt;

/// <summary>
/// Sets, or with null clears, the time the clock takes a post's live version down (an offer that ends). Needs the publish
/// right on the post, like taking it down by hand. It is a note on the post: its version does not change.
/// </summary>
public sealed record SetUnpublishAtCommand(int Id, int Version, DateTimeOffset? UnpublishAt) : ICommand<Result<PostDetail>>;

public sealed class SetUnpublishAtHandler(PostChanges changes, PostAccess access) : ICommandHandler<SetUnpublishAtCommand, Result<PostDetail>>
{
    public async ValueTask<Result<PostDetail>> Handle(SetUnpublishAtCommand command, CancellationToken ct) =>
        await changes.ChangeAsync(command.Id, command.Version, async post =>
        {
            var desk = await access.RequireAsync(ContentPermissions.Publish, post.Scopes, "set when a post comes down in this category", ct);
            if (!desk.IsSuccess) return desk;
            post.SetUnpublishAt(access.Me, command.UnpublishAt, access.Now);
            return Result.Success();
        }, ct);
}
