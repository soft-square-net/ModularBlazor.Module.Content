using soft.square.net.Module.Content.Pages;

namespace soft.square.net.Module.Content.ComponentTests;

public sealed class ContentsSetupLinksTests : ContentPageHost
{
    private static readonly string[] SetupPages = ["contents/taxonomy", "contents/authors", "contents/types", "contents/kinds", "contents/field-migrations"];

    [Fact]
    public void Someone_who_manages_the_module_sees_its_setup_pages()
    {
        var page = Render<Contents>();

        page.WaitForAssertion(() => page.Find("#ct-view"));
        foreach (var href in SetupPages) page.FindAll($"a[href='{href}']").ShouldHaveSingleItem();
    }

    [Fact]
    public void A_writer_without_content_manage_does_not_see_them()
    {
        Permissions.Has("content.manage").Returns(false);

        var page = Render<Contents>();

        page.WaitForAssertion(() => page.Find("#ct-view"));
        foreach (var href in SetupPages) page.FindAll($"a[href='{href}']").ShouldBeEmpty();
    }
}
