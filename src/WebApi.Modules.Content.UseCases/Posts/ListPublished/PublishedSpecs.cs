using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.ListPublished;

/// <summary>The posts with a live version under a URL prefix (any, or the one named).</summary>
public sealed class PublishedCountSpec : Specification<Post>
{
    public PublishedCountSpec(string? prefix)
    {
        Query.Where(p => p.PublishedAt != null && p.PublishedUrlPrefix != null);
        if (prefix is not null) Query.Where(p => p.PublishedUrlPrefix == prefix);
    }
}

/// <summary>One page of them, oldest first.</summary>
public sealed class PublishedPageSpec : Specification<Post>
{
    public PublishedPageSpec(string? prefix, int skip, int take)
    {
        Query.Where(p => p.PublishedAt != null && p.PublishedUrlPrefix != null);
        if (prefix is not null) Query.Where(p => p.PublishedUrlPrefix == prefix);
        Query.OrderBy(p => p.Id).Skip(skip).Take(take).AsNoTracking();
    }
}
