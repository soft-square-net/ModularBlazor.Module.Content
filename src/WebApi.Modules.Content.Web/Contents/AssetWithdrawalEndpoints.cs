using soft.square.net.WebApi.Modules.Content.UseCases.Withdrawals;

namespace soft.square.net.WebApi.Modules.Content.Web.Contents;

/// <summary>The body of putting a file back or dismissing: the version the caller saw. Its name is the OpenAPI schema name.</summary>
public sealed record AssetWithdrawalAction(int Version);

/// <summary>MD3: the work item of a withdrawn file (<c>/asset-withdrawals/{id}</c>). Who may is checked per post.</summary>
public static class AssetWithdrawalEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/asset-withdrawals/{id:guid}", async (Guid id, ISender sender, CancellationToken ct) =>
                (await sender.Send(new GetAssetWithdrawalQuery(id), ct)).ToOkResult())
            .RequireAuthorization()
            .WithName("Content_GetAssetWithdrawal")
            .WithSummary("A withdrawn file replaced in a live post: the post, the reason, the state and what the caller may do.");

        app.MapPost("/asset-withdrawals/{id:guid}/put-back", async (Guid id, AssetWithdrawalAction r, ISender sender, CancellationToken ct) =>
                (await sender.Send(new PutBackAssetCommand(id, r.Version), ct)).ToOkResult())
            .RequireAuthorization()
            .WithName("Content_PutBackAsset")
            .WithSummary("Put a reinstated file back into the live post (the publish right on it); 409 when it cannot be.");

        app.MapPost("/asset-withdrawals/{id:guid}/dismiss", async (Guid id, AssetWithdrawalAction r, ISender sender, CancellationToken ct) =>
                (await sender.Send(new DismissAssetWithdrawalCommand(id, r.Version), ct)).ToOkResult())
            .RequireAuthorization()
            .WithName("Content_DismissAssetWithdrawal")
            .WithSummary("Close the work item without a change (the post's owner or a publisher); the placeholder stays.");
    }
}
