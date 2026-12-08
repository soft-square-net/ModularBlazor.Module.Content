using System.Net;
using System.Text.Json;
using soft.square.net.Module.Content.Pages;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>
/// The post's root values ("Edit values"): DynamicFields' edit-content dialog opens on the kind's values, what it returns
/// is saved (PUT /posts/{id}/root) with the version shown, a cancel saves nothing, and a refused save opens the dialog
/// again with what was typed and the refusal in its title.
/// </summary>
public sealed class RootValuesDialogTests : ContentPageHost
{
    private const string EditContent = "Module.DynamicFields/edit-content";
    private static readonly string RootPath = $"api/content/posts/{PostId}/root";

    /// <summary>Every opening of the dialog: its parameters (as the host would send them) and options.</summary>
    private readonly List<(JsonElement Parameters, DialogOptions? Options)> _opened = [];

    public RootValuesDialogTests()
    {
        Dialogs.IsAvailable(EditContent).Returns(true);
        Dialogs.When(d => d.ShowAsync(EditContent, Arg.Any<object?>(), Arg.Any<DialogOptions?>(), Arg.Any<CancellationToken>()))
            .Do(call => _opened.Add((DialogResult.ToJson(call.ArgAt<object?>(1))!.Value, call.ArgAt<DialogOptions?>(2))));
    }

    private void DialogAnswers(params DialogResult[] answers) =>
        Dialogs.ShowAsync(EditContent, Arg.Any<object?>(), Arg.Any<DialogOptions?>(), Arg.Any<CancellationToken>())
            .Returns(answers[0], answers[1..]);

    private static DialogResult Typed(string headline) => DialogResult.Ok(new
    {
        version = 2,
        content = new { headline, summary = "Wet streets downtown." },
        style = new { tone = "urgent" },
    });

    private IRenderedComponent<PostPage> OpenAndClickEditValues()
    {
        var page = Render<PostPage>(p => p.Add(x => x.Id, PostId));
        page.WaitForAssertion(() => page.FindAll("button").Single(b => b.TextContent == "Edit values"));
        page.FindAll("button").Single(b => b.TextContent == "Edit values").Click();
        return page;
    }

    [Fact]
    public void Edit_values_opens_the_dialog_on_the_kinds_values_and_saves_what_it_returns()
    {
        ServePost(Post());
        Api.Answer(HttpMethod.Put, RootPath, _ => FakeContentApi.Ok(Post(p =>
        {
            p.Version = 4;
            p.Document.Content = Json(new { headline = "Heavy rain in Cairo", summary = "Wet streets downtown." });
        })));
        DialogAnswers(Typed("Heavy rain in Cairo"));

        var page = OpenAndClickEditValues();

        page.WaitForAssertion(() => page.Find(".ct-header .ct-muted").TextContent.ShouldEndWith("version 4"));
        var (parameters, options) = _opened.ShouldHaveSingleItem();
        options.ShouldBeNull(); // the dialog's own title and closing
        parameters.GetProperty("field").GetString().ShouldBe("news.article");
        parameters.GetProperty("version").GetInt32().ShouldBe(2);
        parameters.GetProperty("content").GetProperty("headline").GetString().ShouldBe("Rain in Cairo");
        parameters.GetProperty("postId").GetInt32().ShouldBe(PostId);

        using var sent = JsonDocument.Parse(Api.BodiesOf(HttpMethod.Put, RootPath).Single()!);
        sent.RootElement.GetProperty("version").GetInt32().ShouldBe(3); // the post's version on screen
        sent.RootElement.GetProperty("fieldVersion").GetInt32().ShouldBe(2);
        sent.RootElement.GetProperty("content").GetProperty("headline").GetString().ShouldBe("Heavy rain in Cairo");
        sent.RootElement.GetProperty("style").GetProperty("tone").GetString().ShouldBe("urgent");
        page.FindAll("[role=alert]").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("full", "full", null)]
    [InlineData("basic", "basic", null)]
    [InlineData("none", null, true)]
    [InlineData(null, null, true)]
    public void The_dialog_gets_the_callers_rich_text_right(string? right, string? level, bool? readOnly)
    {
        ServePost(Post(p => p.RichText = right));
        DialogAnswers(DialogResult.Cancel());

        OpenAndClickEditValues();

        var (parameters, _) = _opened.ShouldHaveSingleItem();
        (parameters.TryGetProperty("richTextLevel", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString() : null).ShouldBe(level);
        (parameters.TryGetProperty("richTextReadOnly", out var r) && r.ValueKind == JsonValueKind.True ? true : (bool?)null).ShouldBe(readOnly);
    }

    [Fact]
    public void Cancel_saves_nothing()
    {
        ServePost(Post());
        DialogAnswers(DialogResult.Cancel());

        var page = OpenAndClickEditValues();

        page.WaitForAssertion(() => _opened.ShouldHaveSingleItem());
        Api.Calls.ShouldNotContain(c => c.Path == RootPath);
        page.Find(".ct-header .ct-muted").TextContent.ShouldEndWith("version 3");
        page.FindAll("[role=alert]").ShouldBeEmpty();
    }

    [Fact]
    public void A_refused_save_opens_the_dialog_again_with_what_was_typed_and_why_then_saves_on_confirm()
    {
        ServePost(Post());
        var refuse = true;
        Api.Answer(HttpMethod.Put, RootPath, _ => refuse
            ? FakeContentApi.Problem(HttpStatusCode.Conflict, new { title = "Conflict", status = 409, detail = "The post is being reviewed." })
            : FakeContentApi.Ok(Post(p => p.Version = 4)));
        Dialogs.ShowAsync(EditContent, Arg.Any<object?>(), Arg.Any<DialogOptions?>(), Arg.Any<CancellationToken>())
            .Returns(_ => Typed("Heavy rain"), _ =>
            {
                refuse = false; // the user fixed what was refused and confirms again
                return Typed("Heavy rain in Cairo");
            });

        var page = OpenAndClickEditValues();

        page.WaitForAssertion(() => page.Find(".ct-header .ct-muted").TextContent.ShouldEndWith("version 4"));
        _opened.Count.ShouldBe(2);
        var (again, options) = _opened[1];
        options.ShouldNotBeNull();
        options.Title.ShouldBe("Not saved: 409: The post is being reviewed.");
        options.CloseOnOverlayClick.ShouldBe(false); // a stray click must not drop the typed values
        again.GetProperty("content").GetProperty("headline").GetString().ShouldBe("Heavy rain"); // what was typed, not the saved values
        again.GetProperty("style").GetProperty("tone").GetString().ShouldBe("urgent");

        var bodies = Api.BodiesOf(HttpMethod.Put, RootPath).Select(b => JsonDocument.Parse(b!).RootElement).ToList();
        bodies.Count.ShouldBe(2);
        bodies[1].GetProperty("content").GetProperty("headline").GetString().ShouldBe("Heavy rain in Cairo");
        page.FindAll("[role=alert]").ShouldBeEmpty();
    }

    [Fact]
    public void A_refused_save_cancelled_keeps_the_refusal_on_the_page()
    {
        ServePost(Post());
        Api.Answer(HttpMethod.Put, RootPath, _ => FakeContentApi.Problem(HttpStatusCode.Conflict,
            new { title = "Conflict", status = 409, detail = "The post is being reviewed." }));
        DialogAnswers(Typed("Heavy rain"), DialogResult.Cancel());

        var page = OpenAndClickEditValues();

        page.WaitForAssertion(() => _opened.Count.ShouldBe(2));
        Api.BodiesOf(HttpMethod.Put, RootPath).Count().ShouldBe(1);
        page.WaitForAssertion(() => page.Find("p[role=alert]").TextContent.ShouldBe("409: The post is being reviewed."));
    }

    [Fact]
    public void When_someone_else_changed_the_values_meanwhile_the_dialog_says_so_and_the_next_try_sends_the_new_version()
    {
        var reads = 0;
        ServePost(Post());
        Api.Answer(HttpMethod.Get, $"api/content/posts/{PostId}", _ => FakeContentApi.Ok(++reads == 1 ? Post() : Post(p =>
        {
            p.Version = 5;
            p.Document.Content = Json(new { headline = "Their headline", summary = "Wet streets downtown." });
        })));
        var refuse = true;
        Api.Answer(HttpMethod.Put, RootPath, _ => refuse
            ? FakeContentApi.Problem(HttpStatusCode.Conflict, new { title = "Conflict", status = 409, detail = "Changed meanwhile." })
            : FakeContentApi.Ok(Post(p => p.Version = 6)));
        Dialogs.ShowAsync(EditContent, Arg.Any<object?>(), Arg.Any<DialogOptions?>(), Arg.Any<CancellationToken>())
            .Returns(_ => Typed("Mine"), _ =>
            {
                refuse = false;
                return Typed("Mine");
            });

        var page = OpenAndClickEditValues();

        page.WaitForAssertion(() => page.Find(".ct-header .ct-muted").TextContent.ShouldEndWith("version 6"));
        _opened[1].Options!.Title.ShouldBe(
            "Not saved: 409: Changed meanwhile. Someone else changed these values meanwhile: saving again replaces theirs.");
        var versions = Api.BodiesOf(HttpMethod.Put, RootPath).Select(b => JsonDocument.Parse(b!).RootElement.GetProperty("version").GetInt32());
        versions.ShouldBe([3, 5]); // the second try sends the version read after the refusal
    }
}
