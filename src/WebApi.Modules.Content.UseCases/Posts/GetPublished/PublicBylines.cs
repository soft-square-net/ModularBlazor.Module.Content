using Microsoft.Extensions.Logging;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Modules.Content.Core.AuthorAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Lists;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished;

/// <summary>Who wrote a public post: the name it shows and the address of their page (<c>/{language}/authors/{slug}</c>); null without one.</summary>
public sealed record PostAuthor(string Name, string? Slug);

/// <summary>
/// The authors of a public post, for a page that draws it without its field definitions: names written in the post, and
/// members by the name of their published author record. A member without one is left out: neither their id nor their
/// account's name is public.
/// </summary>
public sealed class PublicBylines(ListingAuthors bylines, IReadRepository<AuthorProfile> records, ILogger<PublicBylines> log)
{
    public async Task<PublishedPost> AddAsync(PublishedPost post, CancellationToken ct)
    {
        if (post.Document.SchemaId == PostDocument.LegacySchemaId) return post;
        try
        {
            var written = await bylines.WrittenAsync(post.Document, ct);
            var members = written.Any(b => b.Kind == PropertyKind.User)
                ? (await records.ListAsync(ct)).Where(a => a.Published && a.UserId is not null).ToLookup(a => a.UserId!, StringComparer.Ordinal)
                : null;
            var authors = new List<PostAuthor>();
            foreach (var (kind, name) in written)
                if (kind != PropertyKind.User)
                    authors.Add(new PostAuthor(name, AuthorSlug.From(name) is { Length: > 0 } slug ? slug : null));
                else if (members![name].FirstOrDefault() is { } record)
                    authors.Add(new PostAuthor(record.TextIn(post.Language).Name, record.Slug));
            return post with { Authors = [.. authors.Distinct()] };
        }
        catch (Exception e) when (PublishedFieldRules.Unanswered(e, ct))
        {
            log.LogDebug(e, "DynamicFields did not answer: the public post carries no authors");
            return post;
        }
    }
}
