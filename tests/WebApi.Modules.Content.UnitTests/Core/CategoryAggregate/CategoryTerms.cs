using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Core.CategoryAggregate;

/// <summary>A category is a Taxonomies term: its id is the term's id; categories of old keep their slug ids.</summary>
public class CategoryTerms
{
    [Theory]
    [InlineData("42", 42)]
    [InlineData("1", 1)]
    [InlineData("042", null)]
    [InlineData("0", null)]
    [InlineData("politics", null)]
    [InlineData("ahram-sports", null)]
    public void The_term_id_is_the_id_when_it_is_a_positive_whole_number(string id, int? term)
    {
        Category.TermIdOf(id).ShouldBe(term);
    }

    [Fact]
    public void A_category_for_a_term_takes_the_term_id()
    {
        var category = Category.ForTerm(42, "daily", "Sports", "رياضة");
        category.Id.ShouldBe("42");
        category.TermId.ShouldBe(42);
        category.PressId.ShouldBe("daily");
        category.NameAr.ShouldBe("رياضة");
        Category.Create("politics", "daily", "Politics").TermId.ShouldBeNull();
        Should.Throw<DomainException>(() => Category.ForTerm(0, "daily", "x"));
    }
}
