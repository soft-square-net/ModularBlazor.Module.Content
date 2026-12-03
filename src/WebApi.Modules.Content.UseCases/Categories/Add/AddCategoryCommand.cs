namespace soft.square.net.WebApi.Modules.Content.UseCases.Categories.Add;

/// <summary>
/// Add a category to an existing press (needs content.manage for the whole tenant). Without an Arabic name it takes the
/// English one. A category of a Taxonomies term gives <see cref="TermId"/>; without an <see cref="Id"/> it then gets
/// <c>{pressId}-{termId}</c>. A press has a term as at most one category.
/// </summary>
public sealed record AddCategoryCommand(string? Id, string PressId, string NameEn, string? NameAr = null, int? TermId = null)
    : ICommand<Result<CategoryDto>>;
