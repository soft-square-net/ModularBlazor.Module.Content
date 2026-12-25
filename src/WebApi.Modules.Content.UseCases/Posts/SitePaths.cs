using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts;

/// <summary>
/// A published post's addresses on the site: every language in its own subfolder, <c>/{language}/{prefix}/{slug}</c>, and
/// dated news at <c>/{language}/news/{year}/{month}/{day}/{publicId}</c>. The address rows (<see cref="PostAddress"/>)
/// keep what follows the language, as they always did; the language is added here, so an address made before subfolders
/// (<c>/{prefix}/{slug}</c>) is the same row, read without a language, and answers with a redirect to its subfolder.
/// <para>A post's languages are its own (<see cref="Original"/>) and those of its published translations. Each has one
/// address: its own slug's when it has one, else the post's one address for every language (dated news), else the
/// original language's slug, else the first live address. The language segment is the tag in lower case (<c>ar</c>,
/// <c>en-gb</c>).</para>
/// </summary>
public static class SitePaths
{
    /// <summary>
    /// The language a post is written in when its root names none (<c>inLanguage</c>), no address says and the tenant had no
    /// default language when it first went live (<see cref="Post.Language"/>).
    /// </summary>
    public const string FallbackLanguage = "en";

    /// <summary>The language segment of a path: the tag in lower case.</summary>
    public static string Segment(string language) => language.Trim().ToLowerInvariant();

    /// <summary>
    /// The language a published post is written in: its live document's root <c>inLanguage</c>, else the culture of a live
    /// address that is no translation's (the slug it was written with), else of such a slug (a post addressed by its public
    /// id), else the tenant's default when it first went live (<see cref="Post.Language"/>), else
    /// <see cref="FallbackLanguage"/>. Of several, the first in ordinal order.
    /// </summary>
    public static string Original(Post post) => Original(post, Document(post));

    /// <summary><see cref="Original(Post)"/> with the live document already read.</summary>
    public static string Original(Post post, PostDocument document) => Named(post, document) ?? post.Language ?? FallbackLanguage;

    /// <summary>
    /// The language of the working copy: as <see cref="Original(Post, PostDocument)"/>, but a post that was never live follows
    /// the tenant's default language now (<see cref="ContentOptions.LanguageOf"/>), as it will when it goes live.
    /// </summary>
    public static string Working(Post post, PostDocument document, string? defaultLanguage) =>
        Named(post, document) ?? (post.WasPublished ? post.Language : defaultLanguage) ?? FallbackLanguage;

    /// <summary>The language the document or the post's own addresses and slugs name; null when nothing does.</summary>
    private static string? Named(Post post, PostDocument document)
    {
        if (document.RootText("inLanguage")?.Trim() is { Length: > 0 } inLanguage && PostTranslationRules.IsLanguage(inLanguage)) return inLanguage;
        var translated = post.PublishedTranslations.Select(t => t.Language).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return post.Addresses.Where(a => a.IsLive && a.Culture != PostAddress.NoCulture && !translated.Contains(a.Culture))
                   .OrderBy(a => a.Culture, StringComparer.Ordinal).Select(a => a.Culture).FirstOrDefault()
               // A post addressed by its public id (dated news) still has the slugs it was written with.
               ?? post.Slugs.Where(s => !translated.Contains(s.Culture)).OrderBy(s => s.Culture, StringComparer.Ordinal)
                   .Select(s => s.Culture).FirstOrDefault();
    }

    /// <summary>
    /// The post's languages on the site: its own first, then its published translations', then the cultures of its live
    /// slugs (a post whose kind has no translations may still be addressed in a culture: it was served there before
    /// subfolders, and keeps that address). None when it is not live.
    /// </summary>
    public static IReadOnlyList<string> Languages(Post post, string original)
    {
        if (post.PublishedAt is null) return [];
        List<string> languages = [original];
        var more = post.PublishedTranslations.Select(t => t.Language)
            .Concat(post.Addresses.Where(a => a.IsLive && a.Culture != PostAddress.NoCulture).Select(a => a.Culture).Order(StringComparer.Ordinal));
        foreach (var language in more)
            if (!languages.Contains(language, StringComparer.OrdinalIgnoreCase)) languages.Add(language);
        return languages;
    }

    /// <summary>
    /// The one of <paramref name="languages"/> a reader asking for <paramref name="asked"/> gets: the same tag, else its
    /// parent (ar-EG, then ar), ignoring case; null when none fits.
    /// </summary>
    public static string? Match(string? asked, IReadOnlyList<string> languages)
    {
        for (var tag = asked?.Trim() ?? ""; tag.Length > 0; tag = tag.LastIndexOf('-') is var dash and > 0 ? tag[..dash] : "")
            if (languages.FirstOrDefault(l => string.Equals(l, tag, StringComparison.OrdinalIgnoreCase)) is { } match) return match;
        return null;
    }

    /// <summary>
    /// The site path of the post in one of its languages, <c>/{language}/{address}</c>; null when the post is not live
    /// under a prefix.
    /// </summary>
    public static string? Path(Post post, string language, string original)
    {
        if (post.PublishedAt is null || string.IsNullOrWhiteSpace(post.PublishedUrlPrefix)) return null;
        var live = post.Addresses.Where(a => a.IsLive).OrderBy(a => a.Culture, StringComparer.Ordinal).ToList();
        var address = live.Count == 0
            ? post.CanonicalPath(PostTranslationRules.Chain(language, post.Slugs.Select(s => s.Culture))) // published before addresses were kept
            : (Own(live, language) ?? live.FirstOrDefault(a => a.Culture == PostAddress.NoCulture) ?? Own(live, original) ?? live[0]).Path;
        return address is null ? null : "/" + Segment(language) + address;
    }

    /// <summary>Every language's site path (<see cref="Path"/>), the post's own language first.</summary>
    public static IReadOnlyList<(string Language, string Path)> Paths(Post post, string original) =>
        [.. Languages(post, original).Select(l => (l, Path(post, l, original))).Where(p => p.Item2 is not null).Select(p => (p.l, p.Item2!))];

    /// <summary>The live address in this language or one of its parents, if the post has one.</summary>
    private static PostAddress? Own(IReadOnlyList<PostAddress> live, string language)
    {
        for (var tag = language; tag.Length > 0; tag = tag.LastIndexOf('-') is var dash and > 0 ? tag[..dash] : "")
            if (live.FirstOrDefault(a => string.Equals(a.Culture, tag, StringComparison.OrdinalIgnoreCase)) is { } match) return match;
        return null;
    }

    /// <summary>
    /// A requested address split into its language and the rest: <c>en/news</c> → (<c>en</c>, <c>news</c>). Null language
    /// when the first segment is no language tag or nothing follows it (an address made before subfolders).
    /// </summary>
    public static (string? Language, string Prefix) Split(string prefix)
    {
        var slash = prefix.IndexOf('/');
        if (slash <= 0 || slash == prefix.Length - 1) return (null, prefix);
        var first = prefix[..slash];
        return PostTranslationRules.IsLanguage(first) ? (first, prefix[(slash + 1)..]) : (null, prefix);
    }

    private static PostDocument Document(Post post) =>
        PostDetails.ReadDocument(post.PublishedDocumentJson, post.PublishedTitle ?? post.Title, post.PublishedBody ?? post.Body,
            $"Post {post.Id} has an invalid published document.");
}
