using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.Module.Content.Pages;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>
/// A content opened from its post leads back to that post: the post page's links carry <c>?post=</c>, and the content
/// page offers "Back to the post" (else to the post the content was made in, as when opened from My Work).
/// </summary>
public sealed class BackToPostTests : ContentPageHost
{
    private static readonly Guid ItemId = Guid.Parse("1b0c3a4e-2f7d-4c1e-9a55-0d2b8e6f7a10");

    public BackToPostTests()
    {
        UseCulture("en");
        Dialogs.IsAvailable(Arg.Any<string>()).Returns(true);
        Api.Answer(HttpMethod.Get, "api/content/kinds", _ => FakeContentApi.Ok(Array.Empty<PostKindInfo>()));
        Api.Answer(HttpMethod.Get, "api/content/pipeline", _ => FakeContentApi.Ok(new PipelineInfo()));
        Api.Answer(HttpMethod.Get, "api/content/categories", _ => FakeContentApi.Ok(Array.Empty<CategoryDto>()));
        Api.Answer(HttpMethod.Get, "api/content/presses", _ => FakeContentApi.Ok(Array.Empty<PressDto>()));
    }

    private void ServeItem(string? originPostId) =>
        Api.Answer(HttpMethod.Get, $"api/content/contents/{ItemId:D}", _ => FakeContentApi.Ok(new ContentDetail
        {
            Id = ItemId, NodeId = "p1", FieldKey = "block.paragraph", FieldVersion = 1, PostKind = "post.news", PressId = "press-1",
            CategoryId = "cat-1", CreatedBy = "u-owner", Stage = "in-progress", Revision = 1, Version = 1, Title = "A paragraph",
            OriginPostId = originPostId,
            Values = new PostNode { NodeId = "p1", SchemaId = "block.paragraph", SchemaVersion = 1, Content = Json(new { }), Style = Json(new { }) },
        }));

    private static string? BackHref(IRenderedComponent<ContentItemPage> page) =>
        page.FindAll("a.ct-back").FirstOrDefault(a => a.TextContent.Contains("Back to the post", StringComparison.Ordinal))?.GetAttribute("href");

    [Fact]
    public void The_post_page_links_its_contents_with_itself()
    {
        ServePost(Post(p => p.Contents =
        [
            new PostContentDto
            {
                ContentId = ItemId, Order = 0, NodeId = "p1", FieldKey = "block.paragraph", FieldVersion = 1, Stage = "in-progress",
                Revision = 1, Version = 1, Title = "A paragraph"
            }
        ]));

        var page = Render<PostPage>(p => p.Add(x => x.Id, PostId));

        page.WaitForAssertion(() => page.FindAll($"a[href='contents/items/{ItemId:D}?post={PostId}']").ShouldNotBeEmpty());
    }

    [Fact]
    public void Opened_from_a_post_it_leads_back_to_that_post()
    {
        ServeItem("7");

        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"contents/items/{ItemId:D}?post=12");

        var page = Render<ContentItemPage>(p => p.Add(x => x.Id, ItemId));

        page.WaitForAssertion(() => page.Markup.ShouldContain("version 1"));
        BackHref(page).ShouldBe("contents/posts/12");
        page.FindAll("a.ct-back").Select(a => a.GetAttribute("href")).ShouldContain("contents");
    }

    [Fact]
    public void Opened_elsewhere_it_leads_to_the_post_it_was_made_in()
    {
        ServeItem("7");

        var page = Render<ContentItemPage>(p => p.Add(x => x.Id, ItemId));

        page.WaitForAssertion(() => page.Markup.ShouldContain("version 1"));
        BackHref(page).ShouldBe("contents/posts/7");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-post")]
    public void Without_a_post_there_is_no_back_link(string? origin)
    {
        ServeItem(origin);

        var page = Render<ContentItemPage>(p => p.Add(x => x.Id, ItemId));

        page.WaitForAssertion(() => page.Markup.ShouldContain("version 1"));
        BackHref(page).ShouldBeNull();
    }
}
