using soft.square.net.WebApi.Modules.Content.Core;
using System.Text.Json;
using System.Text.Json.Nodes;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.Core.Revisions;

/// <summary>
/// Builds the values a restore saves (as a new revision): the current tree with one node's values, or one of its values,
/// taken from an earlier revision. A value the earlier revision did not have is removed. Nodes are matched by id; a
/// node the current tree no longer has is brought back by restoring the whole revision (or the content that held it).
/// </summary>
public static class RevisionRestore
{
    /// <summary>
    /// <paramref name="current"/> with the node <paramref name="nodeId"/> as it was in <paramref name="earlier"/>: its
    /// values and style (what it holds stays as it is now), or, with <paramref name="key"/>, that one value.
    /// </summary>
    public static PostNode Node(PostNode current, PostNode earlier, string nodeId, string? key)
    {
        var then = Find(earlier, nodeId) ?? throw new DomainException(Texts.T("The earlier revision has no node '{0}'.", nodeId));
        if (Find(current, nodeId) is null)
            throw new DomainException(Texts.T("Node '{0}' is no longer there: restore the whole revision to bring it back.", nodeId));
        return Replace(current, nodeId, now => key is null
            ? now with { Content = then.Content.Clone(), Style = then.Style.Clone(), SchemaVersion = then.SchemaVersion }
            : now with { Content = WithValue(now.Content, then.Content, key) });
    }

    /// <summary>One value of <paramref name="values"/> set to what it is in <paramref name="earlier"/> (removed when it has none).</summary>
    public static JsonElement WithValue(JsonElement values, JsonElement earlier, string key)
    {
        var target = values.ValueKind == JsonValueKind.Object ? JsonNode.Parse(values.GetRawText())!.AsObject() : [];
        if (earlier.ValueKind == JsonValueKind.Object && earlier.TryGetProperty(key, out var then)) target[key] = JsonNode.Parse(then.GetRawText());
        else target.Remove(key);
        return JsonSerializer.SerializeToElement(target);
    }

    public static PostNode? Find(PostNode node, string nodeId)
    {
        if (node.NodeId == nodeId) return node;
        foreach (var child in node.Children ?? [])
            if (Find(child, nodeId) is { } found) return found;
        return null;
    }

    private static PostNode Replace(PostNode node, string nodeId, Func<PostNode, PostNode> change) =>
        node.NodeId == nodeId
            ? change(node)
            : node with { Children = [.. (node.Children ?? []).Select(c => Replace(c, nodeId, change))] };
}
