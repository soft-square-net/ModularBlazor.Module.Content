using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Resolve;

/// <summary>
/// What is at <c>/{prefix}/{slug}</c> now: <paramref name="Prefix"/> is everything before the last segment, which may hold
/// slashes and a date (<c>news/2026/12/02</c>), <paramref name="Slug"/> the last segment (a slug or a public id).
/// Anonymous: only published data. Not found when no post ever had the address.
/// </summary>
public sealed record ResolveAddressQuery(string Prefix, string Slug, string? Culture = null) : IQuery<Result<ResolvedAddress>>;

/// <summary>
/// The answer for an address (<see cref="AddressStatus"/>): <c>found</c> (with <see cref="Post"/>, the published snapshot),
/// <c>moved</c> (a permanent redirect to <see cref="Location"/>) or <c>gone</c> (it was published here and is not any more).
/// </summary>
public sealed record ResolvedAddress(string Status, string PublicId, string? Location = null, PublishedPost? Post = null);

/// <summary>The values of <see cref="ResolvedAddress.Status"/>.</summary>
public static class AddressStatus
{
    public const string Found = "found";
    public const string Moved = "moved";
    public const string Gone = "gone";
}

/// <summary>A found post carries its concepts and the keyword-link settings, as the public post does (<see cref="PublicPostLinking"/>).</summary>
public sealed class ResolveAddressHandler(IReadRepository<Post> reader, IContentStore store, PublicPostLinking? linking = null)
    : IQueryHandler<ResolveAddressQuery, Result<ResolvedAddress>>
{
    public async ValueTask<Result<ResolvedAddress>> Handle(ResolveAddressQuery query, CancellationToken ct)
    {
        var prefix = (query.Prefix ?? "").Trim().Trim('/');
        var slug = (query.Slug ?? "").Trim().Trim('/');
        if (prefix.Length is 0 or > UrlPrefixes.MaxLength || slug.Length is 0 or > PostSlug.MaxLength) return NotFound();

        // Compared here too, character for character: some databases' collations ignore case or accents.
        var rows = (await store.AddressesWithSlugsAsync([slug], ct)).Where(a => a.Prefix == prefix && a.Slug == slug);
        var cultures = PublishedSnapshot.CultureChain(query.Culture);
        if (PostAddress.Holder(rows, cultures) is not { } holder) return NotFound();
        if (await reader.FirstOrDefaultAsync(new PostByIdReadSpec(holder.PostId), ct) is not { } post) return NotFound();
        if (post.PublishedAt is null) return new ResolvedAddress(AddressStatus.Gone, post.StablePublicId);

        var culture = string.IsNullOrWhiteSpace(query.Culture)
            ? holder.Culture == PostAddress.NoCulture ? null : holder.Culture
            : query.Culture.Trim();
        if (holder.IsLive)
        {
            var published = PublishedSnapshot.Of(post, culture);
            if (published is not null && linking is not null) published = await linking.AddAsync(published, ct);
            return new ResolvedAddress(AddressStatus.Found, post.StablePublicId, Post: published);
        }

        // To the current address in the asked culture, else in the old address's.
        return post.CanonicalPath([.. cultures, .. PublishedSnapshot.CultureChain(holder.Culture)]) is { } location
            ? new ResolvedAddress(AddressStatus.Moved, post.StablePublicId, location)
            : NotFound();
    }

    private static Result<ResolvedAddress> NotFound() => Result<ResolvedAddress>.NotFound("No post has this address.");
}
