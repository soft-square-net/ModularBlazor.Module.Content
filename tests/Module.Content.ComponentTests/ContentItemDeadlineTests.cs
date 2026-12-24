using System.Text.Json;
using soft.square.net.Module.Content.Pages;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>A task is given with its deadline, and the deadline changes or goes without assigning again.</summary>
public sealed class ContentItemDeadlineTests : ContentPageHost
{
    private static readonly Guid ItemId = Guid.Parse("6e6d5e2f-9b2c-46a9-9c7f-f2e6c82ae76f");
    private static readonly string Item = $"api/content/contents/{ItemId:D}";
    private static readonly DateTime Friday = new(2026, 12, 25, 18, 30, 0);

    private IRenderedComponent<ContentItemPage> Open(string? assignee, DateTime? due)
    {
        ContentDetail Detail(int version, DateTime? at) => new()
        {
            Id = ItemId, NodeId = "n1", FieldKey = "block.text", FieldVersion = 1, PostKind = "post.news", PressId = "press-1", CategoryId = "cat-1",
            CreatedBy = "u-owner", AssigneeId = assignee, DueAt = at is null ? null : new DateTimeOffset(at.Value), Stage = "draft", Revision = 1, Version = version,
            Title = "Text", CanAssign = true, Actions = [],
            History = [new ContentHistoryDto { Action = "deadline set", Actor = "u-owner", At = DateTimeOffset.Now, Detail = new DateTimeOffset(Friday).ToUniversalTime().ToString("O") }],
            Values = new PostNode { NodeId = "n1", SchemaId = "block.text", SchemaVersion = 1, Content = Json(new { text = "Text" }), Style = Json(new { }), Children = [] },
        };
        Api.Answer(HttpMethod.Get, "api/content/kinds", _ => FakeContentApi.Ok(Array.Empty<PostKindInfo>()));
        Api.Answer(HttpMethod.Get, "api/content/pipeline", _ => FakeContentApi.Ok(new PipelineInfo()));
        Api.Answer(HttpMethod.Get, "api/content/categories", _ => FakeContentApi.Ok(Array.Empty<CategoryDto>()));
        Api.Answer(HttpMethod.Get, "api/content/presses", _ => FakeContentApi.Ok(Array.Empty<PressDto>()));
        Api.Answer(HttpMethod.Get, Item, _ => FakeContentApi.Ok(Detail(2, due)));
        Api.Answer(HttpMethod.Put, $"{Item}/due", _ => FakeContentApi.Ok(Detail(3, null)));
        Api.Answer(HttpMethod.Post, $"{Item}/assign", _ => FakeContentApi.Ok(Detail(4, due)));
        Api.Answer(HttpMethod.Put, $"{Item}/assignment", _ => FakeContentApi.Ok(Detail(4, due)));
        var page = Render<ContentItemPage>(p => p.Add(x => x.Id, ItemId));
        page.WaitForAssertion(() => page.Find("#ct-due"));
        return page;
    }

    [Fact]
    public void The_deadline_of_a_task_is_changed_without_assigning_it_again()
    {
        var page = Open("u-owner", null);
        var save = page.FindAll("button").Single(b => b.TextContent.Trim() == "Save the deadline");
        save.HasAttribute("disabled").ShouldBeTrue(); // nothing changed yet
        page.Markup.ShouldContain("(2026-12-25 18:30)"); // the history shows the time here, not the stored one

        page.Find("#ct-due").Change("2026-12-25T18:30:00");
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Save the deadline").Click();

        page.WaitForAssertion(() => Api.BodiesOf(HttpMethod.Put, $"{Item}/due").Count().ShouldBe(1));
        using var sent = JsonDocument.Parse(Api.BodiesOf(HttpMethod.Put, $"{Item}/due").Single()!);
        sent.RootElement.GetProperty("version").GetInt32().ShouldBe(2);
        sent.RootElement.GetProperty("dueAt").GetDateTimeOffset().LocalDateTime.ShouldBe(Friday);
        Api.Calls.ShouldNotContain(c => c.Path.Contains("/assign"));
    }

    [Fact]
    public void An_emptied_deadline_is_removed()
    {
        var page = Open("u-owner", Friday);
        page.Find("#ct-due").GetAttribute("value").ShouldStartWith("2026-12-25T18:30:00");

        page.Find("#ct-due").Change("");
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Save the deadline").Click();

        page.WaitForAssertion(() => Api.BodiesOf(HttpMethod.Put, $"{Item}/due").Count().ShouldBe(1));
        JsonDocument.Parse(Api.BodiesOf(HttpMethod.Put, $"{Item}/due").Single()!).RootElement.GetProperty("dueAt").ValueKind.ShouldBe(JsonValueKind.Null);
    }
}
