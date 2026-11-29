using soft.square.net.WebApi.Contracts.WorkItems;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Workflow;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Workflow;

/// <summary>
/// The workflow command surface: who may send, to which post, once; whose right a person's decision needs; and what the
/// engine may do on its own.
/// </summary>
public class WorkflowCommandHandling
{
    private readonly RunFixture _run = new();

    private async Task<ResultStatus> Status(Post post, WorkflowCommand command) => (await _run.SendAsync(post, command)).Status;

    [Fact]
    public async Task NothingRunsWhileTheTenantsSwitchIsOff()
    {
        var post = _run.Draft();

        var result = await _run.SendAsync(post, _run.Command(post, WorkflowCommandTypes.BindRun) with { ProjectId = RunFixture.Project });

        result.Status.ShouldBe(ResultStatus.Conflict);
        post.RunId.ShouldBeNull();
        _run.Posts.Store.Commands.ShouldBeEmpty();
    }

    [Fact]
    public async Task OnlyTheEngineSendsCommandsWhateverItsRights()
    {
        var post = _run.Bound();
        _run.Posts.SignIn("desk-with-everything");
        foreach (var permission in ContentPermissions.All) _run.Posts.Allow(permission.Name);
        _run.Grant(PostBuilder.Owner, ContentPermissions.Author);

        (await Status(post, _run.Command(post, WorkflowCommandTypes.SetState, PostBuilder.Owner) with { State = "submitted" }))
            .ShouldBe(ResultStatus.Forbidden);

        post.State.ShouldBe(PostState.Draft);
    }

    [Fact]
    public async Task TheEngineNeedsTheUnitAssignRightOnThePost()
    {
        var post = _run.Bound();
        _run.Posts.Access.HasPermissionAsync(ContentPermissions.UnitAssign, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(false);

        (await Status(post, _run.Command(post, WorkflowCommandTypes.MarkProcessed))).ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public async Task BindingTakesTheDraftOfTheNamedProjectOnce()
    {
        var post = _run.Draft();
        _run.Posts.Store.CommandsOn();
        var bind = _run.Command(post, WorkflowCommandTypes.BindRun) with { ProjectId = RunFixture.Project };

        // Another project's run may not take this post.
        await Should.ThrowAsync<DomainException>(() => _run.SendAsync(post, bind with { CommandId = "other", ProjectId = Guid.NewGuid() }));
        post.RunId.ShouldBeNull();
        (await _run.DoAsync(post, bind)).Replayed.ShouldBeFalse();

        post.RunId.ShouldBe(RunFixture.Run);
        // Again under another command id, with the old version: nothing to do.
        (await _run.DoAsync(post, bind with { CommandId = "again" })).Replayed.ShouldBeTrue();
        // Another run is refused: a run is bound once.
        (await Status(post, bind with { CommandId = "second-run", RunId = "run-2", ExpectedVersion = post.Version }))
            .ShouldBe(ResultStatus.Forbidden);
        post.RunId.ShouldBe(RunFixture.Run);
    }

    [Theory]
    [InlineData("run-2")]
    [InlineData("RUN-1")] // ids are compared exactly
    public async Task ACommandOfAnotherRunIsRefused(string runId)
    {
        var post = _run.Bound();

        (await Status(post, _run.Command(post, WorkflowCommandTypes.MarkProcessed) with { RunId = runId })).ShouldBe(ResultStatus.Forbidden);

        post.State.ShouldBe(PostState.Draft);
    }

    [Fact]
    public async Task ACommandNamingAnotherPressIsRefused()
    {
        var post = _run.Bound();

        (await Status(post, _run.Command(post, WorkflowCommandTypes.MarkProcessed) with { PressId = "weekly" })).ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public async Task APostWithoutARunTakesNoCommandButBinding()
    {
        var post = _run.Draft();
        _run.Posts.Store.CommandsOn();

        (await Status(post, _run.Command(post, WorkflowCommandTypes.MarkProcessed))).ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public async Task AForgedContentIdIsRefused()
    {
        var mine = RunFixture.Content();
        var other = RunFixture.Content("Another post's");
        var post = _run.Bound(mine);
        _run.Posts.Store.Add(other);

        var forged = _run.Command(post, WorkflowCommandTypes.Assign) with { ContentId = other.Id, ExpectedVersion = other.Version, AssigneeId = "writer-2" };

        (await Status(post, forged)).ShouldBe(ResultStatus.Forbidden);
        other.AssigneeId.ShouldBeNull();
    }

    [Fact]
    public async Task AnOldVersionIsRefused()
    {
        var post = _run.Bound();

        (await Status(post, _run.Command(post, WorkflowCommandTypes.MarkProcessed) with { ExpectedVersion = post.Version - 1 }))
            .ShouldBe(ResultStatus.Conflict);
    }

    [Fact]
    public async Task ARepeatedCommandChangesNothingAndTheSameIdForSomethingElseIsRefused()
    {
        var post = _run.Bound();
        var processed = _run.Command(post, WorkflowCommandTypes.MarkProcessed, PostBuilder.Owner);

        (await _run.DoAsync(post, processed)).State.ShouldBe(PostState.Processed);
        var version = post.Version;
        (await _run.DoAsync(post, processed)).Replayed.ShouldBeTrue();

        post.Version.ShouldBe(version);
        (await Status(post, processed with { Type = WorkflowCommandTypes.ReleaseLocks, Decision = null })).ShouldBe(ResultStatus.Conflict);
        _run.Posts.Store.Commands.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData(WorkflowCommandTypes.SetState)]
    [InlineData(WorkflowCommandTypes.Schedule)]
    [InlineData(WorkflowCommandTypes.Unschedule)]
    [InlineData(WorkflowCommandTypes.Unpublish)]
    public async Task ADecisionCommandWithoutADecisionIsRefused(string type)
    {
        var post = _run.Bound();
        var command = _run.Command(post, type) with { State = type == WorkflowCommandTypes.SetState ? "accepted" : null, PublishAt = _run.Now.AddDays(1) };

        (await Status(post, command)).ShouldBe(ResultStatus.Invalid);
    }

    [Fact]
    public async Task TheEnginesOwnStepsTakeNoDecisionAndTheEngineIsNeverTheDecider()
    {
        var post = _run.Bound();

        (await Status(post, _run.Command(post, WorkflowCommandTypes.FileInUnit, PostBuilder.Owner))).ShouldBe(ResultStatus.Invalid);
        (await Status(post, _run.Command(post, WorkflowCommandTypes.SetState, RunFixture.Engine) with { State = "accepted" }))
            .ShouldBe(ResultStatus.Invalid);
    }

    [Fact]
    public async Task TheEnginesOwnRightsNeverStandInForTheDeciders()
    {
        var post = _run.Bound();
        // The engine may hold everything: only the person's grants count.
        foreach (var permission in ContentPermissions.All) _run.Posts.Allow(permission.Name);
        _run.Grant(RunFixture.Engine, [.. ContentPermissions.All.Select(p => p.Name)]);

        (await Status(post, _run.Command(post, WorkflowCommandTypes.SetState, "someone") with { State = "accepted" }))
            .ShouldBe(ResultStatus.Forbidden);

        post.State.ShouldBe(PostState.Draft);
        _run.Posts.Store.Commands.ShouldBeEmpty();
    }

    [Fact]
    public async Task EachStepNeedsTheDecidersOwnRight()
    {
        var post = _run.Bound();
        WorkflowCommand State(string state, string decider) => _run.Command(post, WorkflowCommandTypes.SetState, decider) with { State = state };

        // Submit: the owner only.
        (await Status(post, State("submitted", "someone"))).ShouldBe(ResultStatus.Forbidden);
        await _run.DoAsync(post, State("submitted", PostBuilder.Owner));

        // Accept: content.accept.
        (await Status(post, State("accepted", PostBuilder.Manager))).ShouldBe(ResultStatus.Forbidden);
        _run.Grant(PostBuilder.Manager, ContentPermissions.Accept);
        await _run.DoAsync(post, State("accepted", PostBuilder.Manager));
        post.AcceptedBy.ShouldBe(PostBuilder.Manager);

        // Assigning: the reviewer must hold the review right; a person who chose them must hold content.assign.
        var assign = _run.Command(post, WorkflowCommandTypes.Assign) with { AssigneeId = PostBuilder.Reviewer };
        (await Status(post, assign)).ShouldBe(ResultStatus.Conflict);
        _run.Grant(PostBuilder.Reviewer, ContentPermissions.Review);
        (await Status(post, assign with { CommandId = "chosen", Decision = new("someone", "task-2") })).ShouldBe(ResultStatus.Forbidden);
        await _run.DoAsync(post, assign);

        // Approve: the assigned reviewer with the review right.
        _run.Grant("another-reviewer", ContentPermissions.Review);
        (await Status(post, State("approved", "another-reviewer"))).ShouldBe(ResultStatus.Forbidden);
        await _run.DoAsync(post, State("approved", PostBuilder.Reviewer));
        post.ReviewerId.ShouldBe(PostBuilder.Reviewer);

        // Publish: content.publish; the reviewer or owner also needs the editor right.
        (await Status(post, _run.Command(post, WorkflowCommandTypes.Publish, PostBuilder.Desk))).ShouldBe(ResultStatus.Forbidden);
        _run.Grant(PostBuilder.Reviewer, ContentPermissions.Publish);
        (await Status(post, _run.Command(post, WorkflowCommandTypes.Publish, PostBuilder.Reviewer))).ShouldBe(ResultStatus.Forbidden);
        _run.Grant(PostBuilder.Desk, ContentPermissions.Publish);
        await _run.DoAsync(post, _run.Command(post, WorkflowCommandTypes.Publish, PostBuilder.Desk));
        post.State.ShouldBe(PostState.Published);
        post.PublishedBy.ShouldBe(PostBuilder.Desk);

        // Take down: content.publish.
        (await Status(post, _run.Command(post, WorkflowCommandTypes.Unpublish, "someone"))).ShouldBe(ResultStatus.Forbidden);
        await _run.DoAsync(post, _run.Command(post, WorkflowCommandTypes.Unpublish, PostBuilder.Desk));
        post.PublishedAt.ShouldBeNull();

        // The record says who decided, and that the engine sent it.
        _run.Posts.Store.Commands.ShouldAllBe(c => c.SentBy == RunFixture.Engine && c.RunId == RunFixture.Run);
        _run.Posts.Store.Commands.ShouldContain(c => c.DecidedBy == PostBuilder.Desk && c.Type == WorkflowCommandTypes.Publish);
        post.History.ShouldContain(e => e.Actor == PostBuilder.Manager && e.Action == "accepted");
    }

    [Fact]
    public async Task ReturningNeedsTheReturnRight()
    {
        var post = _run.Bound();
        _run.Grant(PostBuilder.Manager, ContentPermissions.Accept);
        await _run.DoAsync(post, _run.Command(post, WorkflowCommandTypes.SetState, PostBuilder.Manager) with { State = "accepted" });
        WorkflowCommand Return(string decider) => _run.Command(post, WorkflowCommandTypes.SetState, decider) with { State = "returned", Reason = "Shorter." };

        (await Status(post, Return("someone"))).ShouldBe(ResultStatus.Forbidden);
        _run.Grant("chief", ContentPermissions.Return);
        await _run.DoAsync(post, Return("chief"));

        post.State.ShouldBe(PostState.Returned);
    }

    [Fact]
    public async Task WithoutADecisionOnlyADuePostIsPublished()
    {
        var post = _run.Bound();
        _run.Grant(PostBuilder.Desk, ContentPermissions.Publish);

        (await Status(post, _run.Command(post, WorkflowCommandTypes.Publish))).ShouldBe(ResultStatus.Conflict);
        await _run.DoAsync(post, _run.Command(post, WorkflowCommandTypes.Schedule, PostBuilder.Desk) with { PublishAt = _run.Now.AddMinutes(5) });
        (await Status(post, _run.Command(post, WorkflowCommandTypes.Publish))).ShouldBe(ResultStatus.Conflict);

        _run.Posts.Clock.Advance(TimeSpan.FromMinutes(6));
        await _run.DoAsync(post, _run.Command(post, WorkflowCommandTypes.Publish));

        post.State.ShouldBe(PostState.Published);
        post.PublishedBy.ShouldBe(PostBuilder.Desk); // whoever scheduled it
    }

    [Fact]
    public async Task ThePostIsProcessedOnlyWhenEveryRequiredContentWasHandedIn()
    {
        var content = RunFixture.Content();
        var post = _run.Bound(content);

        (await Status(post, _run.Command(post, WorkflowCommandTypes.MarkProcessed, PostBuilder.Owner))).ShouldBe(ResultStatus.Conflict);
        var pipeline = soft.square.net.WebApi.Modules.Content.Core.PipelineAggregate.PipelineDefinition.Default;
        content.Act(PostBuilder.Owner, pipeline.SubmitFrom(content.Stage)!, null, _run.Now);
        await _run.DoAsync(post, _run.Command(post, WorkflowCommandTypes.MarkProcessed, PostBuilder.Owner));

        post.State.ShouldBe(PostState.Processed);
    }

    [Fact]
    public async Task AContentTaskCarriesItsDeadlineToTheWorkItem()
    {
        var content = RunFixture.Content();
        var post = _run.Bound(content);
        var due = _run.Now.AddHours(4);

        var result = await _run.DoAsync(post, _run.Command(post, WorkflowCommandTypes.Assign) with
        {
            ContentId = content.Id, ExpectedVersion = content.Version, AssigneeId = "writer-2", DueAt = due
        });

        content.AssigneeId.ShouldBe("writer-2");
        content.DueAt.ShouldBe(due);
        result.ContentVersion.ShouldBe(content.Version);
        _run.Posts.Events.ReceivedCalls().SelectMany(c => c.GetArguments()).OfType<WorkItemAssigned>()
            .ShouldContain(e => e.Item.DueAt == due);
    }

    [Fact]
    public async Task AfterTheProjectIsKilledTheRunMayOnlyTakeThingsBack()
    {
        var post = _run.Bound();
        _run.Grant(PostBuilder.Desk, ContentPermissions.Publish, ContentPermissions.Accept);
        await _run.DoAsync(post, _run.Command(post, WorkflowCommandTypes.Schedule, PostBuilder.Desk) with { PublishAt = _run.Now.AddMinutes(5) });
        post.NoteRunKilled(_run.Now);

        (await Status(post, _run.Command(post, WorkflowCommandTypes.Publish, PostBuilder.Desk))).ShouldBe(ResultStatus.Conflict);
        _run.Posts.Clock.Advance(TimeSpan.FromMinutes(6));
        (await Status(post, _run.Command(post, WorkflowCommandTypes.Publish))).ShouldBe(ResultStatus.Conflict);
        await _run.DoAsync(post, _run.Command(post, WorkflowCommandTypes.Unschedule, PostBuilder.Desk));

        post.State.ShouldBe(PostState.Approved);
    }

    [Theory]
    [InlineData("bad id", "run-1")]
    [InlineData("cmd", "run/1")]
    [InlineData("cmd", "..")]
    public async Task IdsThatCannotGoIntoAnAddressAreRefused(string commandId, string runId)
    {
        var post = _run.Bound();

        (await Status(post, _run.Command(post, WorkflowCommandTypes.MarkProcessed) with { CommandId = commandId, RunId = runId }))
            .ShouldBe(ResultStatus.Invalid);
    }

    [Fact]
    public async Task FilingTakesTheWorkflowAloneAndOnlyContentCommandsNameAContent()
    {
        var post = _run.Bound();

        (await Status(post, _run.Command(post, WorkflowCommandTypes.MarkProcessed) with { ContentId = Guid.NewGuid() }))
            .ShouldBe(ResultStatus.Invalid);
        (await Status(post, _run.Command(post, WorkflowCommandTypes.FileInUnit, PostBuilder.Desk))).ShouldBe(ResultStatus.Invalid);
        await _run.DoAsync(post, _run.Command(post, WorkflowCommandTypes.FileInUnit));
    }
}
