using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished;

/// <summary>
/// The live, immutable snapshot of a published Post, served at its permanent URL. <see cref="Languages"/>: the languages
/// it is translated into; <see cref="ServedLanguages"/>: the ones this document's text came from, best first (none: its own).
/// <see cref="Title"/> is the post's title, or the translated headline when a served translation has one.
/// <see cref="PostKind"/> is a DynamicFields root post field key; <see cref="UrlPrefix"/> the kind's URL prefix when it was
/// published, and <see cref="CanonicalPath"/> the post's site path in <see cref="Language"/> (<see cref="SitePaths"/>):
/// <c>/{language}/{urlPrefix}/{slug}</c> with that language's slug (else the post's own), or the public id, such as dated
/// news's <c>/{language}/news/2026/12/02/{publicId}</c>. Both are null for a post published
/// before kinds had prefixes, until it is published again. <see cref="Body"/> is the published plain-text body: a root of a
/// DynamicFields kind has no value for it, so it is served beside the document: in the served languages' translation of it
/// when the root has no body of its own and one of them has it, else as written.
/// </summary>
public sealed record PublishedPost(int Id, string PublicId, string Permalink, string PostKind, string PressId,
    string CategoryId, string Title, DateTimeOffset PublishedAt, string SchemaId, int SchemaVersion, PostDocument Document,
    IReadOnlyList<string> Languages, IReadOnlyList<string> ServedLanguages, string? UrlPrefix, string? CanonicalPath, string Body = "")
{
    /// <summary>
    /// The Keywords concepts the post names, for keyword links (<see cref="PublicPostLinking"/>); null when they could not
    /// be read (DynamicFields or Keywords did not answer).
    /// </summary>
    public IReadOnlyList<PostConcept>? Concepts { get; init; }

    /// <summary>Who wrote it, in the order of the document (<see cref="PublicBylines"/>); null when that could not be read.</summary>
    public IReadOnlyList<PostAuthor>? Authors { get; init; }

    /// <summary>The tenant's keyword-link settings from Module.Seo's policy; null without Module.Seo (or when it did not answer).</summary>
    public KeywordLinking? Linking { get; init; }

    /// <summary>The language of this page: the served translation's, else the post's own (<see cref="OriginalLanguage"/>).</summary>
    public string Language { get; init; } = "";

    /// <summary>The language the post is written in (<see cref="SitePaths.Original(Post)"/>).</summary>
    public string OriginalLanguage { get; init; } = "";

    /// <summary>The Taxonomies term of its primary category: its section on the site; null when the category has none.</summary>
    public int? CategoryTermId { get; init; }

    /// <summary>
    /// When the desk first put the post out again after taking a correction (<see cref="PublicCorrections"/>): readers get a
    /// "Corrected on" note with it. Null: the post was never corrected (or the history could not be read).
    /// </summary>
    public DateTimeOffset? CorrectedAt { get; init; }

    /// <summary>The post's site path in each of its languages (<c>hreflang</c>), its own language first.</summary>
    public IReadOnlyList<ListPublished.PublishedAddress> Addresses { get; init; } = [];
}
