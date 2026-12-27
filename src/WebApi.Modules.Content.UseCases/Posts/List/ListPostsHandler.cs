using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.List;

public sealed class ListPostsHandler(IReadRepository<Post> reader, PostAccess access, TimeProvider clock)
    : IQueryHandler<ListPostsQuery, Result<IReadOnlyList<PostSummary>>>
{
    /// <summary>How long a post may wait for someone before the Desk is told.</summary>
    public static readonly TimeSpan StuckAfter = TimeSpan.FromHours(4);

    public async ValueTask<Result<IReadOnlyList<PostSummary>>> Handle(ListPostsQuery query, CancellationToken ct)
    {
        var me = access.Me;
        switch (query.View)
        {
            case PostView.Mine:
                return await reader.ListAsync(new PostListSpec(a => a.OwnerId == me), ct);
            case PostView.Review:
                return await reader.ListAsync(new PostListSpec(a => a.AssigneeId == me && a.State == PostState.InReview), ct);
            case PostView.Queue:
            {
                var scope = await access.ScopeFilterAsync([ContentPermissions.Accept, ContentPermissions.Assign], ct);
                return scope is null ? [] : await reader.ListAsync(new PostListSpec(
                    a => a.State == PostState.Submitted || a.State == PostState.Accepted, scope), ct);
            }
            case PostView.Corrections:
            {
                var scope = await access.ScopeFilterAsync([ContentPermissions.Publish], ct);
                return scope is null ? [] : await reader.ListAsync(new PostListSpec(
                    a => a.CorrectionAskedAt != null && a.CorrectionDeclinedAt == null, scope), ct);
            }
            case PostView.Stuck:
            {
                // Posts nobody has touched for a while while they wait for a person: unaccepted, unreviewed or unpublished.
                var scope = await access.ScopeFilterAsync([ContentPermissions.Publish], ct);
                var before = clock.GetUtcNow() - StuckAfter;
                return scope is null ? [] : await reader.ListAsync(new PostListSpec(
                    a => (a.State == PostState.Submitted || a.State == PostState.Accepted || a.State == PostState.InReview
                          || a.State == PostState.Approved || a.State == PostState.AwaitingDeskReapproval) && a.UpdatedAt < before, scope), ct);
            }
            default:
            {
                var scope = await access.ScopeFilterAsync([ContentPermissions.Publish], ct);
                return scope is null ? [] : await reader.ListAsync(new PostListSpec(
                    a => a.State == PostState.Approved || a.State == PostState.Scheduled || a.State == PostState.AwaitingDeskReapproval, scope), ct);
            }
        }
    }
}
