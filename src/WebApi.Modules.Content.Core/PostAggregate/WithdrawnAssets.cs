using System.Text.Json;
using System.Text.Json.Nodes;

namespace soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

/// <summary>What a withdrawal took out of one node, kept so that "Put back" can restore it.</summary>
/// <param name="NodeId">The node (<see cref="PostTranslationRules.RootId"/> for the root).</param>
/// <param name="Files">The keys that showed the file (a single value or a list).</param>
/// <param name="FileId">The file id as the content wrote it.</param>
/// <param name="Slots">The caption, alt and credit values dropped, by key.</param>
/// <param name="Pin">The node's pin of the file (<see cref="PostAssetPins"/>).</param>
public sealed record WithdrawnNode(string NodeId, IReadOnlyList<string> Files, string FileId,
    IReadOnlyDictionary<string, JsonElement> Slots, JsonElement? Pin);

/// <summary>A live translation of a dropped caption, alt or credit.</summary>
public sealed record WithdrawnText(string Language, string NodeId, string Key, TranslatedText Text);

/// <summary>Everything a withdrawal took out of a post's live version.</summary>
public sealed record WithdrawnOriginals(IReadOnlyList<WithdrawnNode> Nodes, IReadOnlyList<WithdrawnText> Translations)
{
    public static readonly WithdrawnOriginals None = new([], []);

    public WithdrawnOriginals Add(WithdrawnOriginals more) => new([.. Nodes, .. more.Nodes], [.. Translations, .. more.Translations]);

    public string ToJson() => JsonSerializer.Serialize(this, PostJson.Options);

    public static WithdrawnOriginals Read(string? json) =>
        string.IsNullOrWhiteSpace(json) ? None : JsonSerializer.Deserialize<WithdrawnOriginals>(json, PostJson.Options) ?? None;
}

/// <summary>
/// MD3: a withdrawn file in a published document. Its asset value becomes a placeholder object
/// (<c>{ "withdrawn": { "reason", "at" }, "mediaId", "itemId", "width", "height" }</c>) with no address, caption, alt or
/// credit; the node's pin of the file and the values that describe it go too. Pure functions over documents.
/// </summary>
public static class WithdrawnAssets
{
    public const string Key = "withdrawn";

    public static JsonElement Placeholder(string reason, DateTimeOffset at, string? mediaId, Guid itemId, int? width, int? height)
    {
        var value = new JsonObject
        {
            [Key] = new JsonObject
            {
                ["reason"] = reason,
                ["at"] = at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture)
            },
            ["mediaId"] = mediaId,
            ["itemId"] = itemId.ToString("D")
        };
        if (width is > 0 && height is > 0)
        {
            value["width"] = width;
            value["height"] = height;
        }
        return JsonSerializer.SerializeToElement(value);
    }

    /// <summary>The file a placeholder stands for; null when the value is no placeholder.</summary>
    public static Guid? ItemOf(JsonElement value) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(Key, out var w) && w.ValueKind == JsonValueKind.Object
        && value.TryGetProperty("itemId", out var id) && id.ValueKind == JsonValueKind.String && Guid.TryParse(id.GetString(), out var item)
            ? item
            : null;

    private static bool IsFile(JsonElement value, Guid itemId) =>
        value.ValueKind == JsonValueKind.String && Guid.TryParse(value.GetString(), out var id) && id == itemId;

    /// <summary>The keys of a node's values that show the file (its pins are not values).</summary>
    public static IReadOnlyList<string> FileKeys(JsonElement content, Guid itemId) =>
        content.ValueKind != JsonValueKind.Object
            ? []
            : [.. content.EnumerateObject()
                .Where(p => p.Name != PostAssetPins.Key
                    && (IsFile(p.Value, itemId) || (p.Value.ValueKind == JsonValueKind.Array && p.Value.EnumerateArray().Any(v => IsFile(v, itemId)))))
                .Select(p => p.Name)];

    /// <summary>Whether the document still names the file, and whether it holds a placeholder of it.</summary>
    public static (bool File, bool Placeholder) Uses(PostDocument document, Guid itemId)
    {
        bool file = false, placeholder = false;
        foreach (var (_, _, _, content) in Nodes(document))
        {
            file |= FileKeys(content, itemId).Count > 0;
            if (content.ValueKind != JsonValueKind.Object) continue;
            foreach (var p in content.EnumerateObject())
                placeholder |= ItemOf(p.Value) == itemId
                    || (p.Value.ValueKind == JsonValueKind.Array && p.Value.EnumerateArray().Any(v => ItemOf(v) == itemId));
        }
        return (file, placeholder);
    }

    /// <summary>Every node: its id, field, field version and values; the root first.</summary>
    public static IEnumerable<(string NodeId, string SchemaId, int SchemaVersion, JsonElement Content)> Nodes(PostDocument document)
    {
        yield return (PostTranslationRules.RootId, document.SchemaId, document.SchemaVersion, document.Content);
        foreach (var node in Walk(document.Children, 1)) yield return (node.NodeId, node.SchemaId, node.SchemaVersion, node.Content);
    }

    /// <summary>
    /// The nodes that show the file, of one version only when <paramref name="version"/> is given (a node shows it when it
    /// pins that version; a node that pins none is left alone).
    /// </summary>
    public static IReadOnlyList<(string NodeId, string SchemaId, int SchemaVersion, JsonElement Content)> Affected(PostDocument document,
        Guid itemId, int? version) =>
        [.. Nodes(document).Where(n => FileKeys(n.Content, itemId) is { Count: > 0 } keys
            && (version is null || PostAssetPins.VersionOf(n.Content, WrittenId(n.Content, keys, itemId)) == version))];

    private static string WrittenId(JsonElement content, IReadOnlyList<string> keys, Guid itemId)
    {
        var value = content.GetProperty(keys[0]);
        if (value.ValueKind == JsonValueKind.Array) value = value.EnumerateArray().First(v => IsFile(v, itemId));
        return value.GetString()!;
    }

    /// <summary>The pin a node keeps of the file, if any.</summary>
    public static JsonElement? PinOf(JsonElement content, Guid itemId)
    {
        if (content.ValueKind != JsonValueKind.Object || !content.TryGetProperty(PostAssetPins.Key, out var pins) || pins.ValueKind != JsonValueKind.Object)
            return null;
        foreach (var pin in pins.EnumerateObject())
            if (Guid.TryParse(pin.Name, out var id) && id == itemId) return pin.Value.Clone();
        return null;
    }

    /// <summary>
    /// The document with the file replaced in the affected nodes. <paramref name="slots"/> says which values describe it in a
    /// node (by node id), <paramref name="placeholder"/> the value that takes its place there.
    /// </summary>
    public static (PostDocument Document, IReadOnlyList<WithdrawnNode> Removed) Replace(PostDocument document, Guid itemId, int? version,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> slots, Func<JsonElement, JsonElement> placeholder)
    {
        var affected = Affected(document, itemId, version).Select(n => n.NodeId).ToHashSet(StringComparer.Ordinal);
        var removed = new List<WithdrawnNode>();

        JsonElement Change(string nodeId, JsonElement content)
        {
            if (!affected.Contains(nodeId)) return content;
            var keys = FileKeys(content, itemId);
            if (keys.Count == 0) return content;
            var written = WrittenId(content, keys, itemId);
            var pin = PinOf(content, itemId);
            var stand = placeholder(content);
            var copy = JsonNode.Parse(content.GetRawText())!.AsObject();
            foreach (var key in keys)
            {
                var value = content.GetProperty(key);
                copy[key] = value.ValueKind == JsonValueKind.Array
                    ? new JsonArray([.. value.EnumerateArray().Select(v => JsonNode.Parse((IsFile(v, itemId) ? stand : v).GetRawText()))])
                    : JsonNode.Parse(stand.GetRawText());
            }
            var dropped = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var slot in slots.GetValueOrDefault(nodeId) ?? [])
                if (!keys.Contains(slot) && content.TryGetProperty(slot, out var text))
                {
                    dropped[slot] = text.Clone();
                    copy.Remove(slot);
                }
            if (copy[PostAssetPins.Key] is JsonObject pins)
            {
                foreach (var name in pins.Select(p => p.Key).Where(n => Guid.TryParse(n, out var id) && id == itemId).ToList()) pins.Remove(name);
                if (pins.Count == 0) copy.Remove(PostAssetPins.Key);
            }
            removed.Add(new WithdrawnNode(nodeId, keys, written, dropped, pin));
            return JsonSerializer.SerializeToElement(copy);
        }

        var changed = Rewrite(document, Change);
        return (removed.Count == 0 ? document : changed, removed);
    }

    /// <summary>
    /// The document with the file back where its placeholder still is; a caption, alt or credit written since stays.
    /// <c>Restored</c> is false when no placeholder of it is left.
    /// </summary>
    public static (PostDocument Document, bool Restored) PutBack(PostDocument document, Guid itemId, IReadOnlyList<WithdrawnNode> originals)
    {
        var restored = false;

        JsonElement Change(string nodeId, JsonElement content)
        {
            if (content.ValueKind != JsonValueKind.Object) return content;
            var copy = JsonNode.Parse(content.GetRawText())!.AsObject();
            var changed = false;
            foreach (var original in originals.Where(o => o.NodeId == nodeId))
            {
                var any = false;
                foreach (var key in original.Files)
                {
                    if (!copy.ContainsKey(key)) continue;
                    var value = JsonSerializer.SerializeToElement(copy[key]);
                    if (ItemOf(value) == itemId)
                    {
                        copy[key] = original.FileId;
                        any = true;
                    }
                    else if (value.ValueKind == JsonValueKind.Array && value.EnumerateArray().Any(v => ItemOf(v) == itemId))
                    {
                        copy[key] = new JsonArray([.. value.EnumerateArray()
                            .Select(v => ItemOf(v) == itemId ? JsonValue.Create(original.FileId) : JsonNode.Parse(v.GetRawText()))]);
                        any = true;
                    }
                }
                if (!any) continue;
                restored = changed = true;
                foreach (var (slot, text) in original.Slots)
                    if (!copy.ContainsKey(slot)) copy[slot] = JsonNode.Parse(text.GetRawText());
                if (original.Pin is { } pin)
                {
                    if (copy[PostAssetPins.Key] is not JsonObject pins) copy[PostAssetPins.Key] = pins = new JsonObject();
                    pins[original.FileId] = JsonNode.Parse(pin.GetRawText());
                }
            }
            return changed ? JsonSerializer.SerializeToElement(copy) : content;
        }

        var result = Rewrite(document, Change);
        return (restored ? result : document, restored);
    }

    /// <summary>The translations without the dropped values, and what was taken out.</summary>
    public static (IReadOnlyList<PostTranslation> Translations, IReadOnlyList<WithdrawnText> Removed) DropTexts(
        IReadOnlyList<PostTranslation> translations, IReadOnlyList<WithdrawnNode> nodes)
    {
        var removed = new List<WithdrawnText>();
        var result = translations.Select(t =>
        {
            var byNode = t.Nodes.ToDictionary(n => n.Key, n => n.Value, StringComparer.Ordinal);
            foreach (var node in nodes)
            {
                if (!byNode.TryGetValue(node.NodeId, out var values)) continue;
                var kept = values.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);
                foreach (var key in node.Slots.Keys)
                    if (kept.Remove(key, out var text)) removed.Add(new WithdrawnText(t.Language, node.NodeId, key, text));
                byNode[node.NodeId] = kept;
            }
            return t with { Nodes = byNode.Where(n => n.Value.Count > 0).ToDictionary(n => n.Key, n => n.Value, StringComparer.Ordinal) };
        }).ToList();
        return (result, removed);
    }

    /// <summary>The translations with the dropped values back, where nothing was written in their place.</summary>
    public static IReadOnlyList<PostTranslation> RestoreTexts(IReadOnlyList<PostTranslation> translations, IReadOnlyList<WithdrawnText> texts) =>
        [.. translations.Select(t =>
        {
            var byNode = t.Nodes.ToDictionary(n => n.Key, n => n.Value, StringComparer.Ordinal);
            foreach (var text in texts.Where(x => string.Equals(x.Language, t.Language, StringComparison.OrdinalIgnoreCase)))
            {
                var values = byNode.TryGetValue(text.NodeId, out var known)
                    ? known.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal)
                    : new Dictionary<string, TranslatedText>(StringComparer.Ordinal);
                values.TryAdd(text.Key, text.Text);
                byNode[text.NodeId] = values;
            }
            return t with { Nodes = byNode };
        })];

    private static PostDocument Rewrite(PostDocument document, Func<string, JsonElement, JsonElement> change)
    {
        IReadOnlyList<PostNode> Children(IReadOnlyList<PostNode>? nodes, int depth) =>
            depth > 16 ? nodes ?? [] : [.. (nodes ?? []).Select(n => n with { Content = change(n.NodeId, n.Content), Children = Children(n.Children, depth + 1) })];

        return document with { Content = change(PostTranslationRules.RootId, document.Content), Children = Children(document.Children, 1) };
    }

    private static IEnumerable<PostNode> Walk(IReadOnlyList<PostNode>? nodes, int depth) =>
        depth > 16 ? [] : (nodes ?? []).SelectMany(n => Walk(n.Children, depth + 1).Prepend(n));
}
