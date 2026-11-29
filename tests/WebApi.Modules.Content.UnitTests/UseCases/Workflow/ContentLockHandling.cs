using System.Text.Json;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Newsroom;
using soft.square.net.WebApi.Modules.Content.UseCases.Shifts;
using soft.square.net.WebApi.Modules.Content.UseCases.Workflow;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Workflow;

/// <summary>The lock of a content a run works on: who takes it, what it holds back, and everything that ends it.</summary>
public class ContentLockHandling
{
    private const string Writer = "writer-2";
    private static readonly Guid Unit = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly string UnitPath = $"/{Unit:N}";

    private readonly RunFixture _run = new();
    private readonly ContentItem _content = RunFixture.Content();
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A content of a bound post, assigned to <see cref="Writer"/>, who is signed in and sees it.</summary>
    private Post AssignedToWriter()
    {
        var post = _run.Bound(_content);
        _content.Assign("chief", null, Writer, _run.Now);
        _run.Posts.SignIn(Writer);
        _run.Posts.Allow(ContentPermissions.Author);
        return post;
    }

    private async Task<Result<ContentLockState>> Take(Guid? id = null)
    {
        var f = _run.Posts;
        return await new TakeContentLockHandler(f.Store, f.ContentAccess, f.Pipelines, f.Locks, f.Workflow, f.Options)
            .Handle(new TakeContentLockCommand(id ?? _content.Id), Ct);
    }

    private async Task<Result<ContentLockState>> Refresh()
    {
        var f = _run.Posts;
        return await new RefreshContentLockHandler(f.Store, f.ContentAccess, f.Pipelines, f.Locks, f.Workflow, f.Options)
            .Handle(new RefreshContentLockCommand(_content.Id), Ct);
    }

    private async Task<Result<ContentLockState>> Release()
    {
        var f = _run.Posts;
        return await new ReleaseContentLockHandler(f.Store, f.ContentAccess, f.Locks, f.Workflow)
            .Handle(new ReleaseContentLockCommand(_content.Id), Ct);
    }

    private async Task<Result<ContentLockState>> Force(string? reason)
    {
        var f = _run.Posts;
        return await new ForceContentLockHandler(f.Store, f.ContentAccess, f.Locks, f.Workflow)
            .Handle(new ForceContentLockCommand(_content.Id, reason), Ct);
    }

    [Fact]
    public async Task TheAssigneeTakesTheLockForTheRunOfThePost()
    {
        AssignedToWriter();

        var result = await Take();

        result.Value.Applies.ShouldBeTrue();
        result.Value.Lock!.HolderId.ShouldBe(Writer);
        result.Value.Lock.RunId.ShouldBe(RunFixture.Run);
        result.Value.Lock.ExpiresAt.ShouldBe(_run.Now.AddMinutes(30));
        result.Value.Lock.Mine.ShouldBeTrue();
        result.Value.Lock.CanForce.ShouldBeFalse();
    }

    [Fact]
    public async Task ThereAreNoLocksWhileTheSwitchIsOffOrWithoutARun()
    {
        _run.Draft(_content);
        _content.Assign("chief", null, Writer, _run.Now);
        _run.Posts.SignIn(Writer);
        _run.Posts.Allow(ContentPermissions.Author);

        (await Take()).Value.Applies.ShouldBeFalse();
        _run.Posts.Store.CommandsOn();
        (await Take()).Value.Applies.ShouldBeFalse();

        _content.ActiveLock(_run.Now).ShouldBeNull();
    }

    [Fact]
    public async Task SomeoneWhoSeesItButMayNotEditItGetsNoLockAndAStrangerSeesNothing()
    {
        AssignedToWriter();
        _run.Posts.SignIn("stranger");
        _run.Posts.Access.HasPermissionAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns(false);

        (await Take()).Status.ShouldBe(ResultStatus.NotFound);
        (await Take(Guid.NewGuid())).Status.ShouldBe(ResultStatus.NotFound);

        _content.ActiveLock(_run.Now).ShouldBeNull();
    }

    [Fact]
    public async Task WhileLockedOthersChangeNothingWorkflowsIncluded()
    {
        var post = AssignedToWriter();
        await Take();
        var expected = ContentItem.LockedMessage(_content.ActiveLock(_run.Now)!);
        expected.ShouldBe($"This content is locked by {Writer} until 2026-11-20T09:30:00Z.");

        Should.Throw<DomainException>(() => _content.Assign("chief", null, "writer-3", _run.Now)).Message.ShouldBe(expected);
        Should.Throw<DomainException>(() => _content.ChangeUnit("chief", Unit, UnitPath, _run.Now));
        Should.Throw<DomainException>(() => _content.Edit("chief", ContentBuilder.Paragraph("", "Mine now"), ContentBuilder.Stage(_content), _run.Now));
        Should.Throw<DomainException>(() =>
            _content.Act("chief", ContentBuilder.Pipeline.SubmitFrom(_content.Stage)!, null, _run.Now));
        // The engine's own task assignment too.
        _run.Posts.SignIn(RunFixture.Engine);
        var command = _run.Command(post, WorkflowCommandTypes.Assign) with
        {
            ContentId = _content.Id, ExpectedVersion = _content.Version, AssigneeId = "writer-3"
        };
        await Should.ThrowAsync<DomainException>(() => _run.SendAsync(post, command));

        _content.AssigneeId.ShouldBe(Writer);
    }

    [Fact]
    public async Task OfTwoWhoMayEditTheSecondIsRefusedUntilTheLockExpires()
    {
        AssignedToWriter();
        // Handed in, the content is the Desk's to edit: two of them may.
        _content.Act(Writer, ContentBuilder.Pipeline.SubmitFrom(_content.Stage)!, null, _run.Now);
        _run.Posts.Allow(ContentPermissions.Publish);
        _run.Posts.SignIn("desk-a");
        (await Take()).Value.Lock!.HolderId.ShouldBe("desk-a");
        _run.Posts.SignIn("desk-b");

        await Should.ThrowAsync<DomainException>(() => Take());
        _run.Posts.Clock.Advance(TimeSpan.FromMinutes(31));
        _content.ActiveLock(_run.Now).ShouldBeNull();
        (await Take()).Value.Lock!.HolderId.ShouldBe("desk-b");

        _content.History.Select(h => h.Action).TakeLast(2).ShouldBe(["unlocked", "locked"]);
    }

    [Fact]
    public async Task SomeoneWhoMayNotEditInTheStageGetsNoLock()
    {
        AssignedToWriter();
        _run.Posts.SignIn("writer-3"); // sees it, is not its assignee

        (await Take()).Status.ShouldBe(ResultStatus.Forbidden);

        _content.ActiveLock(_run.Now).ShouldBeNull();
    }

    [Fact]
    public async Task ActivityKeepsTheLockAndWithoutItTheLockEnds()
    {
        AssignedToWriter();
        await Take();
        var version = _content.Version;

        _run.Posts.Clock.Advance(TimeSpan.FromMinutes(20));
        (await Refresh()).Value.Lock!.ExpiresAt.ShouldBe(_run.Now.AddMinutes(30));
        _content.Version.ShouldBe(version); // a lock is not a change of the content
        _run.Posts.Clock.Advance(TimeSpan.FromMinutes(31));

        await Should.ThrowAsync<DomainException>(Refresh);
        var expiry = new Content.UseCases.Clock.LockExpiry(_run.Posts.Store, _run.Posts.PostAccess);
        (await expiry.ExpiredAsync(Ct)).ShouldBe([_content.Id]);
        (await expiry.ReleaseAsync(_content.Id, Ct)).ShouldBeTrue();
        _content.LockedBy.ShouldBeNull();
        _content.History[^1].Detail.ShouldBe($"expired (held by {Writer})");
    }

    [Fact]
    public async Task OnlyTheHolderGivesItUp()
    {
        AssignedToWriter();
        await Take();
        _run.Posts.SignIn("writer-3");
        _run.Posts.Allow(ContentPermissions.Manage);

        (await Release()).Status.ShouldBe(ResultStatus.Forbidden);
        _run.Posts.SignIn(Writer);
        (await Release()).Value.Lock.ShouldBeNull();

        _content.LockedBy.ShouldBeNull();
    }

    [Fact]
    public async Task HandingTheContentInEndsTheLock()
    {
        AssignedToWriter();
        await Take();
        var pipeline = ContentBuilder.Pipeline;

        _content.ReleaseIfHandedIn(Writer, pipeline, _run.Now);
        _content.LockedBy.ShouldBe(Writer); // still in the work stage
        _content.Act(Writer, pipeline.SubmitFrom(_content.Stage)!, null, _run.Now);
        _content.ReleaseIfHandedIn(Writer, pipeline, _run.Now);

        _content.LockedBy.ShouldBeNull();
    }

    [Fact]
    public async Task TheUnitsManagerOrATenantAdminForcesItWithAReason()
    {
        AssignedToWriter();
        _content.ChangeUnit("chief", Unit, UnitPath, _run.Now);
        await Take();
        _run.Posts.SignIn("chief");
        _run.Posts.Allow(ContentPermissions.Manage);

        (await Force("Needed now.")).Status.ShouldBe(ResultStatus.Forbidden);
        _run.Posts.Allow(UnitManagers.Permission);
        (await Force("  ")).Status.ShouldBe(ResultStatus.Invalid);
        (await Force(new string('x', 501))).Status.ShouldBe(ResultStatus.Invalid);
        (await Force("Needed now.")).IsSuccess.ShouldBeTrue();

        _content.LockedBy.ShouldBeNull();
        _content.History[^1].Actor.ShouldBe("chief");
        _content.History[^1].Detail.ShouldBe($"forced: Needed now. (held by {Writer})");
        (await Force("Again.")).Status.ShouldBe(ResultStatus.Conflict);
    }

    [Fact]
    public async Task ATenantAdminForcesALockOfAContentWithoutAUnit()
    {
        AssignedToWriter();
        await Take();
        _run.Posts.SignIn("admin");
        TenantAdmin();

        (await Force("Left for the day.")).IsSuccess.ShouldBeTrue();
    }

    [Theory]
    [InlineData(ShiftLockReleaseHandler.CheckedOut, true, true)]
    [InlineData(ShiftLockReleaseHandler.CheckedOut, false, false)]
    [InlineData(ShiftLockReleaseHandler.Ended, true, true)]
    [InlineData(ShiftLockReleaseHandler.Ended, false, false)]
    public async Task CheckingOutOrTheShiftsEndReleasesTheLocksOfThatUnit(string type, bool sameUnit, bool released)
    {
        AssignedToWriter();
        _content.ChangeUnit("chief", Unit, UnitPath, _run.Now);
        await Take();
        var shiftUnit = sameUnit ? Unit : Guid.NewGuid();
        object data = type == ShiftLockReleaseHandler.CheckedOut
            ? new ShiftCheckOut(shiftUnit, Writer)
            : new ShiftEnd(new EndedShift(shiftUnit, [new EndedShiftMember(Writer)]));

        await new ShiftLockReleaseHandler(_run.Posts.Store, _run.Posts.Clock).HandleAsync(Envelope(type, data), Ct);

        (_content.LockedBy is null).ShouldBe(released);
    }

    [Theory]
    [InlineData("Killed", true)]
    [InlineData("Published", true)]
    [InlineData("InProgress", false)]
    public async Task TheEndOfTheRunsProjectReleasesItsLocks(string state, bool ends)
    {
        var post = AssignedToWriter();
        await Take();
        var handler = new NewsRoomProjectEventsHandler(_run.Posts.Store, _run.Posts.Clock,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<NewsRoomProjectEventsHandler>.Instance);

        await handler.HandleAsync(Envelope(NewsRoomProjectEventsHandler.StateChanged,
            new NewsRoomProjectEvent(RunFixture.Project, post.Id, state)), Ct);

        (_content.LockedBy is null).ShouldBe(ends);
        (post.RunKilledAt is not null).ShouldBe(state == "Killed");
        post.RunId.ShouldBe(RunFixture.Run);
        // A killed run takes no new lock.
        if (state == "Killed") (await Take()).Value.Applies.ShouldBeFalse();
    }

    [Fact]
    public async Task OnlyATenantAdminTurnsTheSwitchAndOffEndsEveryLock()
    {
        AssignedToWriter();
        await Take();
        var handler = new SetWorkflowSettingsHandler(_run.Posts.Store, _run.Posts.PostAccess);

        _run.Posts.Allow(ContentPermissions.Manage);
        (await handler.Handle(new SetWorkflowSettingsCommand(false), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
        _content.LockedBy.ShouldBe(Writer);

        _run.Posts.SignIn("admin");
        TenantAdmin();
        (await handler.Handle(new SetWorkflowSettingsCommand(false), Ct)).Value.CommandsOnly.ShouldBeFalse();

        _content.LockedBy.ShouldBeNull();
    }

    private void TenantAdmin() =>
        _run.Posts.Access.ScopesAsync(PlatformPermissions.GrantsManage, Arg.Any<CancellationToken>()).Returns([AccessScope.Tenant]);

    private static IntegrationEnvelope Envelope(string type, object data) =>
        new(Guid.NewGuid(), type, "acme", "subject", TestClock.Start, "c", "test",
            JsonSerializer.SerializeToElement(data, IntegrationEnvelope.JsonOptions));
}
