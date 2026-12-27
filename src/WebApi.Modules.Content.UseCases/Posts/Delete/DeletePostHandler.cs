using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Delete;

/// <summary>Delete a post for good: only a draft (or one sent back) that never went out, by its owner or the desk.</summary>
public sealed record DeletePostCommand(int Id, int Version) : ICommand<Result>;

public sealed class DeletePostHandler(IRepository<Post> posts, PostAccess access, WorkflowSwitch workflow)
    : ICommandHandler<DeletePostCommand, Result>
{
    public async ValueTask<Result> Handle(DeletePostCommand command, CancellationToken ct)
    {
        var post = await posts.FirstOrDefaultAsync(new PostByIdSpec(command.Id), ct);
        if (post is null || !(post.OwnerId == access.Me || await access.SeesAsync(post.Scopes, ct)))
            return Result.NotFound(Texts.T("Post {0} was not found.", command.Id));
        if (post.Version != command.Version)
            return Result.Conflict(Texts.T("Post {0} is at version {1}, not {2}; reload it and try again.", command.Id, post.Version, command.Version));
        if (post.OwnerId != access.Me)
        {
            var desk = await access.RequireAsync(ContentPermissions.Publish, post.Scopes, "delete this post", ct);
            if (!desk.IsSuccess) return desk;
        }
        if (!post.CanBeDeleted || await workflow.OwnsAsync(post, ct))
            return Result.Conflict(Texts.T("Only a draft that was never published can be deleted."));
        post.Delete(access.Me, access.Now);
        await posts.DeleteAsync(post, ct);
        return Result.Success();
    }
}
