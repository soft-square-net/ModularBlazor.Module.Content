using soft.square.net.Module.Content;
using Item = soft.square.net.Module.Content.BodyOutline.Item;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Client;

/// <summary>The post page's body outline: moves, nesting and the tray, as the list PUT /posts/{id}/contents takes.</summary>
public class ContentBodyOutlineTests
{
    private static readonly Guid Body = Guid.NewGuid(), Section = Guid.NewGuid(), A = Guid.NewGuid(), B = Guid.NewGuid(), C = Guid.NewGuid();

    private static IReadOnlyList<Item> Post() =>
    [
        new(Body, "block.body", true, null, false),
        new(A, "block.paragraph", true, Body, false),
        new(Section, "block.section", true, Body, false),
        new(B, "block.image", true, Section, false),
        new(C, "block.quote", false, null, true),
    ];

    private static string Shape(IReadOnlyList<Item> items) =>
        string.Join(" ", items.Select(i => $"{Name(i.Id)}{(i.InTray ? "@tray" : i.Parent is { } p ? "<" + Name(p) : "")}"));

    private static string Name(Guid id) => id == Body ? "body" : id == Section ? "s" : id == A ? "a" : id == B ? "b" : "c";

    [Fact]
    public void TheTreeAndTheTray()
    {
        var tree = BodyOutline.Tree(Post());
        tree.ShouldHaveSingleItem().Children.Select(n => n.Item.Id).ShouldBe([A, Section]);
        BodyOutline.Tray(Post()).ShouldHaveSingleItem().Id.ShouldBe(C);
        BodyOutline.Containers(Post()).Select(c => (c.Item.Id, c.Depth)).ShouldBe([(Body, 1), (Section, 2)]);
    }

    [Fact]
    public void MovesStayAmongSiblings()
    {
        Shape(BodyOutline.MoveDown(Post(), A)).ShouldBe("body s<body b<s a<body c@tray");
        Shape(BodyOutline.MoveUp(Post(), A)).ShouldBe(Shape(Post()));
    }

    [Fact]
    public void NestAndUnnest()
    {
        Shape(BodyOutline.Indent(BodyOutline.MoveDown(Post(), A), A)).ShouldBe("body s<body b<s a<s c@tray"); // into the section above
        Shape(BodyOutline.Indent(Post(), Section)).ShouldBe(Shape(Post())); // the one above it is a paragraph: nothing changes
        Shape(BodyOutline.Outdent(Post(), B)).ShouldBe("body a<body s<body b<body c@tray");
        var moved = BodyOutline.Indent(BodyOutline.Outdent(Post(), B), B);
        Shape(moved).ShouldBe(Shape(Post()));
    }

    [Fact]
    public void TheTrayKeepsAContentOutOfTheBody()
    {
        var aside = BodyOutline.ToTray(Post(), Section);
        Shape(aside).ShouldBe("body a<body b<body c@tray s@tray"); // what the section held stays in the body
        Shape(BodyOutline.Place(aside, C)).ShouldBe("body a<body b<body c<body s@tray");
    }
}
