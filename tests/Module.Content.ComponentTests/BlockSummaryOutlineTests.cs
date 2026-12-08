using soft.square.net.Module.Content.Pages;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>
/// The post page's outline names a factbox and a correction (proposal #20): the factbox's title and count of facts, the
/// correction's kind and date, in the UI language. Other blocks show no summary.
/// </summary>
public sealed class BlockSummaryOutlineTests : ContentPageHost
{
    private static readonly Guid Body = Guid.Parse("00000000-0000-0000-0000-0000000000b0");
    private static readonly Guid Factbox = Guid.Parse("00000000-0000-0000-0000-0000000000f1");
    private static readonly Guid Correction = Guid.Parse("00000000-0000-0000-0000-0000000000c1");
    private static readonly Guid Quote = Guid.Parse("00000000-0000-0000-0000-0000000000a1");

    public BlockSummaryOutlineTests() => Dialogs.IsAvailable(Arg.Any<string>()).Returns(true);

    private static PostContentDto Item(Guid id, int order, string field, string title, Guid? parent, BlockSummary? summary = null) => new()
    {
        ContentId = id, Order = order, NodeId = id.ToString("N")[..6], FieldKey = field, FieldVersion = 1, Stage = "in-progress",
        Revision = 1, Version = 1, Title = title, Parent = parent, Summary = summary
    };

    private static PostDetail WithBlocks() => Post(p => p.Contents =
    [
        Item(Body, 0, "block.body", "Body", null),
        Item(Factbox, 1, "block.factbox", "Key facts", Body, new BlockSummary { Block = "factbox", Count = 3 }),
        Item(Correction, 2, "block.correction", "An earlier version gave the wrong date.", Body,
            new BlockSummary { Block = "correction", Kind = "update", Date = "2026-12-08" }),
        Item(Quote, 3, "block.quote", "Words of the day", Body),
    ]);

    private IRenderedComponent<PostPage> Open()
    {
        ServePost(WithBlocks());
        var page = Render<PostPage>(p => p.Add(x => x.Id, PostId));
        page.WaitForAssertion(() => page.FindAll(".ct-block-summary").Count.ShouldBe(2));
        return page;
    }

    private static string Row(IRenderedComponent<PostPage> page, string title) =>
        page.FindAll(".ct-outline-row").Single(r => r.TextContent.Contains(title, StringComparison.Ordinal)).TextContent;

    [Fact]
    public void A_factbox_shows_its_title_and_count_and_a_correction_its_kind_and_date()
    {
        UseCulture("en");

        var page = Open();

        page.FindAll(".ct-block-summary").Select(s => s.TextContent).ShouldBe(["Facts: 3", "Update · 8 December 2026"]);
        Row(page, "Key facts").ShouldContain("Facts: 3");
        Row(page, "Key facts").ShouldContain("Factbox");
        Row(page, "An earlier version").ShouldContain("Update · 8 December 2026");
        Row(page, "An earlier version").ShouldContain("Correction");
        Row(page, "Words of the day").ShouldNotContain("·  ·");
    }

    [Fact]
    public void In_Arabic_the_labels_and_the_month_are_Arabic()
    {
        UseCulture("ar");

        var page = Open();

        page.FindAll(".ct-block-summary").Select(s => s.TextContent).ShouldBe(["الحقائق: 3", "تحديث · 8 ديسمبر 2026"]);
        Row(page, "Key facts").ShouldContain("صندوق حقائق");
        Row(page, "An earlier version").ShouldContain("تصحيح");
        page.FindAll(".ct-block-summary").ShouldAllBe(s => s.GetAttribute("dir") == "auto");
    }
}
