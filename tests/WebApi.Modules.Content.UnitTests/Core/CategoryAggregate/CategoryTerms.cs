using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Core.CategoryAggregate;

/// <summary>A category points to a Taxonomies term and keeps its own id; a post keeps the terms of its categories.</summary>
public class CategoryTerms
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ACategoryOfATermKeepsItsOwnIdAndAddsTheTermToItsScopes()
    {
        var category = Category.Create(Category.IdFor("daily", 42), "daily", "Sports", "رياضة", termId: 42);

        category.Id.ShouldBe("daily-42");
        category.TermId.ShouldBe(42);
        category.Scopes.ShouldBe(["press:daily", "category:daily-42", "category:42"]);
        Category.Create("politics", "daily", "Politics").Scopes.ShouldBe(["press:daily", "category:politics"]);
        Should.Throw<DomainException>(() => Category.Create("daily-0", "daily", "x", termId: 0));
    }

    [Fact]
    public void APostKeepsTheTermsOfItsCategoriesInItsScopes()
    {
        var sports = Category.Create("daily-42", "daily", "Sports", termId: 42);
        var economy = Category.Create("daily-7", "daily", "Economy", termId: 7);
        var old = Category.Create("politics", "daily", "Politics");

        var post = Post.Create("owner", sports, "A title", "A body", Now, otherCategories: [old, economy]);

        post.PrimaryTermId.ShouldBe(42);
        post.TermIds.ShouldBe([42, 7]);
        post.CategoryKeys.ShouldBe(["daily-42", "daily-7", "politics", "42", "7"]);
        post.Scopes.ShouldContain("category:42");
        post.Scopes.ShouldContain("category:politics");
        Post.TermIdsIn(["42", "politics", "daily-7", "-3"]).ShouldBe([42]);
    }
}
