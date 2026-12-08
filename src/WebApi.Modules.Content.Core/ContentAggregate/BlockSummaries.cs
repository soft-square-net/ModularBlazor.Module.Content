using System.Globalization;
using System.Text.Json;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;

/// <summary>
/// What a list shows of a block beside its title, for the blocks whose title alone says too little (proposal #20).
/// Language-neutral: the pages put it in words. <see cref="Block"/> is <c>factbox</c> or <c>correction</c>.
/// A factbox has <see cref="Count"/> (its facts). A correction has <see cref="Kind"/> (<c>correction</c>, <c>update</c> or
/// <c>clarification</c>, as stored) and <see cref="Date"/> (<c>yyyy-MM-dd</c>, as stored).
/// </summary>
public sealed record BlockSummary(string Block, string? Kind = null, string? Date = null, int? Count = null);

/// <summary>
/// The summaries of DynamicFields' starter blocks <c>block.factbox</c> and <c>block.correction</c> (DF 1.0.0-preview.10),
/// and of a tenant's copy keyed under them (<c>block.factbox-sports</c>, <c>block.correction.local</c>).
/// </summary>
public static class BlockSummaries
{
    public const string Factbox = "block.factbox";
    public const string Correction = "block.correction";

    /// <summary>The kinds a correction can be of, in DynamicFields' order (its Choice options).</summary>
    public static readonly IReadOnlyList<string> CorrectionKinds = ["correction", "update", "clarification"];

    /// <summary>The summary of a content of <paramref name="fieldKey"/>; null for any other block.</summary>
    public static BlockSummary? Of(string? fieldKey, PostNode node) => Of(fieldKey, node.Content);

    /// <summary>The summary of a block's values; null for a block that has none.</summary>
    public static BlockSummary? Of(string? fieldKey, JsonElement content)
    {
        var values = content.ValueKind == JsonValueKind.Object ? content : default;
        if (Under(fieldKey, Factbox)) return new BlockSummary("factbox", Count: Facts(values));
        if (Under(fieldKey, Correction)) return new BlockSummary("correction", Kind(values), Date(values));
        return null;
    }

    private static bool Under(string? key, string block) =>
        key is { Length: > 0 } && (key == block
            || (key.Length > block.Length && key.StartsWith(block, StringComparison.Ordinal) && key[block.Length] is '.' or '-'));

    // The facts: a list of texts, each a string or a localized value; empty ones are not counted.
    private static int Facts(JsonElement values) =>
        values.ValueKind == JsonValueKind.Object && values.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array
            ? items.EnumerateArray().Count(HasText)
            : 0;

    private static bool HasText(JsonElement item) => item.ValueKind switch
    {
        JsonValueKind.String => !string.IsNullOrWhiteSpace(item.GetString()),
        JsonValueKind.Object => item.EnumerateObject().Any(p => p.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(p.Value.GetString())),
        _ => false
    };

    // Only a kind DynamicFields offers: anything else (a stray value) is left out rather than shown as typed.
    private static string? Kind(JsonElement values) =>
        String(values, "kind") is { } kind && CorrectionKinds.Contains(kind) ? kind : null;

    private static string? Date(JsonElement values) =>
        String(values, "date") is { } date && DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            ? date
            : null;

    private static string? String(JsonElement values, string name) =>
        values.ValueKind == JsonValueKind.Object && values.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim()
            : null;
}
