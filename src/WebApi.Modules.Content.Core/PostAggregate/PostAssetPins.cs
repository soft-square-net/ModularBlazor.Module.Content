using System.Text.Json;
using System.Text.Json.Nodes;

namespace soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

/// <summary>
/// MD2: what a published document pins of the files it shows, kept in each node's content under <see cref="Key"/>
/// (<c>$assets</c>), by file id: the file version it went live with and Media's caption, alt and credit then, per
/// language (the same shape as DynamicFields.Rendering's <c>AssetPins</c>):
/// <code>"$assets": { "0193…": { "fileVersion": 3, "texts": { "ar": { "alt": "…" }, "en": { … } } } }</code>
/// The file values stay file ids. Only a publication writes pins; a working document has none.
/// </summary>
public static class PostAssetPins
{
    public const string Key = "$assets";

    /// <summary>The version a node pins of a file, or null (no pin, or not pinned to a version).</summary>
    public static int? VersionOf(JsonElement? content, string fileId) =>
        content is { ValueKind: JsonValueKind.Object } c && c.TryGetProperty(Key, out var pins) && pins.ValueKind == JsonValueKind.Object
        && pins.TryGetProperty(fileId, out var pin) && pin.ValueKind == JsonValueKind.Object
        && pin.TryGetProperty("fileVersion", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)
            ? n
            : null;

    /// <summary>Every file version a document pins (file id → versions, a file pinned by several nodes may have several).</summary>
    public static IReadOnlyList<(Guid FileId, int Version)> Versions(PostDocument document)
    {
        var found = new HashSet<(Guid, int)>();
        void Read(JsonElement content)
        {
            if (content.ValueKind != JsonValueKind.Object || !content.TryGetProperty(Key, out var pins) || pins.ValueKind != JsonValueKind.Object) return;
            foreach (var pin in pins.EnumerateObject())
                if (Guid.TryParse(pin.Name, out var id) && VersionOf(content, pin.Name) is { } version)
                    found.Add((id, version));
        }
        Read(document.Content);
        foreach (var node in Walk(document.Children)) Read(node.Content);
        return [.. found.OrderBy(f => f.Item1).ThenBy(f => f.Item2)];
    }

    /// <summary>Whether any node of the document has pins.</summary>
    public static bool Any(PostDocument document) =>
        HasPins(document.Content) || Walk(document.Children).Any(n => HasPins(n.Content));

    /// <summary>The document without pins (a working copy made from a published one must not carry them).</summary>
    public static PostDocument Strip(PostDocument document) =>
        !Any(document) ? document : document with { Content = Strip(document.Content), Children = Strip(document.Children) };

    /// <summary>A node's content without its pins.</summary>
    public static JsonElement Strip(JsonElement content)
    {
        if (!HasPins(content)) return content;
        var copy = JsonNode.Parse(content.GetRawText())!.AsObject();
        copy.Remove(Key);
        return JsonSerializer.SerializeToElement(copy);
    }

    /// <summary>
    /// Whether two stored documents are the same but for pins and the publish date: a post published without contents goes
    /// live with its working document plus pins, and is still "the working version"; and the first publication puts the real
    /// publish date into the live copy only (<see cref="PostDocument.WithPublishDate"/>), which is no change of the text.
    /// </summary>
    public static bool SameIgnoringPins(string? published, string? working)
    {
        if (published == working) return true;
        if (published is null || working is null) return false;
        try
        {
            var a = JsonSerializer.Deserialize<PostDocument>(published, PostJson.Options);
            var b = JsonSerializer.Deserialize<PostDocument>(working, PostJson.Options);
            return a is not null && b is not null
                && JsonSerializer.Serialize(WithoutPublishDate(Strip(a)), PostJson.Options)
                    == JsonSerializer.Serialize(WithoutPublishDate(b), PostJson.Options);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static PostDocument WithoutPublishDate(PostDocument document)
    {
        if (document.Content.ValueKind != JsonValueKind.Object || !document.Content.TryGetProperty(PostDocument.DatePublishedKey, out _)) return document;
        var copy = JsonNode.Parse(document.Content.GetRawText())!.AsObject();
        copy.Remove(PostDocument.DatePublishedKey);
        return document with { Content = JsonSerializer.SerializeToElement(copy) };
    }

    private static bool HasPins(JsonElement content) => content.ValueKind == JsonValueKind.Object && content.TryGetProperty(Key, out _);

    private static IReadOnlyList<PostNode> Strip(IReadOnlyList<PostNode>? nodes) =>
        [.. (nodes ?? []).Select(n => n with { Content = Strip(n.Content), Children = Strip(n.Children) })];

    private static IEnumerable<PostNode> Walk(IReadOnlyList<PostNode>? nodes, int depth = 1) =>
        depth > 16 ? [] : (nodes ?? []).SelectMany(n => Walk(n.Children, depth + 1).Prepend(n));
}
