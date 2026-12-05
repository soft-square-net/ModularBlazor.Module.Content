using System.Text.Json;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Translate;
using soft.square.net.WebApi.Modules.Content.UseCases.Publishing;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

/// <summary>
/// The publish gate on translations: a language going live on a published post is checked like a publish in that
/// language, and what stops it holds only that language (readers keep what they had in it).
/// </summary>
public class TranslationGateTests
{
    private const string Reason = "The Arabic desk signed it off.";
    private readonly PostFixture _fixture = new(PostBuilder.Owner);
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private PostTranslators Translators => new(_fixture.PostAccess, _fixture.Options);
    private ReleasePostTranslationHandler Release => new(_fixture.Changes, Translators, _fixture.Gate);

    /// <summary>A published post whose live version is the current one, stored, with the Desk signed in.</summary>
    private Post Published()
    {
        var now = _fixture.Clock.Now;
        var post = WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "A title", "A body", now, PostKinds.News), 7);
        post.Submit(PostBuilder.Owner, now);
        post.Accept(PostBuilder.Manager, PostBuilder.Shift, now);
        post.Assign(PostBuilder.Manager, PostBuilder.Reviewer, now);
        post.Approve(PostBuilder.Reviewer, now);
        post.Publish(PostBuilder.Desk, now, urlPrefix: "news");
        _fixture.Stored(post);
        _fixture.SignIn(PostBuilder.Desk);
        _fixture.Allow(ContentPermissions.Publish);
        return post;
    }

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, TranslatedText>> Title(string text) =>
        new Dictionary<string, IReadOnlyDictionary<string, TranslatedText>>
        {
            [PostTranslationRules.RootId] = new Dictionary<string, TranslatedText>
            {
                ["title"] = new(JsonSerializer.SerializeToElement(text), "hash")
            }
        };

    private Task<Result<PostDetail>> TranslateAsync(Post post, string language, string text) =>
        new TranslatePostHandler(_fixture.Changes, Translators, _fixture.Gate, Release, _fixture.RichText, _fixture.Guard)
            .Handle(new TranslatePostCommand(post.Id, post.Version, language, Title(text)), Ct).AsTask();

    private Task<Result<PostDetail>> ReleaseAsync(Post post, string language, string? reason = null) =>
        Release.Handle(new ReleasePostTranslationCommand(post.Id, post.Version, language, reason), Ct).AsTask();

    private static string? LiveTitle(Post post, string language) =>
        post.PublishedTranslations.FirstOrDefault(t => t.Language == language)?.Nodes[PostTranslationRules.RootId]["title"].Value.GetString();

    [Fact]
    public async Task ATranslationWhoseChecksPassGoesLiveAndWasAskedForItsLanguageOnly()
    {
        var post = Published();

        var result = await TranslateAsync(post, "ar", "عنوان");

        result.IsSuccess.ShouldBeTrue();
        LiveTitle(post, "ar").ShouldBe("عنوان");
        result.Value.HeldTranslations.ShouldBeEmpty();
        var asked = _fixture.Checks.Requests.ShouldHaveSingleItem();
        asked.Cultures.ShouldBe(["ar"]);
        asked.Version.ShouldBe(post.Version - 1); // the saved, held version the check can read
        post.History.TakeLast(2).Select(e => e.Action).ShouldBe(["translated", "translation published"]);
    }

    [Fact]
    public async Task WithoutTheHostServiceATranslationGoesLiveAtOnceAsBefore()
    {
        _fixture.ChecksInstalled = false;
        var post = Published();
        var version = post.Version;

        (await TranslateAsync(post, "ar", "عنوان")).IsSuccess.ShouldBeTrue();

        LiveTitle(post, "ar").ShouldBe("عنوان");
        post.Version.ShouldBe(version + 1); // one change, nothing held
    }

    [Fact]
    public async Task WhatStopsANewLanguageHoldsOnlyThatLanguage()
    {
        var post = Published();
        (await TranslateAsync(post, "fr", "Un titre")).IsSuccess.ShouldBeTrue();
        _fixture.Checks.Answers.Add(FakePublishChecks.Blocking());

        var result = await TranslateAsync(post, "ar", "عنوان");

        result.IsSuccess.ShouldBeTrue(); // saved
        result.Value.HeldTranslations.ShouldBe(["ar"]);
        post.Translations.Select(t => t.Language).ShouldBe(["fr", "ar"]);
        post.PublishedTranslations.Select(t => t.Language).ShouldBe(["fr"]);
        LiveTitle(post, "fr").ShouldBe("Un titre");
        post.State.ShouldBe(PostState.Published);
    }

    [Fact]
    public async Task ReadersKeepTheLiveTranslationWhileItsChangeIsHeld()
    {
        var post = Published();
        (await TranslateAsync(post, "ar", "عنوان")).IsSuccess.ShouldBeTrue();
        _fixture.Checks.Answers.Add(FakePublishChecks.Blocking());

        (await TranslateAsync(post, "ar", "عنوان جديد")).Value.HeldTranslations.ShouldBe(["ar"]);

        LiveTitle(post, "ar").ShouldBe("عنوان");
        post.Translations.Single().Nodes[PostTranslationRules.RootId]["title"].Value.GetString().ShouldBe("عنوان جديد");
    }

    [Fact]
    public async Task AnotherLanguageGoesLiveWhileOneIsHeld()
    {
        var post = Published();
        _fixture.Checks.Answers.Add(FakePublishChecks.Blocking());
        (await TranslateAsync(post, "ar", "عنوان")).Value.HeldTranslations.ShouldBe(["ar"]);
        _fixture.Checks.Answers.Clear();

        _fixture.ChecksInstalled = false; // fr goes live without a hold; ar must stay held all the same
        var result = await TranslateAsync(post, "fr", "Un titre");

        result.Value.HeldTranslations.ShouldBe(["ar"]);
        post.PublishedTranslations.Select(t => t.Language).ShouldBe(["fr"]);
    }

    [Fact]
    public async Task PublishingTheLanguageSaysWhatStopsItAndTheOverridePutsItLive()
    {
        var post = Published();
        _fixture.Checks.Answers.Add(FakePublishChecks.Blocking());
        await TranslateAsync(post, "ar", "عنوان");

        var stopped = await ReleaseAsync(post, "ar");
        stopped.Status.ShouldBe(ResultStatus.Invalid);
        PublishCheckErrors.Of(stopped).ShouldHaveSingleItem().Rule.ShouldBe("image-alt");
        _fixture.Checks.Requests.Last().Cultures.ShouldBe(["ar"]);

        (await ReleaseAsync(post, "ar", Reason)).Status.ShouldBe(ResultStatus.Forbidden);

        _fixture.Allow(ContentPermissions.PublishOverride);
        var live = await ReleaseAsync(post, "ar", Reason);

        live.IsSuccess.ShouldBeTrue();
        live.Value.HeldTranslations.ShouldBeEmpty();
        LiveTitle(post, "ar").ShouldBe("عنوان");
        post.History.Single(e => e.Action == Post.ChecksOverriddenAction).Detail
            .ShouldBe($"{Reason} | language: ar | blocks: seo:image-alt");
        post.History.Last().Action.ShouldBe("translation published");
    }

    [Fact]
    public async Task OnlyAHeldLanguageIsPublishedApart()
    {
        var post = Published();
        await TranslateAsync(post, "ar", "عنوان");

        (await ReleaseAsync(post, "ar")).Status.ShouldBe(ResultStatus.Conflict);
    }

    [Fact]
    public async Task TheNextPublicationPutsEveryLanguageLive()
    {
        var post = Published();
        _fixture.Checks.Answers.Add(FakePublishChecks.Blocking());
        await TranslateAsync(post, "ar", "عنوان");

        post.EditByDesk(PostBuilder.Desk, "A new title", "A body", _fixture.Clock.Now);
        post.Publish(PostBuilder.Desk, _fixture.Clock.Now, urlPrefix: "news"); // a publish, gated as a whole

        post.HeldTranslations.ShouldBeEmpty();
        LiveTitle(post, "ar").ShouldBe("عنوان");
    }

    [Fact]
    public async Task ADraftsTranslationIsNotAskedAbout()
    {
        var post = WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "A title", "A body", _fixture.Clock.Now, PostKinds.News), 7);
        _fixture.Stored(post);

        (await TranslateAsync(post, "ar", "عنوان")).IsSuccess.ShouldBeTrue();

        _fixture.Checks.Requests.ShouldBeEmpty();
        post.HeldTranslations.ShouldBeEmpty();
    }
}
