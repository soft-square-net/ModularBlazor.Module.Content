using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace soft.square.net.Module.Content;

/// <summary>
/// The translation of a post's plain body: the one text outside its document, kept as <c>$root.body</c> of a
/// translation when the document's root has no <c>body</c> text of its own (the API's rule). DynamicFields' translate
/// dialog only knows the kind's values, and its check refuses any other, so the post page takes this value out before
/// opening the dialog and puts it back in what the dialog returns. Plain functions (no Blazor, no HTTP), so the unit
/// tests compile this file.
/// </summary>
public static class BodyTranslation
{
    public const string RootId = "$root";
    public const string Key = "body";

    /// <summary>Whether the post has a plain body that is translated here, not as a value of its document.</summary>
    public static bool Applies(JsonElement rootContent, string? plainBody) =>
        !string.IsNullOrWhiteSpace(plainBody) && !HasText(rootContent);

    /// <summary>The hash of the source a translation was made from, as DynamicFields computes it for a text.</summary>
    public static string SourceHash(string body) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("s:" + body)))[..16];

    /// <summary>The body's value of an overlay's nodes, if it has one.</summary>
    public static T? Find<T>(IEnumerable<KeyValuePair<string, IDictionary<string, T>>>? nodes) where T : class =>
        nodes?.FirstOrDefault(n => n.Key == RootId).Value is { } root && root.TryGetValue(Key, out var value) ? value : null;

    /// <summary>
    /// A copy of an overlay's nodes with the body's value set to <paramref name="body"/>, or left out when it is null
    /// (and the root with it, when nothing else is in it). The given nodes are not changed.
    /// </summary>
    public static Dictionary<string, IDictionary<string, T>> With<T>(IEnumerable<KeyValuePair<string, IDictionary<string, T>>>? nodes, T? body)
        where T : class
    {
        var copy = (nodes ?? []).ToDictionary(n => n.Key, n => (IDictionary<string, T>)new Dictionary<string, T>(n.Value), StringComparer.Ordinal);
        if (!copy.TryGetValue(RootId, out var root)) copy[RootId] = root = new Dictionary<string, T>();
        if (body is null) root.Remove(Key);
        else root[Key] = body;
        if (root.Count == 0) copy.Remove(RootId);
        return copy;
    }

    private static bool HasText(JsonElement rootContent) =>
        rootContent.ValueKind == JsonValueKind.Object && rootContent.TryGetProperty(Key, out var value) && value.ValueKind switch
        {
            JsonValueKind.String => !string.IsNullOrWhiteSpace(value.GetString()),
            JsonValueKind.Array => value.GetArrayLength() > 0 && value.EnumerateArray().All(i => i.ValueKind == JsonValueKind.String),
            _ => false
        };
}
