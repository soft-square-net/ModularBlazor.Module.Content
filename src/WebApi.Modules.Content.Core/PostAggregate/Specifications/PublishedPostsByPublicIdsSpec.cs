namespace soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;

/// <summary>
/// The live Posts among these permanent ids (<see cref="Post.StablePublicId"/>: public ids, and the ids of legacy posts that
/// have none), untracked, with their addresses (their pages).
/// </summary>
public sealed class PublishedPostsByPublicIdsSpec : Specification<Post>
{
    public PublishedPostsByPublicIdsSpec(IReadOnlyCollection<string> publicIds, IReadOnlyCollection<int> legacyIds) =>
        Query.Where(p => p.PublishedAt != null
                         && ((p.PublicId != "" && publicIds.Contains(p.PublicId)) || (p.PublicId == "" && legacyIds.Contains(p.Id))))
            .AsNoTracking();
}
