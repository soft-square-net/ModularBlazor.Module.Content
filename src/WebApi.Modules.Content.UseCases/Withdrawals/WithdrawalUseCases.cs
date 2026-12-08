using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.WithdrawalAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Withdrawals;

/// <summary>A withdrawn file's work item.</summary>
/// <param name="State"><c>open</c>, <c>reinstated</c>, <c>replaced</c>, <c>put-back</c>, <c>dismissed</c> or <c>unpublished</c>.</param>
/// <param name="CanPutBack">The file was reinstated and the caller may publish the post.</param>
public sealed record AssetWithdrawalView(Guid Id, int PostId, string PostTitle, Guid ItemId, int? FileVersion, string Reason, string WithdrawnBy,
    DateTimeOffset WithdrawnAt, string State, DateTimeOffset? ReinstatedAt, string? ClosedBy, DateTimeOffset? ClosedAt, int Version,
    bool CanPutBack, bool CanDismiss);

/// <summary>Who may see and act on a withdrawal: the post's owner and those who see the post; putting back needs the publish right.</summary>
public sealed class WithdrawalViews(IContentStore store, PostAccess access, PostDetails details)
{
    public async Task<(AssetWithdrawal Withdrawal, Post Post, AssetWithdrawalView View)?> FindAsync(Guid id, CancellationToken ct)
    {
        if (await store.WithdrawalAsync(id, ct) is not { } withdrawal) return null;
        if (await store.PostForCorrectionAsync(withdrawal.PostId, ct) is not { } post) return null;
        if (post.OwnerId != access.Me && !await details.SeesAsync(post, ct)) return null;
        return (withdrawal, post, await ViewAsync(withdrawal, post, ct));
    }

    public async Task<AssetWithdrawalView> ViewAsync(AssetWithdrawal w, Post post, CancellationToken ct)
    {
        var publisher = await access.HasAsync(ContentPermissions.Publish, post.Scopes, ct);
        return new AssetWithdrawalView(w.Id, w.PostId, w.Title, w.ItemId, w.FileVersion, w.Reason, w.WithdrawnBy, w.WithdrawnAt, w.State,
            w.ReinstatedAt, w.ClosedBy, w.ClosedAt, w.Version,
            CanPutBack: w.State == AssetWithdrawalStates.Reinstated && publisher,
            CanDismiss: !w.IsClosed && (publisher || post.OwnerId == access.Me));
    }
}

public sealed record GetAssetWithdrawalQuery(Guid Id) : IQuery<Result<AssetWithdrawalView>>;

public sealed class GetAssetWithdrawalHandler(WithdrawalViews views) : IQueryHandler<GetAssetWithdrawalQuery, Result<AssetWithdrawalView>>
{
    public async ValueTask<Result<AssetWithdrawalView>> Handle(GetAssetWithdrawalQuery query, CancellationToken ct) =>
        await views.FindAsync(query.Id, ct) is { } found
            ? found.View
            : Result<AssetWithdrawalView>.NotFound(Texts.T("The withdrawal was not found."));
}

/// <summary>Puts a reinstated file back into the live post: a correction like the withdrawal, by someone who may publish it.</summary>
public sealed record PutBackAssetCommand(Guid Id, int Version) : ICommand<Result<AssetWithdrawalView>>;

public sealed class PutBackAssetHandler(WithdrawalViews views, PostAccess access, IContentStore store, IWithdrawalPorts ports)
    : ICommandHandler<PutBackAssetCommand, Result<AssetWithdrawalView>>
{
    public async ValueTask<Result<AssetWithdrawalView>> Handle(PutBackAssetCommand command, CancellationToken ct)
    {
        if (await views.FindAsync(command.Id, ct) is not { } found)
            return Result<AssetWithdrawalView>.NotFound(Texts.T("The withdrawal was not found."));
        var (withdrawal, post, _) = found;
        if (!await access.HasAsync(ContentPermissions.Publish, post.Scopes, ct))
            return Result<AssetWithdrawalView>.Forbidden(Texts.T("You may not put a file back into this post ({0}).", ContentPermissions.Publish));
        if (withdrawal.Version != command.Version) return Result<AssetWithdrawalView>.Conflict(Texts.T("It changed meanwhile: read it again."));
        if (withdrawal.State != AssetWithdrawalStates.Reinstated)
            return Result<AssetWithdrawalView>.Conflict(Texts.T("Only a reinstated file can be put back."));
        if (await ports.IsWithdrawnAsync(withdrawal.ItemId, withdrawal.FileVersion, ct))
            return Result<AssetWithdrawalView>.Conflict(Texts.T("The file is still withdrawn in Storage."));
        if (post.PublishedAt is null || post.PublishedDocumentJson is not { } json)
            return Result<AssetWithdrawalView>.Conflict(Texts.T("This post is not published any more."));

        var live = PostDetails.ReadDocument(json, post.PublishedTitle ?? post.Title, post.PublishedBody ?? "", $"Post {post.Id} has an invalid live document.");
        var originals = withdrawal.Originals;
        var (restored, any) = WithdrawnAssets.PutBack(live, withdrawal.ItemId, originals.Nodes);
        if (!any) return Result<AssetWithdrawalView>.Conflict(Texts.T("The live post has no placeholder of this file any more."));
        // Closed first: the follower of the live change then leaves it alone, and who asked is kept.
        withdrawal.Close(AssetWithdrawalStates.PutBack, access.Me, access.Now);
        post.CorrectLive(access.Me, restored, WithdrawnAssets.RestoreTexts(post.PublishedTranslations, originals.Translations),
            PostLiveChange.Republished, access.Now, $"file {withdrawal.ItemId:D}");
        await store.SaveChangesAsync(ct);
        return await views.ViewAsync(withdrawal, post, ct);
    }
}

/// <summary>Closes the work item without a change: the placeholder stays.</summary>
public sealed record DismissAssetWithdrawalCommand(Guid Id, int Version) : ICommand<Result<AssetWithdrawalView>>;

public sealed class DismissAssetWithdrawalHandler(WithdrawalViews views, PostAccess access, IContentStore store)
    : ICommandHandler<DismissAssetWithdrawalCommand, Result<AssetWithdrawalView>>
{
    public async ValueTask<Result<AssetWithdrawalView>> Handle(DismissAssetWithdrawalCommand command, CancellationToken ct)
    {
        if (await views.FindAsync(command.Id, ct) is not { } found)
            return Result<AssetWithdrawalView>.NotFound(Texts.T("The withdrawal was not found."));
        var (withdrawal, post, view) = found;
        if (withdrawal.IsClosed || withdrawal.Version != command.Version)
            return Result<AssetWithdrawalView>.Conflict(Texts.T("It changed meanwhile: read it again."));
        if (!view.CanDismiss)
            return Result<AssetWithdrawalView>.Forbidden(Texts.T("Only the post's owner or a publisher ({0}) may dismiss this.", ContentPermissions.Publish));
        withdrawal.Close(AssetWithdrawalStates.Dismissed, access.Me, access.Now);
        await store.SaveChangesAsync(ct);
        return await views.ViewAsync(withdrawal, post, ct);
    }
}
