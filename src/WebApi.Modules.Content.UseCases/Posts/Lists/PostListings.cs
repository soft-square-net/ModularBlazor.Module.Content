using System.Text.Json;
using Microsoft.Extensions.Logging;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Modules.Content.Core.AuthorAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Lists;

/// <summary>What a public list is narrowed to: a language (its subfolder segment), and a section term, a concept or a post kind.</summary>
public sealed record ListingFilter(string Language, int? TermId = null, string? ConceptId = null, IReadOnlyList<string>? AuthorKeys = null, string? PostKind = null);

/// <summary>One page of a list: how many posts it has in all, and the ids of this page's, newest first.</summary>
public sealed record ListingPage(int Total, IReadOnlyList<int> PostIds);

/// <summary>
/// The public lists' index (<see cref="PostListing"/>, its languages and concepts), over the module's database.
/// <see cref="SyncAsync"/> and <see cref="RemoveAsync"/> add to the caller's save; <see cref="IndexConceptsAsync"/> saves.
/// </summary>
public interface IPostListings
{
    /// <summary>The post is live: its row, its languages (lower case, as the subfolders have them) and its date.</summary>
    /// <param name="newValues">Its values may have changed (a new version): its concepts are read again.</param>
    Task SyncAsync(int postId, IReadOnlyCollection<string> languages, DateTimeOffset sortAt, bool newValues, CancellationToken ct);

    /// <summary>The post is not live any more: it leaves every list.</summary>
    Task RemoveAsync(int postId, CancellationToken ct);

    /// <summary>The posts whose concepts are not those of their live version yet, oldest listing first.</summary>
    Task<IReadOnlyList<int>> UnindexedAsync(int take, CancellationToken ct);

    /// <summary>Replaces the post's concepts and marks them as its live version's; saves. False when another save got there first.</summary>
    Task<bool> IndexConceptsAsync(int postId, IReadOnlyCollection<string> conceptIds, CancellationToken ct);

    /// <summary>The posts whose bylines are not those of their live version yet, oldest listing first.</summary>
    Task<IReadOnlyList<int>> UnindexedAuthorsAsync(int take, CancellationToken ct);

    /// <summary>As <see cref="IndexConceptsAsync"/>, for the post's bylines (<see cref="PostListingAuthor"/> keys).</summary>
    Task<bool> IndexAuthorsAsync(int postId, IReadOnlyCollection<string> authorKeys, CancellationToken ct);

    /// <summary>One page of the posts listed under the filter, newest first (then the newest post).</summary>
    Task<ListingPage> PageAsync(ListingFilter filter, int skip, int take, CancellationToken ct);
}

/// <summary>
/// Keeps the public lists in the same save as every change of what readers get (<see cref="PostLiveChanged"/>): a post that
/// goes live, gets a new version or translations is listed in each of its languages (<see cref="SitePaths.Languages"/>)
/// by the day it first went live; one taken down leaves every list.
/// </summary>
public sealed class PostListingWriter(IPostListings listings) : IDomainEventHandler<PostLiveChanged>
{
    public async Task HandleAsync(PostLiveChanged change, CancellationToken ct)
    {
        var post = change.Post;
        if (post.Id <= 0) return; // not saved yet (the backfill lists it)
        if (change.Change == PostLiveChange.Removed || post.PublishedAt is not { } publishedAt || string.IsNullOrWhiteSpace(post.PublishedUrlPrefix))
        {
            await listings.RemoveAsync(post.Id, ct);
            return;
        }
        await listings.SyncAsync(post.Id, Languages(post), post.FirstPublishedAt ?? publishedAt,
            // Translations too: a translated text may link to concepts the original does not.
            newValues: change.Change is PostLiveChange.Published or PostLiveChange.Republished or PostLiveChange.Translations, ct);
    }

    /// <summary>The post's languages as the lists hold them: its subfolder segments.</summary>
    public static IReadOnlyList<string> Languages(Post post) =>
        [.. SitePaths.Languages(post, SitePaths.Original(post)).Select(SitePaths.Segment).Distinct(StringComparer.Ordinal)];
}

/// <summary>
/// Fills the concepts of listed posts whose live version has not been read yet: the ids its Keyword values name (root and
/// children, at most <see cref="PublicPostLinking.MaxConcepts"/>), which only DynamicFields' fields point out, after their
/// value rules (<see cref="PublishedFieldRules"/>): a post is not listed under a concept only a hidden value names. The
/// concepts its texts link to with the editor's keyword link button count too, in every live language, so such a link never
/// leads to a page without posts (which is no page). Done
/// before a concept's list is read, a batch at a time; when DynamicFields does not answer, the posts wait for the next time.
/// </summary>
public sealed class ListingConcepts(IPostListings listings, IReadRepository<Post> reader, PublicPostLinking linking, PublishedFieldRules rules,
    ILogger<ListingConcepts> log)
{
    /// <summary>The most posts read per call.</summary>
    public const int Batch = 50;

    /// <summary>Returns how many posts it indexed.</summary>
    public async Task<int> IndexAsync(CancellationToken ct)
    {
        var ids = await listings.UnindexedAsync(Batch, ct);
        if (ids.Count == 0) return 0;
        var posts = await reader.ListAsync(new ListedPostsSpec(ids), ct);
        var done = 0;
        foreach (var post in posts)
        {
            var document = PostDetails.ReadDocument(post.PublishedDocumentJson, post.PublishedTitle ?? post.Title, post.PublishedBody ?? post.Body,
                $"Post {post.Id} has an invalid published document.");
            IReadOnlyCollection<string> named;
            try
            {
                if (document.SchemaId == PostDocument.LegacySchemaId) named = [];
                else
                {
                    var read = await rules.ApplyAsync(document, post.PublishedBody ?? "", SitePaths.Original(post, document), ct);
                    var tree = PostRendering.Tree(read.Document);
                    named = [.. (await linking.NamedAsync(tree, ct)).Keys
                        .Union(PublicPostLinking.LinkedIn(tree, post.PublishedTranslations), StringComparer.Ordinal)];
                }
            }
            catch (Exception e) when (PublishedFieldRules.Unanswered(e, ct))
            {
                log.LogInformation(e, "DynamicFields did not answer: the concepts of {Count} listed posts are read later", ids.Count - done);
                break;
            }
            if (await listings.IndexConceptsAsync(post.Id, [.. named.Where(id => id.Length <= PostListingConcept.MaxLength)], ct)) done++;
        }
        return done;
    }
}

/// <summary>
/// Fills the bylines of listed posts, as <see cref="ListingConcepts"/> fills their concepts: the values (text or member) of
/// every field whose schema.org property is <c>author</c>, after the value rules, so a hidden byline lists nothing.
/// </summary>
public sealed class ListingAuthors(IPostListings listings, IReadRepository<Post> reader, IRenderCatalogSource catalogs,
    PublishedFieldRules rules, ILogger<ListingAuthors> log)
{
    public async Task<int> IndexAsync(CancellationToken ct)
    {
        var ids = await listings.UnindexedAuthorsAsync(ListingConcepts.Batch, ct);
        if (ids.Count == 0) return 0;
        var done = 0;
        foreach (var post in await reader.ListAsync(new ListedPostsSpec(ids), ct))
        {
            var document = PostDetails.ReadDocument(post.PublishedDocumentJson, post.PublishedTitle ?? post.Title, post.PublishedBody ?? post.Body,
                $"Post {post.Id} has an invalid published document.");
            var keys = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                if (document.SchemaId != PostDocument.LegacySchemaId)
                {
                    var read = await rules.ApplyAsync(document, post.PublishedBody ?? "", SitePaths.Original(post, document), ct);
                    await WalkAsync(PostRendering.Tree(read.Document), 1, keys, ct);
                }
            }
            catch (Exception e) when (PublishedFieldRules.Unanswered(e, ct))
            {
                log.LogInformation(e, "DynamicFields did not answer: the bylines of listed posts are read later");
                break;
            }
            if (await listings.IndexAuthorsAsync(post.Id, keys, ct)) done++;
        }
        return done;
    }

    private async Task WalkAsync(RenderContent content, int depth, HashSet<string> keys, CancellationToken ct)
    {
        if (depth > 12) return;
        if (content.Content.ValueKind == JsonValueKind.Object
            && await catalogs.FieldAsync(content.Field, content.FieldVersion, ct) is { } field)
            foreach (var p in field.Properties.Where(p => p.SchemaProperty == "author" && p.Kind is PropertyKind.Text or PropertyKind.User))
            {
                if (!content.Content.TryGetProperty(p.Key, out var value)) continue;
                foreach (var item in value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : Enumerable.Repeat(value, 1))
                {
                    if (item.ValueKind != JsonValueKind.String || item.GetString()?.Trim() is not { Length: > 0 } written) continue;
                    var key = p.Kind == PropertyKind.User ? "u:" + written
                        : AuthorSlug.From(written) is { Length: > 0 } slug ? "s:" + slug : null;
                    if (key is { Length: <= PostListingAuthor.MaxLength }) keys.Add(key);
                }
            }
        foreach (var child in content.Children ?? []) await WalkAsync(child, depth + 1, keys, ct);
    }
}

/// <summary>Live posts by id, untracked, with their slugs and addresses (always loaded).</summary>
public sealed class ListedPostsSpec : Specification<Post>
{
    public ListedPostsSpec(IReadOnlyCollection<int> ids) =>
        Query.Where(p => ids.Contains(p.Id) && p.PublishedAt != null && p.PublishedUrlPrefix != null).AsNoTracking();
}
