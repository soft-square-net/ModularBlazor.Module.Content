using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using soft.square.net.WebApi.Contracts.Providers;
using soft.square.net.WebApi.Contracts.Publishing;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Clock;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Publish;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.PublishDue;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Schedule;
using soft.square.net.WebApi.Modules.Content.UseCases.Publishing;
using soft.square.net.WebApi.Modules.Content.Web.Extensions;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

/// <summary>
/// SEO wave 2b, the publish gate: Content asks every publish check before a version goes live; blocks stop it, warnings
/// don't, a check that did not answer makes it wait, and <c>content.publish-override</c> publishes anyway with a reason
/// that the history keeps.
/// </summary>
public class PublishGateTests
{
    private const string Reason = "Breaking news: the alternative text follows in a minute.";
    private readonly PostFixture _fixture = new(PostBuilder.Owner);
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>An approved news post, stored, with the Desk signed in and allowed to publish.</summary>
    private Post Approved()
    {
        var now = _fixture.Clock.Now;
        var post = WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "A title", "", now, PostKinds.News), 7);
        post.Submit(PostBuilder.Owner, now);
        post.Accept(PostBuilder.Manager, PostBuilder.Shift, now);
        post.Assign(PostBuilder.Manager, PostBuilder.Reviewer, now);
        post.Approve(PostBuilder.Reviewer, now);
        _fixture.Stored(post);
        _fixture.SignIn(PostBuilder.Desk);
        _fixture.Allow(ContentPermissions.Publish);
        return post;
    }

    private Task<Result<PostDetail>> PublishAsync(Post post, string? overrideReason = null) =>
        new PublishPostHandler(_fixture.Changes, _fixture.PostAccess, _fixture.Desk, _fixture.Kinds, _fixture.Validation, _fixture.Workflow,
                _fixture.Gate)
            .Handle(new PublishPostCommand(post.Id, post.Version, overrideReason), Ct).AsTask();

    private Task<Result<PostDetail>> ScheduleAsync(Post post, string? overrideReason = null) =>
        new SchedulePostHandler(_fixture.Changes, _fixture.PostAccess, _fixture.Desk, _fixture.Kinds, _fixture.Validation, _fixture.Workflow,
                _fixture.Gate)
            .Handle(new SchedulePostCommand(post.Id, post.Version, _fixture.Clock.Now.AddMinutes(5), overrideReason), Ct).AsTask();

    private static string Text(Ardalis.Result.IResult result) =>
        string.Join(" ", result.Errors.Concat(result.ValidationErrors.Select(e => e.ErrorMessage)));

    [Fact]
    public async Task WithoutTheHostServiceItPublishesAsBefore()
    {
        _fixture.ChecksInstalled = false;
        var post = Approved();

        var result = await PublishAsync(post);

        result.IsSuccess.ShouldBeTrue(Text(result));
        post.State.ShouldBe(PostState.Published);
        _fixture.Checks.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task WithNoCheckProvidedItPublishesAndAsksForThisVersion()
    {
        var post = Approved();
        var version = post.Version;

        var result = await PublishAsync(post);

        result.IsSuccess.ShouldBeTrue(Text(result));
        post.State.ShouldBe(PostState.Published);
        var asked = _fixture.Checks.Requests.ShouldHaveSingleItem();
        asked.PostId.ShouldBe("7");
        asked.Version.ShouldBe(version);
        asked.Cultures.ShouldBeEmpty(); // every language of the version
        post.History.ShouldNotContain(e => e.Action == Post.ChecksOverriddenAction);
    }

    [Fact]
    public async Task WarningsDoNotStopIt()
    {
        _fixture.Checks.Answers.Add(FakePublishChecks.Warning());
        var post = Approved();

        var result = await PublishAsync(post);

        result.IsSuccess.ShouldBeTrue(Text(result));
        post.State.ShouldBe(PostState.Published);
    }

    [Fact]
    public async Task ABlockingFindingStopsItAndComesBackWithEveryFinding()
    {
        _fixture.Checks.Answers.AddRange([FakePublishChecks.Warning(), FakePublishChecks.Blocking()]);
        var post = Approved();
        var version = post.Version;

        var result = await PublishAsync(post);

        result.Status.ShouldBe(ResultStatus.Invalid);
        var problems = PublishCheckErrors.Of(result);
        problems.Count.ShouldBe(2);
        var blocks = problems[0]; // blocking first
        blocks.Level.ShouldBe(PublishCheckProblem.Blocks);
        blocks.Module.ShouldBe("seo");
        blocks.Check.ShouldBe("seo");
        blocks.Rule.ShouldBe("image-alt");
        blocks.Fix.ShouldBe("Add alternative text in the image block.");
        blocks.Where.ShouldBe(new PublishFindingWhere("n1", "image"));
        problems[1].Level.ShouldBe(PublishCheckProblem.Warning);
        post.State.ShouldBe(PostState.Approved);
        post.Version.ShouldBe(version);
        await _fixture.Posts.DidNotReceive().UpdateAsync(Arg.Any<Post>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ACheckThatDidNotAnswerMakesItWait()
    {
        _fixture.Checks.Answers.Add(FakePublishChecks.Silent());
        var post = Approved();

        var result = await PublishAsync(post);

        result.Status.ShouldBe(ResultStatus.Invalid);
        var missing = PublishCheckErrors.Of(result).ShouldHaveSingleItem();
        missing.Level.ShouldBe(PublishCheckProblem.Missing);
        missing.Check.ShouldBe("legal");
        missing.Rule.ShouldBeNull();
        missing.Message.ShouldBe("The legal check could not run, so this version was not checked: The legal module could not be reached.");
        missing.Fix.ShouldNotBeNullOrWhiteSpace();
        post.State.ShouldBe(PostState.Approved);
    }

    [Fact]
    public async Task ACheckThatFailedSaysItCouldNotRunNotThatThePostFailedIt()
    {
        // The platform's runner reports a provider that threw (Seo when DynamicFields is down) as "It failed.".
        _fixture.Checks.Answers.Add(new ProviderAnswer<PublishCheckResult>("seo", "seo") { Problem = "It failed." });

        var missing = PublishCheckErrors.Of(await PublishAsync(Approved())).ShouldHaveSingleItem();

        missing.Level.ShouldBe(PublishCheckProblem.Missing);
        missing.Message.ShouldBe("The seo check could not run, so this version was not checked: it failed with an error; the server log has the details.");
    }

    [Fact]
    public void ACheckThatCouldNotRunIsSaidInArabicForAnArabicRequest()
    {
        var before = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("ar");
        try
        {
            var problem = PublishCheckErrors.Problems(new PublishCheckOutcome(
                [new ProviderAnswer<PublishCheckResult>("seo", "seo") { Problem = "It failed." }])).ShouldHaveSingleItem();
            problem.Message.ShouldBe("تعذّر تشغيل فحص seo، لذا لم تُفحص هذه النسخة: أخفق بخطأ؛ التفاصيل في سجل الخادم.");
            problem.Fix.ShouldStartWith("أعد المحاولة");
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = before;
        }
    }

    [Theory]
    [InlineData(null, "it did not answer.")]
    [InlineData("It failed.", "it failed with an error; the server log has the details.")]
    [InlineData("No pool serves it.", "no server runs it.")]
    [InlineData("It answered HTTP 503.", "It answered HTTP 503.")]
    [InlineData("It did not answer within 10 seconds.", "It did not answer within 10 seconds.")]
    public void TheReasonIsThePlatformsInTheRequestsLanguageOrAsItCame(string? problem, string reason) =>
        PublishCheckErrors.Reason(problem).ShouldBe(reason);

    [Fact]
    public async Task TheRefusalIs422WithTheChecks()
    {
        _fixture.Checks.Answers.Add(FakePublishChecks.Blocking());
        var post = Approved();

        var result = await PublishAsync(post);
        var problem = result.ToProblem();

        problem.StatusCode.ShouldBe(StatusCodes.Status422UnprocessableEntity);
        problem.ProblemDetails.Title.ShouldBe("The publish checks stopped it.");
        // The title follows the request's language, as the detail does.
        var ui = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("ar");
        try { result.ToProblem().ProblemDetails.Title.ShouldBe("أوقفته فحوص النشر."); }
        finally { System.Globalization.CultureInfo.CurrentUICulture = ui; }
        problem.ProblemDetails.Detail.ShouldBe("This image has no alternative text.");
        var checks = problem.ProblemDetails.Extensions["checks"].ShouldBeAssignableTo<IReadOnlyList<PublishCheckProblem>>()!;
        checks.ShouldHaveSingleItem().Rule.ShouldBe("image-alt");
    }

    [Fact]
    public async Task OverridingNeedsThePermission()
    {
        _fixture.Checks.Answers.Add(FakePublishChecks.Blocking());
        var post = Approved();

        var result = await PublishAsync(post, Reason);

        result.Status.ShouldBe(ResultStatus.Forbidden);
        Text(result).ShouldContain(ContentPermissions.PublishOverride);
        post.State.ShouldBe(PostState.Approved);
        post.History.ShouldNotContain(e => e.Action == Post.ChecksOverriddenAction);
    }

    [Fact]
    public async Task TheOverridePublishesAnywayAndTheHistorySaysWhoWhenWhyAndWhat()
    {
        _fixture.Checks.Answers.AddRange([FakePublishChecks.Blocking(), FakePublishChecks.Blocking("no-description"), FakePublishChecks.Silent()]);
        var post = Approved();
        _fixture.Allow(ContentPermissions.PublishOverride);

        var result = await PublishAsync(post, "  " + Reason + " ");

        result.IsSuccess.ShouldBeTrue(Text(result));
        post.State.ShouldBe(PostState.Published);
        var overridden = post.History.Single(e => e.Action == Post.ChecksOverriddenAction);
        overridden.Actor.ShouldBe(PostBuilder.Desk);
        overridden.At.ShouldBe(_fixture.Clock.Now);
        overridden.Detail.ShouldBe($"{Reason} | blocks: seo:image-alt, seo:no-description | did not answer: legal");
        post.History.Last().Action.ShouldBe("published"); // the override, then the publication, in one save
        await _fixture.Posts.Received(1).UpdateAsync(post, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AnOverrideWhenNothingStopsItIsAnOrdinaryPublish()
    {
        var post = Approved();
        _fixture.Allow(ContentPermissions.PublishOverride);

        (await PublishAsync(post, Reason)).IsSuccess.ShouldBeTrue();

        post.History.ShouldNotContain(e => e.Action == Post.ChecksOverriddenAction);
    }

    [Fact]
    public async Task TheReasonHasALimit()
    {
        _fixture.Checks.Answers.Add(FakePublishChecks.Blocking());
        var post = Approved();
        _fixture.Allow(ContentPermissions.PublishOverride);

        var result = await PublishAsync(post, new string('x', PublishGate.MaxReason + 1));

        result.Status.ShouldBe(ResultStatus.Invalid);
        PublishCheckErrors.Of(result).ShouldBeEmpty();
        post.State.ShouldBe(PostState.Approved);
    }

    [Fact]
    public void TheHistoryDetailFitsTheStore()
    {
        var outcome = new PublishCheckOutcome([.. Enumerable.Range(0, 40).Select(i => FakePublishChecks.Blocking($"rule-number-{i}"))]);

        var detail = PublishGate.OverrideDetail(new string('r', PublishGate.MaxReason), outcome);

        detail.Length.ShouldBe(Post.MaxHistoryDetail);
        detail.ShouldEndWith("…");
    }

    [Fact]
    public async Task SchedulingAsksNowAndTheClockPublishesWithoutAskingAgain()
    {
        _fixture.Checks.Answers.Add(FakePublishChecks.Blocking());
        var post = Approved();

        (await ScheduleAsync(post)).Status.ShouldBe(ResultStatus.Invalid);
        post.State.ShouldBe(PostState.Approved);

        _fixture.Allow(ContentPermissions.PublishOverride);
        var scheduled = await ScheduleAsync(post, Reason);
        scheduled.IsSuccess.ShouldBeTrue(Text(scheduled));
        post.State.ShouldBe(PostState.Scheduled);
        post.History.ShouldContain(e => e.Action == Post.ChecksOverriddenAction && e.Detail!.StartsWith(Reason));
        var asked = _fixture.Checks.Requests.Count;

        _fixture.Access.UserId.Returns((string?)null); // the clock acts for no user
        _fixture.Clock.Advance(TimeSpan.FromMinutes(10));
        (await new DuePublishing(_fixture.Reader, _fixture.Posts, _fixture.PostAccess, _fixture.PostContents, _fixture.Workflow, _fixture.Store)
            .PublishAsync(post.Id, Ct)).ShouldBeTrue();

        post.State.ShouldBe(PostState.Published);
        _fixture.Checks.Requests.Count.ShouldBe(asked);
    }

    private DuePublishing Clock => new(_fixture.Reader, _fixture.Posts, _fixture.PostAccess, _fixture.PostContents, _fixture.Workflow,
        _fixture.Store, _fixture.Gate);

    /// <summary>A post scheduled with the checks clean, whose time has come.</summary>
    private async Task<Post> ScheduledAndDueAsync()
    {
        var post = Approved();
        (await ScheduleAsync(post)).IsSuccess.ShouldBeTrue();
        _fixture.Access.UserId.Returns((string?)null); // the clock acts for no user
        _fixture.Clock.Advance(TimeSpan.FromMinutes(10));
        return post;
    }

    [Fact]
    public async Task AnImageThatTurnedPrivateAfterSchedulingHoldsThePostAtDueTimeAndSaysWhyOnce()
    {
        var post = await ScheduledAndDueAsync();
        _fixture.Checks.Answers.Add(FakePublishChecks.Blocking("image-private"));

        (await Clock.PublishAsync(post.Id, Ct)).ShouldBeFalse();
        (await Clock.PublishAsync(post.Id, Ct)).ShouldBeFalse(); // the next tick asks again, and says nothing more

        post.State.ShouldBe(PostState.Scheduled);
        post.History.Count(e => e.Action == Post.HeldByChecksAction).ShouldBe(1);
        post.History.Last(e => e.Action == Post.HeldByChecksAction).Detail.ShouldContain("seo:image-private");
    }

    [Fact]
    public async Task AHeldPostGoesOutOnTheNextTickOnceTheFindingIsFixed()
    {
        var post = await ScheduledAndDueAsync();
        _fixture.Checks.Answers.Add(FakePublishChecks.Blocking());
        (await Clock.PublishAsync(post.Id, Ct)).ShouldBeFalse();

        _fixture.Checks.Answers.Clear();

        (await Clock.PublishAsync(post.Id, Ct)).ShouldBeTrue();
        post.State.ShouldBe(PostState.Published);
    }

    [Fact]
    public async Task ACheckThatCannotAnswerForTheClockDoesNotHoldAScheduledPost()
    {
        var post = await ScheduledAndDueAsync();
        _fixture.Checks.Answers.Add(FakePublishChecks.Silent()); // no user to ask as: it was checked when it was scheduled

        (await Clock.PublishAsync(post.Id, Ct)).ShouldBeTrue();

        post.State.ShouldBe(PostState.Published);
        post.History.ShouldNotContain(e => e.Action == Post.HeldByChecksAction);
    }

    [Fact]
    public async Task TheDueRunOfPublishDueHoldsAPostThePublishChecksBlockToo()
    {
        var post = await ScheduledAndDueAsync();
        _fixture.Checks.Answers.Add(FakePublishChecks.Blocking());
        _fixture.Posts.ListAsync(Arg.Any<Ardalis.Specification.ISpecification<Post>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<Ardalis.Specification.ISpecification<Post>>().Evaluate([post]).ToList());
        _fixture.Access.ScopesAsync(ContentPermissions.Publish, Arg.Any<CancellationToken>()).Returns([AccessScope.Tenant]);

        var due = await new PublishDuePostsHandler(_fixture.Posts, _fixture.PostAccess, _fixture.PostContents, _fixture.Kinds, _fixture.Workflow,
            _fixture.Gate).Handle(new PublishDuePostsCommand(), Ct);

        due.Value.ShouldBeEmpty();
        post.State.ShouldBe(PostState.Scheduled);
        post.History.ShouldContain(e => e.Action == Post.HeldByChecksAction);
    }

    [Fact]
    public async Task TheActionsSayWhoMayOverride()
    {
        var post = Approved();
        (await _fixture.Details.GetAsync(post.Id, Ct)).Value.Actions.PublishOverride.ShouldBeFalse();

        _fixture.Allow(ContentPermissions.PublishOverride);

        var actions = (await _fixture.Details.GetAsync(post.Id, Ct)).Value.Actions;
        actions.Publish.ShouldBeTrue();
        actions.PublishOverride.ShouldBeTrue();
    }

    [Fact]
    public void ThePermissionIsDeclared() =>
        ContentPermissions.All.ShouldContain(p => p.Name == "content.publish-override");
}
