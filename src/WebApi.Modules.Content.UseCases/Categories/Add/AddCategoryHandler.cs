using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PressAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Presses;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Categories.Add;

public sealed class AddCategoryHandler(IReadRepository<Press> presses, IRepository<Category> categories, IAccessScopes access)
    : ICommandHandler<AddCategoryCommand, Result<CategoryDto>>
{
    public async ValueTask<Result<CategoryDto>> Handle(AddCategoryCommand command, CancellationToken ct)
    {
        if (!(await access.ScopesAsync(ContentPermissions.Manage, ct)).Contains(AccessScope.Tenant))
            return Result<CategoryDto>.Forbidden(TaxonomyMessages.ManageNeedsTenant);
        if (command.TermId is <= 0)
            return Result<CategoryDto>.Invalid(new ValidationError("termId", "A term id is a positive number."));
        var id = string.IsNullOrWhiteSpace(command.Id)
            ? command.TermId is { } term ? Category.IdFor(command.PressId, term) : null
            : command.Id.Trim();
        if (id is null)
            return Result<CategoryDto>.Invalid(new ValidationError("id", "Give the category's id, or the term it stands for."));
        if (await presses.GetByIdAsync(command.PressId, ct) is null)
            return Result<CategoryDto>.Conflict($"Unknown press '{command.PressId}'.");
        if (await categories.GetByIdAsync(id, ct) is not null)
            return Result<CategoryDto>.Conflict($"Category '{id}' exists already.");
        if (command.TermId is { } termId
            && (await categories.ListAsync(ct)).FirstOrDefault(c => c.PressId == command.PressId && c.TermId == termId) is { } same)
            return Result<CategoryDto>.Conflict($"Press '{command.PressId}' has term {termId} already, as category '{same.Id}'.");

        var category = await categories.AddAsync(Category.Create(id, command.PressId, command.NameEn, command.NameAr, command.TermId), ct);
        return CategoryDto.From(category);
    }
}
