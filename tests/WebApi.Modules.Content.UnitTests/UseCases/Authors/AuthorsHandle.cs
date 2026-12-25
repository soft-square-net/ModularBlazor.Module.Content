using soft.square.net.Content.Contracts;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Content.Core.AuthorAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Authors;
using soft.square.net.WebApi.Modules.Content.UseCases.Events;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Authors;

public class AuthorsHandle
{
    private readonly IRepository<AuthorProfile> _authors = Substitute.For<IRepository<AuthorProfile>>();
    private readonly IReadRepository<AuthorProfile> _read = Substitute.For<IReadRepository<AuthorProfile>>();
    private readonly IAccessScopes _access = Substitute.For<IAccessScopes>();
    private readonly IIntegrationEvents _events = Substitute.For<IIntegrationEvents>();
    private readonly List<AuthorProfile> _stored = [];

    public AuthorsHandle()
    {
        _authors.ListAsync(Arg.Any<CancellationToken>()).Returns(_stored);
        _read.ListAsync(Arg.Any<CancellationToken>()).Returns(_stored);
        _access.ScopesAsync(ContentPermissions.Manage, Arg.Any<CancellationToken>()).Returns([AccessScope.Tenant]);
    }

    private static AuthorDto Dto(string name = "Mona Ali", string? slug = null, bool published = true, params AuthorLink[] links) =>
        new(0, slug, null, null, published, [new AuthorText("en", name, "Writes about cities.")], links);

    private ValueTask<Result<AuthorDto>> SaveAsync(AuthorDto dto) =>
        new SaveAuthorHandler(_authors, _access, new ContentEventPublisher(_events)).Handle(new SaveAuthorCommand(dto), TestContext.Current.CancellationToken);

    private ValueTask<Result<List<PublicAuthor>>> PublicAsync(string language, string? slug = null) =>
        new ListPublicAuthorsHandler(_read).Handle(new ListPublicAuthorsQuery(language, slug), TestContext.Current.CancellationToken);

    private void Store(AuthorDto dto, string slug)
    {
        var author = AuthorProfile.Create();
        author.Change(slug, null, null, dto.Published, dto.Texts, dto.Links);
        typeof(AuthorProfile).GetProperty(nameof(AuthorProfile.Id))!.SetValue(author, _stored.Count + 1);
        _stored.Add(author);
    }

    [Fact]
    public async Task NeedsManageForTheWholeTenant()
    {
        _access.ScopesAsync(ContentPermissions.Manage, Arg.Any<CancellationToken>()).Returns([AccessScope.Press("daily")]);

        (await SaveAsync(Dto())).Status.ShouldBe(ResultStatus.Forbidden);
    }

    [Theory]
    [InlineData("Mona Ali", "mona-ali")]
    [InlineData("منى علي", "منى-علي")]
    public async Task MakesTheAddressFromTheName(string name, string slug) =>
        (await SaveAsync(Dto(name))).Value.Slug.ShouldBe(slug);

    [Fact]
    public async Task RefusesATakenAddressAndAScriptLink()
    {
        Store(Dto(), "mona-ali");

        (await SaveAsync(Dto())).Status.ShouldBe(ResultStatus.Conflict);
        (await SaveAsync(Dto("Sami", links: new AuthorLink("Site", "javascript:alert(1)")))).Status.ShouldBe(ResultStatus.Invalid);
    }

    [Fact]
    public async Task ShowsReadersOnlyPublishedAuthorsInTheirLanguage()
    {
        Store(Dto(), "mona-ali");
        Store(Dto("Hidden", published: false), "hidden");

        (await PublicAsync("en-gb")).Value.Single().Name.ShouldBe("Mona Ali");
        (await PublicAsync("ar", "mona-ali")).Value.Single().Language.ShouldBe("en"); // no Arabic text: the one there is
        (await PublicAsync("en", "hidden")).Status.ShouldBe(ResultStatus.NotFound);
    }

    [Fact]
    public async Task AnnouncesAPublicRecordItsNewAddressAndItsWithdrawalAndNothingPrivate()
    {
        await SaveAsync(Dto("Draft", published: false));
        _events.ReceivedCalls().ShouldBeEmpty();

        await SaveAsync(Dto());
        Announced().ShouldBe(new AuthorChanged("mona-ali", null, true));

        Store(Dto(), "mona-ali");
        await SaveAsync(Dto(slug: "mona") with { Id = 1 });
        Announced().ShouldBe(new AuthorChanged("mona", "mona-ali", true));

        await SaveAsync(Dto(slug: "mona", published: false) with { Id = 1 });
        Announced().ShouldBe(new AuthorChanged("mona", null, false));

        await SaveAsync(Dto(slug: "mona", published: false) with { Id = 1 });
        _events.ReceivedCalls().ShouldBeEmpty();
    }

    /// <summary>The one event since the last call.</summary>
    private object? Announced()
    {
        var call = _events.ReceivedCalls().ShouldHaveSingleItem().GetArguments();
        call[0].ShouldBe(ContentEventTypes.AuthorChanged);
        _events.ClearReceivedCalls();
        return call[1];
    }
}
