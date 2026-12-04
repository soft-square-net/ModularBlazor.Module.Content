using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

/// <summary>
/// The pages of a post's child contents (<c>RenderSources.Links</c>, by node id): a shared content's page is the live page
/// of the post it was written for (<see cref="ContentItem.OriginPostId"/>), in the page's language when that post has an
/// address in it. A content written for this post, one with no origin, or one whose origin is not live has no page of its
/// own: it is part of this one.
/// </summary>
public sealed class ChildPages(IReadRepository<ContentItem> contents, IReadRepository<Post> posts)
{
    private const string Legacy = "legacy-";

    /// <param name="post">The post being rendered (its working contents, or the ones its live version pinned).</param>
    /// <param name="root">The tree being rendered: only its children are looked up.</param>
    /// <param name="cultures">The page's language and its parents, the order a child's address is picked in.</param>
    /// <param name="site">The site's base address; without one there are no pages to link to.</param>
    public async Task<IReadOnlyDictionary<string, string>?> LinksAsync(Post post, RenderContent root, IReadOnlyList<string> cultures,
        string site, bool working, CancellationToken ct)
    {
        site = site.TrimEnd('/');
        var nodes = (root.Children ?? []).Select(c => c.NodeId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var ids = (working ? post.ContentLinks.Select(c => c.ContentId) : post.PublishedPins.Select(p => p.ContentId)).Distinct().ToList();
        if (site.Length == 0 || nodes.Count == 0 || ids.Count == 0) return null;

        var origins = (await contents.ListAsync(new ContentsByIdsSpec(ids), ct) ?? [])
            .Where(c => nodes.Contains(c.NodeId) && !string.IsNullOrWhiteSpace(c.OriginPostId) && c.OriginPostId != post.StablePublicId)
            .GroupBy(c => c.NodeId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().OriginPostId!, StringComparer.Ordinal);
        if (origins.Count == 0) return null;

        var publicIds = new HashSet<string>(StringComparer.Ordinal);
        var legacyIds = new HashSet<int>();
        foreach (var origin in origins.Values)
            if (origin.StartsWith(Legacy, StringComparison.Ordinal) && int.TryParse(origin.AsSpan(Legacy.Length), out var id)) legacyIds.Add(id);
            else publicIds.Add(origin);

        var live = (await posts.ListAsync(new PublishedPostsByPublicIdsSpec(publicIds, legacyIds), ct) ?? [])
            .Select(p => (p.StablePublicId, Path: PageIn(p, cultures)))
            .Where(p => p.Path is not null)
            .GroupBy(p => p.StablePublicId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => site + g.First().Path, StringComparer.Ordinal);

        var links = origins.Where(o => live.ContainsKey(o.Value)).ToDictionary(o => o.Key, o => live[o.Value], StringComparer.Ordinal);
        return links.Count == 0 ? null : links;
    }

    /// <summary>The post's site path in the page's language when it is published in it (or a parent), else in its own.</summary>
    private static string? PageIn(Post post, IReadOnlyList<string> cultures)
    {
        var original = SitePaths.Original(post);
        var languages = SitePaths.Languages(post, original);
        var language = cultures.Select(c => SitePaths.Match(c, languages)).FirstOrDefault(l => l is not null) ?? original;
        return SitePaths.Path(post, language, original);
    }
}
