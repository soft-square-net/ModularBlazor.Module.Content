using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Clock;

/// <summary>
/// Ends the locks that expired, so the history and the feed say so. An expired lock holds nothing back before this runs.
/// </summary>
public sealed class LockExpiry(IContentStore store, PostAccess access)
{
    public const int BatchSize = 200;

    /// <summary>A batch of contents whose lock has expired.</summary>
    public Task<IReadOnlyList<Guid>> ExpiredAsync(CancellationToken ct) => store.ExpiredLockIdsAsync(access.Now, BatchSize, ct);

    public async Task<bool> ReleaseAsync(Guid contentId, CancellationToken ct)
    {
        var content = (await store.ContentsAsync([contentId], ct)).FirstOrDefault();
        if (content?.LockExpiresAt is not { } expires || expires > access.Now) return false;
        content.ReleaseLock(ReviewHandover.ClockActor, "expired", access.Now);
        await store.SaveChangesAsync(ct); // a lock refreshed meanwhile wins: the stamp is a concurrency token
        return true;
    }
}
