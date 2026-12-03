using soft.square.net.WebApi.Modules.Content.Core.Common;

namespace soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;

/// <summary>
/// A category of one press, named in English and Arabic. A category is a Taxonomies term: its id is the term's id
/// (<c>42</c>, <see cref="TermId"/>), so a post's categories are term ids and compare as they are with an Organization
/// Section's (also term ids). One term can be a category of several presses: the key is (<see cref="PressId"/>,
/// <see cref="AggregateRoot{TId}.Id"/>), and a grant scope <c>category:{id}</c> names the term in every press that uses it
/// (a press scope narrows it). Categories made before they were terms keep their slug ids (<c>ahram-sports</c>,
/// <see cref="TermId"/> null).
/// </summary>
public sealed class Category : AggregateRoot<string>, ITenantOwned
{
    private Category() { } // EF Core

    public string TenantId { get; set; } = "";
    public string PressId { get; private set; } = "";
    /// <summary>The English name (the column that was <c>Name</c>).</summary>
    public string NameEn { get; private set; } = "";
    /// <summary>The Arabic name (the English one until someone gives it).</summary>
    public string NameAr { get; private set; } = "";

    /// <summary>The Taxonomies term this category is: its id as a number; null for a category of old (a slug id).</summary>
    public int? TermId => TermIdOf(Id);

    /// <summary>The term id in a category id: a positive whole number; null for a slug id.</summary>
    public static int? TermIdOf(string? id) =>
        int.TryParse(id, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n > 0
            && n.ToString(System.Globalization.CultureInfo.InvariantCulture) == id ? n : null;

    /// <summary>A new category of a press that is a Taxonomies term; without an Arabic name it takes the English one.</summary>
    public static Category ForTerm(int termId, string pressId, string nameEn, string? nameAr = null) =>
        termId > 0
            ? Create(termId.ToString(System.Globalization.CultureInfo.InvariantCulture), pressId, nameEn, nameAr)
            : throw new DomainException("A term id is a positive whole number.");

    /// <summary>A new category; without an Arabic name it takes the English one.</summary>
    public static Category Create(string id, string pressId, string nameEn, string? nameAr = null)
    {
        var category = new Category { Id = Slugs.Require(id, "category"), PressId = Slugs.Require(pressId, "press") };
        category.Rename(nameEn, nameAr);
        return category;
    }

    public void Rename(string nameEn, string? nameAr = null)
    {
        NameEn = Names.Require(nameEn, "category");
        NameAr = string.IsNullOrWhiteSpace(nameAr) ? NameEn : Names.Require(nameAr, "category");
    }

    /// <summary>The name in a culture: Arabic for <c>ar</c> and its variants, else English.</summary>
    public string NameIn(string? culture) =>
        culture is not null && culture.StartsWith("ar", StringComparison.OrdinalIgnoreCase) ? NameAr : NameEn;
}
