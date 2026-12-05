using System.Net;
using System.Text.RegularExpressions;

namespace soft.square.net.WebApi.Modules.Content.Core.Revisions;

/// <summary>
/// Word-level differences of two texts. A word is a run of letters, combining marks and digits of any script (Arabic
/// with its diacritics stays one word); whitespace runs and every other character are tokens of their own. The runs it
/// returns keep the whitespace, so the equal and deleted runs give the older text and the equal and inserted ones the newer.
/// </summary>
public static partial class WordDiff
{
    /// <summary>Above this many cells (tokens × tokens, after the common start and end) a change is one delete and one insert.</summary>
    public const int MaxCells = 1_000_000;

    public static IReadOnlyList<WordChange> Compare(string? before, string? after)
    {
        var a = Tokens(before ?? "");
        var b = Tokens(after ?? "");
        var start = 0;
        while (start < a.Count && start < b.Count && a[start] == b[start]) start++;
        var endA = a.Count;
        var endB = b.Count;
        while (endA > start && endB > start && a[endA - 1] == b[endB - 1]) { endA--; endB--; }

        var runs = new List<WordChange>();
        Add(runs, WordChange.Equal, a, 0, start);
        var n = endA - start;
        var m = endB - start;
        if ((long)n * m > MaxCells)
        {
            Add(runs, WordChange.Delete, a, start, endA);
            Add(runs, WordChange.Insert, b, start, endB);
        }
        else Middle(runs, a, b, start, endA, endB);
        Add(runs, WordChange.Equal, a, endA, a.Count);
        return runs;
    }

    /// <summary>
    /// The visible text of rich text (HTML): tags out, line and block ends as new lines, entities decoded. Used to compare
    /// what readers read; a change of markup alone shows as <see cref="TextDiff.FormatOnly"/>.
    /// </summary>
    public static string VisibleText(string? html)
    {
        if (string.IsNullOrEmpty(html) || html.IndexOf('<') < 0) return WebUtility.HtmlDecode(html ?? "");
        var text = BlockEnd().Replace(html, "\n");
        text = Tag().Replace(text, "");
        return WebUtility.HtmlDecode(text).Trim('\n');
    }

    /// <summary>Whether a string looks like rich text (it holds an HTML tag).</summary>
    public static bool LooksLikeHtml(string? value) => value is not null && Tag().IsMatch(value);

    internal static List<string> Tokens(string text) => [.. Token().Matches(text).Select(m => m.Value)];

    // Longest common subsequence over the part between the common start and end (at most MaxCells cells).
    private static void Middle(List<WordChange> runs, List<string> a, List<string> b, int start, int endA, int endB)
    {
        var n = endA - start;
        var m = endB - start;
        var lcs = new int[(n + 1) * (m + 1)];
        for (var i = n - 1; i >= 0; i--)
            for (var j = m - 1; j >= 0; j--)
                lcs[i * (m + 1) + j] = a[start + i] == b[start + j]
                    ? lcs[(i + 1) * (m + 1) + j + 1] + 1
                    : Math.Max(lcs[(i + 1) * (m + 1) + j], lcs[i * (m + 1) + j + 1]);
        int x = 0, y = 0;
        while (x < n && y < m)
        {
            if (a[start + x] == b[start + y]) { Push(runs, WordChange.Equal, a[start + x]); x++; y++; }
            else if (lcs[(x + 1) * (m + 1) + y] >= lcs[x * (m + 1) + y + 1]) { Push(runs, WordChange.Delete, a[start + x]); x++; }
            else { Push(runs, WordChange.Insert, b[start + y]); y++; }
        }
        for (; x < n; x++) Push(runs, WordChange.Delete, a[start + x]);
        for (; y < m; y++) Push(runs, WordChange.Insert, b[start + y]);
    }

    private static void Add(List<WordChange> runs, string op, List<string> tokens, int from, int to)
    {
        for (var i = from; i < to; i++) Push(runs, op, tokens[i]);
    }

    // Joins a token to the last run when it has the same op; a delete and an insert stay apart.
    private static void Push(List<WordChange> runs, string op, string token)
    {
        if (runs.Count > 0 && runs[^1].Op == op) runs[^1] = runs[^1] with { Text = runs[^1].Text + token };
        else runs.Add(new WordChange(op, token));
    }

    [GeneratedRegex(@"[\p{L}\p{M}\p{N}_]+|\s+|.", RegexOptions.Singleline)]
    private static partial Regex Token();

    [GeneratedRegex(@"<[A-Za-z/!][^>]*>", RegexOptions.Singleline)]
    private static partial Regex Tag();

    [GeneratedRegex(@"<br\s*/?>|</(p|div|li|h[1-6]|blockquote|tr|figcaption)\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockEnd();
}
