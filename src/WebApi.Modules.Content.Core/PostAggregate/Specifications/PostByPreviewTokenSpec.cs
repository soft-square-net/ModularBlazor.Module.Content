namespace soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;

/// <summary>The post whose preview link has this secret hash and has not ended (<paramref name="now"/>).</summary>
public sealed class PostByPreviewTokenSpec : SingleResultSpecification<Post>
{
    public PostByPreviewTokenSpec(string tokenHash, DateTimeOffset now) =>
        Query.Where(p => p.PreviewTokenHash == tokenHash && p.PreviewExpiresAt != null && p.PreviewExpiresAt > now).AsNoTracking();
}
