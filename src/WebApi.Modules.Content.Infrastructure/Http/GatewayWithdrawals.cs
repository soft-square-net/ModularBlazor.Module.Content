using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using soft.square.net.WebApi.Modules.Content.UseCases.Withdrawals;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Http;

/// <summary>
/// MD3's questions to Storage, with Content's service client (<c>storage.lifecycle</c>): who holds a file
/// (<c>GET api/storage/items/{id}/holds</c>), its withdrawals (<c>GET .../withdrawals</c>) and an image's size.
/// </summary>
public sealed class GatewayWithdrawals(RenderGateway gateway) : IWithdrawalPorts
{
    private const string PostPrefix = "post:";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<int>> HoldingPostsAsync(Guid itemId, int? version, CancellationToken ct)
    {
        var http = await gateway.ServiceClientAsync(ct);
        using var response = await http.GetAsync($"api/storage/items/{itemId:D}/holds", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return [];
        // Anything else is retried: a post left showing a withdrawn file is not acceptable.
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Storage answered {(int)response.StatusCode} to the holds of file {itemId:D}: " +
                                           "give Content's service client storage.lifecycle.");
        var holds = await response.Content.ReadFromJsonAsync<List<HoldWire>>(Json, ct) ?? [];
        var posts = new List<int>();
        foreach (var hold in holds.Where(h => h.Owner == GatewayAssetPinning.Owner
                     && (version is null || h.FileVersion is null || h.FileVersion == version)))
            if (hold.Reference?.StartsWith(PostPrefix, StringComparison.Ordinal) == true
                && int.TryParse(hold.Reference.AsSpan(PostPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                posts.Add(id);
        return [.. posts.Distinct()];
    }

    public async Task<string?> WithdrawnByAsync(Guid itemId, int? version, CancellationToken ct) =>
        (await WithdrawalsAsync(itemId, ct)).Where(w => w.ReinstatedAt is null && w.Version == version).OrderByDescending(w => w.At)
        .Select(w => w.By).FirstOrDefault();

    public async Task<bool> IsWithdrawnAsync(Guid itemId, int? version, CancellationToken ct) =>
        (await WithdrawalsAsync(itemId, ct)).Any(w => w.ReinstatedAt is null && (w.Version is null || version is null || w.Version == version));

    public async Task<(int Width, int Height)?> SizeAsync(Guid itemId, CancellationToken ct) =>
        await GatewayAssetPinning.ImageSizeAsync(await gateway.ServiceClientAsync(ct), itemId.ToString("D"), null, ct);

    /// <summary>Best effort: none when Storage does not say.</summary>
    private async Task<IReadOnlyList<WithdrawalWire>> WithdrawalsAsync(Guid itemId, CancellationToken ct)
    {
        try
        {
            var http = await gateway.ServiceClientAsync(ct);
            using var response = await http.GetAsync($"api/storage/items/{itemId:D}/withdrawals", ct);
            return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<List<WithdrawalWire>>(Json, ct) ?? [] : [];
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException or InvalidOperationException
                                      || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return [];
        }
    }

    private sealed record HoldWire(string? Owner, string? Reference, int? FileVersion);

    private sealed record WithdrawalWire(int? Version, string? By, DateTimeOffset At, DateTimeOffset? ReinstatedAt);
}
