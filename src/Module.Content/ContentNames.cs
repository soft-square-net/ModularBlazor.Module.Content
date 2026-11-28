namespace soft.square.net.Module.Content;

/// <summary>
/// How the pages name post kinds and units. Plain functions (no Blazor, no HTTP), so the unit tests compile this file.
/// </summary>
public static class ContentNames
{
    /// <summary>
    /// The kinds of DynamicFields' starter library, each with the English title it gives them: the pages translate that
    /// title, and offer these keys when the tenant's kinds cannot be read.
    /// </summary>
    public static readonly IReadOnlyList<(string Key, string Title)> StarterKinds =
    [
        ("post.article", "Article"), ("post.news", "News"), ("post.review", "Review"), ("post.blog", "Blog post"),
        ("post.video", "Video"), ("post.reportage", "Reportage"), ("post.photo-story", "Photo story"), ("post.other", "Other")
    ];

    /// <summary>The blocks of DynamicFields' starter library with the English title it gives each: the pages translate it.</summary>
    public static readonly IReadOnlyList<(string Key, string Title)> StarterBlocks =
    [
        ("block.heading", "Heading"), ("block.text", "Text"), ("block.paragraph", "Paragraph"), ("block.quote", "Quote"),
        ("block.image", "Image"), ("block.video", "Video"), ("block.audio", "Audio"), ("block.gallery", "Gallery")
    ];

    /// <summary>A block's label, by the same rule as <see cref="Kind"/>.</summary>
    public static string Block(string key, string? title, Func<string, string> translate) =>
        Labelled(key, title, StarterBlocks.FirstOrDefault(b => b.Key == key).Title, translate);

    /// <summary>
    /// A kind's label. A starter kind under its starter title is translated (<paramref name="translate"/>: the English
    /// text to the UI language). Any other kind, and a starter the tenant renamed, shows the title the tenant gave it
    /// (DynamicFields keeps one title per field); a kind without a title shows its key.
    /// </summary>
    public static string Kind(string? kind, string? title, Func<string, string> translate) =>
        Labelled(kind, title, StarterKinds.FirstOrDefault(k => k.Key == kind).Title, translate);

    private static string Labelled(string? key, string? title, string? starter, Func<string, string> translate)
    {
        if (starter is not null && (string.IsNullOrWhiteSpace(title) || title == starter)) return translate(starter);
        return string.IsNullOrWhiteSpace(title) ? key ?? "" : title;
    }

    /// <summary>
    /// The English label of a stage of the built-in content pipeline; a stage of the tenant's own pipeline shows its key.
    /// </summary>
    public static string Stage(string? key, Func<string, string> translate) => Known(key, key switch
    {
        "assigned" => "Assigned",
        "in-progress" => "In progress",
        "submitted" => "Submitted",
        "in-review" => "In review",
        "accepted" => "Accepted",
        "returned" => "Returned",
        _ => null
    }, translate);

    /// <summary>The button of an action of the built-in content pipeline; another action shows its key.</summary>
    public static string Action(string? key, Func<string, string> translate) => Known(key, key switch
    {
        "start" => "Start work",
        "submit" => "Submit for review",
        "review" => "Start review",
        "accept" => "Accept",
        "return" => "Return to author",
        "reopen" => "Reopen",
        _ => null
    }, translate);

    private static string Known(string? key, string? english, Func<string, string> translate) =>
        english is null ? key ?? "" : translate(english);

    /// <summary>A unit's name in the UI language; the start of its id while Organization does not name it.</summary>
    public static string Unit(Guid id, string? nameEn, string? nameAr, string culture)
    {
        var (first, second) = culture == "ar" ? (nameAr, nameEn) : (nameEn, nameAr);
        return !string.IsNullOrWhiteSpace(first) ? first : !string.IsNullOrWhiteSpace(second) ? second : id.ToString("N")[..8];
    }
}
