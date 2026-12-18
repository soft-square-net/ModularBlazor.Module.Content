using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Assign;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.AutoAssign;

/// <summary>
/// Picks the editor, then runs the ordinary assignment (<see cref="AssignPostCommand"/>) through the mediator. The
/// candidates are the holders of content.review on an active shift grant that covers the post. The choice is by the
/// post's id, so one post goes to the same candidate while the set is unchanged. The assignment derives the shift from
/// the grant, as a manual assignment does.
/// </summary>
public sealed class AutoAssignPostHandler(IReadRepository<Post> reader, PostAccess access, IGrantStore grants, ISender sender)
    : ICommandHandler<AutoAssignPostCommand, Result<PostDetail>>
{
    public async ValueTask<Result<PostDetail>> Handle(AutoAssignPostCommand command, CancellationToken ct)
    {
        var id = command.Id;
        var post = await reader.FirstOrDefaultAsync(new PostByIdSpec(id), ct);
        if (post is null) return PostDetails.NotFound(id);
        if (post.State != PostState.Accepted)
            return Result<PostDetail>.Conflict("The work is no longer waiting for assignment.");

        var allowed = await access.RequireAsync(ContentPermissions.Assign, post.Scopes, "auto-assign in this category", ct);
        if (!allowed.IsSuccess) return allowed.As<PostDetail>();

        var assignee = Pick(post, await grants.ListAsync(ct: ct), access.Now);
        if (assignee is null)
            return Result<PostDetail>.Forbidden("There is no eligible editor on an active shift for this category.");

        return await sender.Send(new AssignPostCommand(id, post.Version, assignee), ct);
    }

    /// <summary>
    /// The editor a post goes to, or null when none is eligible: the holders of content.review on an active shift grant
    /// that covers the post, other than its owner, ordered by user id. The post's id picks one of them.
    /// </summary>
    public static string? Pick(Post post, IEnumerable<AccessGrant> grants, DateTimeOffset now)
    {
        var candidates = grants
            .Where(g => g.Permission == ContentPermissions.Review && g.Source.StartsWith(ReviewShifts.ShiftSource, StringComparison.Ordinal)
                        && g.Source.Length > ReviewShifts.ShiftSource.Length && g.IsActiveAt(now)
                        && g.Covers(post.Scopes) && g.UserId != post.OwnerId)
            .Select(g => g.UserId)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(u => u, StringComparer.Ordinal)
            .ToArray();
        return candidates.Length == 0 ? null : candidates[(int)((uint)post.Id % (uint)candidates.Length)];
    }
}
