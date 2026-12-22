namespace soft.square.net.Module.Content;

/// <summary>
/// Where a page that sends a writer to Content asks to be sent back to (<c>returnTo</c> in the address): another module's page of
/// this app, such as <c>tournaments/8/results</c>. Only a relative path of the app is followed: never an address with a scheme or
/// a host, never <c>//host</c>, never a backslash or a control character, so the link cannot leave the app.
/// Plain functions (no Blazor, no HTTP), so the unit tests compile this file.
/// </summary>
public static class ReturnTarget
{
    public const int MaxLength = 300;

    /// <summary>The path to go back to, as given, or null when it is not a path of this app.</summary>
    public static string? Safe(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > MaxLength) return null;
        var p = path.Trim();
        if (p.Any(c => char.IsControl(c) || c == '\\' || c == ' ')) return null;
        if (p.StartsWith("//", StringComparison.Ordinal) || p.Contains("://", StringComparison.Ordinal)) return null;
        // A first segment with a colon is a scheme (javascript:, data:, mailto:).
        var first = p.TrimStart('/').Split('/', '?', '#')[0];
        if (first.Contains(':', StringComparison.Ordinal)) return null;
        return p;
    }

    /// <summary>The path with <c>report={publicId}</c> added to its query (the id encoded); null when the path is not safe.</summary>
    public static string? WithReport(string? path, string publicId)
    {
        if (Safe(path) is not { } safe || string.IsNullOrWhiteSpace(publicId)) return null;
        var hash = safe.IndexOf('#', StringComparison.Ordinal);
        var head = hash < 0 ? safe : safe[..hash];
        var tail = hash < 0 ? "" : safe[hash..];
        return head + (head.Contains('?', StringComparison.Ordinal) ? "&" : "?") + "report=" + Uri.EscapeDataString(publicId) + tail;
    }
}
