using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.ListPublished;

/// <summary>
/// The published posts that have an address, a page at a time in a stable order (oldest post first), for a sitemap.
/// Anonymous: only published data. <paramref name="Prefix"/> narrows to one URL prefix.
/// </summary>
public sealed record ListPublishedQuery(int Page = 1, int PageSize = ListPublishedQuery.DefaultPageSize, string? Prefix = null)
    : IQuery<Result<PublishedPage>>
{
    public const int DefaultPageSize = 100;
    public const int MaxPageSize = 500;
}

public sealed record PublishedPage(int Page, int PageSize, int Total, IReadOnlyList<PublishedListItem> Items);

/// <summary>One published post: where it is, and when what readers get last changed.</summary>
public sealed record PublishedListItem(string PublicId, string PostKind, string Title, string UrlPrefix, string CanonicalPath,
    IReadOnlyList<PublishedAddress> Addresses, IReadOnlyList<string> Languages, DateTimeOffset PublishedAt, DateTimeOffset UpdatedAt);

/// <summary>A live address in one culture; no culture for a post without slugs.</summary>
public sealed record PublishedAddress(string? Culture, string Path);

public sealed class ListPublishedHandler(IReadRepository<Post> reader) : IQueryHandler<ListPublishedQuery, Result<PublishedPage>>
{
    public async ValueTask<Result<PublishedPage>> Handle(ListPublishedQuery query, CancellationToken ct)
    {
        if (query.Page < 1 || query.PageSize is < 1 or > ListPublishedQuery.MaxPageSize)
            return Result<PublishedPage>.Invalid(new ValidationError(
                $"The page starts at 1 and has 1 to {ListPublishedQuery.MaxPageSize} posts."));
        var prefix = string.IsNullOrWhiteSpace(query.Prefix) ? null : query.Prefix.Trim().Trim('/');
        var total = await reader.CountAsync(new PublishedCountSpec(prefix), ct);
        var skip = (long)(query.Page - 1) * query.PageSize;
        var rows = skip >= total ? [] : await reader.ListAsync(new PublishedPageSpec(prefix, (int)skip, query.PageSize), ct);
        return new PublishedPage(query.Page, query.PageSize, total, rows.Select(Item).ToList());
    }

    private static PublishedListItem Item(Post post)
    {
        var live = post.Addresses.Where(a => a.IsLive).OrderBy(a => a.Culture, StringComparer.Ordinal)
            .Select(a => new PublishedAddress(a.Culture == PostAddress.NoCulture ? null : a.Culture, a.Path)).ToList();
        return new PublishedListItem(post.StablePublicId, post.PostKind, post.PublishedTitle ?? post.Title, post.PublishedUrlPrefix!,
            post.CanonicalPath()!, live, post.PublishedTranslations.Select(t => t.Language).ToList(), post.PublishedAt!.Value,
            post.PublishedUpdatedAt ?? post.PublishedAt!.Value);
    }
}
