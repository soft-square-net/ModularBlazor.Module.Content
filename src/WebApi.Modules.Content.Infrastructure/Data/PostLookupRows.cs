using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data;

/// <summary>
/// One post as the <c>content.posts</c> lookup reads it: a projection over the public lists' index
/// (<see cref="PostListing"/>) and the post, so search, filters, order and paging run in SQL on indexed tables.
/// </summary>
public sealed class PostLookupRow
{
    /// <summary>The key: the post id, the value a reference stores.</summary>
    public int Id { get; init; }

    /// <summary>The id of the post's public address (never changes).</summary>
    public string PublicId { get; init; } = "";

    /// <summary>The live headline; for a post that is not live any more, the last one readers got.</summary>
    public string Title { get; init; } = "";

    /// <summary>Its kind (<c>article</c>, ...), the key DynamicFields' <c>dynamicfields.post-kinds</c> lists.</summary>
    public string Kind { get; init; } = "";

    /// <summary>Its primary category, a key of <c>content.categories</c>.</summary>
    public string CategoryId { get; init; } = "";

    /// <summary>The language it was written in (its subfolder segment, lower case); null while the backfill has not listed it again.</summary>
    public string? Language { get; init; }

    /// <summary>The day it first went live: the date of its news addresses, which a correction does not move.</summary>
    public DateTimeOffset PublishedAt { get; init; }

    /// <summary>False for a post that was published once and is not live any more (unpublished or taken down).</summary>
    public bool Live { get; init; }
}

/// <summary>The two sources of the <c>content.posts</c> lookup.</summary>
public static class PostLookupRows
{
    /// <summary>
    /// The live posts: what a search, a query and a picker list. Rooted at <see cref="PostListing"/> (one row per live post,
    /// indexed by date and by language), joined to the post by its key.
    /// </summary>
    public static IQueryable<PostLookupRow> Live(ContentDbContext db) =>
        from listing in db.PostListings.AsNoTracking()
        join post in db.Posts.AsNoTracking() on listing.PostId equals post.Id
        select new PostLookupRow
        {
            Id = post.Id,
            PublicId = post.PublicId,
            Title = post.PublishedTitle ?? post.Title,
            Kind = post.PostKind,
            CategoryId = post.PrimaryCategoryId,
            Language = listing.Language,
            PublishedAt = listing.SortAt,
            Live = true
        };

    /// <summary>
    /// Every post that was ever published, live or not: what resolving keys reads, so a stored reference to a post that
    /// was unpublished or taken down keeps its text (marked as gone) instead of failing. Its text is the last headline
    /// readers got (its last published revision), else its public id; never the working title, which readers never saw.
    /// A post never published is not here.
    /// </summary>
    public static IQueryable<PostLookupRow> EverPublished(ContentDbContext db) =>
        from post in db.Posts.AsNoTracking()
        where post.FirstPublishedAt != null
        let listed = db.PostListings.Any(l => l.PostId == post.Id)
        select new PostLookupRow
        {
            Id = post.Id,
            PublicId = post.PublicId,
            Title = post.PublishedTitle
                    ?? db.PostRevisions.Where(r => r.PostId == post.Id && r.Kind == PostRevision.Published)
                        .OrderByDescending(r => r.Revision).Select(r => r.Title).FirstOrDefault()
                    ?? post.PublicId,
            Kind = post.PostKind,
            CategoryId = post.PrimaryCategoryId,
            Language = db.PostListings.Where(l => l.PostId == post.Id).Select(l => l.Language).FirstOrDefault(),
            PublishedAt = post.FirstPublishedAt!.Value,
            Live = listed
        };
}
