using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using soft.square.net.DynamicFields.Rendering.Logic;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Http;

/// <summary>
/// MD2's ports over the gateway, with Content's service client (<see cref="RenderGateway.ServiceClientAsync"/>: a
/// publisher may not see every file in Media, and the clock has no caller):
/// <list type="bullet">
/// <item>fields: <c>GET api/dynamicfields/fields/{key}/versions/{n}</c> (published versions do not change: cached per tenant);</item>
/// <item>files: each file's current version from <c>GET api/storage/items/{id}</c>, and Media's texts from
/// <c>POST api/media/files</c> (without Media, files go live with their versions pinned and no texts);</item>
/// <item>holds: <c>PUT api/storage/holds/sync</c> (<c>owner=content</c>, <c>reference=post:{id}</c>; the service client needs
/// <c>storage.lifecycle</c>).</item>
/// </list>
/// </summary>
public sealed class GatewayAssetPinning(RenderGateway gateway, ILogger<GatewayAssetPinning> log) : IAssetPinningPorts
{
    public const string Owner = "content";

    public static string Reference(int postId) => "post:" + postId.ToString(CultureInfo.InvariantCulture);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly ConcurrentDictionary<(string, string, int), AssetField> Fields = new();

    public async Task<AssetField?> FieldAsync(string key, int version, CancellationToken ct)
    {
        var tenant = gateway.TenantId ?? "";
        if (Fields.TryGetValue((tenant, key, version), out var known)) return known;
        try
        {
            var http = await gateway.ServiceClientAsync(ct);
            using var response = await http.GetAsync(
                $"api/dynamicfields/fields/{Uri.EscapeDataString(key)}/versions/{version.ToString(CultureInfo.InvariantCulture)}", ct);
            if (!response.IsSuccessStatusCode) return null;
            // DynamicFields answers { field: { ... } } (older versions: the field itself).
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
            var at = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("field", out var inner) && inner.ValueKind == JsonValueKind.Object ? inner : body;
            if (at.ValueKind != JsonValueKind.Object || at.Deserialize<FieldWire>(Json) is not { } wire) return null;
            var field = new AssetField(wire.SchemaType ?? "", [.. (wire.Properties ?? []).Where(p => p.Key is { Length: > 0 }).Select(p =>
                new AssetFieldValue(p.Key!, Is(p.Kind, "Asset"), Is(p.Kind, "Text") || Is(p.Kind, "RichText"), p.Multiple == true,
                    p.Required == true, p.SchemaProperty, p.Label)
                { HasFileRules = Is(p.Kind, "Asset") && AsksOfTheFile(p.Rules) })])
            { Rules = RulesOf(at) };
            Fields[(tenant, key, version)] = field;
            return field;
        }
        catch (Exception e) when (Quiet(e, ct))
        {
            log.LogWarning(e, "DynamicFields did not answer field {Field} version {Version}; its files go live unpinned", key, version);
            return null;
        }
    }

    public async Task<IReadOnlyDictionary<string, AssetFile>> FilesAsync(IReadOnlyCollection<string> fileIds, CancellationToken ct)
    {
        var result = new Dictionary<string, AssetFile>(StringComparer.OrdinalIgnoreCase);
        if (fileIds.Count == 0) return result;
        HttpClient http;
        try { http = await gateway.ServiceClientAsync(ct); }
        catch (Exception e) when (Quiet(e, ct))
        {
            log.LogWarning(e, "The gateway is not reachable; the publication's files go live unpinned");
            return result;
        }

        var texts = await MediaTextsAsync(http, fileIds, ct);
        foreach (var id in fileIds)
        {
            int? version = null;
            try
            {
                using var response = await http.GetAsync($"api/storage/items/{Uri.EscapeDataString(id)}", ct);
                if (response.IsSuccessStatusCode && (await response.Content.ReadFromJsonAsync<ItemDetailWire>(Json, ct))?.Item is { CurrentVersion: > 0 } item)
                    version = item.CurrentVersion;
            }
            catch (Exception e) when (Quiet(e, ct))
            {
                log.LogWarning(e, "Storage did not answer for file {File}; it goes live unpinned", id);
            }
            if (version is null && !texts.ContainsKey(id)) continue; // neither knows it
            var size = version is null ? null : await ImageSizeAsync(http, id, version, ct);
            result[id] = new AssetFile(version, texts.GetValueOrDefault(id)) { Width = size?.Width, Height = size?.Height };
        }
        return result;
    }

    public async Task<bool> SyncHoldsAsync(int postId, IReadOnlyList<(Guid FileId, int Version)> holds, CancellationToken ct)
    {
        try
        {
            var http = await gateway.ServiceClientAsync(ct);
            using var response = await http.PutAsJsonAsync("api/storage/holds/sync", new
            {
                owner = Owner,
                reference = Reference(postId),
                holds = holds.Select(h => new { itemId = h.FileId, fileVersion = h.Version }).ToList(),
                reason = "Shown by a published post"
            }, Json, ct);
            if (response.IsSuccessStatusCode) return true;
            log.LogWarning("Storage answered {Status} to the holds of post {Post}: give Content's service client storage.lifecycle so " +
                           "published posts keep their file versions", (int)response.StatusCode, postId);
            return false;
        }
        catch (Exception e) when (Quiet(e, ct))
        {
            log.LogWarning(e, "Storage did not answer for the holds of post {Post}", postId);
            return false;
        }
    }

    /// <summary>Media's texts by file id → language → alt / caption / credit; empty without Media or its permission.</summary>
    private async Task<Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>> MediaTextsAsync(HttpClient http,
        IReadOnlyCollection<string> fileIds, CancellationToken ct)
    {
        var result = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>(StringComparer.OrdinalIgnoreCase);
        var ids = fileIds.Select(i => Guid.TryParse(i, out var g) ? g : (Guid?)null).OfType<Guid>().Distinct().ToList();
        foreach (var chunk in ids.Chunk(200))
        {
            try
            {
                using var response = await http.PostAsJsonAsync("api/media/files", new { fileIds = chunk }, Json, ct);
                if (!response.IsSuccessStatusCode)
                {
                    log.LogDebug("Media answered {Status}; files go live without Media's texts", (int)response.StatusCode);
                    break;
                }
                foreach (var item in await response.Content.ReadFromJsonAsync<List<MediaWire>>(Json, ct) ?? [])
                {
                    var byLanguage = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
                    foreach (var text in item.Texts ?? [])
                    {
                        if (string.IsNullOrWhiteSpace(text.Language)) continue;
                        var names = new Dictionary<string, string>(StringComparer.Ordinal);
                        if (!string.IsNullOrWhiteSpace(text.AltText)) names["alt"] = text.AltText.Trim();
                        if (!string.IsNullOrWhiteSpace(text.Caption)) names["caption"] = text.Caption.Trim();
                        if (!string.IsNullOrWhiteSpace(text.Credit)) names["credit"] = text.Credit.Trim();
                        byLanguage[text.Language] = names;
                    }
                    result[item.FileId.ToString()] = byLanguage;
                }
            }
            catch (Exception e) when (Quiet(e, ct))
            {
                log.LogDebug(e, "Media did not answer; files go live without Media's texts");
                break;
            }
        }
        return result;
    }

    /// <summary>An image's size (<c>GET api/storage/items/{id}/image</c>); null for other files, or when Storage does not say.</summary>
    internal static async Task<(int Width, int Height)?> ImageSizeAsync(HttpClient http, string fileId, int? version, CancellationToken ct)
    {
        try
        {
            var query = version is { } v ? "?fileVersion=" + v.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
            using var response = await http.GetAsync($"api/storage/items/{Uri.EscapeDataString(fileId)}/image{query}", ct);
            if (!response.IsSuccessStatusCode) return null;
            var image = await response.Content.ReadFromJsonAsync<ImageWire>(Json, ct);
            return image is { Width: > 0, Height: > 0 } ? (image.Width, image.Height) : null;
        }
        catch (Exception e) when (Quiet(e, ct))
        {
            return null;
        }
    }

    /// <summary>The field's values as its value rules read them; null when it has no rules, or they cannot be read.</summary>
    private static IReadOnlyList<LogicValue>? RulesOf(JsonElement field)
    {
        try
        {
            var values = field.Deserialize<RenderField>(RenderJson.Options) is { Properties: not null } read ? RenderLogic.ValuesOf(read) : null;
            return values is not null && ValueLogic.HasRules(values) ? values : null;
        }
        catch (JsonException) { return null; } // the static "required" still applies
    }

    private static readonly string[] FileRuleNames = ["extensions", "minSize", "maxSize", "minWidth", "minHeight"];

    // Read from the JSON: the pinned DynamicFields.Rendering package may be older than these rules.
    private static bool AsksOfTheFile(JsonElement? rules) =>
        rules is { ValueKind: JsonValueKind.Object } set
        && FileRuleNames.Any(name => set.TryGetProperty(name, out var limit) && limit.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined));

    private static bool Is(string? kind, string name) => string.Equals(kind, name, StringComparison.OrdinalIgnoreCase);

    private static bool Quiet(Exception e, CancellationToken ct) =>
        e is HttpRequestException or JsonException or NotSupportedException or InvalidOperationException
        || (e is TaskCanceledException && !ct.IsCancellationRequested);

    private sealed record FieldWire(string? SchemaType, List<PropertyWire>? Properties);

    private sealed record PropertyWire(string? Key, string? Label, string? Kind, bool? Multiple, bool? Required, string? SchemaProperty, JsonElement? Rules);

    private sealed record ItemDetailWire(ItemWire? Item);

    private sealed record ItemWire(int CurrentVersion);

    private sealed record ImageWire(int Width, int Height);

    private sealed record MediaWire(Guid FileId, List<MediaTextWire>? Texts);

    private sealed record MediaTextWire(string? Language, string? AltText, string? Caption, string? Credit);
}
