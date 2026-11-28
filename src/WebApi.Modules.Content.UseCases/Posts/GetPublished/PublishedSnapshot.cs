using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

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
        return new PublishedPost(post.Id, post.StablePublicId, PostDetails.Permalink(post.StablePublicId), post.PostKind, post.PressId,
            post.PrimaryCategoryId, post.PublishedTitle ?? post.Title, publishedAt, document.SchemaId, document.SchemaVersion,
            PostTranslationRules.Apply(document, chain), translations.Select(t => t.Language).ToList(), served,
            post.PublishedUrlPrefix, post.CanonicalPath([.. served, .. CultureChain(culture)]),
            PostTranslationRules.ApplyToPlainBody(document, post.PublishedBody ?? "", chain));
    }
}
