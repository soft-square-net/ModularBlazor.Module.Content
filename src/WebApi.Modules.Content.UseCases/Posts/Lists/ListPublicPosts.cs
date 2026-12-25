using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.AuthorAggregate;
using System.Globalization;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.ListPublished;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Lists;

/// <summary>
/// A public list (the site's home, section and tag pages, sitemaps, feeds): the posts live in <paramref name="Language"/>
/// (its subfolder segment, such as <c>ar</c> or <c>en-gb</c>), newest first by the day they first went live, a page at a
/// time; with <paramref name="Term"/> only those filed under that section term (a Taxonomies term id or slug), with
/// <paramref name="Concept"/> only those naming that Keywords concept (id or slug). With <paramref name="Display"/>
/// (<c>card</c>, <c>teaser</c>, <c>list-item</c>, or a tenant's own key) each item carries its HTML in that list display,
/// its title a heading at <paramref name="HeadingLevel"/>, through the display's tree for <paramref name="Device"/>
/// (<c>mobile</c>, <c>tablet</c>, <c>desktop</c>, <c>amp</c>; empty: the default tree; <c>amp</c> writes AMP elements
/// when the tenant has AMP on). With <paramref name="Post"/> (a public id) the list is that one post, when it is live in
/// the language, and else empty: a page that shows one post as a card. With <paramref name="Kind"/> (a root field key) only
/// the posts of that kind. With <paramref name="Author"/> (an author's address) only the posts their byline is on: a published
/// author record's (<see cref="AuthorProfile"/>), else those of the name written so. Anonymous: only published data.
/// </summary>
public sealed record ListPublicPostsQuery(string Language, int Page = 1, int PageSize = ListPublicPostsQuery.DefaultPageSize,
    string? Term = null, string? Concept = null, string? Display = null, int HeadingLevel = ListPublicPostsQuery.DefaultHeadingLevel,
    string? Device = null, string? Post = null, string? Author = null, string? Kind = null)
    : IQuery<Result<PublicList>>
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    public const int DefaultHeadingLevel = 2;

    /// <summary>The list displays every starter kind has (DynamicFields' starter list displays); a tenant may add its own keys.</summary>
    public static IReadOnlyList<string> StarterDisplays { get; } = ["card", "teaser", "list-item"];
}

/// <summary>
/// A page of a public list: the language, the page, how many posts in all, the display asked for, the section term or
/// concept it is narrowed to (<see cref="ListSubject"/>, in the list's language), and the items.
/// <see cref="Device"/> is the device the items' HTML was rendered for, and <see cref="Amp"/> whether it is AMP markup
/// (false for <c>amp</c> when the tenant has AMP off: the Mobile tree as normal HTML).
/// </summary>
public sealed record PublicList(string Language, int Page, int PageSize, int Total, string? Display, ListSubject? Term,
    ListSubject? Concept, IReadOnlyList<PublicListItem> Items, string Device = "default", bool Amp = false, ListSubject? Author = null);

/// <summary>
/// The section term or concept a list is about, in the list's language: its id, name, slug and description.
/// <see cref="NameLanguage"/> is the language <see cref="Name"/> is written in: the list's when it has a name in it,
/// else its own (Taxonomies' terms are named in their scheme's language). <see cref="SlugInLanguage"/> is false when
/// the slug is the same in every language (neither Taxonomies nor Keywords has a slug per language yet).
/// <see cref="Type"/> and <see cref="SameAs"/> are a concept's (schema.org type, links to Wikidata and Wikipedia).
/// </summary>
public sealed record ListSubject(string Id, string Name, string Slug, string? Description, string NameLanguage,
    bool SlugInLanguage = false, string? Type = null, IReadOnlyList<string>? SameAs = null,
    string? Image = null, IReadOnlyList<AuthorLink>? Links = null);

/// <summary>
/// One post of a list, with what a list page, a sitemap and a feed need, in the list's language: its title and summary,
/// its lead image, when it first went live (<see cref="FirstPublishedAt"/>, the date it is listed by), when this version
/// went live and when what readers get last changed; its address in the list's language (<see cref="Path"/>) and in every
/// language (<see cref="Addresses"/>); whether it asks not to be indexed (<see cref="NoIndex"/>), and its canonical
/// address when it names one of its own (<see cref="Canonical"/>; <see cref="CanonicalElsewhere"/> when that is not this
/// post's own address, so sitemaps leave it out). <see cref="Html"/>: the post in the list display asked for.
/// </summary>
public sealed record PublicListItem(string PublicId, string PostKind, string Title, string? Summary, ListImage? LeadImage,
    DateTimeOffset FirstPublishedAt, DateTimeOffset PublishedAt, DateTimeOffset UpdatedAt, string Path,
    IReadOnlyList<PublishedAddress> Addresses, bool NoIndex, string? Canonical, bool CanonicalElsewhere, string? Html = null);

/// <summary>
/// A lead image: its Storage file id, a rendition's address (<see cref="Url"/>, the largest size of its original crop; null
/// when it is not public), its size, its alternative text, and Storage's image information (crops, sizes, formats) for a
/// <c>srcset</c> of one's own.
/// </summary>
public sealed record ListImage(string FileId, string? Url, int Width, int Height, string? Alt,
    soft.square.net.DynamicFields.Rendering.Host.RenderImage? Image);

/// <summary>
/// The section terms (Taxonomies) and concepts (Keywords) a list can be about, in a language, read with Content's service
/// client like the public render's names. Null when there is no such term or concept. Throws
/// <see cref="ListSubjectUnavailableException"/> when the module cannot be asked.
/// </summary>
public interface IListSubjects
{
    /// <param name="sectionTerms">The terms the tenant's categories stand for: a slug is looked for among them first.</param>
    Task<ListSubject?> TermAsync(string idOrSlug, string language, IReadOnlyCollection<int> sectionTerms, CancellationToken ct);

    Task<ListSubject?> ConceptAsync(string idOrSlug, string language, CancellationToken ct);
}

/// <summary>Taxonomies or Keywords could not be asked (not installed, refused, down).</summary>
public sealed class ListSubjectUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// The public lists (<see cref="ListPublicPostsQuery"/>). Before a concept's list it reads the concepts of posts whose live
/// version has not been read yet (<see cref="ListingConcepts"/>). Items are the published snapshots in the list's language
/// (<see cref="PublishedSnapshot"/>), their fields read by their kind (<see cref="PostRendering.ListItemAsync"/>).
/// </summary>
public sealed class ListPublicPostsHandler(IPostListings listings, IReadRepository<Post> reader, IReadRepository<Category> categories,
    IListSubjects subjects, ListingConcepts concepts, PostRendering rendering,
    IReadRepository<AuthorProfile> authors, ListingAuthors bylines)
    : IQueryHandler<ListPublicPostsQuery, Result<PublicList>>
{
    public async ValueTask<Result<PublicList>> Handle(ListPublicPostsQuery query, CancellationToken ct)
    {
        var language = (query.Language ?? "").Trim();
        if (!PostTranslationRules.IsLanguage(language))
            return Result<PublicList>.Invalid(new ValidationError(nameof(query.Language), Texts.T("The language is a tag such as ar, en or en-gb.")));
        if (query.Page < 1 || query.PageSize is < 1 or > ListPublicPostsQuery.MaxPageSize)
            return Result<PublicList>.Invalid(new ValidationError(nameof(query.Page),
                Texts.T("The page starts at 1 and has 1 to {0} posts.", ListPublicPostsQuery.MaxPageSize)));
        if (query.HeadingLevel is < 2 or > 6)
            return Result<PublicList>.Invalid(new ValidationError(nameof(query.HeadingLevel), Texts.T("The heading level is 2 to 6.")));
        var read = new PostRenderAsk(query.Display, query.Device, null).Read();
        if (!read.IsSuccess) return read.As<PublicList>();
        var display = string.IsNullOrWhiteSpace(query.Display) ? null : read.Value.Display;
        var device = read.Value.Device;
        if (!string.IsNullOrWhiteSpace(query.Post) && (!string.IsNullOrWhiteSpace(query.Term) || !string.IsNullOrWhiteSpace(query.Concept)))
            return Result<PublicList>.Invalid(new ValidationError(nameof(query.Post), Texts.T("Ask for one post, or for a term's or concept's list.")));
        var kind = string.IsNullOrWhiteSpace(query.Kind) ? null : PostKinds.Normalize(query.Kind);
        if (kind is not null && !PostKinds.IsKey(kind))
            return Result<PublicList>.Invalid(new ValidationError(nameof(query.Kind),
                Texts.T("'{0}' is not a post kind: a DynamicFields root post field key such as {1}.", query.Kind, PostKinds.Article)));
        language = SitePaths.Segment(language);
        var amp = await rendering.ListAmpAsync(device, ct);

        ListSubject? term = null, concept = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(query.Term))
            {
                var all = await categories.ListAsync(ct);
                var sectionTerms = all.Select(c => c.TermId).OfType<int>().Distinct().ToList();
                term = await subjects.TermAsync(query.Term.Trim(), language, sectionTerms, ct);
                if (term is null) return Result<PublicList>.NotFound(Texts.T("No section term has this id or slug."));
                var id = term.Id;
                term = Named(term, language, [.. all.Where(c => c.TermId?.ToString(CultureInfo.InvariantCulture) == id)]);
            }
            if (!string.IsNullOrWhiteSpace(query.Concept))
            {
                concept = await subjects.ConceptAsync(query.Concept.Trim(), language, ct);
                if (concept is null) return Result<PublicList>.NotFound(Texts.T("No concept has this id or slug."));
            }
        }
        catch (ListSubjectUnavailableException e)
        {
            return Result<PublicList>.Unavailable(e.Message);
        }

        ListSubject? author = null;
        IReadOnlyList<string>? authorKeys = null;
        string? byline = null;
        if (!string.IsNullOrWhiteSpace(query.Author))
        {
            var asked = AuthorSlug.From(query.Author);
            var published = (await authors.ListAsync(ct)).Where(a => a.Published).ToList();
            // A byline's link is made from the name as written, so any of the author's names finds them; the answer
            // carries the record's own address, and a site moves the reader there.
            var record = published.FirstOrDefault(a => a.Slug == asked)
                ?? published.OrderBy(a => a.Slug, StringComparer.Ordinal).FirstOrDefault(a => a.Texts.Any(t => AuthorSlug.From(t.Name) == asked));
            if (record is null)
            {
                // No record says who they are: the page has the byline's name and its posts, when there are any (below).
                if (asked.Length == 0) return Result<PublicList>.NotFound(Texts.T("No author has this address."));
                byline = asked;
                authorKeys = ["s:" + asked];
            }
            else
            {
                var text = record.TextIn(language);
                author = new ListSubject(record.Slug, text.Name, record.Slug, text.Bio, text.Language, Type: "Person",
                    SameAs: [.. record.Links.Select(l => l.Url)], Image: await rendering.PublicAddressAsync(record.PhotoUrl, language, ct), Links: record.Links);
                // A byline written as text names the author in any of their languages, or by the address.
                var keys = record.Texts.Select(t => "s:" + AuthorSlug.From(t.Name)).Append("s:" + record.Slug).ToList();
                if (record.UserId is { } user) keys.Add("u:" + user);
                authorKeys = [.. keys.Distinct(StringComparer.Ordinal)];
            }
        }

        ListingPage page;
        Dictionary<int, Post> posts;
        if (!string.IsNullOrWhiteSpace(query.Post))
        {
            // One post, as the lists would hold it: live under a prefix, and in this language.
            var one = (await reader.ListAsync(new PublishedPostByPublicIdSpec(query.Post.Trim()), ct)).FirstOrDefault();
            var listed = one is { PublishedUrlPrefix: not null } && (kind is null || one.PostKind == kind) && PostListingWriter.Languages(one).Contains(language, StringComparer.Ordinal);
            posts = listed ? new() { [one!.Id] = one } : [];
            page = new ListingPage(posts.Count, query.Page == 1 ? [.. posts.Keys] : []);
        }
        else
        {
            if (concept is not null) await concepts.IndexAsync(ct);
            if (authorKeys is not null) await bylines.IndexAsync(ct);
            var filter = new ListingFilter(language, term is null ? null : int.Parse(term.Id, CultureInfo.InvariantCulture), concept?.Id, authorKeys, kind);
            var skip = (long)(query.Page - 1) * query.PageSize;
            page = await listings.PageAsync(filter, (int)Math.Min(skip, int.MaxValue), query.PageSize, ct);
            posts = page.PostIds.Count == 0 ? [] : (await reader.ListAsync(new ListedPostsSpec(page.PostIds), ct)).ToDictionary(p => p.Id);
            if (byline is not null)
            {
                if (page.Total == 0) return Result<PublicList>.NotFound(Texts.T("No author has this address."));
                author = await BylineAsync(byline, language, filter, posts.Values.FirstOrDefault(), ct);
            }
        }

        var items = new List<PublicListItem>();
        foreach (var id in page.PostIds)
            if (posts.TryGetValue(id, out var post)
                && await rendering.ListItemAsync(post, language, display, query.HeadingLevel, ct, device) is { } item)
                items.Add(item);
        return new PublicList(language, query.Page, query.PageSize, page.Total, display, term, concept, items,
            device.ToString().ToLowerInvariant(), amp, author);
    }

    /// <summary>
    /// The author of a list that only bylines name, not a published record: the name as a post writes it, at the address
    /// asked for. No photo, biography or links: those are a record's.
    /// </summary>
    /// <param name="post">A post of the page asked for; null past the last page, and the list's newest post is read.</param>
    private async Task<ListSubject> BylineAsync(string slug, string language, ListingFilter filter, Post? post, CancellationToken ct)
    {
        if (post is null)
        {
            var first = await listings.PageAsync(filter, 0, 1, ct);
            post = first.PostIds.Count == 0 ? null : (await reader.ListAsync(new ListedPostsSpec(first.PostIds), ct)).FirstOrDefault();
        }
        var name = post is null ? null : await bylines.NameAsync(post, slug, language, ct);
        return new ListSubject(slug, name ?? slug.Replace('-', ' '), slug, null, language, Type: "Person");
    }

    /// <summary>
    /// A term named in its scheme's language; in another one, the name of the tenant's category of that term in the list's
    /// language when there is one (categories are named in English and Arabic).
    /// </summary>
    private static ListSubject Named(ListSubject term, string language, IReadOnlyList<Category> ofTerm)
    {
        if (SitePaths.Match(language, [term.NameLanguage]) is not null || ofTerm.Count == 0) return term;
        var arabic = language.StartsWith("ar", StringComparison.OrdinalIgnoreCase);
        if (!arabic && !language.StartsWith("en", StringComparison.OrdinalIgnoreCase)) return term;
        var category = ofTerm.OrderBy(c => c.Id, StringComparer.Ordinal).First();
        return term with { Name = category.NameIn(language), NameLanguage = arabic ? "ar" : "en" };
    }
}
