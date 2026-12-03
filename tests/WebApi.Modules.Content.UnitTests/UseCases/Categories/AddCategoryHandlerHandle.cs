using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PressAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Categories;
using soft.square.net.WebApi.Modules.Content.UseCases.Categories.Add;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Categories;

/// <summary>Adding a category of a Taxonomies term: its id is made from the press and the term, once per press.</summary>
public class AddCategoryHandlerHandle
{
    private readonly IReadRepository<Press> _presses = Substitute.For<IReadRepository<Press>>();
    private readonly IRepository<Category> _categories = Substitute.For<IRepository<Category>>();
    private readonly IAccessScopes _access = Substitute.For<IAccessScopes>();
    private readonly List<Category> _stored = [];
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public AddCategoryHandlerHandle()
    {
        _access.ScopesAsync(ContentPermissions.Manage, Arg.Any<CancellationToken>()).Returns([AccessScope.Tenant]);
        foreach (var press in new[] { "daily", "weekly" })
            _presses.GetByIdAsync(press, Arg.Any<CancellationToken>()).Returns(Press.Create(press, press));
        _categories.ListAsync(Arg.Any<CancellationToken>()).Returns(_ => _stored.ToList());
        _categories.GetByIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => _stored.FirstOrDefault(c => c.Id == call.Arg<string>()));
        _categories.AddAsync(Arg.Any<Category>(), Arg.Any<CancellationToken>())
            .Returns(call => { _stored.Add(call.Arg<Category>()); return call.Arg<Category>(); });
    }

    private Task<Result<CategoryDto>> AddAsync(string? id, string press, int? term) =>
        new AddCategoryHandler(_presses, _categories, _access).Handle(new AddCategoryCommand(id, press, "Sports", null, term), Ct).AsTask();

    [Fact]
    public async Task ATermBecomesACategoryOfEachPressOnce()
    {
        var daily = await AddAsync(null, "daily", 42);
        var weekly = await AddAsync(null, "weekly", 42);
        var again = await AddAsync("daily-sports", "daily", 42);

        daily.Value.Id.ShouldBe("daily-42");
        daily.Value.TermId.ShouldBe(42);
        weekly.Value.Id.ShouldBe("weekly-42");
        again.Status.ShouldBe(ResultStatus.Conflict);
        again.Errors.Single().ShouldContain("daily-42");
    }

    [Fact]
    public async Task ACategoryNeedsAnIdOrATerm()
    {
        (await AddAsync(null, "daily", null)).Status.ShouldBe(ResultStatus.Invalid);
        (await AddAsync(null, "daily", 0)).Status.ShouldBe(ResultStatus.Invalid);
        (await AddAsync("politics", "daily", null)).Value.TermId.ShouldBeNull();
    }
}
