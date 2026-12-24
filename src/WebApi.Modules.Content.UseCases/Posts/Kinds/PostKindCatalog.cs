using soft.square.net.WebApi.Modules.Content.Core;
using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds;

/// <summary>
/// A post kind as DynamicFields publishes it: a root post field with its static URL prefix; and, Content's own, the URL
/// pattern its posts' addresses are made by (<see cref="UrlPatterns"/>).
/// </summary>
/// <param name="Version">The field's newest published version: the one a new post's root is made against.</param>
public sealed record PostKindInfo(string Key, string Title, string UrlPrefix, string? SchemaType, int Version = 1)
{
    /// <summary>The kind's URL pattern in this tenant: its own, else <see cref="UrlPatterns.DefaultFor"/>.</summary>
    public string UrlPattern { get; init; } = UrlPatterns.DefaultFor(Key);

    /// <summary>True when the tenant has not set the kind's pattern: it is the kind's default.</summary>
    public bool UrlPatternIsDefault { get; init; } = true;

    /// <summary>What an address of this kind looks like, for a post published today with the slug <c>my-post</c> (or its public id).</summary>
    public string UrlExample { get; init; } = "";
}

/// <summary>
/// The current tenant's post kinds: DynamicFields' published root post fields
/// (<c>GET /api/dynamicfields/catalog/root-post-fields</c>). A key missing from the list is unknown, unpublished or no
/// longer a root. Implementations may cache an answer for a short time, only for the caller it was given to.
/// </summary>
public interface IPostKindCatalog
{
    /// <summary>The kinds; throws <see cref="PostKindCatalogUnavailableException"/> when DynamicFields cannot answer.</summary>
    Task<IReadOnlyList<PostKindInfo>> ListAsync(CancellationToken ct);

    /// <summary>
    /// The keys of the values a published field version defines (<c>GET /api/dynamicfields/fields/{key}/versions/{version}</c>);
    /// throws <see cref="PostKindCatalogUnavailableException"/> when DynamicFields cannot answer.
    /// </summary>
    Task<IReadOnlyList<string>> ValueKeysAsync(string key, int version, CancellationToken ct);

    /// <summary>
    /// Which of the values Content fills in on a new post (<see cref="PostDefaultKeys"/>) a published field version defines.
    /// Throws <see cref="PostKindCatalogUnavailableException"/> when DynamicFields cannot answer.
    /// </summary>
    Task<PostDefaultKeys> DefaultsAsync(string key, int version, CancellationToken ct);

    /// <summary>
    /// The version of <c>block.body</c> a published field version takes as its child (its child rules,
    /// <c>GET /api/dynamicfields/fields/{key}/versions/{version}</c>), or null when it takes none: its posts hold their
    /// blocks at the top. Throws <see cref="PostKindCatalogUnavailableException"/> when DynamicFields cannot answer.
    /// </summary>
    Task<int?> BodyVersionAsync(string key, int version, CancellationToken ct);

    /// <summary>
    /// The keys of the rich text values a published field version defines, or null when DynamicFields has no such version.
    /// Throws <see cref="PostKindCatalogUnavailableException"/> when DynamicFields cannot answer.
    /// </summary>
    Task<IReadOnlySet<string>?> RichTextKeysAsync(string key, int version, CancellationToken ct);
}

/// <summary>
/// The values of a kind that Content fills in on a new post, so its writer is not asked for what is already known: the
/// byline (<c>author</c>, a text value; <paramref name="AuthorMultiple"/>: a list of names) and the publish date
/// (<c>datePublished</c>, a date-time value).
/// </summary>
public sealed record PostDefaultKeys(bool Author, bool AuthorMultiple, bool DatePublished)
{
    public static PostDefaultKeys None { get; } = new(false, false, false);
}

/// <summary>DynamicFields could not be reached, or refused the call: the kinds are unknown for now.</summary>
public sealed class PostKindCatalogUnavailableException(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>DynamicFields' answer, when it gave one.</summary>
    public System.Net.HttpStatusCode? Status { get; init; }
}

/// <summary>
/// The rules on a post's kind (wave 4, decision D3):
/// <list type="bullet">
/// <item>a new post's kind must be a published DynamicFields root post field;</item>
/// <item>a post whose kind has no such field yet (a legacy kind such as <c>post.video</c> before its field exists) can
/// still be edited, but it cannot be published or scheduled until the field exists;</item>
/// <item>when DynamicFields cannot answer, creating and publishing are refused with 503, and reads go without a prefix.</item>
/// </list>
/// </summary>
public sealed class PostKindRules(IPostKindCatalog catalog, IContentStore store, TimeProvider clock, ILoggerFactory loggers,
    IServiceProvider? services = null)
{
    private readonly ILogger _log = loggers.CreateLogger("soft.square.net.WebApi.Modules.Content.UseCases.PostKinds");
    private Dictionary<string, PostKindUrl>? _urls;

    /// <summary>The slug and public id an example address (<see cref="PostKindInfo.UrlExample"/>) is made with.</summary>
    public const string ExampleSlug = "my-post", ExamplePublicId = "a1b2c3d4e5";

    /// <summary>The kind for a new post: its key, when DynamicFields publishes it as a root post field.</summary>
    public async Task<Result<PostKindInfo>> ForNewPostAsync(string? kind, CancellationToken ct)
    {
        var key = PostKinds.Normalize(kind);
        if (!PostKinds.IsKey(key))
            return Result<PostKindInfo>.Invalid(new ValidationError(nameof(Post.PostKind),
                Texts.T("'{0}' is not a post kind: a DynamicFields root post field key such as {1}.", kind, PostKinds.Article)));
        var found = await FindAsync(key, ct);
        if (!found.IsSuccess) return found.As<PostKindInfo>();
        return found.Value is { } info
            ? info
            : Result<PostKindInfo>.Invalid(new ValidationError(nameof(Post.PostKind),
                Texts.T("'{0}' is not a published DynamicFields root post field. Publish that field (with its URL prefix) first, or choose another kind.", key)));
    }

    /// <summary>
    /// The root of a new post of this kind: made against the field's published version, with the title as its headline when
    /// the field has one, and, when the version takes a body, a body whose first paragraph is <paramref name="text"/>.
    /// The byline is the name of <paramref name="ownerId"/> and the publish date is now, when the version has those values: the
    /// writer may change both, and a date left as it is becomes the real one when the post is first published
    /// (<see cref="Post.Publish"/>). Unavailable when DynamicFields cannot answer.
    /// </summary>
    public async Task<Result<PostDocument>> NewRootAsync(PostKindInfo kind, string title, string? text, CancellationToken ct, string? ownerId = null)
    {
        try
        {
            var keys = await catalog.ValueKeysAsync(kind.Key, kind.Version, ct);
            var body = await catalog.BodyVersionAsync(kind.Key, kind.Version, ct);
            var root = PostDocument.NewRoot(kind.Key, kind.Version, keys.Contains(PostDocument.HeadlineKey, StringComparer.Ordinal), title, body, text);
            if (ownerId is null) return root;
            var known = await catalog.DefaultsAsync(kind.Key, kind.Version, ct);
            return root.WithDefaults(known.Author ? await NameOfAsync(ownerId, ct) : null, known.AuthorMultiple,
                known.DatePublished ? clock.GetLocalNow() : null);
        }
        catch (PostKindCatalogUnavailableException e)
        {
            _log.LogWarning(e, "The post kind {Kind} could not be read from DynamicFields: {Reason}", kind.Key, e.Message);
            return Result<PostDocument>.Unavailable(Texts.T("The post kinds could not be read from DynamicFields ({0}); try again later.", e.Message));
        }
    }

    /// <summary>A member's display name; null when they have none, or the names cannot be read (the byline is then left to fill in).</summary>
    private async Task<string?> NameOfAsync(string userId, CancellationToken ct)
    {
        if (services?.GetService(typeof(IUserNames)) is not IUserNames names) return null;
        try
        {
            return (await names.ResolveAsync([userId], ct)).FirstOrDefault(n => n.UserId == userId)?.DisplayName;
        }
        catch (Exception e) when (e is UserNamesUnavailableException or UnauthorizedAccessException)
        {
            _log.LogDebug(e, "The name of a new post's owner is not available; its byline is left empty");
            return null;
        }
    }

    /// <summary>Every published kind, by title; Unavailable when DynamicFields cannot answer.</summary>
    public async Task<Result<IReadOnlyList<PostKindInfo>>> ListAsync(CancellationToken ct)
    {
        try
        {
            var kinds = await catalog.ListAsync(ct);
            var urls = await UrlsAsync(ct);
            return Result<IReadOnlyList<PostKindInfo>>.Success(
                [.. kinds.Select(k => WithPattern(k, urls)).OrderBy(k => k.Title, StringComparer.OrdinalIgnoreCase)]);
        }
        catch (PostKindCatalogUnavailableException e)
        {
            _log.LogWarning(e, "The post kinds could not be read from DynamicFields: {Reason}", e.Message);
            return Result<IReadOnlyList<PostKindInfo>>.Unavailable(Texts.T("The post kinds could not be read from DynamicFields ({0}); try again later.", e.Message));
        }
    }

    /// <summary>The kind a post is published (or scheduled) under: refused while DynamicFields has no published root field for it.</summary>
    public async Task<Result<PostKindInfo>> ForPublishingAsync(Post post, CancellationToken ct)
    {
        var found = await FindAsync(post.PostKind, ct);
        if (!found.IsSuccess) return found.As<PostKindInfo>();
        return found.Value is { } info
            ? info
            : Result<PostKindInfo>.Conflict(
                Texts.T("Post {0} is of kind '{1}', which has no published DynamicFields root post field, so it has no URL and ", post.Id, post.PostKind) +
                Texts.T("cannot be published yet. Publish the root post field '{0}' (with its URL prefix) in DynamicFields first; the post can still be edited.", post.PostKind));
    }

    /// <summary>The kind's current URL prefix for display; null when it has none or DynamicFields cannot answer (logged).</summary>
    public async Task<string?> UrlPrefixOrNullAsync(string kind, CancellationToken ct)
    {
        var found = await FindAsync(kind, ct);
        return found.IsSuccess ? found.Value?.UrlPrefix : null;
    }

    /// <summary>The kind (null: not published), or Unavailable when DynamicFields cannot answer.</summary>
    private async Task<Result<PostKindInfo?>> FindAsync(string key, CancellationToken ct)
    {
        try
        {
            var kinds = await catalog.ListAsync(ct);
            return kinds.FirstOrDefault(k => string.Equals(k.Key, key, StringComparison.Ordinal)) is { } kind
                ? Result<PostKindInfo?>.Success(WithPattern(kind, await UrlsAsync(ct)))
                : Result<PostKindInfo?>.Success(null);
        }
        catch (PostKindCatalogUnavailableException e)
        {
            _log.LogWarning(e, "The post kinds could not be read from DynamicFields: {Reason}", e.Message);
            return Result<PostKindInfo?>.Unavailable(Texts.T("The post kinds could not be read from DynamicFields ({0}); try again later.", e.Message));
        }
    }

    /// <summary>The kind's URL pattern in this tenant: its own (a stored row), else its default.</summary>
    public async Task<string> UrlPatternAsync(string kind, CancellationToken ct) =>
        (await UrlsAsync(ct)).TryGetValue(PostKinds.Normalize(kind), out var row) ? row.Pattern : UrlPatterns.DefaultFor(kind);

    /// <summary>The tenant's own patterns by kind, read once per scope.</summary>
    private async Task<Dictionary<string, PostKindUrl>> UrlsAsync(CancellationToken ct) =>
        _urls ??= (await store.PostKindUrlsAsync(ct)).ToDictionary(r => r.Kind, StringComparer.Ordinal);

    /// <summary>Forgets the patterns read, after one was changed in this scope.</summary>
    internal void ForgetUrls() => _urls = null;

    private PostKindInfo WithPattern(PostKindInfo kind, IReadOnlyDictionary<string, PostKindUrl> urls)
    {
        var own = urls.TryGetValue(kind.Key, out var row) ? row.Pattern : null;
        var pattern = own ?? UrlPatterns.DefaultFor(kind.Key);
        return kind with
        {
            UrlPattern = pattern,
            UrlPatternIsDefault = own is null,
            UrlExample = Example(pattern, kind.UrlPrefix, clock.GetUtcNow())
        };
    }

    /// <summary>An address of <paramref name="pattern"/> for a post published at <paramref name="at"/>; empty when it makes none.</summary>
    public static string Example(string pattern, string urlPrefix, DateTimeOffset at) =>
        UrlPatterns.IsValid(pattern) && UrlPrefixes.IsValid(urlPrefix?.Trim('/'))
            ? UrlPatterns.RenderPath(pattern, urlPrefix!, UrlPatterns.DateOf(at), ExampleSlug, ExamplePublicId)
            : "";
}
