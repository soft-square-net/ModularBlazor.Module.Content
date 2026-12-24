using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace soft.square.net.WebApi.Modules.Content.Core.Common;

/// <summary>What a caller may do to rich text values: nothing, the basic marks, or all of it.</summary>
public enum RichTextLevel
{
    None,
    /// <summary>Words, bold, italic, underline and line breaks.</summary>
    Basic,
    /// <summary>Also links, headings h2-h4, lists and quotes.</summary>
    Full
}

/// <summary>
/// The HTML of a rich text value, as Content saves it. <see cref="Clean"/> keeps the formatting of the two levels
/// (<see cref="Basic"/>, <see cref="Full"/>) and whatever tag the stored value already had (so nothing is silently lost),
/// drops every other tag (its text stays), scripts and the like with their content, and every attribute but a safe
/// <c>href</c>. <see cref="Formatting"/> is what a basic caller must leave as it was: everything above the basic marks,
/// in order, with link addresses and whether each element still holds text.
/// </summary>
public static partial class RichTextHtml
{
    private static readonly HashSet<string> Basic = new(StringComparer.Ordinal) { "p", "br", "strong", "b", "em", "i", "u" };
    private static readonly HashSet<string> Full = new(StringComparer.Ordinal) { "a", "h2", "h3", "h4", "ul", "ol", "li", "blockquote" };
    private static readonly HashSet<string> Void = new(StringComparer.Ordinal) { "br", "hr", "img", "wbr" };

    private static readonly HashSet<string> DropWithContent = new(StringComparer.Ordinal)
        { "script", "style", "iframe", "object", "embed", "template", "noscript", "svg", "math" };

    [GeneratedRegex("""<!--[\s\S]*?(?:-->|$)|<![^>]*>|<\?[^>]*>|<(/?)([a-zA-Z][a-zA-Z0-9-]*)((?:"[^"]*"|'[^']*'|[^'">])*?)(/?)>""")]
    private static partial Regex TagPattern();

    [GeneratedRegex("""(?<![\w-])href\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s"'>]+))""", RegexOptions.IgnoreCase)]
    private static partial Regex HrefPattern();

    [GeneratedRegex("""^(?:https?://[^\s"<>]+|mailto:[^\s"<>]+|/(?!/)[^\s"<>]*|#[^\s"<>]*)$""", RegexOptions.IgnoreCase)]
    private static partial Regex SafeHrefPattern();

    /// <summary>One piece of a value: a run of text, or a tag with its safe href.</summary>
    private readonly record struct Piece(string? Text, string Name, bool Closing, string? Href);

    [GeneratedRegex("^/tags/([0-9]{1,10})$")]
    private static partial Regex KeywordHrefPattern();

    /// <summary>
    /// The Keywords concepts a value links to with the editor's keyword link button, each once, in order: links stored as
    /// <c>/tags/{id}</c> (the platform's <c>KeywordLinks</c>), which Module.Site points at the concept's page.
    /// </summary>
    public static IReadOnlyList<string> KeywordIds(string? html) =>
        html is null || !html.Contains("/tags/", StringComparison.Ordinal)
            ? []
            : [.. Pieces(html).Select(p => p.Href is { } href ? KeywordHrefPattern().Match(href) : Match.Empty)
                .Where(m => m.Success).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal)];

    /// <summary>Whether a value holds any markup at all.</summary>
    public static bool HasMarkup(string? html) => html is not null && TagPattern().IsMatch(html);

    /// <summary>The tags a value uses (what <see cref="Clean"/> keeps of a stored value).</summary>
    public static IReadOnlySet<string> Tags(IEnumerable<string?> values)
    {
        var tags = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in values)
            foreach (Match m in TagPattern().Matches(value ?? ""))
                if (m.Groups[2].Success) tags.Add(m.Groups[2].Value.ToLowerInvariant());
        return tags;
    }

    /// <summary>
    /// The value as it is saved. It comes back as given (the same string) when nothing in it has to change, so a value
    /// written by another editor is not rewritten for its spelling.
    /// </summary>
    public static string Clean(string html, IReadOnlySet<string>? kept = null)
    {
        var output = new StringBuilder(html.Length);
        var changed = false;
        var at = 0;
        string? dropping = null;
        foreach (Match m in TagPattern().Matches(html))
        {
            if (dropping is null) changed |= AppendText(output, html.AsSpan(at, m.Index - at));
            at = m.Index + m.Length;
            if (!m.Groups[2].Success) // a comment, a doctype or a processing instruction
            {
                changed = true;
                continue;
            }
            var name = m.Groups[2].Value.ToLowerInvariant();
            var closing = m.Groups[1].Value == "/";
            if (dropping is not null)
            {
                if (closing && name == dropping) dropping = null;
                continue;
            }
            if (DropWithContent.Contains(name))
            {
                changed = true;
                if (!closing && m.Groups[4].Value != "/") dropping = name;
                continue;
            }
            if (!Basic.Contains(name) && !Full.Contains(name) && kept?.Contains(name) != true)
            {
                changed = true;
                continue;
            }
            var href = name == "a" && !closing ? Href(m.Groups[3].Value) : null;
            var tag = closing ? $"</{name}>"
                : href is null ? $"<{name}>"
                : $"<{name} href=\"{WebUtility.HtmlEncode(href)}\"{(href.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? " rel=\"noopener\"" : "")}>";
            // Kept as written when only spelling would differ (<BR/>, quotes, the rel this adds).
            if (SameTag(m, name, closing, href)) tag = m.Value;
            else changed = true;
            output.Append(tag);
        }
        if (dropping is null) changed |= AppendText(output, html.AsSpan(at));
        else changed = true;
        return changed ? output.ToString() : html;
    }

    /// <summary>
    /// The formatting above the basic marks, in order: each element's name (a link with its address), where it ends, and
    /// whether it held any text. Equal for two values means a basic caller changed only words and basic marks.
    /// </summary>
    public static IReadOnlyList<string> Formatting(string? html)
    {
        var found = new List<string>();
        var open = new List<(string Name, int At, bool Text)>();
        foreach (var piece in Pieces(html ?? ""))
        {
            if (piece.Text is { } text)
            {
                if (WebUtility.HtmlDecode(text).Trim().Length > 0)
                    for (var i = 0; i < open.Count; i++) open[i] = open[i] with { Text = true };
                continue;
            }
            if (Basic.Contains(piece.Name)) continue;
            if (Void.Contains(piece.Name))
            {
                found.Add(piece.Name);
                continue;
            }
            if (!piece.Closing)
            {
                open.Add((piece.Name, found.Count, false));
                found.Add(piece.Name == "a" ? $"a {piece.Href}" : piece.Name);
                continue;
            }
            var match = open.FindLastIndex(o => o.Name == piece.Name);
            if (match < 0) continue;
            if (!open[match].Text) found[open[match].At] += " (empty)";
            open.RemoveAt(match);
            found.Add("/" + piece.Name);
        }
        foreach (var left in open.Where(o => !o.Text)) found[left.At] += " (empty)";
        return found;
    }

    private static IEnumerable<Piece> Pieces(string html)
    {
        var at = 0;
        foreach (Match m in TagPattern().Matches(html))
        {
            if (m.Index > at) yield return new Piece(html[at..m.Index], "", false, null);
            at = m.Index + m.Length;
            if (!m.Groups[2].Success) continue;
            var name = m.Groups[2].Value.ToLowerInvariant();
            var closing = m.Groups[1].Value == "/";
            yield return new Piece(null, name, closing, name == "a" && !closing ? Href(m.Groups[3].Value) : null);
        }
        if (at < html.Length) yield return new Piece(html[at..], "", false, null);
    }

    /// <summary>The link address of a tag's attributes, when it is one that is kept (http(s), mailto, a site path, an anchor).</summary>
    private static string? Href(string attributes)
    {
        var m = HrefPattern().Match(attributes);
        if (!m.Success) return null;
        var value = WebUtility.HtmlDecode(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value).Trim();
        return value.Length is > 0 and <= 2048 && SafeHrefPattern().IsMatch(value) ? value : null;
    }

    /// <summary>Whether the tag as written says exactly what the cleaned one would: no other attribute.</summary>
    private static bool SameTag(Match m, string name, bool closing, string? href)
    {
        var attributes = m.Groups[3].Value.Trim();
        if (closing) return attributes.Length == 0;
        if (attributes.Length == 0) return href is null;
        if (href is null) return false;
        var rest = HrefPattern().Replace(attributes, "", 1).Trim();
        return name == "a" && (rest.Length == 0 || rest == "rel=\"noopener\"");
    }

    /// <summary>Text, with a '&lt;' that opens no tag written as an entity (a browser could still read it as one).</summary>
    private static bool AppendText(StringBuilder output, ReadOnlySpan<char> text)
    {
        var changed = false;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '<' && i + 1 < text.Length && (char.IsAsciiLetter(text[i + 1]) || text[i + 1] is '/' or '!' or '?'))
            {
                output.Append("&lt;");
                changed = true;
            }
            else output.Append(text[i]);
        }
        return changed;
    }
}
