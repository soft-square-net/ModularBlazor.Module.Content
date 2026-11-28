using System.Text.Json;

namespace soft.square.net.Module.Content;

/// <summary>
/// The kinds a new content of a post can be of: the blocks the post's kind takes, as its published DynamicFields field
/// version says (<c>GET /api/dynamicfields/fields/{key}/versions/{n}</c>: <c>field.children</c>, each pinned to a version
/// of its own, which a new content must be made with). Plain functions (no Blazor, no HTTP), so the unit tests compile
/// this file.
/// </summary>
public static class BlockKinds
{
    /// <summary>A block a field takes: its key, the version it is pinned to, and how many of them (null: any number).</summary>
    public sealed record Child(string Key, int Version, int Min, int? Max);

    /// <summary>What the pages read of a field version: its title and the blocks it takes.</summary>
    public sealed record Field(string? Title, IReadOnlyList<Child> Children)
    {
        /// <summary>
        /// Whether a content of this field needs parts inside it (a gallery's images). No Content page adds parts, so such a
        /// content could never pass DynamicFields' check.
        /// </summary>
        public bool NeedsParts => Children.Any(c => c.Min > 0);
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record VersionWire(FieldWire? Field);
    private sealed record FieldWire(string? Title, List<ChildWire>? Children);
    private sealed record ChildWire(string? FieldKey, int Version, int Min, int? Max);

    /// <summary>The field of DynamicFields' answer; null when it is not one.</summary>
    public static Field? Read(string json)
    {
        if (JsonSerializer.Deserialize<VersionWire>(json, Json)?.Field is not { } field) return null;
        return new Field(field.Title, [.. (field.Children ?? []).Where(c => !string.IsNullOrWhiteSpace(c.FieldKey) && c.Version > 0)
            .Select(c => new Child(c.FieldKey!, c.Version, c.Min, c.Max))]);
    }

    /// <summary>Whether the post has as many contents of this block as its kind takes.</summary>
    public static bool IsFull(Child block, IEnumerable<string> usedKeys) =>
        block.Max is { } max && usedKeys.Count(k => k == block.Key) >= max;
}
