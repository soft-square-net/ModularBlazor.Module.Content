using soft.square.net.Module.Content;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Client;

/// <summary>What "New content" offers: the blocks a post's kind takes, read from DynamicFields' field version.</summary>
public class ContentBlockKindsTests
{
    [Fact]
    public void AFieldVersionGivesItsBlocksAtTheirPinnedVersions()
    {
        var field = BlockKinds.Read("""
            {"field":{"key":"post.news","version":3,"title":"News","children":[
              {"fieldKey":"block.paragraph","version":2,"min":0,"max":null},
              {"fieldKey":"block.image","version":1,"min":0,"max":2}]},"publishedBy":"admin"}
            """)!;

        field.Title.ShouldBe("News");
        field.NeedsParts.ShouldBeFalse();
        field.Children.ShouldBe([new BlockKinds.Child("block.paragraph", 2, 0, null), new BlockKinds.Child("block.image", 1, 0, 2)]);
    }

    [Fact]
    public void ABlockThatNeedsPartsSaysSo() =>
        BlockKinds.Read("""{"field":{"title":"Gallery","children":[{"fieldKey":"block.image","version":1,"min":1,"max":100}]}}""")!
            .NeedsParts.ShouldBeTrue();

    [Fact]
    public void AnAnswerWithoutAFieldIsNone() => BlockKinds.Read("{}").ShouldBeNull();

    [Fact]
    public void AFieldVersionGivesTheKeysOfItsStyles() =>
        BlockKinds.Read("""
            {"field":{"title":"Image","style":[
              {"key":"width","label":"Width","values":["full","half"],"responsive":true,"default":"full","type":"Token"},
              {"key":"tone","label":"Tone","values":["calm","urgent"]}]}}
            """)!.StyleKeys.ShouldBe(["width", "tone"]);

    [Fact]
    public void AFieldWithoutStylesSaysSo() =>
        BlockKinds.Read("""{"field":{"title":"Note","style":[]}}""")!.StyleKeys.ShouldNotBeNull().ShouldBeEmpty();

    [Theory]
    [InlineData("""{"field":{"title":"Note"}}""")]
    [InlineData("""{"field":{"title":"Note","style":null}}""")]
    public void AnAnswerWithoutAListOfStylesDoesNotSayWhichTheFieldHas(string json) =>
        BlockKinds.Read(json)!.StyleKeys.ShouldBeNull();

    [Theory]
    [InlineData(2, 1, false)]
    [InlineData(2, 2, true)]
    [InlineData(null, 9, false)]
    public void ABlockIsFullAtItsMaximum(int? max, int used, bool full) =>
        BlockKinds.IsFull(new BlockKinds.Child("block.image", 1, 0, max),
            Enumerable.Repeat("block.image", used).Append("block.quote")).ShouldBe(full);

    [Theory]
    [InlineData("block.paragraph", "Paragraph", "ar:Paragraph")]
    [InlineData("block.paragraph", "فقرة المحرر", "فقرة المحرر")] // the tenant renamed it
    [InlineData("block.poll", "Poll", "Poll")]
    [InlineData("block.poll", null, "block.poll")]
    public void ABlockIsNamedInTheUiLanguageWhereTheModuleKnowsIt(string key, string? title, string expected) =>
        ContentNames.Block(key, title, text => "ar:" + text).ShouldBe(expected);
}
