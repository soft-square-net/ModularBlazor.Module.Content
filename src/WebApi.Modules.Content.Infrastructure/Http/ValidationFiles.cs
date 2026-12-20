using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using soft.square.net.DynamicFields.Contracts;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Http;

/// <summary>What Storage says of a file, as DynamicFields' content checks take it (<c>files</c>, by file id).</summary>
public sealed record ValidationFile(string? Name, long? Size, int? Width, int? Height);

/// <summary>
/// The facts of the files whose values have rules about them, for a content check: each field version's values from
/// DynamicFields, then <c>GET api/storage/items/{id}</c> (and <c>/image</c> for an image) with Content's service client,
/// as pinning reads them. Best effort: a file Storage does not answer for is left out, and DynamicFields then applies no
/// rule to it.
/// </summary>
public sealed class ValidationFiles(RenderGateway gateway, IAssetPinningPorts fields, ILogger<ValidationFiles> log)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyDictionary<string, ValidationFile>?> ForAsync(ContentNode root, CancellationToken ct)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await CollectAsync(root, ids, depth: 1, ct);
        if (ids.Count == 0) return null;

        var found = new Dictionary<string, ValidationFile>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var http = await gateway.ServiceClientAsync(ct);
            foreach (var id in ids)
                if (await FileAsync(http, id, ct) is { } file) found[id] = file;
        }
        catch (Exception e) when (Quiet(e, ct))
        {
            log.LogWarning(e, "Storage did not answer; {Count} files are not checked against their values' rules", ids.Count - found.Count);
        }
        return found;
    }

    private async Task CollectAsync(ContentNode node, HashSet<string> ids, int depth, CancellationToken ct)
    {
        if (node is null || depth > 16) return;
        if (await fields.FieldAsync(node.Field, node.FieldVersion, ct) is { } field && field.Values.Any(v => v.HasFileRules))
            foreach (var id in AssetPinning.FileIds(field with { Values = [.. field.Values.Where(v => v.HasFileRules)] }, node.Content))
                if (ids.Count < AssetPinning.MaxFiles && Guid.TryParse(id, out _)) ids.Add(id);
        foreach (var child in node.Children ?? []) await CollectAsync(child, ids, depth + 1, ct);
    }

    private async Task<ValidationFile?> FileAsync(HttpClient http, string id, CancellationToken ct)
    {
        using var response = await http.GetAsync($"api/storage/items/{Uri.EscapeDataString(id)}", ct);
        if (!response.IsSuccessStatusCode
            || (await response.Content.ReadFromJsonAsync<Details>(Json, ct))?.Item is not { } item) return null;
        var size = item.ContentType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true
            ? await GatewayAssetPinning.ImageSizeAsync(http, id, version: null, ct)
            : null;
        return new(item.Name, item.Size, size?.Width, size?.Height);
    }

    private static bool Quiet(Exception e, CancellationToken ct) =>
        e is HttpRequestException or JsonException or NotSupportedException or InvalidOperationException
        || (e is TaskCanceledException && !ct.IsCancellationRequested);

    private sealed record Details(Item? Item);

    private sealed record Item(string? Name, long? Size, string? ContentType);
}
