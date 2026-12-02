using System.Globalization;

namespace soft.square.net.Module.Content;

/// <summary>
/// What a post kind's URL pattern makes, while it is typed: the server's rule (Content's <c>UrlPatterns</c>) without its
/// checks, which the server makes when the pattern is saved. Plain functions (no Blazor, no HTTP), so the unit tests
/// compile this file.
/// </summary>
public static class UrlPatternPreview
{
    /// <summary>The tokens a pattern may use, for the page's hint.</summary>
    public static readonly IReadOnlyList<string> Tokens = ["{urlPrefix}", "{year}", "{month}", "{day}", "{slug}", "{publicId}"];

    /// <summary>
    /// The address <paramref name="pattern"/> gives a post of a kind with <paramref name="urlPrefix"/> first published on
    /// <paramref name="day"/> (UTC), with the slug <paramref name="slug"/> or the public id <paramref name="publicId"/>.
    /// Tokens it does not know stay as they are, so a typo shows.
    /// </summary>
    public static string Example(string? pattern, string? urlPrefix, DateTimeOffset day, string slug = "my-post", string publicId = "a1b2c3d4e5")
    {
        var text = (pattern ?? "").Trim().Trim('/');
        if (text.Length == 0) return "";
        var utc = day.UtcDateTime;
        return "/" + text
            .Replace("{urlPrefix}", (urlPrefix ?? "").Trim('/'), StringComparison.Ordinal)
            .Replace("{year}", utc.Year.ToString("0000", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{month}", utc.Month.ToString("00", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{day}", utc.Day.ToString("00", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{slug}", slug, StringComparison.Ordinal)
            .Replace("{publicId}", publicId, StringComparison.Ordinal);
    }

    /// <summary>Whether addresses of this pattern end with the slug (one per language) rather than the public id.</summary>
    public static bool UsesSlug(string? pattern) => (pattern ?? "").Trim().Trim('/').EndsWith("/{slug}", StringComparison.Ordinal);

    /// <summary>
    /// The address a page shows for a post that is not live (or whose next publication changes it): the planned path in the
    /// first of <paramref name="cultures"/> that has one, else the one of every language (<c>und</c>), else the first.
    /// </summary>
    public static string? PlannedPath(IDictionary<string, string>? planned, params string?[] cultures)
    {
        if (planned is null || planned.Count == 0) return null;
        foreach (var culture in cultures)
            if (!string.IsNullOrEmpty(culture) && planned.FirstOrDefault(p => string.Equals(p.Key, culture, StringComparison.OrdinalIgnoreCase)) is { Value: { } path })
                return path;
        return planned.TryGetValue("und", out var shared) ? shared : planned.OrderBy(p => p.Key, StringComparer.Ordinal).First().Value;
    }
}
