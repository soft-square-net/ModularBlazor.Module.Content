using System.Text.Json;
using System.Text.Json.Nodes;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

/// <summary>
/// MD2 on the page: a live post's empty caption, alt or credit shows Media's text pinned at publish
/// (<see cref="PostAssetPins"/>), in the page's culture (<c>ar-EG</c>, then <c>ar</c>; never another language), and
/// its files are asked of Storage at the pinned versions (<see cref="Versions"/>). Done here, before the renderer, so it
/// works with every version of DynamicFields.Rendering (a version that resolves pins itself finds them filled already).
/// </summary>
public static class PublishedAssetTexts
{
    /// <summary>The tree with every node's empty slots filled from its pins; the same tree when nothing changes.</summary>
    public static RenderContent Resolve(RenderContent root, IRenderCatalog catalog, string culture, int depth = 1)
    {
        if (depth > 16) return root;
        var children = root.Children?.Select(c => Resolve(c, catalog, culture, depth + 1)).ToList();
        var childrenChanged = children is not null && children.Where((c, i) => !ReferenceEquals(c, root.Children![i])).Any();
        var content = Fill(root.Content, catalog.Field(root.Field, root.FieldVersion), culture);
        return content is null && !childrenChanged
            ? root
            : root with { Content = content ?? root.Content, Children = childrenChanged ? children : root.Children };
    }

    /// <summary>The file versions the tree pins (the newest when two nodes pin one file at different versions).</summary>
    public static IReadOnlyDictionary<string, int> Versions(RenderContent root)
    {
        var versions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        void Walk(RenderContent c, int depth)
        {
            if (depth > 16) return;
            if (c.Content.ValueKind == JsonValueKind.Object && c.Content.TryGetProperty(PostAssetPins.Key, out var pins) && pins.ValueKind == JsonValueKind.Object)
                foreach (var pin in pins.EnumerateObject())
                    if (PostAssetPins.VersionOf(c.Content, pin.Name) is { } v && (!versions.TryGetValue(pin.Name, out var known) || v > known))
                        versions[pin.Name] = v;
            foreach (var child in c.Children ?? []) Walk(child, depth + 1);
        }
        Walk(root, 1);
        return versions;
    }

    /// <summary>A content with its empty slots filled from its pins; null when nothing changes.</summary>
    public static JsonElement? Fill(JsonElement content, RenderField? field, string culture)
    {
        if (field is null || content.ValueKind != JsonValueKind.Object || !content.TryGetProperty(PostAssetPins.Key, out var pins)
            || pins.ValueKind != JsonValueKind.Object)
            return null;
        JsonObject? copy = null;
        foreach (var (assetKey, slots) in AssetPinning.Slots(Of(field)))
        {
            if (!content.TryGetProperty(assetKey, out var v) || v.ValueKind != JsonValueKind.String || v.GetString() is not { Length: > 0 } id
                || !pins.TryGetProperty(id, out var pin) || Texts(pin) is not { } texts)
                continue;
            foreach (var (name, slot) in slots)
            {
                if (content.TryGetProperty(slot.Key, out var own) && own.ValueKind == JsonValueKind.String && own.GetString()!.Trim().Length > 0) continue;
                if (AssetPinning.TextIn(texts, culture, name) is not { } inherited) continue;
                copy ??= JsonNode.Parse(content.GetRawText())!.AsObject();
                copy[slot.Key] = inherited;
            }
        }
        return copy is null ? null : JsonSerializer.SerializeToElement(copy);
    }

    /// <summary>A renderer field as pinning sees it.</summary>
    public static AssetField Of(RenderField field) =>
        new(field.SchemaType ?? "", [.. field.Properties.Select(p => new AssetFieldValue(p.Key, p.Kind == PropertyKind.Asset,
            p.Kind is PropertyKind.Text or PropertyKind.RichText, p.Multiple, Required: false, p.SchemaProperty, p.Label))]);

    private static Dictionary<string, IReadOnlyDictionary<string, string>>? Texts(JsonElement pin)
    {
        if (pin.ValueKind != JsonValueKind.Object || !pin.TryGetProperty("texts", out var all) || all.ValueKind != JsonValueKind.Object) return null;
        var texts = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var language in all.EnumerateObject().Where(l => l.Value.ValueKind == JsonValueKind.Object))
            texts[language.Name] = language.Value.EnumerateObject().Where(t => t.Value.ValueKind == JsonValueKind.String)
                .ToDictionary(t => t.Name, t => t.Value.GetString()!, StringComparer.Ordinal);
        return texts;
    }
}
