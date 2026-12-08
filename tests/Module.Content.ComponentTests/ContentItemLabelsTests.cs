using soft.square.net.Module.Content.Pages;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>
/// The content item page names its values with the field's labels in the UI language. A label only DynamicFields
/// translates ("Date") comes from DynamicFields' texts, so the page loads that (lazy) module itself when opened directly.
/// </summary>
public sealed class ContentItemLabelsTests : ContentPageHost
{
    private const string DynamicFieldsModule = "Module.DynamicFields";
    private const string DynamicFieldsAssembly = "soft.square.net.Module.DynamicFields";
    private static readonly Guid ItemId = Guid.Parse("6e6d5e2f-9b2c-46a9-9c7f-f2e6c82ae76f");

    public ContentItemLabelsTests()
    {
        UseCulture("ar");
        Api.Answer(HttpMethod.Get, "api/content/kinds", _ => FakeContentApi.Ok(Array.Empty<PostKindInfo>()));
        Api.Answer(HttpMethod.Get, "api/content/pipeline", _ => FakeContentApi.Ok(new PipelineInfo()));
        Api.Answer(HttpMethod.Get, "api/content/categories", _ => FakeContentApi.Ok(Array.Empty<CategoryDto>()));
        Api.Answer(HttpMethod.Get, "api/content/presses", _ => FakeContentApi.Ok(Array.Empty<PressDto>()));
        Api.Answer(HttpMethod.Get, $"api/content/contents/{ItemId:D}", _ => FakeContentApi.Ok(Correction()));
        Api.Answer(HttpMethod.Get, "api/dynamicfields/fields/block.correction/versions/1", _ => FakeContentApi.Ok(new
        {
            field = new
            {
                key = "block.correction",
                version = 1,
                title = "Correction",
                properties = new object[]
                {
                    new { key = "text", label = "Note", kind = "Text" },
                    new { key = "date", label = "Date", kind = "Date" },
                },
            },
        }));
    }

    private static ContentDetail Correction() => new()
    {
        Id = ItemId,
        NodeId = "correction-1",
        FieldKey = "block.correction",
        FieldVersion = 1,
        PostKind = "post.news",
        PressId = "press-1",
        CategoryId = "cat-1",
        CreatedBy = "u-owner",
        Stage = "accepted",
        Revision = 2,
        Version = 2,
        Title = "Corrected the population.",
        Values = new PostNode
        {
            NodeId = "correction-1",
            SchemaId = "block.correction",
            SchemaVersion = 1,
            Content = Json(new { text = "Corrected the population.", date = "2026-12-08" }),
            Style = Json(new { }),
        },
    };

    [Fact]
    public void Opened_directly_the_page_loads_DynamicFields_and_shows_its_arabic_label()
    {
        Modules.EnsureModuleLoadedAsync(DynamicFieldsModule, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            Texts.Others[DynamicFieldsAssembly] = new Dictionary<string, string> { ["Date"] = "تاريخ" };
            return true;
        });

        var page = Render<ContentItemPage>(p => p.Add(x => x.Id, ItemId));

        page.WaitForAssertion(() => page.Markup.ShouldContain("تاريخ"));
        page.Markup.ShouldNotContain(">Date<");
        Modules.Received().EnsureModuleLoadedAsync(DynamicFieldsModule, Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Without_DynamicFields_in_the_catalog_the_label_stays_english()
    {
        var page = Render<ContentItemPage>(p => p.Add(x => x.Id, ItemId));

        page.WaitForAssertion(() => page.Markup.ShouldContain("Date"));
        page.Markup.ShouldContain("Corrected the population.");
    }
}
