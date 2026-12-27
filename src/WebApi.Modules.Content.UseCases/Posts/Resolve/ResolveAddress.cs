using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Resolve;

/// <summary>
/// What is at <c>/{prefix}/{slug}</c> now: <paramref name="Prefix"/> is everything before the last segment, which may hold
/// slashes, a language and a date (<c>en/news/2026/12/02</c>), <paramref name="Slug"/> the last segment (a slug or a public
/// id). <paramref name="Culture"/> is a language asked for besides the path (the site's old <c>?lang=</c>).
/// Anonymous: only published data. Not found when no post ever had the address.
/// </summary>
public sealed record ResolveAddressQuery(string Prefix, string Slug, string? Culture = null) : IQuery<Result<ResolvedAddress>>;

/// <summary>
/// The answer for an address (<see cref="AddressStatus"/>): <c>found</c> (with <see cref="Post"/>, the published snapshot in
/// <see cref="Language"/>, the path's language), <c>moved</c> (a permanent redirect to <see cref="Location"/>) or
/// <c>gone</c> (it was published here and is not any more).
/// </summary>
public sealed record ResolvedAddress(string Status, string PublicId, string? Location = null, PublishedPost? Post = null,
    string? Language = null)
{
    /// <summary>Why a gone post is gone: <see cref="PostRemovalReasons.Unpublished"/> or <see cref="PostRemovalReasons.Takedown"/>; null when not known.</summary>
    public string? GoneReason { get; init; }
}

/// <summary>The values of <see cref="ResolvedAddress.Status"/>.</summary>
public static class AddressStatus
{
    public const string Found = "found";
    public const string Moved = "moved";
    public const string Gone = "gone";
}

/// <summary>
/// Resolves a site address (<see cref="SitePaths"/>). The first segment is read as the language when it is a language tag
/// and an address follows it; otherwise the address is one made before every language had its subfolder.
/// <list type="bullet">
/// <item><c>/{language}/{address}</c>, the post live there in that language: found, served in that language.</item>
/// <item>The same address in a language the post has another address for (its own slug), an earlier address of the post,
/// a parent tag (<c>/ar-eg/…</c> for a post in <c>ar</c>), the language in other letter case, or another language asked
/// with <see cref="ResolveAddressQuery.Culture"/>: moved to the post's address in that language.</item>
/// <item>An address without a language (<c>/{prefix}/{slug}</c>, dated news without one): moved to the address in the
/// asked culture, else the old address's language, else the post's own.</item>
/// <item>A language the post is not published in: not found. An unpublished post: gone.</item>
/// </list>
/// A found post is served as the public post is: its fields' value rules applied (<see cref="PublishedFieldRules"/>;
/// unavailable without them), with its concepts and the keyword-link settings (<see cref="PublicPostLinking"/>) and its authors (<see cref="PublicBylines"/>).
/// </summary>
public sealed class ResolveAddressHandler(IReadRepository<Post> reader, IContentStore store, PublishedFieldRules rules,
    PublicPostLinking? linking = null, PublicBylines? authors = null, PublicCorrections? corrections = null)
    : IQueryHandler<ResolveAddressQuery, Result<ResolvedAddress>>
{
    public async ValueTask<Result<ResolvedAddress>> Handle(ResolveAddressQuery query, CancellationToken ct)
    {
        var prefix = (query.Prefix ?? "").Trim().Trim('/');
        var slug = (query.Slug ?? "").Trim().Trim('/');
        if (prefix.Length is 0 or > UrlPrefixes.MaxLength + PostTranslationRules.MaxLanguageLength + 1 || slug.Length is 0 or > PostSlug.MaxLength)
            return NotFound();
        var asked = string.IsNullOrWhiteSpace(query.Culture) ? null : query.Culture.Trim();

        // Compared here too, character for character: some databases' collations ignore case or accents.
        var rows = await store.AddressesWithSlugsAsync([slug], ct);
        var (language, rest) = SitePaths.Split(prefix);
        var at = language is null ? [] : rows.Where(a => a.Prefix == rest && a.Slug == slug).ToList();
        if (at.Count == 0)
        {
            language = null; // an address made before subfolders (or a prefix whose first segment looks like a language)
            at = [.. rows.Where(a => a.Prefix == prefix && a.Slug == slug)];
        }

        if (PostAddress.Holder(at, PublishedSnapshot.CultureChain(language ?? asked)) is not { } holder) return NotFound();
        if (await reader.FirstOrDefaultAsync(new PostByIdReadSpec(holder.PostId), ct) is not { } post) return NotFound();
        if (post.PublishedAt is null)
            return new ResolvedAddress(AddressStatus.Gone, post.StablePublicId)
            {
                GoneReason = corrections is null ? null : await corrections.GoneReasonAsync(post.Id, ct)
            };

        var original = SitePaths.Original(post);
        var languages = SitePaths.Languages(post, original);
        string? target;
        if (language is not null)
        {
            // The path's language, unless another one is asked for besides it.
            target = SitePaths.Match(asked, languages) ?? SitePaths.Match(language, languages);
            if (target is null) return NotFound();
        }
        else
        {
            target = SitePaths.Match(asked, languages)
                     ?? (holder.Culture == PostAddress.NoCulture ? null : SitePaths.Match(holder.Culture, languages))
                     ?? original;
        }

        if (SitePaths.Path(post, target, original) is not { } location) return NotFound();
        if (holder.IsLive && language is not null && location == $"/{language}/{rest}/{slug}")
        {
            var published = PublishedSnapshot.Of(post, target);
            if (published is not null)
            {
                var read = await rules.ReadAsync(published, ct);
                if (!read.IsSuccess) return read.As<ResolvedAddress>();
                published = linking is null ? read.Value : await linking.AddAsync(read.Value, ct);
                if (authors is not null) published = await authors.AddAsync(published, ct);
                if (corrections is not null) published = await corrections.AddAsync(published, ct);
            }
            return new ResolvedAddress(AddressStatus.Found, post.StablePublicId, Post: published, Language: target);
        }
        return new ResolvedAddress(AddressStatus.Moved, post.StablePublicId, location, Language: target);
    }

    private static Result<ResolvedAddress> NotFound() => Result<ResolvedAddress>.NotFound(Texts.T("No post has this address."));
}
