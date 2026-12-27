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
}
