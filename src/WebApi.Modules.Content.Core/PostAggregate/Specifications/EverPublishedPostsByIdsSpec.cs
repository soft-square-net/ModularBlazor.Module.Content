namespace soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;

/// <summary>
/// The Posts among these ids that were ever published, live or not (what a post reference may name, as the
/// <c>content.posts</c> lookup resolves them), untracked, with their addresses.
/// </summary>
public sealed class EverPublishedPostsByIdsSpec : Specification<Post>
{
    public EverPublishedPostsByIdsSpec(IReadOnlyCollection<int> ids) =>
        Query.Where(p => p.FirstPublishedAt != null && ids.Contains(p.Id)).AsNoTracking();
}
