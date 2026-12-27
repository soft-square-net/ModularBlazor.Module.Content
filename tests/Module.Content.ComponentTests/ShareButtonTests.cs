using System.Text.Json;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.Module.Content.Pages;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>A published post offers "Share" when the Social module's share dialog is installed, and opens it on the post's public id.</summary>
public sealed class ShareButtonTests : ContentPageHost
{
    private const string ShareDialog = "Module.Social/share";

    public ShareButtonTests() => UseCulture("en");

    private IRenderedComponent<PostPage> Open()
    {
        var page = Render<PostPage>(p => p.Add(x => x.Id, PostId));
        page.WaitForAssertion(() => page.Find("#ct-edit-title"));
        return page;
    }

    [Fact]
    public void A_published_post_can_be_shared_and_the_dialog_gets_its_public_id()
    {
        Dialogs.IsAvailable(Arg.Any<string>()).Returns(true);
        ServePost(Post(p => { p.State = PostState.Published; p.PublicId = "abc123"; }));
        object? sent = null;
        Dialogs.ShowAsync(ShareDialog, Arg.Do<object?>(o => sent = o), Arg.Any<DialogOptions?>(), Arg.Any<CancellationToken>())
            .Returns(DialogResult.Cancel());
        var page = Open();

        page.Find("button[data-share]").Click();

        page.WaitForAssertion(() => sent.ShouldNotBeNull());
        JsonSerializer.SerializeToElement(sent).GetProperty("storyId").GetString().ShouldBe("abc123");
    }

    [Fact]
    public void Without_the_social_dialog_or_before_publication_there_is_no_share_button()
    {
        Dialogs.IsAvailable(Arg.Any<string>()).Returns(true);
        Dialogs.IsAvailable(ShareDialog).Returns(false);
        ServePost(Post(p => p.State = PostState.Published));
        Open().FindAll("button[data-share]").ShouldBeEmpty();

        Dialogs.IsAvailable(ShareDialog).Returns(true);
        ServePost(Post(p => p.State = PostState.Draft));
        Open().FindAll("button[data-share]").ShouldBeEmpty();
    }
}
