using System.Text.Json;
using Ardalis.Result;
using soft.square.net.WebApi.Contracts.Decisions;
using soft.square.net.WebApi.Contracts.WorkItems;
using soft.square.net.Content.Contracts;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Events;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Corrections;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

/// <summary>Asking for a correction and answering it: who may, and the decision task the desk is told by.</summary>
public class Corrections
{
    private readonly PostFixture _fixture = new(PostBuilder.Owner);
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private Post Published(bool asked = false)
    {
        var post = WithId(PostBuilder.Approved(_fixture.Clock.Now), 7);
        post.Publish(PostBuilder.Desk, _fixture.Clock.Now);
        if (asked) post.AskCorrection(PostBuilder.Owner, "The date is wrong", _fixture.Clock.Now);
        _fixture.Stored(post);
        return post;
    }

    private Task<Result<Content.UseCases.Posts.PostDetail>> AskAsync(Post post, string? note) =>
        new AskCorrectionHandler(_fixture.Changes, _fixture.PostAccess, _fixture.Workflow)
            .Handle(new AskCorrectionCommand(7, post.Version, note), Ct).AsTask();

    private Task<Result<Content.UseCases.Posts.PostDetail>> AnswerAsync(Post post, bool accept, string? note) =>
        new AnswerCorrectionHandler(_fixture.Changes, _fixture.PostAccess, _fixture.Workflow)
            .Handle(new AnswerCorrectionCommand(7, post.Version, accept, note), Ct).AsTask();

    private Task<Result<DecisionTaskView>> TaskAsync() =>
        new GetCorrectionDecisionHandler(_fixture.Reader, _fixture.PostAccess).Handle(new GetCorrectionDecisionQuery(7), Ct).AsTask();

    [Fact]
    public async Task TheWriterIsOfferedItAndAsksOnce()
    {
        var post = Published();
        (await _fixture.Details.GetAsync(7, Ct)).Value.Actions.AskCorrection.ShouldBeTrue();

        var asked = await AskAsync(post, "The date is wrong");

        asked.IsSuccess.ShouldBeTrue(string.Join(" ", asked.Errors));
        asked.Value.Correction.ShouldNotBeNull().Note.ShouldBe("The date is wrong");
        asked.Value.Correction!.DeclinedAt.ShouldBeNull();
        asked.Value.Actions.AskCorrection.ShouldBeFalse();
        asked.Value.Actions.AnswerCorrection.ShouldBeFalse(); // may not publish
    }

    [Fact]
    public async Task SomeoneElseIsRefusedAndANoteIsNeeded()
    {
        var post = Published();
        (await AskAsync(post, " ")).Status.ShouldBe(ResultStatus.Invalid);
        _fixture.SignIn("someone");
        (await AskAsync(post, "x")).Status.ShouldBe(ResultStatus.Forbidden);
        post.HasOpenCorrection.ShouldBeFalse();
    }

    [Fact]
    public async Task OnlyWhoMayPublishAnswers()
    {
        var post = Published(asked: true);
        _fixture.SignIn(PostBuilder.Desk);
        (await AnswerAsync(post, true, null)).Status.ShouldBe(ResultStatus.Forbidden);
        (await TaskAsync()).Status.ShouldBe(ResultStatus.NotFound);

        _fixture.Allow(ContentPermissions.Publish);
        (await _fixture.Details.GetAsync(7, Ct)).Value.Actions.AnswerCorrection.ShouldBeTrue();
        (await AnswerAsync(post, false, null)).Status.ShouldBe(ResultStatus.Invalid);
        var task = (await TaskAsync()).Value;
        task.CanAnswer.ShouldBeTrue();
        task.Messages!["ar"].ShouldBe("The date is wrong");
        DecisionSchema.TryRead(task.Schema, out var fields, out var problems).ShouldBeTrue(string.Join(" ", problems));
        fields.ShouldHaveSingleItem().Key.ShouldBe(CorrectionDecision.NoteField);

        (await AnswerAsync(post, true, null)).IsSuccess.ShouldBeTrue();
        post.State.ShouldBe(PostState.Returned);
        (await TaskAsync()).Status.ShouldBe(ResultStatus.NotFound);
    }

    [Fact]
    public void TheDialogsAnswerIsChecked()
    {
        static JsonElement Note(object? value) => JsonSerializer.SerializeToElement(new Dictionary<string, object?> { ["note"] = value });
        static string? Code(DecisionAnswerRequest? answer) => CorrectionDecision.Problems(answer).FirstOrDefault()?.Code;

        Code(null).ShouldBe("unknown-choice");
        Code(new DecisionAnswerRequest("other")).ShouldBe("unknown-choice");
        Code(new DecisionAnswerRequest(CorrectionDecision.SendBack)).ShouldBeNull();
        Code(new DecisionAnswerRequest(CorrectionDecision.Decline)).ShouldBe("required");
        Code(new DecisionAnswerRequest(CorrectionDecision.Decline) { Fields = Note("  ") }).ShouldBe("required");
        Code(new DecisionAnswerRequest(CorrectionDecision.Decline) { Fields = Note("It is right") }).ShouldBeNull();
        Code(new DecisionAnswerRequest(CorrectionDecision.SendBack) { Fields = Note(new string('x', Post.MaxNote + 1)) }).ShouldBe("too-long");
    }

    [Theory]
    [InlineData("correction-7", 7)]
    [InlineData("correction-", null)]
    [InlineData("correction--7", null)]
    [InlineData("7", null)]
    public void ATaskIdNamesItsPost(string id, int? post) => CorrectionDecision.PostIdOf(id).ShouldBe(post);

    [Fact]
    public void ItIsADecisionOfWhoMayPublishThePost()
    {
        string[] scopes = ["category:politics", "press:daily"];
        _fixture.Publisher.PostCorrection(new PostCorrectionChanged(PostCorrectionStatus.Asked, 7, "A post", "writer", scopes, null, null));
        _fixture.Publisher.PostCorrection(new PostCorrectionChanged(PostCorrectionStatus.Answered, 7, "A post", "writer", scopes, null, null));
        _fixture.Publisher.PostCorrection(new PostCorrectionChanged(PostCorrectionStatus.Closed, 7, "A post", "writer", scopes, null, null));

        var published = _fixture.Events.ReceivedCalls().Select(c => (Type: (string)c.GetArguments()[0]!, Data: c.GetArguments()[1]!)).ToList();
        published.Select(p => p.Type).ShouldBe(
            [ContentEventTypes.WorkItemAssigned, ContentEventTypes.WorkItemStateChanged, ContentEventTypes.WorkItemStateChanged]);
        var item = published[0].Data.ShouldBeOfType<WorkItemAssigned>().Item;
        item.Ref.ToString().ShouldBe("content:decision:correction-7");
        item.State.ShouldBe(DecisionTasks.OpenState);
        item.Titles!["ar"].ShouldContain("A post");
        item.Assignee.ShouldBe(WorkItemAssignee.Approvers(ContentPermissions.Publish));
        var rule = item.Approvers.ShouldNotBeNull();
        rule.Permission.ShouldBe(ContentPermissions.Publish);
        rule.Levels.ShouldHaveSingleItem().ShouldBe(scopes);
        rule.Excluded.ShouldBe(["writer"]);
        published[1].Data.ShouldBeOfType<WorkItemStateChanged>().Item.State.ShouldBe(DecisionTasks.AnsweredState);
        published[2].Data.ShouldBeOfType<WorkItemStateChanged>().Item.State.ShouldBe(DecisionTasks.CancelledState);
    }
}
