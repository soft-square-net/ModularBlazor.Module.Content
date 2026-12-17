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

    /// <summary>
    /// One value of a field: its key in the content, its English label (the field's author's words, which the pages
    /// translate), its kind (DynamicFields' <c>PropertyKind</c> by name: Text, Date, Choice, ...) and a choice's options.
    /// </summary>
    public sealed record Property(string Key, string Label, string Kind, IReadOnlyList<string> Options);

    /// <summary>What the pages read of a field version: its title, the blocks it takes, its values and its styles.</summary>
    public sealed record Field(string? Title, IReadOnlyList<Child> Children)
    {
        /// <summary>The field's values in the field's order (empty when the answer had none).</summary>
        public IReadOnlyList<Property> Properties { get; init; } = [];

        /// <summary>
        /// The keys of the field's style choices. Empty: the field has none. Null: the answer had no list of them, so it
        /// does not say which the field has.
        /// </summary>
        public IReadOnlyList<string>? StyleKeys { get; init; }

        /// <summary>
        /// Whether a content of this field needs parts inside it (a gallery's images). No Content page adds parts, so such a
        /// content could never pass DynamicFields' check.
        /// </summary>
        public bool NeedsParts => Children.Any(c => c.Min > 0);

        /// <summary>Whether the answer had a list of values at all. Without one it cannot say that a value is not the field's.</summary>
        public bool ListsValues { get; init; }
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record VersionWire(FieldWire? Field);
    private sealed record FieldWire(string? Title, List<ChildWire>? Children, List<PropertyWire>? Properties, List<StyleWire>? Style);
    private sealed record PropertyWire(string? Key, string? Label, string? Kind, List<string>? Options);
    private sealed record StyleWire(string? Key);
    private sealed record ChildWire(string? FieldKey, int Version, int Min, int? Max);

    /// <summary>The field of DynamicFields' answer; null when it is not one.</summary>
    public static Field? Read(string json)
    {
        if (JsonSerializer.Deserialize<VersionWire>(json, Json)?.Field is not { } field) return null;
        return new Field(field.Title, [.. (field.Children ?? []).Where(c => !string.IsNullOrWhiteSpace(c.FieldKey) && c.Version > 0)
            .Select(c => new Child(c.FieldKey!, c.Version, c.Min, c.Max))])
        {
            ListsValues = field.Properties is not null,
            Properties = [.. (field.Properties ?? []).Where(p => !string.IsNullOrWhiteSpace(p.Key))
                .Select(p => new Property(p.Key!, string.IsNullOrWhiteSpace(p.Label) ? p.Key! : p.Label!, p.Kind ?? "Text", p.Options ?? []))],
            StyleKeys = field.Style?.Where(s => !string.IsNullOrWhiteSpace(s.Key)).Select(s => s.Key!).ToList()
        };
    }

    /// <summary>Whether the post has as many contents of this block as its kind takes.</summary>
    public static bool IsFull(Child block, IEnumerable<string> usedKeys) =>
        block.Max is { } max && usedKeys.Count(k => k == block.Key) >= max;
}
