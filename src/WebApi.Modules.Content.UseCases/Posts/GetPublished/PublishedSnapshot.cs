using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.ListPublished;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished;

/// <summary>What readers get of a published Post: its immutable snapshot in one culture. Never the working version.</summary>
public static class PublishedSnapshot
{
    /// <summary>A culture and its parents: ar-EG, then ar.</summary>
    public static IReadOnlyList<string> CultureChain(string? culture)
    {
        var chain = new List<string>();
        for (var c = culture?.Trim(); !string.IsNullOrEmpty(c); c = c.LastIndexOf('-') is var dash and > 0 ? c[..dash] : null)
            chain.Add(c);
        return chain;
    }

    /// <summary>
    /// The translated headline (a root made from a title and a body only: its translated <c>title</c>) when the served
    /// translations have one, else the post's title. A post's title is in its own language only; a translation of it is
    /// kept as the headline's.
    /// </summary>
    private static string Title(string own, PostDocument document, PostDocument shown)
    {
        var key = document.SchemaId == PostDocument.LegacySchemaId ? "title" : PostDocument.HeadlineKey;
        return shown.RootText(key) is { } text && text != document.RootText(key) ? text : own;
    }

    /// <summary>Null when the post has no live version.</summary>
    public static PublishedPost? Of(Post post, string? culture)
    {
        if (post.PublishedAt is not { } publishedAt) return null;

        // A published post always has its title snapshot; with it, a NULL body is an empty one (Oracle stores '' as NULL).
        var publishedBody = post.PublishedBody ?? (post.PublishedTitle is null ? post.Body : "");
        var document = PostDetails.ReadDocument(post.PublishedDocumentJson, post.PublishedTitle ?? post.Title, publishedBody,
            "The published Post document is invalid.");
        var translations = post.PublishedTranslations;
        var served = PostTranslationRules.Chain(culture, translations.Select(t => t.Language));
        var chain = served.Select(language => translations.First(t => t.Language == language)).ToList();
        // The page's language: the served translation's, else the post's own; its address is that language's subfolder.
        var original = SitePaths.Original(post, document);
        var language = served.Count > 0 ? served[0] : SitePaths.Match(culture, SitePaths.Languages(post, original)) ?? original;
        var paths = SitePaths.Paths(post, original);
        var shown = PostTranslationRules.Apply(document, chain);
        return new PublishedPost(post.Id, post.StablePublicId, PostDetails.Permalink(post.StablePublicId), post.PostKind, post.PressId,
            post.PrimaryCategoryId, Title(post.PublishedTitle ?? post.Title, document, shown), publishedAt, document.SchemaId,
            document.SchemaVersion, shown, translations.Select(t => t.Language).ToList(), served,
            post.PublishedUrlPrefix, SitePaths.Path(post, language, original),
            PostTranslationRules.ApplyToPlainBody(document, post.PublishedBody ?? "", chain))
        {
            Language = language,
            OriginalLanguage = original,
            CategoryTermId = post.PrimaryTermId,
            Addresses = [.. paths.Select(p => new PublishedAddress(p.Language, p.Path))]
        };
    }
}
