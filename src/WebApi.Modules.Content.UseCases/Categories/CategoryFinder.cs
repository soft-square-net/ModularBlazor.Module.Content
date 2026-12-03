using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate.Specifications;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Categories;

/// <summary>
/// Finds a category by its id and, when given, its press. A category is a Taxonomies term, and a term can be a category
/// of several presses: without a press, an id that more than one press uses is refused (409), naming the presses.
/// </summary>
public sealed class CategoryFinder(IReadRepository<Category> categories)
{
    /// <summary>The category; 409 when it is unknown (in that press), or when no press is given and several presses use it.</summary>
    public async Task<Result<Category>> FindAsync(string id, string? pressId, CancellationToken ct)
    {
        var found = await categories.ListAsync(new CategoriesWithIdSpec(id, pressId), ct);
        return found.Count switch
        {
            0 when !string.IsNullOrWhiteSpace(pressId) => Result<Category>.Conflict($"Press '{pressId}' has no category '{id}'."),
            0 => Result<Category>.Conflict($"Unknown category '{id}'."),
            1 => found[0],
            _ => Result<Category>.Conflict(
                $"Category '{id}' is a category of several presses ({string.Join(", ", found.Select(c => c.PressId))}): say which press (pressId)."),
        };
    }
}
