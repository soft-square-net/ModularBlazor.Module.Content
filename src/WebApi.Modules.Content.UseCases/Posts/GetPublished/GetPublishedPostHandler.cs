using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished;

public sealed class GetPublishedPostHandler(IReadRepository<Post> reader) : IQueryHandler<GetPublishedPostQuery, Result<PublishedPost>>
{
    private const string Legacy = "legacy-";

    public async ValueTask<Result<PublishedPost>> Handle(GetPublishedPostQuery query, CancellationToken ct)
    {
        var publicId = query.PublicId;
        var post = publicId.StartsWith(Legacy, StringComparison.Ordinal) && int.TryParse(publicId.AsSpan(Legacy.Length), out var legacyId)
            ? await reader.FirstOrDefaultAsync(new PublishedPostByLegacyIdSpec(legacyId), ct)
            : await reader.FirstOrDefaultAsync(new PublishedPostByPublicIdSpec(publicId), ct);
        return (post is null ? null : PublishedSnapshot.Of(post, query.Culture)) is { } published
            ? published
            : Result<PublishedPost>.NotFound("Published Post was not found.");
    }
}
