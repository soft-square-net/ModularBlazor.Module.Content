using soft.square.net.WebApi.Modules.Content.Core.PressAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Units;
using soft.square.net.WebApi.Modules.Content.UseCases.Workflow;
using soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Workflow;

/// <summary>How long a task gets: the section's time on a press, else the press's, else the system's.</summary>
public class ProcessingTimeHandling
{
    private static readonly Guid Section = Guid.Parse("cccccccc-0000-0000-0000-000000000001");

    private readonly PostFixture _fixture = new("chief");
    private readonly FakeUnits _units = new();
    private readonly Press _press = Press.Create("daily", "Daily");
    private readonly IRepository<Press> _presses = Substitute.For<IRepository<Press>>();
    private readonly IReadRepository<Press> _reader = Substitute.For<IReadRepository<Press>>();
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public ProcessingTimeHandling()
    {
        _presses.GetByIdAsync("daily", Arg.Any<CancellationToken>()).Returns(_press);
        _reader.GetByIdAsync("daily", Arg.Any<CancellationToken>()).Returns(_press);
        _units.Add(new UnitInfo(Section, $"/{Section:N}", "section", "Politics desk", "قسم السياسة", []));
    }

    private async Task<ResolvedProcessingTime> Resolve(Guid? unit) =>
        (await new ResolveProcessingTimeHandler(_reader, _fixture.Store, _fixture.Options)
            .Handle(new ResolveProcessingTimeQuery("daily", unit), Ct)).Value;

    private async Task<Result> SetPress(int? minutes) =>
        await new SetPressProcessingTimeHandler(_presses, _fixture.PostAccess).Handle(new SetPressProcessingTimeCommand("daily", minutes), Ct);

    private async Task<Result> SetSection(int? minutes, Guid? unit = null) =>
        await new SetSectionProcessingTimeHandler(_reader, _fixture.Store, _fixture.PostAccess, _units)
            .Handle(new SetSectionProcessingTimeCommand("daily", unit ?? Section, minutes), Ct);

    [Fact]
    public async Task TheSectionsTimeComesBeforeThePressesBeforeTheSystems()
    {
        _fixture.Allow(ContentPermissions.Manage);
        _fixture.Allow(UnitManagers.Permission);

        (await Resolve(Section)).ShouldSatisfyAllConditions(r => r.Minutes.ShouldBe(24 * 60), r => r.Source.ShouldBe("system"));
        (await SetPress(240)).IsSuccess.ShouldBeTrue();
        (await Resolve(Section)).ShouldSatisfyAllConditions(r => r.Minutes.ShouldBe(240), r => r.Source.ShouldBe("press"));
        (await SetSection(90)).IsSuccess.ShouldBeTrue();
        (await Resolve(Section)).ShouldSatisfyAllConditions(r => r.Minutes.ShouldBe(90), r => r.Source.ShouldBe("section"));
        (await Resolve(null)).Source.ShouldBe("press");
        (await SetSection(null)).IsSuccess.ShouldBeTrue();
        (await Resolve(Section)).Source.ShouldBe("press");
    }

    [Fact]
    public async Task EachTimeNeedsItsOwnRight()
    {
        // content.manage is not the section manager's right, nor the other way round.
        _fixture.Allow(ContentPermissions.Manage);
        (await SetSection(90)).Status.ShouldBe(ResultStatus.Forbidden);
        _fixture.Access.HasPermissionAsync(ContentPermissions.Manage, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(false);
        _fixture.Allow(UnitManagers.Permission);
        (await SetPress(240)).Status.ShouldBe(ResultStatus.Forbidden);

        _press.ProcessingMinutes.ShouldBeNull();
        _fixture.Store.SectionTimes.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(525601)]
    public async Task ATimeOutOfRangeIsRefused(int minutes)
    {
        _fixture.Allow(ContentPermissions.Manage);
        _fixture.Allow(UnitManagers.Permission);

        (await SetPress(minutes)).Status.ShouldBe(ResultStatus.Invalid);
        (await SetSection(minutes)).Status.ShouldBe(ResultStatus.Invalid);
    }

    [Fact]
    public async Task AnUnknownUnitIsNotFound()
    {
        _fixture.Allow(UnitManagers.Permission);

        (await SetSection(90, Guid.NewGuid())).Status.ShouldBe(ResultStatus.NotFound);
    }
}
