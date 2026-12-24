using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Create;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

public class CreatePostHandlerHandle
{
    private readonly PostFixture _fixture = new(PostBuilder.Owner);
    private readonly IReadRepository<Category> _categories = Substitute.For<IReadRepository<Category>>();
    private readonly CreatePostHandler _handler;

    public CreatePostHandlerHandle()
    {
        _handler = new CreatePostHandler(_categories, _fixture.Posts, _fixture.Store, _fixture.Split, _fixture.PostAccess, _fixture.Details, _fixture.Kinds, _fixture.Publisher, _fixture.Guard);
        _categories.GetByIdAsync("politics", Arg.Any<CancellationToken>()).Returns(PostBuilder.Category());
    }

    private static CreatePostCommand Command(string category = "politics") => new(category, "A title", "A body", PostKinds.Article, null);

    [Fact]
    public async Task ConflictsOnAnUnknownCategory()
    {
        var result = await _handler.Handle(Command("nowhere"), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Conflict);
    }

    [Fact]
    public async Task ForbidsAnAuthorWithoutTheRightInTheCategory()
    {
        var result = await _handler.Handle(Command(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Forbidden);
        await _fixture.Posts.DidNotReceiveWithAnyArgs().AddAsync(default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task CreatesADraftOwnedByTheCaller()
    {
        _fixture.Allow(ContentPermissions.Author);
        _fixture.Posts.AddAsync(Arg.Any<Post>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            _fixture.Stored(call.Arg<Post>());
            return call.Arg<Post>();
        });

        var result = await _handler.Handle(Command(), TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Value.OwnerId.ShouldBe(PostBuilder.Owner);
        result.Value.State.ShouldBe(PostState.Draft);
        result.Value.CreatedAt.ShouldBe(TestClock.Start);
        await _fixture.Access.Received().HasPermissionAsync(ContentPermissions.Author,
            Arg.Is<IReadOnlyCollection<string>>(s => s.Contains("category:politics")), Arg.Any<CancellationToken>());
    }

    private async Task<PostDocument> CreatedDocumentAsync()
    {
        _fixture.Allow(ContentPermissions.Author);
        Post? added = null;
        _fixture.Posts.AddAsync(Arg.Any<Post>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            _fixture.Stored(added = call.Arg<Post>());
            return call.Arg<Post>();
        });
        (await _handler.Handle(Command(), TestContext.Current.CancellationToken)).IsSuccess.ShouldBeTrue();
        return added!.Working;
    }

    private void Named(string? name)
    {
        var names = Substitute.For<IUserNames>();
        names.ResolveAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(name is null ? [] : [new UserDisplayName(PostBuilder.Owner, name)]);
        _fixture.Services.GetService(typeof(IUserNames)).Returns(names);
    }

    [Fact]
    public async Task FillsInTheBylineAndThePublishDateOfAKindThatHasThem()
    {
        _fixture.KindCatalog.Defaults[PostKinds.Article] = new(Author: true, AuthorMultiple: true, DatePublished: true);
        Named("Salma Adel");

        var document = await CreatedDocumentAsync();

        document.Content.GetProperty("author").EnumerateArray().Select(a => a.GetString()).ShouldBe(["Salma Adel"]);
        DateTimeOffset.Parse(document.RootText("datePublished")!).ShouldBe(TestClock.Start, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task WritesThePublishDateInTheServersTimeZone()
    {
        _fixture.Clock.Zone = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(2), "test", "test");
        _fixture.KindCatalog.Defaults[PostKinds.Article] = new(Author: false, AuthorMultiple: false, DatePublished: true);

        (await CreatedDocumentAsync()).RootText("datePublished").ShouldBe("2026-11-20T11:00:00+02:00");
    }

    [Fact]
    public async Task LeavesTheBylineToFillInWhenTheOwnerHasNoName()
    {
        _fixture.KindCatalog.Defaults[PostKinds.Article] = new(Author: true, AuthorMultiple: false, DatePublished: false);
        Named(null);

        var document = await CreatedDocumentAsync();

        document.Content.TryGetProperty("author", out _).ShouldBeFalse();
        document.Content.TryGetProperty("datePublished", out _).ShouldBeFalse();
    }
}
