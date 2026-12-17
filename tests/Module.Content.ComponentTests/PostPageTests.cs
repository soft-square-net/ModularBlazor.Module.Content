using System.Net;
using System.Text.Json;
using soft.square.net.Module.Content.Pages;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>
/// The post page (<c>/contents/posts/{id}</c>): it reads the post with its kinds, categories and presses, shows its facts and
/// its editable title and body, and saves them with the version it shows.
/// </summary>
public sealed class PostPageTests : ContentPageHost
{
    public PostPageTests() => Dialogs.IsAvailable(Arg.Any<string>()).Returns(true);

    private IRenderedComponent<PostPage> Open()
    {
        var page = Render<PostPage>(p => p.Add(x => x.Id, PostId));
        page.WaitForAssertion(() => page.Find("#ct-edit-title"));
        return page;
    }

    [Fact]
    public void It_loads_the_post_and_shows_its_facts_and_values()
    {
        ServePost(Post());

        var page = Open();

        page.Find("#ct-edit-title").GetAttribute("value").ShouldBe("Rain in Cairo");
        page.Find("#ct-edit-body").GetAttribute("value").ShouldBe("First rain of the season.");
        // The kind, press and category by name (not their keys), and the version every step sends.
        page.Find(".ct-header .ct-muted").TextContent.Trim().ShouldBe("#7 · News article · Daily Press / Weather · version 3");
        page.Find(".ct-state strong").TextContent.ShouldBe("Draft");
        page.WaitForAssertion(() => page.Markup.ShouldContain("Mona Owner")); // the owner by name, read after the first render
        page.FindAll("h2").Select(h => h.TextContent).ShouldContain("News article values");
        page.FindAll("button").Select(b => b.TextContent).ShouldContain("Edit values");
        page.FindAll("[role=alert]").ShouldBeEmpty();

        // Plus the field version of its values, to tell the ones the field no longer has.
        page.WaitForAssertion(() => Api.Calls.Select(c => c.Path).ShouldBe(
            ["api/content/kinds", "api/content/categories", "api/content/presses", $"api/content/posts/{PostId}",
                "api/dynamicfields/fields/news.article/versions/2"], ignoreOrder: true));
    }

    [Fact]
    public void Save_sends_the_title_and_body_with_the_version_shown_and_shows_the_saved_post()
    {
        ServePost(Post());
        Api.Answer(HttpMethod.Put, $"api/content/posts/{PostId}", request => FakeContentApi.Ok(Post(p =>
        {
            p.Version = 4;
            p.Title = "Heavy rain in Cairo";
        })));
        var page = Open();

        page.Find("#ct-edit-title").Change("  Heavy rain in Cairo ");
        page.Find("#ct-edit-body").Change("Streets flooded.");
        page.FindAll("form").Single(f => f.QuerySelector("#ct-edit-title") is not null).Submit();

        page.WaitForAssertion(() => page.Find(".ct-header .ct-muted").TextContent.ShouldEndWith("version 4"));
        using var sent = JsonDocument.Parse(Api.BodiesOf(HttpMethod.Put, $"api/content/posts/{PostId}").Single()!);
        sent.RootElement.GetProperty("version").GetInt32().ShouldBe(3);
        sent.RootElement.GetProperty("title").GetString().ShouldBe("Heavy rain in Cairo"); // trimmed
        sent.RootElement.GetProperty("body").GetString().ShouldBe("Streets flooded.");
        page.Find("#ct-edit-title").GetAttribute("value").ShouldBe("Heavy rain in Cairo");
        page.FindAll("[role=alert]").ShouldBeEmpty();
    }

    [Fact]
    public void A_refused_save_shows_why_and_keeps_what_was_typed()
    {
        ServePost(Post());
        Api.Answer(HttpMethod.Put, $"api/content/posts/{PostId}", _ => FakeContentApi.Problem(HttpStatusCode.Conflict,
            new { title = "Conflict", status = 409, detail = "The post changed meanwhile: it is at version 4, not 3." }));
        var page = Open();

        page.Find("#ct-edit-title").Change("Heavy rain in Cairo");
        page.FindAll("form").Single(f => f.QuerySelector("#ct-edit-title") is not null).Submit();

        page.WaitForAssertion(() => page.Find("p[role=alert]").TextContent
            .ShouldBe("409: The post changed meanwhile: it is at version 4, not 3."));
        page.Find("#ct-edit-title").GetAttribute("value").ShouldBe("Heavy rain in Cairo");
        page.Find(".ct-header .ct-muted").TextContent.ShouldEndWith("version 3");
    }

    [Fact]
    public void Without_the_edit_permission_the_title_and_body_are_read_only()
    {
        ServePost(Post(p => p.Actions = new PostActions()));

        var page = Open();

        page.FindAll("fieldset.ct-readonly").ShouldAllBe(f => f.HasAttribute("disabled"));
        page.FindAll("button").Select(b => b.TextContent).ShouldNotContain("Save");
        page.FindAll("button").Select(b => b.TextContent).ShouldNotContain("Edit values");
        page.Markup.ShouldContain("You cannot edit the values of this post now.");
    }

    [Fact]
    public void Without_DynamicFields_the_values_cannot_be_edited_and_the_page_says_why()
    {
        Dialogs.IsAvailable(Arg.Any<string>()).Returns(false);
        ServePost(Post());

        var page = Open();

        page.FindAll("button").Select(b => b.TextContent).ShouldNotContain("Edit values");
        page.Markup.ShouldContain("Editing the values needs the Dynamic Fields module (its edit-content dialog).");
    }

    [Fact]
    public void A_post_that_cannot_be_read_shows_the_reason()
    {
        ServePost(Post());
        Api.Answer(HttpMethod.Get, $"api/content/posts/{PostId}", _ => new HttpResponseMessage(HttpStatusCode.NotFound));

        var page = Render<PostPage>(p => p.Add(x => x.Id, PostId));

        page.WaitForAssertion(() => page.Find("p[role=alert]").TextContent.ShouldBe("404: not found, or not visible to you."));
        page.FindAll("#ct-edit-title").ShouldBeEmpty();
    }
}
