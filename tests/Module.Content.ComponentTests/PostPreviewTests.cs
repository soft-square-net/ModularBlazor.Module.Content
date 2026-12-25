using System.Net;
using System.Text;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.Module.Content.Pages;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>The content page's and the post page's "Preview" open the post's preview in a dialog, which renders the working copy.</summary>
public sealed class PostPreviewTests : ContentPageHost
{
    private static readonly Guid ItemId = Guid.Parse("1b0c3a4e-2f7d-4c1e-9a55-0d2b8e6f7a10");
    private readonly List<string> _queries = [];
    private readonly IDialogReference _dialog = Substitute.For<IDialogReference>();

    private void ServeItem(string? originPostId)
    {
        ServePost(Post());
        Api.Answer(HttpMethod.Get, "api/content/pipeline", _ => FakeContentApi.Ok(new PipelineInfo()));
        Api.Answer(HttpMethod.Get, $"api/content/contents/{ItemId:D}", _ => FakeContentApi.Ok(new ContentDetail
        {
            Id = ItemId, NodeId = "p1", FieldKey = "block.paragraph", FieldVersion = 1, PostKind = "post.news", PressId = "press-1",
            CategoryId = "cat-1", CreatedBy = "u-owner", Stage = "in-progress", Revision = 1, Version = 1, Title = "A paragraph",
            OriginPostId = originPostId,
            Values = new PostNode { NodeId = "p1", SchemaId = "block.paragraph", SchemaVersion = 1, Content = Json(new { }), Style = Json(new { }) },
        }));
    }

    private void ServeRender(Func<HttpResponseMessage>? answer = null) =>
        Api.Answer(HttpMethod.Get, $"api/content/posts/{PostId}/render", request =>
        {
            _queries.Add(request.RequestUri!.Query);
            return answer?.Invoke() ?? new(HttpStatusCode.OK) { Content = new StringContent("<h1>Rain</h1>", Encoding.UTF8, "text/html") };
        });

    private IRenderedComponent<PreviewPostDialog> OpenDialog()
    {
        _dialog.GetParameters<PreviewPostDialog.PreviewPostParameters>().Returns(new PreviewPostDialog.PreviewPostParameters(PostId));
        return Render<PreviewPostDialog>(p => p.AddCascadingValue(_dialog));
    }

    private static AngleSharp.Dom.IElement? PreviewButton(IRenderedComponent<ContentItemPage> page) =>
        page.FindAll(".ct-header button").FirstOrDefault(b => b.TextContent.Trim() == "Preview");

    [Theory]
    [InlineData("7", null, 7)]
    [InlineData("7", 12, 12)]
    public void The_content_page_previews_the_post_it_leads_back_to(string origin, int? from, int expected)
    {
        ServeItem(origin);
        object? sent = null;
        Dialogs.ShowAsync(PreviewPostDialog.DialogId, Arg.Do<object?>(p => sent = p), Arg.Any<DialogOptions?>(), Arg.Any<CancellationToken>())
            .Returns(DialogResult.Cancel());
        if (from is not null) Services.GetRequiredService<NavigationManager>().NavigateTo($"contents/items/{ItemId:D}?post={from}");
        var page = Render<ContentItemPage>(p => p.Add(x => x.Id, ItemId));
        page.WaitForAssertion(() => PreviewButton(page).ShouldNotBeNull());

        PreviewButton(page)!.Click();

        sent.ShouldBe(new PreviewPostDialog.PreviewPostParameters(expected));
    }

    [Fact]
    public void A_content_without_a_post_has_no_preview()
    {
        ServeItem(null);

        var page = Render<ContentItemPage>(p => p.Add(x => x.Id, ItemId));

        page.WaitForAssertion(() => page.Markup.ShouldContain("version 1"));
        PreviewButton(page).ShouldBeNull();
    }

    [Fact]
    public void The_dialog_renders_the_post_at_once_and_with_every_choice()
    {
        ServePost(Post(p => p.Translations = [new PostTranslation { Language = "en" }]));
        ServeRender();

        var dialog = OpenDialog();
        dialog.WaitForAssertion(() => dialog.Find("iframe").GetAttribute("srcdoc").ShouldBe("<h1>Rain</h1>"));
        dialog.Find("iframe").GetAttribute("sandbox").ShouldBe("allow-same-origin");
        dialog.Find("h2").TextContent.ShouldBe("Rain in Cairo");

        dialog.Find("#ct-preview-dialog-device").Change("mobile");
        dialog.WaitForAssertion(() => dialog.Find(".ct-preview-frame").GetAttribute("data-device").ShouldBe("mobile"));
        dialog.Find("#ct-preview-dialog-language").Change("en");

        dialog.WaitForAssertion(() => _queries.ShouldBe(["?device=default", "?device=mobile", "?device=mobile&culture=en"]));
    }

    [Fact]
    public void The_dialog_over_the_post_page_shares_no_id_with_it()
    {
        ServePost(Post());
        ServeRender();
        var page = Render<PostPage>(p => p.Add(x => x.Id, PostId));
        page.WaitForAssertion(() => page.FindAll("#ct-preview-device").ShouldNotBeEmpty());
        var dialog = OpenDialog();
        dialog.WaitForAssertion(() => dialog.FindAll("select").Count.ShouldBe(2));

        var ids = dialog.FindAll("[id]").Select(e => e.Id).ToList();
        ids.ShouldNotBeEmpty();
        ids.Intersect(page.FindAll("[id]").Select(e => e.Id)).ShouldBeEmpty();
        dialog.FindAll("label").Select(l => l.GetAttribute("for")).ShouldBe(dialog.FindAll("select").Select(e => e.Id));
    }

    [Fact]
    public void A_refused_preview_says_why()
    {
        ServePost(Post());
        ServeRender(() => FakeContentApi.Problem(HttpStatusCode.ServiceUnavailable, new { title = "Down", detail = "No displays now." }));

        var dialog = OpenDialog();

        dialog.WaitForAssertion(() => dialog.Find("[role=alert]").TextContent.ShouldBe("No displays now."));
        dialog.FindAll("iframe").ShouldBeEmpty();
    }

    [Fact]
    public void A_post_you_may_not_see_is_an_error_in_the_dialog()
    {
        var dialog = OpenDialog();

        dialog.WaitForAssertion(() => dialog.Find("[role=alert]").TextContent.ShouldStartWith("404"));
        dialog.FindAll("button").Single().Click();
        _dialog.Received().Cancel();
    }

    [Fact]
    public void The_post_page_previews_its_post_in_the_dialog()
    {
        ServePost(Post());
        ServeRender();
        object? sent = null;
        Dialogs.ShowAsync(PreviewPostDialog.DialogId, Arg.Do<object?>(p => sent = p), Arg.Any<DialogOptions?>(), Arg.Any<CancellationToken>())
            .Returns(DialogResult.Cancel());
        var page = Render<PostPage>(p => p.Add(x => x.Id, PostId));
        AngleSharp.Dom.IElement? Button() => page.FindAll(".ct-header button").FirstOrDefault(b => b.TextContent.Trim() == "Preview");
        page.WaitForAssertion(() => Button().ShouldNotBeNull());
        Button()!.GetAttribute("aria-haspopup").ShouldBe("dialog");

        Button()!.Click();

        sent.ShouldBe(new PreviewPostDialog.PreviewPostParameters(PostId));
        _queries.ShouldBeEmpty(); // the dialog renders it, not the page's own preview section
    }

    [Fact]
    public void A_post_that_could_not_be_read_has_no_preview_button()
    {
        var page = Render<PostPage>(p => p.Add(x => x.Id, PostId));

        page.WaitForAssertion(() => page.Find("[role=alert]").TextContent.ShouldStartWith("404"));
        page.FindAll(".ct-header button").ShouldNotContain(b => b.TextContent.Trim() == "Preview");
    }

    [Fact]
    public void The_post_page_renders_only_when_asked()
    {
        ServePost(Post());
        ServeRender();
        var page = Render<PostPage>(p => p.Add(x => x.Id, PostId));
        page.WaitForAssertion(() => page.FindAll("#ct-preview-device").ShouldNotBeEmpty());
        _queries.ShouldBeEmpty();

        page.FindAll(".ct-row-actions button").Single(b => b.TextContent.Trim() == "Preview").Click();

        page.WaitForAssertion(() => page.Find(".ct-preview-frame iframe").GetAttribute("srcdoc").ShouldBe("<h1>Rain</h1>"));
    }
}
