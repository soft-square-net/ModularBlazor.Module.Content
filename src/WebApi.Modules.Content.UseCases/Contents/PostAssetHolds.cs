using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Contents;

/// <summary>
/// MD2: keeps Storage's holds of a post (<c>owner=content, reference=post:{id}</c>) the file versions its live version
/// pins, on every change of what readers get (<see cref="PostLiveChanged"/>): a publication or republication holds what
/// it pinned and releases what it no longer shows; an unpublish or takedown releases them all. Every publish path (Desk,
/// the clock, publish-due, workflows) raises it, so they all hold.
/// <para>Best effort, in the save of the change: a failure is logged and never fails the change. A save that fails after
/// it leaves holds the next change of the post corrects (an extra hold only keeps an old version servable).</para>
/// </summary>
public sealed class PostAssetHolds(AssetPinning pinning, ILogger<PostAssetHolds> log) : IDomainEventHandler<PostLiveChanged>
{
    public async Task HandleAsync(PostLiveChanged change, CancellationToken ct)
    {
        // A withdrawal's correction releases the old holds only once it is committed (AssetHoldsAfterWithdrawal): a save
        // that fails must still find the post by its hold when the event is handled again.
        if (change.Change == PostLiveChange.AssetWithdrawn) return;
        var post = change.Post;
        PostDocument? live = null;
        if (change.Change != PostLiveChange.Removed && post.PublishedDocumentJson is { Length: > 0 } json)
        {
            try { live = Posts.PostDetails.ReadDocument(json, post.PublishedTitle ?? post.Title, post.PublishedBody ?? "", $"Post {post.Id} has an invalid live document."); }
            catch (Exception e) when (e is System.Text.Json.JsonException or DomainException)
            {
                log.LogWarning(e, "The live document of post {Post} could not be read; its file holds are left as they are", post.Id);
                return;
            }
        }
        try
        {
            await pinning.HoldAsync(post.Id, live, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.LogWarning(e, "Storage's holds of post {Post} were not synced", post.Id);
        }
    }
}
