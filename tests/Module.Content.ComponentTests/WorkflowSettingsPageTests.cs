using soft.square.net.Module.Content.Pages;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>The workflow settings page: the switch, a press's processing time, and a content's force-unlock.</summary>
public sealed class WorkflowSettingsPageTests : ContentPageHost
{
    private const string SwitchPath = "api/content/workflow-settings";

    private void Serve(bool commandsOnly)
    {
        Api.Answer(HttpMethod.Get, SwitchPath, _ => FakeContentApi.Ok(new WorkflowSettingsDto { CommandsOnly = commandsOnly }));
        Api.Answer(HttpMethod.Get, "api/content/presses", _ => FakeContentApi.Ok(new[] { new PressDto { Id = "p1", Name = "Daily Press" } }));
        Api.Answer(HttpMethod.Get, "api/content/presses/p1/processing-times",
            _ => FakeContentApi.Ok(new ProcessingTimesDto { PressId = "p1", PressMinutes = 90, Sections = [] }));
    }

    private IRenderedComponent<WorkflowSettings> Open()
    {
        var page = Render<WorkflowSettings>();
        page.WaitForAssertion(() => page.Find(".ct-wf-press-minutes"));
        return page;
    }

    [Fact]
    public void WhileTheSwitchIsOffThePageSaysSoAndTurningItOnSendsTheSetting()
    {
        Serve(commandsOnly: false);
        Api.Answer(HttpMethod.Put, SwitchPath, _ => FakeContentApi.Ok(new WorkflowSettingsDto { CommandsOnly = true }));
        var page = Open();

        page.Find("#ct-wf-off-note").ShouldNotBeNull();
        page.Find("#ct-wf-toggle").Click();

        page.WaitForAssertion(() => Api.BodiesOf(HttpMethod.Put, SwitchPath).ShouldHaveSingleItem());
        using var sent = System.Text.Json.JsonDocument.Parse(Api.BodiesOf(HttpMethod.Put, SwitchPath).Single()!);
        sent.RootElement.GetProperty("commandsOnly").GetBoolean().ShouldBeTrue();
        page.WaitForAssertion(() => page.FindAll("#ct-wf-off-note").Count.ShouldBe(0));
    }

    [Fact]
    public void ThePressTimeShowsAndSavingSendsTheMinutes()
    {
        Serve(commandsOnly: true);
        const string path = "api/content/presses/p1/processing-time";
        Api.Answer(HttpMethod.Put, path, _ => new HttpResponseMessage(System.Net.HttpStatusCode.NoContent));
        var page = Open();

        page.Find(".ct-wf-press-minutes").GetAttribute("value").ShouldBe("90");
        page.Find(".ct-wf-press-minutes").Input("120");
        page.Find(".ct-wf-press form").Submit();

        page.WaitForAssertion(() => Api.BodiesOf(HttpMethod.Put, path).ShouldHaveSingleItem());
        using var sent = System.Text.Json.JsonDocument.Parse(Api.BodiesOf(HttpMethod.Put, path).Single()!);
        sent.RootElement.GetProperty("minutes").GetInt32().ShouldBe(120);
    }

    [Fact]
    public void SavingABoxNobodyTypedInKeepsItsMinutes()
    {
        Serve(commandsOnly: true);
        const string path = "api/content/presses/p1/processing-time";
        Api.Answer(HttpMethod.Put, path, _ => new HttpResponseMessage(System.Net.HttpStatusCode.NoContent));
        var page = Open();

        page.Find(".ct-wf-press form").Submit();

        page.WaitForAssertion(() => Api.BodiesOf(HttpMethod.Put, path).ShouldHaveSingleItem());
        using var sent = System.Text.Json.JsonDocument.Parse(Api.BodiesOf(HttpMethod.Put, path).Single()!);
        sent.RootElement.GetProperty("minutes").GetInt32().ShouldBe(90);
    }

    [Fact]
    public void FreeingAContentNeedsAnIdAndAReason()
    {
        Serve(commandsOnly: true);
        var id = Guid.NewGuid();
        var path = $"api/content/contents/{id}/lock/force";
        Api.Answer(HttpMethod.Post, path, _ => FakeContentApi.Ok(new ContentLockState()));
        var page = Open();

        page.Find("#ct-wf-unlock-go").HasAttribute("disabled").ShouldBeTrue();
        page.Find("#ct-wf-unlock-id").Input(id.ToString());
        page.Find("#ct-wf-unlock-go").HasAttribute("disabled").ShouldBeTrue();
        page.Find("#ct-wf-unlock-reason").Input("holder is away");
        page.Find("#ct-wf-unlock-go").HasAttribute("disabled").ShouldBeFalse();
        page.Find("#ct-wf-unlock form").Submit();

        page.WaitForAssertion(() => Api.BodiesOf(HttpMethod.Post, path).ShouldHaveSingleItem());
        using var sent = System.Text.Json.JsonDocument.Parse(Api.BodiesOf(HttpMethod.Post, path).Single()!);
        sent.RootElement.GetProperty("reason").GetString().ShouldBe("holder is away");
    }
}
