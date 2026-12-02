using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Publishing;
using soft.square.net.WebApi.Modules.Content.UseCases.Workflow;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Workflow;

/// <summary>The publish gate on a workflow run's publish and schedule: the person who decided may override, with a reason.</summary>
public class RunPublishChecks
{
    private const string Reason = "The editor-in-chief signed it off.";
    private readonly RunFixture _run = new();

    [Theory]
    [InlineData(WorkflowCommandTypes.Publish)]
    [InlineData(WorkflowCommandTypes.Schedule)]
    public async Task ABlockingFindingStopsTheRunsStepAndTheDecidersOverrideTakesIt(string type)
    {
        _run.Posts.Checks.Answers.Add(FakePublishChecks.Blocking());
        var post = _run.Bound();
        _run.Grant(PostBuilder.Desk, ContentPermissions.Publish);
        var command = _run.Command(post, type, PostBuilder.Desk) with { PublishAt = _run.Now.AddMinutes(5) };

        var stopped = await _run.SendAsync(post, command);
        stopped.Status.ShouldBe(ResultStatus.Invalid);
        PublishCheckErrors.Of(stopped).ShouldHaveSingleItem().Rule.ShouldBe("image-alt");
        post.State.ShouldBe(PostState.Draft);

        var refused = await _run.SendAsync(post, command with { CommandId = "cmd-override-1", OverrideReason = Reason });
        refused.Status.ShouldBe(ResultStatus.Forbidden); // the decider lacks content.publish-override

        _run.Grant(PostBuilder.Desk, ContentPermissions.PublishOverride);
        await _run.DoAsync(post, command with { CommandId = "cmd-override-2", OverrideReason = Reason });

        post.State.ShouldBe(type == WorkflowCommandTypes.Publish ? PostState.Published : PostState.Scheduled);
        var overridden = post.History.Single(e => e.Action == Post.ChecksOverriddenAction);
        overridden.Actor.ShouldBe(PostBuilder.Desk);
        overridden.Detail.ShouldBe($"{Reason} | blocks: seo:image-alt");
    }

    [Fact]
    public async Task OnlyAPersonOverrides()
    {
        var post = _run.Bound();

        var result = await _run.SendAsync(post, _run.Command(post, WorkflowCommandTypes.Publish) with { OverrideReason = Reason });

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.ValidationErrors.ShouldHaveSingleItem().ErrorMessage.ShouldContain("person's decision");
    }

    [Fact]
    public async Task AnOverrideReasonIsOnlyForPublishAndSchedule()
    {
        var post = _run.Bound();

        var result = await _run.SendAsync(post, _run.Command(post, WorkflowCommandTypes.Unpublish, PostBuilder.Desk) with { OverrideReason = Reason });

        result.Status.ShouldBe(ResultStatus.Invalid);
    }
}
