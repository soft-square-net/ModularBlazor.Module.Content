using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.Common;

namespace soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;

/// <summary>
/// A category of one press, named in English and Arabic. Category ids are unique within the tenant (e.g.
/// <c>ahram-sports</c>), so a grant scope <c>category:{id}</c> names exactly one category even when a shift section spans
/// presses. A category can point to a Taxonomies term (<see cref="TermId"/>): the shared vocabulary that Organization's
/// Sections list. One term can be a category of several presses (each its own category, with its own id); within a press a
/// term is at most one category.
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
    /// <summary>The Taxonomies term this category stands for; null for a category that is no term.</summary>
    public int? TermId { get; private set; }

    /// <summary>A new category; without an Arabic name it takes the English one.</summary>
    public static Category Create(string id, string pressId, string nameEn, string? nameAr = null, int? termId = null)
    {
        if (termId is <= 0) throw new DomainException(Texts.T("A term id is a positive number."));
        var category = new Category { Id = Slugs.Require(id, "category"), PressId = Slugs.Require(pressId, "press"), TermId = termId };
        category.Rename(nameEn, nameAr);
        return category;
    }

    /// <summary>
    /// The grant scopes that cover writing in it: its press, <c>category:{id}</c> and, for a category of a term,
    /// <c>category:{termId}</c> (Shifts grants a Section's categories, which are terms).
    /// </summary>
    public IReadOnlyList<string> Scopes => TermId is { } term
        ? [$"press:{PressId}", $"category:{Id}", $"category:{term.ToString(System.Globalization.CultureInfo.InvariantCulture)}"]
        : [$"press:{PressId}", $"category:{Id}"];

    /// <summary>The id a category of a term gets when none is given: <c>{pressId}-{termId}</c>, unique in the tenant.</summary>
    public static string IdFor(string pressId, int termId) => $"{pressId}-{termId}";

    public void Rename(string nameEn, string? nameAr = null)
    {
        NameEn = Names.Require(nameEn, "category");
        NameAr = string.IsNullOrWhiteSpace(nameAr) ? NameEn : Names.Require(nameAr, "category");
    }

    /// <summary>The name in a culture: Arabic for <c>ar</c> and its variants, else English.</summary>
    public string NameIn(string? culture) =>
        culture is not null && culture.StartsWith("ar", StringComparison.OrdinalIgnoreCase) ? NameAr : NameEn;
}
