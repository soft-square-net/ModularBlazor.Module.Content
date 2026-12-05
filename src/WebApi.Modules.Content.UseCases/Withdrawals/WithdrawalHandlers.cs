using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using soft.square.net.Content.Contracts;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Contracts.WorkItems;
using soft.square.net.WebApi.Modules.Content.Core.FeedAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.WithdrawalAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Live;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Withdrawals;

/// <summary>What Content reads of <c>storage.file-withdrawn.v1</c>. Copied: no type is shared between modules.</summary>
public sealed record StorageFileWithdrawn(Guid ItemId, int? Version, string? Reason, DateTimeOffset At);

/// <summary>What Content reads of <c>storage.file-reinstated.v1</c>.</summary>
public sealed record StorageFileReinstated(Guid ItemId, int? Version, DateTimeOffset At);

/// <summary>What a withdrawal asks of Storage (Infrastructure, over the gateway with Content's service client).</summary>
public interface IWithdrawalPorts
{
    /// <summary>
    /// The posts whose live version holds the file (that version, when given). Throws when Storage cannot be asked: the
    /// event is then handled again.
    /// </summary>
    Task<IReadOnlyList<int>> HoldingPostsAsync(Guid itemId, int? version, CancellationToken ct);

    /// <summary>Who withdrew it; null when Storage does not say. Never the note.</summary>
    Task<string?> WithdrawnByAsync(Guid itemId, int? version, CancellationToken ct);

    /// <summary>An image's size now; null when Storage does not say (a withdrawn version).</summary>
    Task<(int Width, int Height)?> SizeAsync(Guid itemId, CancellationToken ct);

    /// <summary>Whether a withdrawal still covers the file (the version, when given); false when Storage does not say.</summary>
    Task<bool> IsWithdrawnAsync(Guid itemId, int? version, CancellationToken ct);
}

/// <summary>The work item <c>content:asset-withdrawn:{id}</c> as the manifest declares it.</summary>
public static class WithdrawalWorkItems
{
    private static Dictionary<string, string> Text(string en, string ar) => new() { ["en"] = en, ["ar"] = ar };

    public static WorkItemTypeDefinition Definition { get; } = new(ContentWorkItems.AssetWithdrawn)
    {
        PagePattern = "contents/asset-withdrawals/{id}",
        ClosedStates = AssetWithdrawalStates.Closed,
        Titles = Text("Withdrawn file in a published post", "ملف محجوب في منشور"),
        StateTitles = new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            [AssetWithdrawalStates.Open] = Text("To replace", "بانتظار الاستبدال"),
            [AssetWithdrawalStates.Reinstated] = Text("Reinstated: may be put back", "أُعيد تفعيله: يمكن إرجاعه"),
            [AssetWithdrawalStates.Replaced] = Text("Replaced", "استُبدل"),
            [AssetWithdrawalStates.PutBack] = Text("Put back", "أُرجع"),
            [AssetWithdrawalStates.Dismissed] = Text("Dismissed", "صُرف النظر عنه"),
            [AssetWithdrawalStates.Unpublished] = Text("Post taken down", "أُلغي نشر المنشور")
        }
    };
}

/// <summary>
/// MD3 on <c>storage.file-withdrawn.v1</c>: every live post that holds the file gets a system correction (a published
/// revision with a placeholder, outside the desk pipeline), and its owner a work item. A repeated event finds the file
/// gone and changes nothing. Runs in the platform's inbox transaction, so it never saves.
/// </summary>
public sealed class FileWithdrawnHandler(IContentStore store, IWithdrawalPorts ports, IAssetPinningPorts assets, PostRenderCache cache,
    ITenantContext tenant, TimeProvider clock, ILogger<FileWithdrawnHandler> log) : IIntegrationEventHandler
{
    public const string Type = "storage.file-withdrawn.v1";

    public async Task HandleAsync(IntegrationEnvelope envelope, CancellationToken ct)
    {
        var data = envelope.DataAs<StorageFileWithdrawn>();
        if (data.ItemId == Guid.Empty) return;
        var reason = data.Reason?.Trim().ToLowerInvariant() is "legal" or "rights" or "editorial" ? data.Reason!.Trim().ToLowerInvariant() : "editorial";
        var at = data.At == default ? clock.GetUtcNow() : data.At;

        var known = await store.OpenWithdrawalsOfAsync(data.ItemId, ct);
        var posts = await ports.HoldingPostsAsync(data.ItemId, data.Version, ct);
        if (posts.Count == 0 && known.Count == 0) return;

        var by = await ports.WithdrawnByAsync(data.ItemId, data.Version, ct) ?? "storage";
        // Posts that already show a placeholder of this file, and were told it may come back: it may not any more.
        foreach (var again in known.Where(w => w.State == AssetWithdrawalStates.Reinstated && !posts.Contains(w.PostId)
                     && (data.Version is null || w.FileVersion is null || w.FileVersion == data.Version)))
            again.WithdrawAgain(data.Version, reason, by, at, WithdrawnOriginals.None);
        if (posts.Count == 0) return;

        var file = (await assets.FilesAsync([data.ItemId.ToString("D")], ct)).Values.FirstOrDefault();
        var mediaId = file?.Texts is null ? null : data.ItemId.ToString("D");
        var current = await ports.SizeAsync(data.ItemId, ct);

        foreach (var postId in posts)
        {
            if (await store.PostForCorrectionAsync(postId, ct) is not { PublishedAt: not null, PublishedDocumentJson: { } json } post) continue;
            var live = PostDetails.ReadDocument(json, post.PublishedTitle ?? post.Title, post.PublishedBody ?? "", $"Post {post.Id} has an invalid live document.");
            var affected = WithdrawnAssets.Affected(live, data.ItemId, data.Version);
            if (affected.Count == 0) continue;

            var slots = new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.Ordinal);
            foreach (var node in affected)
                slots[node.NodeId] = await SlotsAsync(node.SchemaId, node.SchemaVersion, node.Content, data.ItemId, ct);

            var (corrected, removed) = WithdrawnAssets.Replace(live, data.ItemId, data.Version, slots, content =>
            {
                var pin = WithdrawnAssets.PinOf(content, data.ItemId);
                var width = Number(pin, "width");
                var height = Number(pin, "height");
                if (width is null || height is null) (width, height) = (current?.Width, current?.Height);
                return WithdrawnAssets.Placeholder(reason, at, mediaId, data.ItemId, width, height);
            });
            var (translations, texts) = WithdrawnAssets.DropTexts(post.PublishedTranslations, removed);
            var originals = new WithdrawnOriginals(removed, texts);

            var detail = $"{reason}: file {data.ItemId:D}" + (data.Version is { } v ? " version " + v.ToString(CultureInfo.InvariantCulture) : "");
            post.CorrectLive(by, corrected, translations, PostLiveChange.AssetWithdrawn, clock.GetUtcNow(), detail);

            if (known.FirstOrDefault(w => w.PostId == post.Id) is { } open) open.WithdrawAgain(data.Version, reason, by, at, originals);
            else store.Add(AssetWithdrawal.Open(post, data.ItemId, data.Version, reason, by, at, originals));

            var dropped = cache.ForgetPost(tenant.TenantId ?? envelope.TenantId, post.Id);
            log.LogInformation("File {File} withdrawn ({Reason}): post {Post} corrected, {Count} rendered pages dropped", data.ItemId, reason,
                post.Id, dropped);
        }
    }

    /// <summary>
    /// The values that describe the file in a node: the field's caption, alt and credit slots; without the field (or for a
    /// list), the usual names.
    /// </summary>
    private async Task<IReadOnlyCollection<string>> SlotsAsync(string field, int version, JsonElement content, Guid itemId, CancellationToken ct)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        var known = await assets.FieldAsync(field, version, ct);
        var slots = known is null ? null : AssetPinning.Slots(known);
        // A node with one file value: its own caption, alt and credit are the file's.
        var files = content.EnumerateObject().Count(p => p.Name != PostAssetPins.Key && p.Value.ValueKind == JsonValueKind.String
            && Guid.TryParse(p.Value.GetString(), out _));
        foreach (var key in WithdrawnAssets.FileKeys(content, itemId))
        {
            if (slots is not null && slots.TryGetValue(key, out var own))
            {
                found.UnionWith(own.Values.Select(s => s.Key));
                continue;
            }
            found.UnionWith([key + "Alt", key + "Caption", key + "Credit"]);
            if (files <= 1) found.UnionWith(["alt", "caption", "credit", "creditText"]);
        }
        return found;
    }

    private static int? Number(JsonElement? pin, string name) =>
        pin is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
        && v.TryGetInt32(out var n) ? n : null;
}

/// <summary>On <c>storage.file-reinstated.v1</c>: nothing is put back by itself; the open work items offer it.</summary>
public sealed class FileReinstatedHandler(IContentStore store, TimeProvider clock) : IIntegrationEventHandler
{
    public const string Type = "storage.file-reinstated.v1";

    public async Task HandleAsync(IntegrationEnvelope envelope, CancellationToken ct)
    {
        var data = envelope.DataAs<StorageFileReinstated>();
        // A reinstated version does not bring back a file withdrawn as a whole.
        foreach (var withdrawal in await store.OpenWithdrawalsOfAsync(data.ItemId, ct))
            if (data.Version is null || withdrawal.FileVersion == data.Version)
                withdrawal.Reinstate(data.At == default ? clock.GetUtcNow() : data.At);
    }
}

/// <summary>
/// Closes a post's work items as its live version changes: published again without the file (replaced), with the
/// reinstated file (put back), or taken down.
/// </summary>
public sealed class WithdrawalFollower(IContentStore store, TimeProvider clock) : IDomainEventHandler<PostLiveChanged>
{
    public async Task HandleAsync(PostLiveChanged change, CancellationToken ct)
    {
        if (change.Change is not (PostLiveChange.Published or PostLiveChange.Republished or PostLiveChange.Removed) || change.Post.Id <= 0) return;
        var open = await store.OpenWithdrawalsAsync(change.Post.Id, ct);
        if (open.Count == 0) return;
        var post = change.Post;
        var live = change.Change == PostLiveChange.Removed || post.PublishedDocumentJson is not { } json
            ? null
            : PostDetails.ReadDocument(json, post.PublishedTitle ?? post.Title, post.PublishedBody ?? "", $"Post {post.Id} has an invalid live document.");
        foreach (var withdrawal in open)
        {
            if (live is null)
            {
                withdrawal.Close(AssetWithdrawalStates.Unpublished, change.By, clock.GetUtcNow());
                continue;
            }
            var (file, placeholder) = WithdrawnAssets.Uses(live, withdrawal.ItemId);
            if (!file && !placeholder) withdrawal.Close(AssetWithdrawalStates.Replaced, change.By, clock.GetUtcNow());
            else if (file && !placeholder && withdrawal.State == AssetWithdrawalStates.Reinstated)
                withdrawal.Close(AssetWithdrawalStates.PutBack, change.By, clock.GetUtcNow());
        }
    }
}

/// <summary>Releases a corrected post's old holds once the correction is committed (see <see cref="PostAssetHolds"/>).</summary>
public sealed class AssetHoldsAfterWithdrawal(IContentStore store, AssetPinning pinning, ILogger<AssetHoldsAfterWithdrawal> log) : IFeedCommitObserver
{
    public async Task CommittedAsync(IReadOnlyList<FeedEntry> entries, CancellationToken ct)
    {
        foreach (var postId in entries.Where(e => e.Type == FeedEventTypes.PostChanged && e.Detail == Post.AssetWithdrawnAction && e.PostId is not null)
                     .Select(e => e.PostId!.Value).Distinct())
        {
            try
            {
                // After the commit the context may still carry the finished transaction: the post it saved, without a query.
                if (await store.SavedPostAsync(postId, ct) is not { PublishedDocumentJson: { } json } post) continue;
                var live = PostDetails.ReadDocument(json, post.PublishedTitle ?? post.Title, post.PublishedBody ?? "", $"Post {postId} has an invalid live document.");
                await pinning.HoldAsync(postId, live, ct);
            }
            catch (Exception e)
            {
                log.LogWarning(e, "The old file holds of post {Post} were not released", postId);
            }
        }
    }
}
