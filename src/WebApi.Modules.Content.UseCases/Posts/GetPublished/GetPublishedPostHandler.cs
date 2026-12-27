using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished;

/// <summary>
/// The published snapshot as readers get it, its fields' value rules applied (<see cref="PublishedFieldRules"/>;
/// unavailable without them), with the post's concepts, the tenant's keyword-link settings and the authors when the host has
/// <see cref="PublicPostLinking"/> and <see cref="PublicBylines"/> (it always does; tests may leave them out).
/// </summary>
public sealed class GetPublishedPostHandler(IReadRepository<Post> reader, PublishedFieldRules rules, PublicPostLinking? linking = null,
    PublicBylines? authors = null, PublicCorrections? corrections = null)
    : IQueryHandler<GetPublishedPostQuery, Result<PublishedPost>>
{
    private const string Legacy = "legacy-";

    public async ValueTask<Result<PublishedPost>> Handle(GetPublishedPostQuery query, CancellationToken ct)
    {
        var publicId = query.PublicId;
        var post = publicId.StartsWith(Legacy, StringComparison.Ordinal) && int.TryParse(publicId.AsSpan(Legacy.Length), out var legacyId)
            ? await reader.FirstOrDefaultAsync(new PublishedPostByLegacyIdSpec(legacyId), ct)
            : await reader.FirstOrDefaultAsync(new PublishedPostByPublicIdSpec(publicId), ct);
        if ((post is null ? null : PublishedSnapshot.Of(post, query.Culture)) is not { } snapshot)
            return Result<PublishedPost>.NotFound(Texts.T("Published Post was not found."));
        // The rules first: the concepts are those of the values readers get.
        var read = await rules.ReadAsync(snapshot, ct);
        if (!read.IsSuccess) return read;
        var published = linking is null ? read.Value : await linking.AddAsync(read.Value, ct);
        if (authors is not null) published = await authors.AddAsync(published, ct);
        return corrections is null ? published : await corrections.AddAsync(published, ct);
    }
}
