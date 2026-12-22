using soft.square.net.Module.Content.Pages;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>
/// A content with no text gets the title "{field key} {node id}" from the API ("block.body body"). The post page's
/// link names it by its block instead ("Body"); a content with a real title keeps it.
/// </summary>
public sealed class BodyLinkNameTests : ContentPageHost
{
    private static readonly Guid Body = Guid.Parse("00000000-0000-0000-0000-0000000000b0");
    private static readonly Guid Quote = Guid.Parse("00000000-0000-0000-0000-0000000000a1");

    public BodyLinkNameTests() => Dialogs.IsAvailable(Arg.Any<string>()).Returns(true);

    private static PostContentDto Item(Guid id, int order, string field, string nodeId, string title, Guid? parent) => new()
    {
        ContentId = id, Order = order, NodeId = nodeId, FieldKey = field, FieldVersion = 1, Stage = "in-progress",
        Revision = 1, Version = 1, Title = title, Parent = parent
    };

    private IRenderedComponent<PostPage> Open()
    {
        ServePost(Post(p => p.Contents =
        [
            Item(Body, 0, "block.body", "body", "block.body body", null),
            Item(Quote, 1, "block.quote", "q1", "Words of the day", Body),
        ]));
        var page = Render<PostPage>(p => p.Add(x => x.Id, PostId));
        page.WaitForAssertion(() => page.FindAll(".ct-outline-row").Count.ShouldBe(2));
        return page;
    }

    [Fact]
    public void A_body_without_text_is_linked_by_its_block_name_not_by_its_key()
    {
        UseCulture("en");

        var page = Open();

        var links = page.FindAll(".ct-item-title a").Select(a => a.TextContent.Trim()).ToList();
        links.ShouldBe(["Body", "Words of the day"]);
    }

    [Fact]
    public void The_block_name_is_in_the_UI_language()
    {
        UseCulture("ar");

        var page = Open();

        page.FindAll(".ct-item-title a")[0].TextContent.Trim().ShouldBe("المتن");
    }
}
