using soft.square.net.Module.Content.Pages;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>The comments on a post's blocks: threads by block, replies, resolving, and the open count.</summary>
public sealed class PostCommentsTests : ContentPageHost
{
    private static readonly Guid One = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Two = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid Three = Guid.Parse("33333333-3333-3333-3333-333333333333");

    public PostCommentsTests()
    {
        UseCulture("en");
        Dialogs.IsAvailable(Arg.Any<string>()).Returns(true);
    }

    private static PostCommentDto Comment(Guid id, string node, string text, Guid? parent = null, bool resolved = false) => new()
    {
        Id = id, PostId = 7, NodeId = node, ParentId = parent, Author = "alice", Text = text,
        CreatedAt = DateTimeOffset.Parse("2026-12-28T08:00:00Z"), ResolvedAt = resolved ? DateTimeOffset.Parse("2026-12-28T09:00:00Z") : null,
        ResolvedBy = resolved ? "bob" : null,
    };

    private IRenderedComponent<PostPage> Open(params PostCommentDto[] comments)
    {
        ServePost(Post());
        Api.Answer(HttpMethod.Get, $"api/content/posts/{PostId}/comments", _ => FakeContentApi.Ok(comments));
        var page = Render<PostPage>(p => p.Add(x => x.Id, PostId));
        page.WaitForAssertion(() => page.Find("#ct-comment-block"));
        return page;
    }

    [Fact]
    public void Open_threads_show_with_their_replies_and_the_open_count_and_resolved_ones_fold_away()
    {
        var page = Open(Comment(One, "$root", "Check the date"), Comment(Two, "$root", "Done", One), Comment(Three, "$root", "Old point", resolved: true));

        var threads = page.FindAll("[data-comment-thread]");
        threads.Count.ShouldBe(2);
        threads.Count(t => t.GetAttribute("data-resolved") == "false").ShouldBe(1);
        page.Find($"[data-comment-thread='{One}']").QuerySelectorAll("[data-comment]").Length.ShouldBe(2);
        page.Find("[data-open-comments]").TextContent.ShouldBe("1 open");
        page.Find(".ct-comments-resolved summary").TextContent.ShouldBe("Resolved (1)");
    }

    [Fact]
    public void A_comment_goes_to_the_chosen_block()
    {
        var page = Open();
        Api.Answer(HttpMethod.Post, $"api/content/posts/{PostId}/comments", _ => FakeContentApi.Ok(Comment(One, "$root", "Check the date")));

        page.Find("#ct-comment-text").Input("Check the date");
        page.Find(".ct-comment-new").Submit();

        page.WaitForAssertion(() => page.Find($"[data-comment-thread='{One}']"));
        var body = Api.BodiesOf(HttpMethod.Post, $"api/content/posts/{PostId}/comments").ShouldHaveSingleItem()!;
        body.ShouldContain("\"nodeId\":\"$root\"");
        body.ShouldContain("Check the date");
    }

    [Fact]
    public void A_thread_is_resolved_and_then_folds_away()
    {
        var page = Open(Comment(One, "$root", "Check the date"));
        Api.Answer(HttpMethod.Post, $"api/content/posts/{PostId}/comments/{One}/resolve", _ => FakeContentApi.Ok(Comment(One, "$root", "Check the date", resolved: true)));

        page.FindAll($"[data-comment-thread='{One}'] button").Single(b => b.TextContent == "Resolve").Click();

        page.WaitForAssertion(() => page.Find(".ct-comments-resolved summary").TextContent.ShouldBe("Resolved (1)"));
        page.FindAll("[data-open-comments]").ShouldBeEmpty();
    }
}
