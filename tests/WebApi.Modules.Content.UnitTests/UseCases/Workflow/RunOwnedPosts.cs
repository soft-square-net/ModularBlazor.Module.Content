using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Edit;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Submit;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Unpublish;
using soft.square.net.WebApi.Modules.Content.UseCases.Workflow;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Workflow;

/// <summary>
/// What a run's post refuses by hand while the switch is on, what stays, and who may see the run's record.
/// </summary>
public class RunOwnedPosts
{
    private readonly RunFixture _run = new();
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<Result<PostDetail>> Submit(Post post) =>
        await new SubmitPostHandler(_run.Posts.Changes, _run.Posts.PostAccess, _run.Posts.Workflow)
            .Handle(new SubmitPostCommand(post.Id, post.Version), Ct);

    [Fact]
    public async Task TheOwnerCannotSubmitARunsPostByHandWhileTheSwitchIsOn()
    {
        var post = _run.Bound();
        _run.Posts.SignIn(PostBuilder.Owner);
        _run.Posts.Allow(ContentPermissions.Author);

        var result = await Submit(post);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Errors.ShouldContain(e => e.Contains("belongs to a workflow run"));
        post.State.ShouldBe(PostState.Draft);
    }

    [Fact]
    public async Task SomeoneElseIsRefusedAsBeforeNotToldAboutTheRun()
    {
        var post = _run.Bound();
        _run.Posts.SignIn("stranger");

        (await Should.ThrowAsync<DomainException>(() => Submit(post))).Message.ShouldBe("Only the owner submits a Post.");
    }

    [Fact]
    public async Task WithTheSwitchOffTheManualRulesHold()
    {
        var post = _run.Draft();
        post.BindRun(RunFixture.Engine, RunFixture.Run, RunFixture.Project, _run.Now);
        _run.Posts.SignIn(PostBuilder.Owner);
        _run.Posts.Allow(ContentPermissions.Author);

        (await Submit(post)).IsSuccess.ShouldBeTrue();

        post.State.ShouldBe(PostState.Submitted);
    }

    [Fact]
    public async Task ThoseWhoMayTakeAPublishedPostDownStillMay()
    {
        var post = _run.Bound();
        _run.Grant(PostBuilder.Desk, ContentPermissions.Publish);
        await _run.DoAsync(post, _run.Command(post, WorkflowCommandTypes.Publish, PostBuilder.Desk));
        _run.Posts.SignIn(PostBuilder.Desk);
        _run.Posts.Allow(ContentPermissions.Publish);

        var result = await new UnpublishPostHandler(_run.Posts.Changes, _run.Posts.PostAccess)
            .Handle(new UnpublishPostCommand(post.Id, post.Version), Ct);

        result.IsSuccess.ShouldBeTrue();
        post.PublishedAt.ShouldBeNull();
    }

    private Task<Result<PostDetail>> DeskEditsAsync(Post post) =>
        new EditPostHandler(_run.Posts.Changes, _run.Posts.PostAccess, _run.Posts.Editors, _run.Posts.Split, _run.Posts.PostContents,
                _run.Posts.RichText, _run.Posts.Guard, _run.Posts.Workflow)
            .Handle(new EditPostCommand(post.Id, post.Version, "A new title", post.Body, null), Ct).AsTask();

    [Fact]
    public async Task TheDeskCannotEditAPublishedPostWhileItsRunOwnsIt()
    {
        var post = _run.Bound();
        _run.Grant(PostBuilder.Desk, ContentPermissions.Publish);
        await _run.DoAsync(post, _run.Command(post, WorkflowCommandTypes.Publish, PostBuilder.Desk));
        _run.Posts.SignIn(PostBuilder.Desk);
        _run.Posts.Allow(ContentPermissions.Publish);
        var title = post.Title;

        var result = await DeskEditsAsync(post);

        result.Status.ShouldBe(ResultStatus.Conflict);
        post.Title.ShouldBe(title);
        post.State.ShouldBe(PostState.Published);
    }

    [Fact]
    public async Task TheDeskEditsThePublishedPostOnceTheRunIsOver()
    {
        var post = _run.Bound();
        _run.Grant(PostBuilder.Desk, ContentPermissions.Publish);
        await _run.DoAsync(post, _run.Command(post, WorkflowCommandTypes.Publish, PostBuilder.Desk));
        post.NoteRunKilled(_run.Now); // the run is over: the manual rules apply again
        _run.Posts.SignIn(PostBuilder.Desk);
        _run.Posts.Allow(ContentPermissions.Publish);

        var result = await DeskEditsAsync(post);

        result.IsSuccess.ShouldBeTrue(string.Join(" ", result.Errors));
    }

    [Fact]
    public async Task ThePageOffersNoManualStepOfARunsPost()
    {
        var post = _run.Bound();
        _run.Posts.SignIn(PostBuilder.Owner);
        _run.Posts.Allow(ContentPermissions.Author);

        var detail = (await _run.Posts.Details.GetAsync(post.Id, Ct)).Value;

        detail.RunId.ShouldBe(RunFixture.Run);
        detail.Actions.Submit.ShouldBeFalse();
        detail.Actions.EditValues.ShouldBeTrue(); // editing stays: the lock guards it
    }

    [Theory]
    [InlineData("post", "7", RunFixture.Run, PostBuilder.Owner, true)]
    [InlineData("post", "7", "run-2", PostBuilder.Owner, false)]
    [InlineData("post", "7", "RUN-1", PostBuilder.Owner, false)]
    [InlineData("post", "7", RunFixture.Run, "stranger", false)]
    [InlineData("content", "7", RunFixture.Run, PostBuilder.Owner, false)]
    [InlineData("post", "+7", RunFixture.Run, PostBuilder.Owner, false)]
    [InlineData("post", " 7", RunFixture.Run, PostBuilder.Owner, false)]
    [InlineData("post", "seven", RunFixture.Run, PostBuilder.Owner, false)]
    public async Task ARunsRecordIsShownOnlyToThoseWhoSeeThePostAndOnlyForItsOwnRun(string type, string id, string runId, string user,
        bool may)
    {
        _run.Bound();
        _run.Posts.SignIn(user);
        _run.Posts.Access.HasPermissionAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns(false);

        (await new MayViewRunHandler(_run.Posts.Details).Handle(new MayViewRunQuery(type, id, runId), Ct)).ShouldBe(may);
    }

    [Fact]
    public async Task APostWithoutARunHasNoRunRecord()
    {
        _run.Draft();
        _run.Posts.SignIn(PostBuilder.Owner);

        (await new MayViewRunHandler(_run.Posts.Details).Handle(new MayViewRunQuery("post", "7", RunFixture.Run), Ct)).ShouldBeFalse();
    }
}
