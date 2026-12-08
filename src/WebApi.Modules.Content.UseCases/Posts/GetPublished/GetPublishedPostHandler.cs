using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished;

/// <summary>
/// The published snapshot, with the post's concepts and the tenant's keyword-link settings when the host has
/// <see cref="PublicPostLinking"/> (it always does; tests may leave it out).
/// </summary>
public sealed class GetPublishedPostHandler(IReadRepository<Post> reader, PublicPostLinking? linking = null)
    : IQueryHandler<GetPublishedPostQuery, Result<PublishedPost>>
{
    private const string Legacy = "legacy-";

    public async ValueTask<Result<PublishedPost>> Handle(GetPublishedPostQuery query, CancellationToken ct)
    {
        var publicId = query.PublicId;
        var post = publicId.StartsWith(Legacy, StringComparison.Ordinal) && int.TryParse(publicId.AsSpan(Legacy.Length), out var legacyId)
            ? await reader.FirstOrDefaultAsync(new PublishedPostByLegacyIdSpec(legacyId), ct)
            : await reader.FirstOrDefaultAsync(new PublishedPostByPublicIdSpec(publicId), ct);
        if ((post is null ? null : PublishedSnapshot.Of(post, query.Culture)) is not { } published)
            return Result<PublishedPost>.NotFound(Texts.T("Published Post was not found."));
        return linking is null ? published : await linking.AddAsync(published, ct);
    }
}
