using System.Text.Json;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UseCases.RichText;

/// <summary>The nodes and texts a check compares a save with.</summary>
internal static class RichTextNodes
{
    public static IReadOnlyDictionary<string, PostNode> ById(PostNode root) => ById([root]);

    /// <summary>Every node of these trees by its id (the first one wins).</summary>
    public static IReadOnlyDictionary<string, PostNode> ById(IEnumerable<PostNode> roots)
    {
        var found = new Dictionary<string, PostNode>(StringComparer.Ordinal);
        foreach (var node in Flatten(roots))
            if (node.NodeId is { Length: > 0 } id) found.TryAdd(id, node);
        return found;
    }

    /// <summary>Which content holds each node (its own node first, then those inside it).</summary>
    public static IReadOnlyDictionary<string, ContentItem> Owners(IReadOnlyCollection<ContentItem> contents)
    {
        var owners = new Dictionary<string, ContentItem>(StringComparer.Ordinal);
        foreach (var content in contents) owners.TryAdd(content.NodeId, content);
        foreach (var content in contents)
            foreach (var node in Flatten([content.Node]))
                if (node.NodeId is { Length: > 0 } id) owners.TryAdd(id, content);
        return owners;
    }

    /// <summary>The strings of a node's values.</summary>
    public static IReadOnlyCollection<string?> Texts(JsonElement values) =>
        values.ValueKind != JsonValueKind.Object ? []
            : [.. values.EnumerateObject().SelectMany(p => p.Value.ValueKind == JsonValueKind.Array
                ? p.Value.EnumerateArray().ToArray()
                : [p.Value]).Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString())];

    private static IEnumerable<PostNode> Flatten(IEnumerable<PostNode> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            foreach (var child in Flatten(node.Children ?? [])) yield return child;
        }
    }
}
