using soft.square.net.Module.Content.Pages;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>A draft that never went out can be deleted, after one confirmation.</summary>
public sealed class DeleteDraftTests : ContentPageHost
{
    public DeleteDraftTests() => UseCulture("en");

    private IRenderedComponent<PostPage> Open()
    {
        var page = Render<PostPage>(p => p.Add(x => x.Id, PostId));
        page.WaitForAssertion(() => page.Find("#ct-edit-title"));
        return page;
    }

    [Fact]
    public void Nobody_is_offered_a_delete_the_server_does_not_allow()
    {
        ServePost(Post());

        Open().FindAll("[data-delete]").ShouldBeEmpty();
    }

    [Fact]
    public void Confirming_deletes_the_post_at_its_version()
    {
        ServePost(Post(p => p.Actions = new PostActions { EditValues = true, SaveCategories = true, Delete = true }));
        Api.Answer(HttpMethod.Delete, $"api/content/posts/{PostId}", _ => new HttpResponseMessage(System.Net.HttpStatusCode.NoContent));
        var page = Open();

        page.Find("[data-delete]").Click();
        Api.Calls.ShouldNotContain(c => c.Method == HttpMethod.Delete); // one click asks, it does not delete
        page.Find("[data-delete-yes]").Click();

        page.WaitForAssertion(() => Api.Calls.ShouldContain(c => c.Method == HttpMethod.Delete && c.Path == $"api/content/posts/{PostId}"));
    }
}
