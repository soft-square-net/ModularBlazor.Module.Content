using Microsoft.Extensions.DependencyInjection;
using soft.square.net.Module.Content.Pages;
using soft.square.net.ModularBlazor.Abstractions.Menus;
using soft.square.net.Share.All;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>
/// The content types page: each published kind with its settings, saved as a whole; links to other modules' pages only
/// while their menu entries are there; Arabic words in Arabic.
/// </summary>
public sealed class ContentTypesPageTests : ContentPageHost
{
    private const string SettingsPath = "api/content/kinds/post.recipe/settings";

    private void Serve()
    {
        Api.Answer(HttpMethod.Get, "api/content/kinds", _ => FakeContentApi.Ok(new[]
        {
            new PostKindInfo { Key = "post.recipe", Title = "Recipe", UrlPrefix = "recipes", Version = 2, UrlExample = "/recipes/my-post" },
        }));
        Api.Answer(HttpMethod.Get, "api/content/kinds/settings", _ => FakeContentApi.Ok(new[]
        {
            new PostKindSettingsDto
            {
                Kind = "post.recipe", ListPage = false, UrlPrefix = "recipes", PressIds = ["press-1"], UpdatedBy = "u-owner",
                Names = new Dictionary<string, string> { ["en"] = "Recipes", ["fr"] = "Recettes" },
            },
        }));
        Api.Answer(HttpMethod.Get, "api/content/presses", _ => FakeContentApi.Ok(new[]
        {
            new PressDto { Id = "press-1", Name = "Daily Press" }, new PressDto { Id = "press-2", Name = "Weekly" },
        }));
    }

    private void Menu(params string[] hrefs)
    {
        var menus = Substitute.For<IMenuService>();
        menus.Zone(MenuZones.Main).Returns([.. hrefs.Select(h => new MenuNode(new MenuItem(h, MenuItemKinds.Link, MenuZones.Main, h, h), []))]);
        Services.AddSingleton(menus);
    }

    private IRenderedComponent<ContentTypes> Open()
    {
        var page = Render<ContentTypes>();
        page.WaitForAssertion(() => page.Find("#ct-type-post-recipe"));
        return page;
    }

    [Fact]
    public void ATypeShowsWhatItHasAndSavingSendsAllOfIt()
    {
        Serve();
        Api.Answer(HttpMethod.Put, SettingsPath, _ => FakeContentApi.Ok(new PostKindSettingsDto { Kind = "post.recipe" }));
        var page = Open();

        page.Find(".ct-facet-fields").TextContent.ShouldContain("Fields: version 2");
        page.Find("h2").TextContent.ShouldContain("Recipes");
        page.Find("input[data-press=press-1]").HasAttribute("checked").ShouldBeTrue();

        page.Find(".ct-list-page").Change(true);
        page.Find("#ct-type-post-recipe-ar").Input("وصفات");
        page.Find("input[data-press=press-2]").Change(true);
        page.Find("form").Submit();

        page.WaitForAssertion(() => Api.BodiesOf(HttpMethod.Put, SettingsPath).ShouldHaveSingleItem());
        using var sent = System.Text.Json.JsonDocument.Parse(Api.BodiesOf(HttpMethod.Put, SettingsPath).Single()!);
        sent.RootElement.GetProperty("listPage").GetBoolean().ShouldBeTrue();
        var names = sent.RootElement.GetProperty("names");
        names.GetProperty("ar").GetString().ShouldBe("وصفات");
        names.GetProperty("en").GetString().ShouldBe("Recipes");
        names.GetProperty("fr").GetString().ShouldBe("Recettes"); // a language the page has no field for stays
        sent.RootElement.GetProperty("pressIds").EnumerateArray().Select(p => p.GetString()).ShouldBe(["press-1", "press-2"]);
    }

    [Fact]
    public void LinksToAModuleShowOnlyWhileItsMenuEntryIsThere()
    {
        Serve();
        Menu("dynamicfields", "newsroom/admin/workflows");

        var page = Open();

        page.FindAll("a[href='dynamicfields/build?key=post.recipe']").ShouldHaveSingleItem();
        page.FindAll(".ct-facet-workflow").ShouldHaveSingleItem();
        page.FindAll(".ct-facet-seo").ShouldBeEmpty();
        page.FindAll(".ct-facet-design").ShouldBeEmpty();
    }

    [Fact]
    public void InArabicThePagesWordsAreArabic()
    {
        UseCulture("ar");
        Serve();

        var page = Open();

        page.Markup.ShouldContain("للموقع صفحة قائمة لهذا النوع");
        page.Markup.ShouldContain("الإصدارات التي تقدمه");
    }
}
