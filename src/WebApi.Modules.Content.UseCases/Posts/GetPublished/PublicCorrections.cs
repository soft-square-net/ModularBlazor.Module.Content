using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished;

/// <summary>
/// What readers are told about a post's history, read from the post's own history (nothing stored for it): when it was
/// first put out again after the desk took a correction (<see cref="PublishedPost.CorrectedAt"/>), and why a gone post is gone.
/// </summary>
public sealed class PublicCorrections(IReadRepository<Post> reader, ILogger<PublicCorrections> log)
{
    public const string ReturnedForCorrection = "returned for correction";

    /// <summary>The post with <see cref="PublishedPost.CorrectedAt"/>: left as it was when the history cannot be read.</summary>
    public async ValueTask<PublishedPost> AddAsync(PublishedPost post, CancellationToken ct)
    {
        try
        {
            if (await reader.FirstOrDefaultAsync(new LastCorrectionSpec(post.Id), ct) is not { } corrected) return post;
            return await reader.FirstOrDefaultAsync(new FirstPublicationAfterSpec(post.Id, corrected), ct) is { } at
                ? post with { CorrectedAt = at }
                : post;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "The correction history of post {PostId} could not be read; its page has no correction note.", post.Id);
            return post;
        }
    }

    /// <summary>Why the post is not live: its last removal's reason; null when none is recorded.</summary>
    public async ValueTask<string?> GoneReasonAsync(int postId, CancellationToken ct)
    {
        try
        {
            return await reader.FirstOrDefaultAsync(new LastRemovalSpec(postId), ct) switch
            {
                "taken down" => PostRemovalReasons.Takedown,
                "unpublished" => PostRemovalReasons.Unpublished,
                _ => null
            };
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "The removal of post {PostId} could not be read.", postId);
            return null;
        }
    }
}

/// <summary>When the desk last gave the post back for a correction.</summary>
public sealed class LastCorrectionSpec : SingleResultSpecification<Post, DateTimeOffset?>
{
    public LastCorrectionSpec(int postId)
    {
        Query.Where(p => p.Id == postId).AsNoTracking();
        Query.Select(p => p.History.Where(e => e.Action == PublicCorrections.ReturnedForCorrection)
            .OrderByDescending(e => e.At).Select(e => (DateTimeOffset?)e.At).FirstOrDefault());
    }
}

/// <summary>The first time the post was published after <paramref name="after"/>.</summary>
public sealed class FirstPublicationAfterSpec : SingleResultSpecification<Post, DateTimeOffset?>
{
    public FirstPublicationAfterSpec(int postId, DateTimeOffset after)
    {
        Query.Where(p => p.Id == postId).AsNoTracking();
        Query.Select(p => p.History.Where(e => (e.Action == "published" || e.Action == "published (scheduled)") && e.At > after)
            .OrderBy(e => e.At).Select(e => (DateTimeOffset?)e.At).FirstOrDefault());
    }
}

/// <summary>What the post's last removal was called in its history.</summary>
public sealed class LastRemovalSpec : SingleResultSpecification<Post, string?>
{
    public LastRemovalSpec(int postId)
    {
        Query.Where(p => p.Id == postId).AsNoTracking();
        Query.Select(p => p.History.Where(e => e.Action == "unpublished" || e.Action == "taken down")
            .OrderByDescending(e => e.At).Select(e => e.Action).FirstOrDefault());
    }
}
