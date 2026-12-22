using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.Module.Content.Pages;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>
/// Another module's page may send the writer to Content with a post to make (<c>newKind</c>, <c>newTitle</c>) and ask for a way
/// back (<c>returnTo</c>): the form opens filled in, the draft is opened with the same <c>returnTo</c>, and its page offers the
/// way back with the post's public id. Only a path of the app is ever followed.
/// </summary>
public sealed class ReturnToTests : ContentPageHost
{
    public ReturnToTests()
    {
        UseCulture("en");
        Dialogs.IsAvailable(Arg.Any<string>()).Returns(true);
        Api.Answer(HttpMethod.Get, "api/content/kinds", _ => FakeContentApi.Ok(new[]
        {
            new PostKindInfo { Key = "post.article", Title = "Article", UrlPrefix = "posts" },
            new PostKindInfo { Key = "post.match-report", Title = "Match report", UrlPrefix = "match-reports" }
        }));
        Api.Answer(HttpMethod.Get, "api/content/pipeline", _ => FakeContentApi.Ok(new PipelineInfo()));
        Api.Answer(HttpMethod.Get, "api/content/categories", _ => FakeContentApi.Ok(Array.Empty<CategoryDto>()));
        Api.Answer(HttpMethod.Get, "api/content/presses", _ => FakeContentApi.Ok(Array.Empty<PressDto>()));
        Api.Answer(HttpMethod.Get, "api/content/posts", _ => FakeContentApi.Ok(Array.Empty<PostSummary>()));
    }

    /// <summary>The page is opened at an address with this query, as a link from another module does.</summary>
    private void OpenAt(string query) => Services.GetRequiredService<NavigationManager>().NavigateTo("/page?" + query);

    private static string? BackHref(IRenderedComponent<PostPage> page) =>
        page.FindAll("a.ct-back-to").FirstOrDefault()?.GetAttribute("href");

    [Fact]
    public void A_post_opened_with_a_return_path_offers_the_way_back_with_its_public_id()
    {
        ServePost(Post());

        OpenAt("returnTo=" + Uri.EscapeDataString("tournaments/8/results"));
        var page = Render<PostPage>(p => p.Add(x => x.Id, PostId));

        page.WaitForAssertion(() => BackHref(page).ShouldBe("tournaments/8/results?report=p7"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://evil.example/x")]
    [InlineData("//evil.example/x")]
    [InlineData("javascript:alert(1)")]
    public void Without_a_path_of_the_app_there_is_no_way_back(string? returnTo)
    {
        ServePost(Post());

        OpenAt(returnTo is null ? "x=1" : "returnTo=" + Uri.EscapeDataString(returnTo));
        var page = Render<PostPage>(p => p.Add(x => x.Id, PostId));

        page.WaitForAssertion(() => page.FindAll("span.ct-chip").ShouldNotBeEmpty());
        page.FindAll("a.ct-back-to").ShouldBeEmpty();
    }

    [Fact]
    public void The_new_post_form_opens_with_the_kind_and_title_asked_for_and_ignores_a_kind_the_tenant_does_not_offer()
    {
        OpenAt("newKind=post.match-report&newTitle=" + Uri.EscapeDataString("Masry 2-1 Pyramids"));
        var page = Render<Contents>();

        page.WaitForAssertion(() => page.Find("#ct-title").GetAttribute("value").ShouldBe("Masry 2-1 Pyramids"));
        page.Find("#ct-kind").GetAttribute("value").ShouldBe("post.match-report");

        OpenAt("newKind=post.unknown&newTitle=x");
        var other = Render<Contents>();
        other.WaitForAssertion(() => other.Find("#ct-title").GetAttribute("value").ShouldBe("x"));
        other.Find("#ct-kind").GetAttribute("value").ShouldBe("post.article");
    }
}
