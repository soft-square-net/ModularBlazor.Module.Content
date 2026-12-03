using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Categories;

/// <summary>
/// A category of one press, named in English and Arabic. Its id is a Taxonomies term id (<see cref="TermId"/>), unique
/// within the press; one term can be a category of several presses, so the same id can be listed once per press. A
/// category made before categories were terms has a slug id and no <see cref="TermId"/>. <see cref="Name"/> is the
/// English name (kept for older clients).
/// </summary>
public sealed record CategoryDto(string Id, string PressId, string Name, string NameEn, string NameAr, int? TermId = null)
{
    public static CategoryDto From(Category c) => new(c.Id, c.PressId, c.NameEn, c.NameEn, c.NameAr, c.TermId);
}
