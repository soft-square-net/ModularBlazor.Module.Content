using System.Globalization;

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
        ("block.image", "Image"), ("block.video", "Video"), ("block.audio", "Audio"), ("block.gallery", "Gallery"),
        ("block.embed", "Embed"), ("block.factbox", "Factbox"), ("block.correction", "Correction"),
        ("block.body", "Body"), ("block.section", "Section")
    ];

    /// <summary>The English label of each kind a correction note can be of (DynamicFields' Choice options).</summary>
    public static readonly IReadOnlyList<(string Key, string Label)> CorrectionKinds =
        [("correction", "Correction"), ("update", "Update"), ("clarification", "Clarification")];

    /// <summary>
    /// What a list shows of a factbox or a correction beside its title, from the API's summary of it (proposal #20):
    /// a factbox's count of facts (<c>Facts: 3</c>), a correction's kind and date (<c>Update · 8 December 2026</c>), in the
    /// UI language (<paramref name="format"/>: an English template with <c>{0}</c> to the UI language, filled). Null for
    /// any other block, and when nothing is known yet (a correction without kind or date).
    /// </summary>
    public static string? Summary(string? block, string? kind, string? date, int? count, Func<string, string> translate,
        Func<string, object, string> format, CultureInfo culture)
    {
        switch (block)
        {
            case "factbox":
                return format("Facts: {0}", (count ?? 0).ToString(culture));
            case "correction":
                var label = CorrectionKinds.FirstOrDefault(k => k.Key == kind).Label is { } english ? translate(english) : null;
                var day = Day(date, culture);
                return label is null && day is null ? null : string.Join(" · ", new[] { label, day }.Where(p => p is not null));
            default:
                return null;
        }
    }

    /// <summary>
    /// A <c>yyyy-MM-dd</c> date as the UI language writes a day (<c>8 December 2026</c>, <c>8 ديسمبر 2026</c>), on the
    /// Gregorian calendar whatever the culture's own; as stored when it is not such a date.
    /// </summary>
    public static string? Day(string? date, CultureInfo culture)
    {
        if (string.IsNullOrWhiteSpace(date)) return null;
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) return date;
        return Gregorian(culture) is { } writing ? day.ToString("d MMMM yyyy", writing) : date;
    }

    /// <summary>The culture on the Gregorian calendar (Arabic's default is Hijri in some cultures); null when it has none.</summary>
    public static CultureInfo? Gregorian(CultureInfo culture)
    {
        if (culture.DateTimeFormat.Calendar is GregorianCalendar) return culture;
        var writing = (CultureInfo)culture.Clone();
        try { writing.DateTimeFormat.Calendar = new GregorianCalendar(); }
        catch (ArgumentOutOfRangeException) { return null; }
        return writing;
    }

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

    /// <summary>
    /// The actions a post's or a content's history records (the API's <c>action</c>, in English): the pages translate them.
    /// An action not listed (a pipeline action of the tenant's own) shows as recorded, or as its button when it is one of
    /// the built-in pipeline's.
    /// </summary>
    public static readonly IReadOnlySet<string> HistoryActions = new HashSet<string>(StringComparer.Ordinal)
    {
        // Posts (Post.Change, ChangeMetadata, BackToQueue, Edit, Unpublish, NoteChecksOverridden)
        "created", "edited", "edited in review", "edited; schedule cancelled", "edited after publication; live version retained",
        "edited by desk", "translated", "translation published", "translation removed", "categories changed", "unit removed",
        "unit set", "workflow run bound", "processed", "submitted", "accepted", "assigned", "approved", "returned", "transferred",
        "handed over", "scheduled", "unscheduled", "published", "published (scheduled)", "publish checks overridden", "unpublish time set", "unpublish time cleared", "preview link created", "preview link revoked", "publication held by checks",
        "taken down", "unpublished", "asset withdrawn", "asset put back",
        "correction asked for", "returned for correction", "correction declined",
        // Contents (ContentItem)
        "migrated", "locked", "unlocked", "deadline set", "archived",
        // Revisions (a restore, and the first revision of a post kept before revisions existed)
        "restored", "baseline",
        // Field-version migrations (proposal #22): a post's revision of before, and the change of a post or a content
        "before migration", "values migrated"
    };

    /// <summary>The history action <c>publish checks overridden</c> (Content's <c>Post.ChecksOverriddenAction</c>).</summary>
    public const string ChecksOverridden = "publish checks overridden";

    /// <summary>A history action in the UI language (see <see cref="HistoryActions"/>).</summary>
    public static string HistoryAction(string? action, Func<string, string> translate) =>
        action is not null && HistoryActions.Contains(action) ? translate(action) : Action(action, translate);

    /// <summary>
    /// A history entry's detail in the UI language where Content wrote its words: an override's
    /// <c>reason | language: ar | blocks: seo:image-alt | did not answer: seo</c> gets its labels translated
    /// (<paramref name="format"/>: an English template with <c>{0}</c> to the UI language, filled). Anything else, and the
    /// reason itself, is shown as written.
    /// </summary>
    public static string HistoryDetail(string? action, string? detail, Func<string, string, string> format)
    {
        if (action != ChecksOverridden || string.IsNullOrEmpty(detail)) return detail ?? "";
        var parts = detail.Split(" | ");
        for (var i = 1; i < parts.Length; i++)
            parts[i] = parts[i] switch
            {
                var p when p.StartsWith("language: ", StringComparison.Ordinal) => format("Language: {0}", p["language: ".Length..]),
                var p when p.StartsWith("blocks: ", StringComparison.Ordinal) => format("Blocked by: {0}", p["blocks: ".Length..]),
                var p when p.StartsWith("did not answer: ", StringComparison.Ordinal) => format("Did not answer: {0}", p["did not answer: ".Length..]),
                var p => p
            };
        return string.Join(" | ", parts);
    }

    private static string Known(string? key, string? english, Func<string, string> translate) =>
        english is null ? key ?? "" : translate(english);

    /// <summary>A unit's name in the UI language; the start of its id while Organization does not name it.</summary>
    public static string Unit(Guid id, string? nameEn, string? nameAr, string culture)
    {
        var (first, second) = culture == "ar" ? (nameAr, nameEn) : (nameEn, nameAr);
        return !string.IsNullOrWhiteSpace(first) ? first : !string.IsNullOrWhiteSpace(second) ? second : id.ToString("N")[..8];
    }
}
