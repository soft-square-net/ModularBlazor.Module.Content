using Ardalis.Specification;
using NSubstitute;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;

/// <summary>A category repository double that answers specifications from a list (a term can be a category of several presses).</summary>
public static class CategoryStore
{
    public static void Serve(this IReadRepository<Category> repository, params Category[] categories)
    {
        repository.ListAsync(Arg.Any<ISpecification<Category>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<ISpecification<Category>>().Evaluate(categories).ToList());
        repository.AnyAsync(Arg.Any<ISpecification<Category>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<ISpecification<Category>>().Evaluate(categories).Any());
    }
}
