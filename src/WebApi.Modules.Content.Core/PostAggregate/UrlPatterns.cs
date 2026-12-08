using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

/// <summary>
/// A post kind's URL pattern: how a published post's address is made from its kind's URL prefix, its first publish date,
/// and its slug or public id. Segments are joined by '/', with no leading or trailing slash. A segment is made of
/// tokens and lowercase ASCII letters, digits and '-':
/// <list type="bullet">
/// <item><c>{urlPrefix}</c>: the kind's URL prefix (DynamicFields' root field <c>urlPrefix</c>; may hold a '/');</item>
/// <item><c>{year}</c>, <c>{month}</c>, <c>{day}</c>: the post's first publish date (four digits, then two, zero-padded),
/// in UTC: tenants have no time zone setting yet;</item>
/// <item><c>{slug}</c>: the post's slug in the address's language (the public id when the post has no slug);</item>
/// <item><c>{publicId}</c>: the post's public id, one address for every language.</item>
/// </list>
/// The last segment is exactly <c>{slug}</c> or <c>{publicId}</c>, and neither appears anywhere else, so an address is
/// stored and resolved as a prefix and a last segment, as it always was: <c>news/2026/12/02</c> + <c>{publicId}</c>.
/// Each token appears at most once; any other <c>{…}</c> is refused.
/// </summary>
public static partial class UrlPatterns
{
    public const string UrlPrefixToken = "{urlPrefix}";
    public const string YearToken = "{year}";
    public const string MonthToken = "{month}";
    public const string DayToken = "{day}";
    public const string SlugToken = "{slug}";
    public const string PublicIdToken = "{publicId}";

    /// <summary>Every kind's pattern unless it has its own: <c>/{urlPrefix}/{slug}</c>, as addresses always were.</summary>
    public const string Default = UrlPrefixToken + "/" + SlugToken;

    /// <summary>The dated news pattern: <c>/news/2026/12/02/{publicId}</c>, permanent from the first publication.</summary>
    public const string Dated = UrlPrefixToken + "/" + YearToken + "/" + MonthToken + "/" + DayToken + "/" + PublicIdToken;

    /// <summary>The longest pattern stored.</summary>
    public const int MaxLength = 200;

    /// <summary>The tokens a pattern may use.</summary>
    public static IReadOnlyList<string> Tokens { get; } = [UrlPrefixToken, YearToken, MonthToken, DayToken, SlugToken, PublicIdToken];

    /// <summary>The pattern of a kind that has none of its own: news is dated, every other kind keeps <see cref="Default"/>.</summary>
    public static string DefaultFor(string? kind) =>
        string.Equals(PostKinds.Normalize(kind), PostKinds.News, StringComparison.Ordinal) ? Dated : Default;

    /// <summary>The pattern trimmed of spaces and of slashes at either end; empty for null or blank.</summary>
    public static string Normalize(string? pattern) => (pattern ?? "").Trim().Trim('/');

    /// <summary>Why <paramref name="pattern"/> is not a URL pattern (see <see cref="Normalize"/>); null when it is one.</summary>
    public static string? Problem(string? pattern)
    {
        var text = Normalize(pattern);
        if (text.Length == 0) return Texts.T("A URL pattern is required, such as {urlPrefix}/{slug}.");
        if (text.Length > MaxLength) return Texts.T("A URL pattern has at most {0} characters.", MaxLength);
        var segments = text.Split('/');
        if (segments.Any(s => s.Length == 0)) return Texts.T("A URL pattern has no empty segment ('//').");

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var segment in segments)
        {
            var rest = TokenPattern().Replace(segment, match =>
            {
                seen.Add(match.Value); // duplicates are found below
                return "";
            });
            if (rest.Contains('{') || rest.Contains('}'))
            {
                var unknown = UnknownToken().Match(rest);
                return unknown.Success
                    ? Texts.T("'{0}' is not a URL pattern token; use {1}.", unknown.Value, string.Join(", ", Tokens))
                    : Texts.T("A URL pattern's braces enclose a token, such as {slug}.");
            }
            if (!LiteralPattern().IsMatch(rest)) return Texts.T("'{0}' may hold only tokens, lowercase letters a-z, digits and '-'.", segment);
        }
        foreach (var token in Tokens)
            if (CountOf(text, token) > 1) return Texts.T("{0} appears more than once.", token);

        var last = segments[^1];
        if (last is not (SlugToken or PublicIdToken))
            return Texts.T("The last segment of a URL pattern is {0} or {1}.", SlugToken, PublicIdToken);
        if (segments.Length < 2) return Texts.T("A URL pattern has at least one segment before its last, such as {urlPrefix}.");
        if (segments[..^1].Any(s => s.Contains(SlugToken, StringComparison.Ordinal) || s.Contains(PublicIdToken, StringComparison.Ordinal)))
            return Texts.T("{0} and {1} may only be the last segment.", SlugToken, PublicIdToken);

        // What it makes must be an address: no '-' at a segment's edge, none doubled.
        var sample = RenderPrefix(text, "news", new DateOnly(2026, 12, 2));
        return UrlPrefixes.IsValid(sample) ? null : Texts.T("'{0}' would make addresses such as /{1}/…, which is not a valid address.", text, sample);
    }

    /// <summary>Whether <paramref name="pattern"/> is a URL pattern.</summary>
    public static bool IsValid(string? pattern) => Problem(pattern) is null;

    /// <summary>The pattern normalized, or a domain error when it is not one.</summary>
    public static string Require(string? pattern) =>
        Problem(pattern) is { } problem ? throw new DomainException(problem) : Normalize(pattern);

    /// <summary>Whether addresses of this pattern end with the slug (one per language) rather than the public id.</summary>
    public static bool UsesSlug(string? pattern) => Normalize(pattern).EndsWith("/" + SlugToken, StringComparison.Ordinal);

    /// <summary>Whether addresses of this pattern carry the publish date.</summary>
    public static bool IsDated(string? pattern)
    {
        var text = Normalize(pattern);
        return text.Contains(YearToken, StringComparison.Ordinal) || text.Contains(MonthToken, StringComparison.Ordinal)
               || text.Contains(DayToken, StringComparison.Ordinal);
    }

    /// <summary>
    /// The day of a publication as the address shows it: UTC. (Tenants have no time zone setting; when one exists, this is
    /// where it is applied.)
    /// </summary>
    public static DateOnly DateOf(DateTimeOffset at) => DateOnly.FromDateTime(at.UtcDateTime);

    /// <summary>
    /// The address's prefix, every segment but the last, of a valid <paramref name="pattern"/>: <c>news/2026/12/02</c>.
    /// </summary>
    public static string RenderPrefix(string pattern, string urlPrefix, DateOnly date)
    {
        var text = Normalize(pattern);
        var cut = text.LastIndexOf('/');
        var head = cut < 0 ? "" : text[..cut];
        return new StringBuilder(head)
            .Replace(UrlPrefixToken, urlPrefix.Trim('/'))
            .Replace(YearToken, date.Year.ToString("0000", CultureInfo.InvariantCulture))
            .Replace(MonthToken, date.Month.ToString("00", CultureInfo.InvariantCulture))
            .Replace(DayToken, date.Day.ToString("00", CultureInfo.InvariantCulture))
            .ToString();
    }

    /// <summary>A whole path of a valid pattern: <c>/news/2026/12/02/a1b2c3</c>.</summary>
    public static string RenderPath(string pattern, string urlPrefix, DateOnly date, string slug, string publicId) =>
        $"/{RenderPrefix(pattern, urlPrefix, date)}/{(UsesSlug(pattern) ? slug : publicId)}";

    private static int CountOf(string text, string token)
    {
        var count = 0;
        for (var i = text.IndexOf(token, StringComparison.Ordinal); i >= 0; i = text.IndexOf(token, i + token.Length, StringComparison.Ordinal)) count++;
        return count;
    }

    [GeneratedRegex(@"\{(?:urlPrefix|year|month|day|slug|publicId)\}")]
    private static partial Regex TokenPattern();

    [GeneratedRegex(@"\{[^{}/]*\}")]
    private static partial Regex UnknownToken();

    [GeneratedRegex("^[a-z0-9-]*$")]
    private static partial Regex LiteralPattern();
}
