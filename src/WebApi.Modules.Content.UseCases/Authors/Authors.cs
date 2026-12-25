using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.AuthorAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Events;
using soft.square.net.WebApi.Modules.Content.UseCases.Presses;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Authors;

/// <summary>An author record as its editors see it. An empty <see cref="Slug"/> is made from the first name.</summary>
public sealed record AuthorDto(int Id, string? Slug, string? UserId, string? PhotoUrl, bool Published,
    IReadOnlyList<AuthorText> Texts, IReadOnlyList<AuthorLink> Links);

/// <summary>A published author in a language.</summary>
public sealed record PublicAuthor(string Slug, string Language, string Name, string? Bio, string? PhotoUrl,
    IReadOnlyList<AuthorLink> Links);

/// <summary>Every author record of the tenant (content.manage).</summary>
public sealed record ListAuthorsQuery : IQuery<Result<List<AuthorDto>>>;

/// <summary>Add (<see cref="AuthorDto.Id"/> 0) or change an author record (content.manage for the whole tenant).</summary>
public sealed record SaveAuthorCommand(AuthorDto Author) : ICommand<Result<AuthorDto>>;

/// <summary>The published authors in a language, or the one at a slug.</summary>
public sealed record ListPublicAuthorsQuery(string Language, string? Slug = null) : IQuery<Result<List<PublicAuthor>>>;

internal static class AuthorMapping
{
    public static AuthorDto ToDto(this AuthorProfile a) => new(a.Id, a.Slug, a.UserId, a.PhotoUrl, a.Published, a.Texts, a.Links);
}

public sealed class ListAuthorsHandler(IReadRepository<AuthorProfile> authors, IAccessScopes access)
    : IQueryHandler<ListAuthorsQuery, Result<List<AuthorDto>>>
{
    public async ValueTask<Result<List<AuthorDto>>> Handle(ListAuthorsQuery query, CancellationToken ct)
    {
        if (!(await access.ScopesAsync(ContentPermissions.Manage, ct)).Contains(AccessScope.Tenant))
            return Result<List<AuthorDto>>.Forbidden(TaxonomyMessages.ManageNeedsTenant);
        return (await authors.ListAsync(ct)).OrderBy(a => a.Slug, StringComparer.Ordinal).Select(a => a.ToDto()).ToList();
    }
}

public sealed class SaveAuthorHandler(IRepository<AuthorProfile> authors, IAccessScopes access, ContentEventPublisher events)
    : ICommandHandler<SaveAuthorCommand, Result<AuthorDto>>
{
    public async ValueTask<Result<AuthorDto>> Handle(SaveAuthorCommand command, CancellationToken ct)
    {
        if (!(await access.ScopesAsync(ContentPermissions.Manage, ct)).Contains(AccessScope.Tenant))
            return Result<AuthorDto>.Forbidden(TaxonomyMessages.ManageNeedsTenant);
        var dto = command.Author;

        var texts = (dto.Texts ?? []).Select(t => new AuthorText((t.Language ?? "").Trim().ToLowerInvariant(),
            (t.Name ?? "").Trim(), string.IsNullOrWhiteSpace(t.Bio) ? null : t.Bio.Trim())).ToList();
        if (texts.Count is 0 or > AuthorProfile.MaxTexts
            || texts.Any(t => !PostTranslationRules.IsLanguage(t.Language) || t.Name.Length is 0 or > AuthorProfile.MaxName
                || t.Bio?.Length > AuthorProfile.MaxBio)
            || texts.Select(t => t.Language).Distinct().Count() != texts.Count)
            return Invalid(nameof(dto.Texts), Texts.T("Give a name in at least one language, each language once; a name has at most 200 characters and a biography 2000."));

        var links = (dto.Links ?? []).Select(l => new AuthorLink((l.Label ?? "").Trim(), (l.Url ?? "").Trim())).ToList();
        if (links.Count > AuthorProfile.MaxLinks || links.Any(l => l.Label.Length is 0 or > AuthorProfile.MaxName || !IsWebAddress(l.Url)))
            return Invalid(nameof(dto.Links), Texts.T("A link has a label and an http or https address; at most 10 links."));
        var photo = dto.PhotoUrl?.Trim();
        if (!string.IsNullOrEmpty(photo) && !IsWebAddress(photo) && !(photo.StartsWith('/') && !photo.StartsWith("//") && photo.Length <= AuthorProfile.MaxUrl))
            return Invalid(nameof(dto.PhotoUrl), Texts.T("The photo is an http or https address, or a path starting with /."));
        if (dto.UserId?.Trim().Length > AuthorProfile.MaxUserId)
            return Invalid(nameof(dto.UserId), Texts.T("The member id is too long."));

        var slug = AuthorSlug.From(string.IsNullOrWhiteSpace(dto.Slug) ? texts[0].Name : dto.Slug);
        if (slug.Length == 0) return Invalid(nameof(dto.Slug), Texts.T("The address needs a letter or a digit."));

        var all = await authors.ListAsync(ct);
        var author = dto.Id == 0 ? AuthorProfile.Create() : all.FirstOrDefault(a => a.Id == dto.Id);
        if (author is null) return Result<AuthorDto>.NotFound(Texts.T("No author has this id."));
        if (all.Any(a => a.Id != dto.Id && a.Slug == slug))
            return Result<AuthorDto>.Conflict(Texts.T("Another author has the address '{0}'.", slug));
        var user = string.IsNullOrWhiteSpace(dto.UserId) ? null : dto.UserId.Trim();
        if (user is not null && all.Any(a => a.Id != dto.Id && a.UserId == user))
            return Result<AuthorDto>.Conflict(Texts.T("This member has an author record already."));

        var was = author.Published ? author.Slug : null;
        author.Change(slug, user, photo, dto.Published, texts, links);
        events.AuthorChanged(author, was); // in the outbox of the save below
        if (dto.Id == 0) await authors.AddAsync(author, ct);
        else await authors.UpdateAsync(author, ct);
        return author.ToDto();
    }

    private static Result<AuthorDto> Invalid(string field, string message) =>
        Result<AuthorDto>.Invalid(new ValidationError(field, message));

    private static bool IsWebAddress(string url) =>
        url.Length <= AuthorProfile.MaxUrl && Uri.TryCreate(url, UriKind.Absolute, out var u)
        && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp);
}

public sealed class ListPublicAuthorsHandler(IReadRepository<AuthorProfile> authors)
    : IQueryHandler<ListPublicAuthorsQuery, Result<List<PublicAuthor>>>
{
    public async ValueTask<Result<List<PublicAuthor>>> Handle(ListPublicAuthorsQuery query, CancellationToken ct)
    {
        var language = (query.Language ?? "").Trim().ToLowerInvariant();
        if (!PostTranslationRules.IsLanguage(language))
            return Result<List<PublicAuthor>>.Invalid(new ValidationError(nameof(query.Language), Texts.T("The language is a tag such as ar, en or en-gb.")));
        var found = (await authors.ListAsync(ct))
            .Where(a => a.Published && (query.Slug is null || a.Slug == AuthorSlug.From(query.Slug)))
            .OrderBy(a => a.Slug, StringComparer.Ordinal)
            .Select(a =>
            {
                var text = a.TextIn(language);
                return new PublicAuthor(a.Slug, text.Language, text.Name, text.Bio, a.PhotoUrl, a.Links);
            })
            .ToList();
        return query.Slug is not null && found.Count == 0
            ? Result<List<PublicAuthor>>.NotFound(Texts.T("No author has this address."))
            : found;
    }
}
