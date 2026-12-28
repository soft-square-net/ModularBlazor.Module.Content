using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Publishing;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Clock;

/// <summary>
/// The clock publishes due scheduled posts. It has no caller's token, so it asks DynamicFields nothing: each post goes out
/// with its contents at the revisions pinned when it was scheduled, under the URL prefix kept then. A post scheduled before
/// the prefix was kept stays scheduled until someone publishes it, schedules it again or calls <c>publish-due</c>.
/// Just before it publishes, it asks the publish checks again (<see cref="PublishGate.BlockedAtDueTimeAsync"/>): a post they
/// now block stays scheduled with a note in its history.
/// </summary>
public sealed class DuePublishing(IReadRepository<Post> reads, IRepository<Post> posts, PostAccess access, PostContents contents,
    WorkflowSwitch workflow, IContentStore store, PublishGate? gate = null)
{
    public const int BatchSize = 200;

    /// <summary>The next batch of due posts the clock can publish, after this id.</summary>
    public async Task<IReadOnlyList<int>> DueAsync(int afterId, CancellationToken ct) =>
        await reads.ListAsync(new DuePostIdsSpec(access.Now, withPrefix: true, afterId, BatchSize), ct);

    /// <summary>The next batch of due posts without a kept URL prefix, after this id.</summary>
    public async Task<IReadOnlyList<int>> DueWithoutPrefixAsync(int afterId, CancellationToken ct) =>
        await reads.ListAsync(new DuePostIdsSpec(access.Now, withPrefix: false, afterId, BatchSize), ct);

    /// <summary>The next batch of live posts with a held translation that has a release time, after this id.</summary>
    public async Task<IReadOnlyList<int>> TranslationReleaseIdsAsync(int afterId, CancellationToken ct) =>
        await reads.ListAsync(new DueTranslationIdsSpec(afterId, BatchSize), ct);

    /// <summary>
    /// Releases the held translations of one post whose release time has come, each only if its publish checks pass now (a
    /// language they stop stays held and is asked again at the next tick). Returns the languages released.
    /// </summary>
    public async Task<IReadOnlyList<string>> ReleaseTranslationsAsync(int postId, CancellationToken ct)
    {
        var post = await posts.FirstOrDefaultAsync(new PostByIdSpec(postId), ct);
        if (post is null) return [];
        var released = new List<string>();
        foreach (var language in post.TranslationsDueForRelease(access.Now))
        {
            if (gate is not null && (await gate.CheckAsync(post, ReviewHandover.ClockActor, null, ct, [language])) is { IsSuccess: false }) continue;
            post.ReleaseTranslation(ReviewHandover.ClockActor, language, access.Now);
            released.Add(language);
        }
        if (post.TidyReleaseTimes() || released.Count > 0) await posts.UpdateAsync(post, ct);
        return released;
    }

    /// <summary>The next batch of live posts whose set time to come down has come, after this id.</summary>
    public async Task<IReadOnlyList<int>> UnpublishDueAsync(int afterId, CancellationToken ct) =>
        await reads.ListAsync(new DueUnpublishIdsSpec(access.Now, afterId, BatchSize), ct);

    /// <summary>
    /// Takes one live post down if its time has come. Under a workflow run too: taking a post down is what a run may not
    /// refuse (<see cref="WorkflowSwitch.RequireManualAsync"/>). The history says it was the clock, as set by whom.
    /// </summary>
    public async Task<bool> UnpublishAsync(int postId, CancellationToken ct)
    {
        var post = await posts.FirstOrDefaultAsync(new PostByIdSpec(postId), ct);
        if (post is null || !post.IsUnpublishDue(access.Now)) return false;
        post.Unpublish(ReviewHandover.ClockActor, PostRemovalReasons.Unpublished, "scheduled", access.Now);
        await posts.UpdateAsync(post, ct); // the version is a concurrency token: a racing change wins or loses whole
        return true;
    }

    /// <summary>Publishes one post if it is still due. The publisher recorded is whoever scheduled it.</summary>
    public async Task<bool> PublishAsync(int postId, CancellationToken ct)
    {
        var post = await posts.FirstOrDefaultAsync(new PostByIdSpec(postId), ct);
        if (post is not { ScheduledUrlPrefix: { } prefix } || !post.IsDue(access.Now)) return false;
        if (await workflow.OwnsAsync(post, ct)) return false; // its workflow run publishes it
        if (gate is not null && await gate.BlockedAtDueTimeAsync(post, ct) is { } held)
        {
            // The checks block it now: it stays scheduled, and the history says why (once).
            if (post.NoteHeldByChecks(ReviewHandover.ClockActor, access.Now, held)) await posts.UpdateAsync(post, ct);
            return false;
        }
        var document = await contents.DueDocumentAsync(post, ct);
        // The pattern kept when it was scheduled; one scheduled before patterns were kept gets its kind's pattern in the
        // tenant now (its own row, e.g. the slug pattern kept for a tenant that already had news, else the default).
        var pattern = post.ScheduledUrlPattern ?? await KindPatternAsync(post.PostKind, ct);
        if (!post.PublishIfDue(ReviewHandover.ClockActor, access.Now, document, prefix, pattern)) return false;
        await posts.UpdateAsync(post, ct); // the version is a concurrency token: a racing change wins or loses whole
        return true;
    }

    private async Task<string> KindPatternAsync(string kind, CancellationToken ct) =>
        (await store.PostKindUrlsAsync(ct)).FirstOrDefault(r => r.Kind == PostKinds.Normalize(kind))?.Pattern
        ?? UrlPatterns.DefaultFor(kind);
}
