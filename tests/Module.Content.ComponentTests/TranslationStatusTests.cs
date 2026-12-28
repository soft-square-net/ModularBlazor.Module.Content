using soft.square.net.Module.Content.Pages;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>Each translation says where it stands: live, waiting for the publish checks, or saved before publication.</summary>
public sealed class TranslationStatusTests : ContentPageHost
{
    public TranslationStatusTests()
    {
        UseCulture("en");
        Dialogs.IsAvailable(Arg.Any<string>()).Returns(true);
    }

    private IRenderedComponent<PostPage> Open()
    {
        var page = Render<PostPage>(p => p.Add(x => x.Id, PostId));
        page.WaitForAssertion(() => page.Find("#ct-edit-title"));
        return page;
    }

    [Fact]
    public void A_published_post_shows_live_and_held_languages_and_a_summary()
    {
        ServePost(Post(p =>
        {
            p.State = PostState.Published;
            p.Translations = [new PostTranslation { Language = "en" }, new PostTranslation { Language = "fr" }];
            p.HeldTranslations = ["fr"];
        }));

        var page = Open();

        page.FindAll("[data-translation-status]").Select(e => e.GetAttribute("data-translation-status")).ShouldBe(["live", "held"]);
        page.Find("[data-translation-summary]").TextContent.ShouldBe("1 live · 1 waiting for the publish checks");
    }

    [Fact]
    public void Before_publication_translations_are_saved_not_published()
    {
        ServePost(Post(p => { p.State = PostState.Draft; p.Translations = [new PostTranslation { Language = "en" }]; }));

        var page = Open();

        page.Find("[data-translation-status]").GetAttribute("data-translation-status").ShouldBe("saved");
        page.Find("[data-translation-summary]").TextContent.ShouldBe("1 saved, not published");
    }

    [Fact]
    public void A_translation_made_from_text_that_changed_says_so()
    {
        ServePost(Post(p =>
        {
            p.State = PostState.Published;
            p.Translations = [new PostTranslation { Language = "en" }, new PostTranslation { Language = "fr" }];
            p.StaleTranslations = ["fr"];
        }));

        var page = Open();

        var items = page.FindAll(".ct-translations li");
        items.Count.ShouldBe(2);
        items[0].QuerySelector("[data-translation-status=stale]").ShouldBeNull();
        items[1].QuerySelector("[data-translation-status=stale]")!.TextContent.ShouldBe("Source changed");
        page.Find("[data-translation-summary]").TextContent.ShouldBe("2 live · 1 to check: the text changed after they were made");
    }

    [Fact]
    public void Languages_the_tenant_wants_and_the_post_lacks_are_listed_with_a_translate_button()
    {
        ServePost(Post(p =>
        {
            p.State = PostState.Draft;
            p.Translations = [new PostTranslation { Language = "en" }];
            p.MissingLanguages = ["fr", "de"];
            p.Actions.Translate = true;
        }));

        var page = Open();

        page.FindAll("[data-missing-language]").Select(e => e.GetAttribute("data-missing-language")).ShouldBe(["fr", "de"]);
        page.Find("[data-missing-languages]").QuerySelectorAll("button").Length.ShouldBe(2);
    }

    [Fact]
    public void Nothing_is_listed_when_no_language_is_missing()
    {
        ServePost(Post(p => p.Translations = [new PostTranslation { Language = "en" }]));

        Open().FindAll("[data-missing-languages]").ShouldBeEmpty();
    }

    [Fact]
    public void A_translation_held_for_a_time_says_when_it_goes_live_and_is_counted_apart()
    {
        ServePost(Post(p =>
        {
            p.State = PostState.Published;
            p.Translations = [new PostTranslation { Language = "en" }, new PostTranslation { Language = "fr", ReleaseAt = DateTimeOffset.Parse("2026-12-30T09:00:00Z") }];
            p.HeldTranslations = ["fr"];
        }));

        var page = Open();

        page.FindAll("[data-translation-status]").Select(e => e.GetAttribute("data-translation-status")).ShouldBe(["live", "embargo"]);
        page.Find("[data-translation-status=embargo]").TextContent.ShouldStartWith("Goes live at 2026-12-30");
        page.Find("[data-translation-summary]").TextContent.ShouldBe("1 live · 1 held until their time");
    }

    [Fact]
    public void The_hold_time_is_offered_on_a_published_post_only()
    {
        ServePost(Post(p => { p.State = PostState.Published; p.Actions.Translate = true; }));
        Open().FindAll("#ct-hold-until").Count.ShouldBe(1);
    }

    [Fact]
    public void The_hold_time_is_not_offered_before_publication()
    {
        ServePost(Post(p => p.State = PostState.Draft));
        Open().FindAll("#ct-hold-until").ShouldBeEmpty();
    }
}
