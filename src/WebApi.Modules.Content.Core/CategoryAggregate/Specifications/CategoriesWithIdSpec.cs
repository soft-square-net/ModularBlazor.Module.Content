namespace soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate.Specifications;

/// <summary>The categories with this id: one per press that uses the term, or the one of <paramref name="pressId"/>.</summary>
public sealed class CategoriesWithIdSpec : Specification<Category>
{
    public CategoriesWithIdSpec(string id, string? pressId = null)
    {
        Query.Where(c => c.Id == id);
        if (!string.IsNullOrWhiteSpace(pressId)) Query.Where(c => c.PressId == pressId);
        Query.OrderBy(c => c.PressId);
    }
}
