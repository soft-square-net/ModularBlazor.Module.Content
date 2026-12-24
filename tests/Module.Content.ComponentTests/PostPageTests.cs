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
            ["api/content/kinds", "api/content/kinds/settings", "api/content/categories", "api/content/presses", $"api/content/posts/{PostId}",
                "api/dynamicfields/fields/news.article/versions/2"], ignoreOrder: true));
    }

    private void ServeSteps(PostActions actions)
    {
        ServePost(Post(p => { p.State = PostState.Submitted; p.Actions = actions; }));
        void Step(string name, int version, PostState state) => Api.Answer(HttpMethod.Post, $"api/content/posts/{PostId}/{name}",
            _ => FakeContentApi.Ok(Post(p => { p.State = state; p.Version = version; p.Actions = new PostActions(); })));
        Step("accept", 4, PostState.Accepted);
        Step("assign", 5, PostState.InReview);
        Step("approve", 6, PostState.Approved);
        Step("publish", 7, PostState.Published);
    }

    private List<string> Steps() => [.. Api.Calls.Where(c => c.Method == HttpMethod.Post && c.Path.StartsWith($"api/content/posts/{PostId}/", StringComparison.Ordinal))
        .Select(c => $"{c.Path[(c.Path.LastIndexOf('/') + 1)..]} {JsonDocument.Parse(c.Body!).RootElement.GetProperty("version").GetInt32()}")];

    [Fact]
    public void One_button_takes_every_step_each_with_the_version_of_the_one_before()
    {
        ServeSteps(new PostActions { Accept = true, Assign = true, ApproveInOne = true, ApproveAndPublish = true });
        var page = Open();

        page.Find("[data-one-step] button").TextContent.Trim().ShouldBe("Approve and publish");
        page.Find("[data-one-step] button").Click();

        page.WaitForAssertion(() => Steps().ShouldBe(["accept 3", "assign 4", "approve 5", "publish 6"]));
    }

    [Fact]
    public void Who_may_not_publish_approves_in_one_step_and_a_refused_step_stops_there()
    {
        ServeSteps(new PostActions { Accept = true, Assign = true, ApproveInOne = true });
        Api.Answer(HttpMethod.Post, $"api/content/posts/{PostId}/assign", _ => FakeContentApi.Problem(HttpStatusCode.Conflict, new { detail = "No review right now." }));
        var page = Open();

        page.Find("[data-one-step] button").TextContent.Trim().ShouldBe("Approve");
        page.Find("[data-one-step] button").Click();

        page.WaitForAssertion(() => page.Find("[role=alert]").TextContent.ShouldContain("No review right now."));
        Steps().ShouldBe(["accept 3", "assign 4"]);
        page.Find(".ct-state strong").TextContent.ShouldBe("Accepted"); // where the last step that worked left it
    }

    [Fact]
    public void Without_a_step_to_save_there_is_no_one_step_button()
    {
        ServePost(Post(p => { p.State = PostState.InReview; p.Actions = new PostActions { Approve = true, ApproveInOne = true }; }));

        Open().FindAll("[data-one-step]").ShouldBeEmpty();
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
