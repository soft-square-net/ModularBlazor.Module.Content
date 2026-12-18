using System.Text;
using System.Text.Json;
using soft.square.net.WebApi.Modules.Content.Core.Common;

namespace soft.square.net.WebApi.Modules.Content.Core.AuthorAggregate;

/// <summary>An author's name and biography in one language.</summary>
public sealed record AuthorText(string Language, string Name, string? Bio);

/// <summary>A link an author page shows.</summary>
public sealed record AuthorLink(string Label, string Url);

/// <summary>
/// An author as readers see them: published content of its own, not a user's profile. A guest or agency author has no
/// account; <see cref="UserId"/> names the member the record is about, when there is one. Nothing of it is public until
/// <see cref="Published"/>. Its address is <see cref="Slug"/>, made as a byline's is (<see cref="AuthorSlug"/>).
/// </summary>
public sealed class AuthorProfile : AggregateRoot<int>, ITenantOwned
{
    public const int MaxSlug = 80, MaxName = 200, MaxBio = 2000, MaxUrl = 500, MaxLinks = 10, MaxTexts = 10, MaxUserId = 64;

    private AuthorProfile() { } // EF Core

    public string TenantId { get; set; } = "";
    public string Slug { get; private set; } = "";
    public string? UserId { get; private set; }
    public string? PhotoUrl { get; private set; }
    public bool Published { get; private set; }
    public string TextsJson { get; private set; } = "[]";
    public string LinksJson { get; private set; } = "[]";

    public IReadOnlyList<AuthorText> Texts => JsonSerializer.Deserialize<List<AuthorText>>(TextsJson) ?? [];
    public IReadOnlyList<AuthorLink> Links => JsonSerializer.Deserialize<List<AuthorLink>>(LinksJson) ?? [];

    /// <summary>The name and biography in a language: that language, else one of its family (en for en-gb), else the first.</summary>
    public AuthorText TextIn(string language)
    {
        var texts = Texts;
        static string Family(string tag) => tag.Split('-')[0];
        return texts.FirstOrDefault(t => t.Language.Equals(language, StringComparison.OrdinalIgnoreCase))
            ?? texts.FirstOrDefault(t => Family(t.Language).Equals(Family(language), StringComparison.OrdinalIgnoreCase))
            ?? texts[0];
    }

    public void Change(string slug, string? userId, string? photoUrl, bool published,
        IEnumerable<AuthorText> texts, IEnumerable<AuthorLink> links)
    {
        Slug = slug;
        UserId = string.IsNullOrWhiteSpace(userId) ? null : userId.Trim();
        PhotoUrl = string.IsNullOrWhiteSpace(photoUrl) ? null : photoUrl.Trim();
        Published = published;
        TextsJson = JsonSerializer.Serialize(texts.ToList());
        LinksJson = JsonSerializer.Serialize(links.ToList());
    }

    public static AuthorProfile Create() => new();
}

/// <summary>
/// A name as a slug, as bylines' author pages use it: letters and digits of any script in lower case, single hyphens
/// between words, at most 80 characters.
/// </summary>
public static class AuthorSlug
{
    public static string From(string text)
    {
        var slug = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormC))
        {
            if (char.IsLetterOrDigit(c)) slug.Append(char.ToLowerInvariant(c));
            else if (slug.Length > 0 && slug[^1] != '-') slug.Append('-');
            if (slug.Length >= AuthorProfile.MaxSlug) break;
        }
        return slug.ToString().Trim('-');
    }
}
