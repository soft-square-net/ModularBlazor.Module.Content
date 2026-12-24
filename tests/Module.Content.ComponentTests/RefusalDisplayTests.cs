using System.Net;
using soft.square.net.Module.Content.Pages;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>
/// How the post page shows a refusal. DynamicFields' issues reach the page in a 422's <c>problems</c> list as
/// <c>{ path, message, nodeId, code, args }</c>: the server writes <c>message</c> from <c>code</c> and <c>args</c> in the
/// request's language (ar/en), and the page shows that text, never the bare code; an older DynamicFields sends no code and
/// the message alone shows the same way. Checked in English and in Arabic (the platform's default, a right-to-left UI).
/// </summary>
public sealed class RefusalDisplayTests : ContentPageHost
{
    private static readonly string ApprovePath = $"api/content/posts/{PostId}/approve";

    private static PostDetail ToApprove() => Post(p =>
    {
        p.State = PostState.InReview;
        p.Actions = new PostActions { Approve = true, Publish = true };
    });

    private static object Issue(string path, string message, string? code = null, object? args = null) =>
        new { path, message, nodeId = (string?)null, code, args };

    private IRenderedComponent<PostPage> ClickAfterLoad(string button)
    {
        var page = Render<PostPage>(p => p.Add(x => x.Id, PostId));
        page.WaitForAssertion(() => page.FindAll("button").Single(b => b.TextContent == button));
        page.FindAll("button").Single(b => b.TextContent == button).Click();
        return page;
    }

    private static string Alert(IRenderedComponent<PostPage> page)
    {
        var text = "";
        page.WaitForAssertion(() => text = page.Find("p[role=alert]").TextContent);
        return text;
    }

    [Fact]
    public void DynamicFields_issues_show_their_translated_message_after_the_title_never_the_code()
    {
        ServePost(ToApprove());
        Api.Answer(HttpMethod.Post, ApprovePath, _ => FakeContentApi.Problem(HttpStatusCode.UnprocessableEntity, new
        {
            title = "The content is not valid.",
            status = 422,
            problems = new[]
            {
                Issue("/headline", "Headline is required.", "required", new Dictionary<string, string> { ["field"] = "headline" }),
                Issue("/summary", "Summary is longer than 200 characters.", "max-length",
                    new Dictionary<string, string> { ["field"] = "summary", ["max"] = "200" }),
            },
        }));

        var page = ClickAfterLoad("Approve");

        Alert(page).ShouldBe(
            "422: The content is not valid. · /headline Headline is required. · /summary Summary is longer than 200 characters.");
        Alert(page).ShouldNotContain("max-length");
        page.Find(".ct-state strong").TextContent.ShouldBe("In review"); // nothing changed
    }

    [Fact]
    public void Issues_of_an_older_DynamicFields_without_a_code_fall_back_to_their_message()
    {
        ServePost(ToApprove());
        Api.Answer(HttpMethod.Post, ApprovePath, _ => FakeContentApi.Problem(HttpStatusCode.UnprocessableEntity, new
        {
            title = "The content is not valid.",
            status = 422,
            problems = new[] { new { path = "/headline", message = "Headline is required.", nodeId = (string?)null } },
        }));

        var page = ClickAfterLoad("Approve");

        Alert(page).ShouldBe("422: The content is not valid. · /headline Headline is required.");
    }

    [Fact]
    public void Only_the_first_five_issues_are_listed()
    {
        ServePost(ToApprove());
        Api.Answer(HttpMethod.Post, ApprovePath, _ => FakeContentApi.Problem(HttpStatusCode.UnprocessableEntity, new
        {
            title = "The content is not valid.",
            status = 422,
            problems = Enumerable.Range(1, 7).Select(i => Issue($"/items/{i}", $"Item {i} is empty.", "required")).ToArray(),
        }));

        var page = ClickAfterLoad("Approve");

        Alert(page).ShouldEndWith("/items/5 Item 5 is empty.");
        Alert(page).ShouldNotContain("Item 6");
    }

    [Fact]
    public void In_Arabic_the_page_and_the_refusal_are_in_Arabic()
    {
        UseCulture("ar");
        ServePost(ToApprove());
        // DynamicFields and Content answer in the request's language: the message is already Arabic, the path stays as is.
        Api.Answer(HttpMethod.Post, ApprovePath, _ => FakeContentApi.Problem(HttpStatusCode.UnprocessableEntity, new
        {
            title = "المحتوى غير صالح.",
            status = 422,
            problems = new[]
            {
                Issue("/headline", "العنوان الرئيسي مطلوب.", "required", new Dictionary<string, string> { ["field"] = "headline" }),
            },
        }));

        var page = ClickAfterLoad("اعتماد"); // "Approve"

        Alert(page).ShouldBe("422: المحتوى غير صالح. · /headline العنوان الرئيسي مطلوب.");
        Alert(page).ShouldNotContain("required");
        // The page's own texts are the module's Arabic ones.
        page.Find(".ct-header .ct-muted").TextContent.ShouldEndWith("النسخة 3");
        page.Find(".ct-header .ct-muted").TextContent.ShouldContain("الطقس"); // the category's Arabic name
        page.Find(".ct-state strong").TextContent.ShouldBe("قيد المراجعة");
    }

    [Fact]
    public void In_Arabic_the_publish_checks_list_their_findings_in_Arabic_each_with_its_own_direction()
    {
        UseCulture("ar");
        ServePost(ToApprove());
        Api.Answer(HttpMethod.Post, $"api/content/posts/{PostId}/publish", _ => FakeContentApi.Problem(HttpStatusCode.UnprocessableEntity, new
        {
            title = "أوقفت فحوص النشر النشر.",
            status = 422,
            checks = new[]
            {
                new { module = "seo", check = "seo", rule = "image-alt", level = "blocks", message = "الصورة بلا نص بديل.", fix = (string?)null },
                new { module = "seo", check = "seo", rule = "title-length", level = "warning", message = "Title is short.", fix = (string?)"Add words." },
            },
        }));

        var page = ClickAfterLoad("نشر الآن"); // "Publish now"

        page.WaitForAssertion(() => page.Find(".ct-checks"));
        page.Find("#ct-checks-title").TextContent.Trim().ShouldBe("أوقفت فحوص النشر النشر.");
        var findings = page.FindAll(".ct-checks-list li");
        findings.Count.ShouldBe(2);
        findings[0].QuerySelector(".ct-chip")!.TextContent.ShouldBe("يمنع النشر");
        findings[1].QuerySelector(".ct-chip")!.TextContent.ShouldBe("تنبيه");
        // Each message takes the direction of its own text in the right-to-left page (an English one stays left-to-right).
        var messages = page.FindAll(".ct-checks-list li span[dir=auto]");
        messages.Select(m => m.TextContent).ShouldBe(["الصورة بلا نص بديل.", "Title is short."]);
        findings[0].TextContent.ShouldContain("(seo: image-alt)");
    }

    [Fact]
    public void In_Arabic_a_refused_values_save_reopens_the_dialog_with_the_refusal_in_Arabic()
    {
        UseCulture("ar");
        const string editContent = "Module.DynamicFields/edit-content";
        Dialogs.IsAvailable(editContent).Returns(true);
        var options = new List<DialogOptions?>();
        Dialogs.ShowAsync(editContent, Arg.Any<object?>(), Arg.Do<DialogOptions?>(options.Add), Arg.Any<CancellationToken>())
            .Returns(DialogResult.Ok(new { version = 2, content = new { headline = "مطر", summary = "شوارع مبتلة." }, style = new { } }), DialogResult.Cancel());
        ServePost(Post());
        Api.Answer(HttpMethod.Put, $"api/content/posts/{PostId}/root", _ => FakeContentApi.Problem(HttpStatusCode.Conflict,
            new { title = "تعارض", status = 409, detail = "المنشور قيد المراجعة." }));

        var page = ClickAfterLoad("تعديل المحتوى"); // "Edit values"

        page.WaitForAssertion(() => options.Count.ShouldBe(2));
        options[1]!.Title.ShouldBe("لم يُحفظ: 409: المنشور قيد المراجعة.");
        Alert(page).ShouldBe("409: المنشور قيد المراجعة.");
    }
}
