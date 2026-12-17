using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace soft.square.net.Module.Content;

/// <summary>
/// A content node's values as the content item page lists them: each under its field's label in the UI language, and
/// each value as its kind reads (a date in the UI language, a choice by its option's label, yes or no, a lookup item's
/// text, rich text without its tags), as DynamicFields' own displays show them. Plain functions (no Blazor, no HTTP), so
/// the unit tests compile this file.
/// </summary>
public static partial class NodeValues
{
    /// <summary>One value: the label it shows under and its text.</summary>
    public sealed record Row(string Name, string Text);

    /// <summary>
    /// The rows of <paramref name="content"/>: first the field's values in the field's order (those with a value), then,
    /// unless <paramref name="unnamed"/> is false, any value the field does not name, under its key and as stored.
    /// <paramref name="translate"/>: an English text
    /// (a label, <c>option: {value}</c>, Yes, No) in the UI language, or null when there is no translation (the English
    /// shows); <paramref name="userName"/>: a member's name by id, or null. With no <paramref name="properties"/> (the field
    /// could not be read), every value shows under its key.
    /// </summary>
    public static IReadOnlyList<Row> Of(JsonElement content, IReadOnlyList<BlockKinds.Property>? properties,
        Func<string, string?> translate, CultureInfo culture, Func<string, string?>? userName = null, bool unnamed = true)
    {
        if (content.ValueKind != JsonValueKind.Object) return [];
        var rows = new List<Row>();
        var named = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in properties ?? [])
        {
            named.Add(property.Key);
            if (!content.TryGetProperty(property.Key, out var value) || !Has(value)) continue;
            rows.Add(new Row(translate(property.Label) ?? property.Label, Text(value, property.Kind, translate, culture, userName)));
        }
        if (!unnamed) return rows;
        foreach (var value in content.EnumerateObject().Where(p => !named.Contains(p.Name)))
            rows.Add(new Row(value.Name, Text(value.Value, null, translate, culture, userName)));
        return rows;
    }

    /// <summary>A value as its kind reads; a list's items one after the other.</summary>
    public static string Text(JsonElement value, string? kind, Func<string, string?> translate, CultureInfo culture,
        Func<string, string?>? userName = null) => value.ValueKind switch
    {
        JsonValueKind.Array => string.Join(" · ", value.EnumerateArray().Where(Has).Select(i => Text(i, kind, translate, culture, userName))),
        JsonValueKind.String => OfString(value.GetString()!, kind, translate, culture, userName),
        JsonValueKind.True => translate("Yes") ?? "Yes",
        JsonValueKind.False => translate("No") ?? "No",
        JsonValueKind.Number => value.TryGetDecimal(out var number) ? number.ToString(culture) : value.GetRawText(),
        // A lookup item or a post reference: { key, text }; its text is what was picked.
        JsonValueKind.Object when value.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String => PlainText(text.GetString()!),
        _ => value.GetRawText()
    };

    private static string OfString(string text, string? kind, Func<string, string?> translate, CultureInfo culture, Func<string, string?>? userName) =>
        kind switch
        {
            "Date" => ContentNames.Day(text, culture) ?? text,
            "DateTime" => Moment(text, culture),
            "Choice" => translate($"option: {text}") ?? Starter(text, translate) ?? text,
            "User" => userName?.Invoke(text) ?? text,
            _ => PlainText(text)
        };

    /// <summary>A starter option the module itself names (a correction's kind), translated.</summary>
    private static string? Starter(string option, Func<string, string?> translate) =>
        ContentNames.CorrectionKinds.FirstOrDefault(k => k.Key == option).Label is { } english ? translate(english) ?? english : null;

    /// <summary>An ISO date and time as the UI language writes it, in the reader's time zone; as stored when it is not one.</summary>
    private static string Moment(string text, CultureInfo culture) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var moment)
        && ContentNames.Gregorian(culture) is { } writing
            ? moment.ToLocalTime().ToString("d MMMM yyyy HH:mm", writing)
            : text;

    /// <summary>Whether a value is there: not null, empty text or an empty list (false counts as a value).</summary>
    public static bool Has(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => false,
        JsonValueKind.String => !string.IsNullOrWhiteSpace(value.GetString()),
        JsonValueKind.Array => value.EnumerateArray().Any(Has),
        _ => true
    };

    /// <summary>Rich text as a reader sees it: block ends as spaces, tags out, entities decoded; plain text as it is.</summary>
    public static string PlainText(string value)
    {
        if (!Tag().IsMatch(value)) return value;
        var text = BlockEnd().Replace(value, " ");
        text = Tag().Replace(text, "");
        return Space().Replace(WebUtility.HtmlDecode(text), " ").Trim();
    }

    [GeneratedRegex("<[A-Za-z/!][^>]*>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"<br\s*/?>|</(p|div|li|h[1-6]|blockquote)\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockEnd();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Space();
}
