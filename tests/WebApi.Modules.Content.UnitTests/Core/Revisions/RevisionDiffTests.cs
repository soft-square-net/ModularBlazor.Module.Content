using System.Text.Json;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.Revisions;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Core.Revisions;

public class RevisionDiffTests
{
    private static readonly RevisionSide A = new(1, "revision", "u1", TestClock.Start, "draft", "block.gallery", 1);
    private static readonly RevisionSide B = new(2, "revision", "u2", TestClock.Start.AddMinutes(5), "review", "block.gallery", 1);

    private static PostNode Node(string id, string field, string values, string style = "{}", params PostNode[] children) =>
        new(id, PostKinds.Article, field, 1, Json(values), Json(style), children);

    private static readonly DiffField Gallery = new("Gallery", new Dictionary<string, DiffValueInfo>
    {
        ["title"] = new("Title", "Text"),
        ["intro"] = new("Introduction", "RichText")
    });

    private static readonly DiffField Image = new("Image", new Dictionary<string, DiffValueInfo>
    {
        ["image"] = new("Picture", "Asset"),
        ["caption"] = new("Caption", "Text"),
        ["credit"] = new("Credit", "Text")
    });

    private static DiffField? Fields(string key, int version) => key switch { "block.gallery" => Gallery, "block.image" => Image, _ => null };

    private static RevisionDiff Compare(PostNode from, PostNode to) => RevisionDiffer.Compare("content", "c1", A, from, B, to, Fields);

    [Fact]
    public void TheSameTreeIsIdentical()
    {
        var node = Node("g", "block.gallery", """{ "title": "Floods" }""", "{}", Node("i1", "block.image", """{ "image": "f1" }"""));

        var diff = Compare(node, node);

        diff.Identical.ShouldBeTrue();
        diff.Nodes.Select(n => n.Change).ShouldAllBe(c => c == DiffChange.Unchanged);
        diff.Summary.ShouldBe(new DiffSummary(0, 0, 0, 0, 0));
    }

    [Fact]
    public void AChangedTextHasItsLabelAndItsWords()
    {
        var diff = Compare(Node("g", "block.gallery", """{ "title": "The floods in the north" }"""),
            Node("g", "block.gallery", """{ "title": "The great floods in the south" }"""));

        var value = diff.Nodes.Single().Values.Single();
        value.Label.ShouldBe("Title");
        value.Kind.ShouldBe("Text");
        value.Change.ShouldBe(DiffChange.Changed);
        var words = value.Texts!.Single().Words;
        string.Concat(words.Where(w => w.Op != WordChange.Insert).Select(w => w.Text)).ShouldBe("The floods in the north");
        string.Concat(words.Where(w => w.Op != WordChange.Delete).Select(w => w.Text)).ShouldBe("The great floods in the south");
        words.ShouldContain(w => w.Op == WordChange.Insert && w.Text.Contains("great"));
        words.ShouldContain(w => w.Op == WordChange.Delete && w.Text == "north");
        diff.Nodes.Single().FieldTitle.ShouldBe("Gallery");
    }

    [Fact]
    public void ArabicWordsKeepTheirMarks()
    {
        var diff = Compare(Node("g", "block.gallery", """{ "title": "فَيَضانات في الشمال" }"""),
            Node("g", "block.gallery", """{ "title": "فَيَضانات في الجنوب" }"""));

        var words = diff.Nodes.Single().Values.Single().Texts!.Single().Words;
        words.ShouldBe([new WordChange("equal", "فَيَضانات في "), new WordChange("delete", "الشمال"), new WordChange("insert", "الجنوب")]);
    }

    [Fact]
    public void RichTextComparesWhatReadersReadAndFlagsAMarkupChange()
    {
        var words = Compare(Node("g", "block.gallery", """{ "intro": "<p>Rain <b>fell</b></p>" }"""),
            Node("g", "block.gallery", """{ "intro": "<p>Rain fell</p>" }""")).Nodes.Single().Values.Single().Texts!.Single();

        words.FormatOnly.ShouldBeTrue();
        words.Words.ShouldBe([new WordChange("equal", "Rain fell")]);
    }

    [Fact]
    public void AValuePerLanguageIsComparedPerLanguage()
    {
        var value = Compare(Node("g", "block.gallery", """{ "title": { "ar": "مطر", "en": "Rain" } }"""),
            Node("g", "block.gallery", """{ "title": { "ar": "مطر", "en": "Heavy rain" } }""")).Nodes.Single().Values.Single();

        value.Texts!.Single().Language.ShouldBe("en");
    }

    [Fact]
    public void AddedRemovedAndMovedNodesAreFoundByTheirIds()
    {
        var from = Node("g", "block.gallery", "{}", "{}",
            Node("i1", "block.image", """{ "image": "f1" }"""), Node("i2", "block.image", """{ "image": "f2" }"""),
            Node("i3", "block.image", """{ "image": "f3" }"""));
        var to = Node("g", "block.gallery", "{}", "{}",
            Node("i3", "block.image", """{ "image": "f3" }"""), Node("i1", "block.image", """{ "image": "f1" }"""),
            Node("i4", "block.image", """{ "image": "f4" }"""));

        var diff = Compare(from, to);

        // i3 and i1 swapped places: one of them counts as moved (the other kept its place relative to it).
        diff.Nodes.Select(n => (n.NodeId, n.Change)).ShouldBe([
            ("g", DiffChange.Unchanged), ("i3", DiffChange.Unchanged), ("i1", DiffChange.Unchanged),
            ("i2", DiffChange.Removed), ("i4", DiffChange.Added)]);
        diff.Nodes.Count(n => n.Moved && n.NodeId is "i1" or "i3").ShouldBe(1);
        diff.Summary.ShouldBe(new DiffSummary(0, 1, 1, 1, 0));
        diff.Identical.ShouldBeFalse();
    }

    [Fact]
    public void ANodeUnderAnotherParentMoved()
    {
        var from = Node("g", "block.gallery", "{}", "{}", Node("s1", "block.section", "{}", "{}", Node("p", "block.paragraph", """{ "text": "x" }""")),
            Node("s2", "block.section", "{}"));
        var to = Node("g", "block.gallery", "{}", "{}", Node("s1", "block.section", "{}"),
            Node("s2", "block.section", "{}", "{}", Node("p", "block.paragraph", """{ "text": "x" }""")));

        var moved = Compare(from, to).Nodes.Single(n => n.NodeId == "p");

        moved.Moved.ShouldBeTrue();
        moved.ParentId.ShouldBe("s2");
        moved.FromParentId.ShouldBe("s1");
    }

    [Fact]
    public void AnAssetChangeNamesTheFileItsVersionAndItsTexts()
    {
        var value = Compare(Node("i", "block.image", """{ "image": "f1", "caption": "Old bridge", "credit": "AFP" }"""),
                Node("i", "block.image", """{ "image": { "id": "f2", "fileVersion": 3 }, "caption": "New bridge", "credit": "AFP" }"""))
            .Nodes.Single().Values.Single(v => v.Key == "image");

        value.Kind.ShouldBe("Asset");
        value.Label.ShouldBe("Picture");
        value.Assets!.Single().ShouldBe(new AssetChange(new AssetRef("f1", null, "Old bridge", null, "AFP"), new AssetRef("f2", 3, "New bridge", null, "AFP")));
    }

    [Fact]
    public void TwoPublicationsThatPinnedOtherVersionsOfAFileShowTheVersionChange()
    {
        // MD2: the file value stays the same id; the publication's pins name the versions.
        var value = Compare(Node("i", "block.image", """{ "image": "f1", "$assets": { "f1": { "fileVersion": 3 } } }"""),
                Node("i", "block.image", """{ "image": "f1", "$assets": { "f1": { "fileVersion": 4 } } }"""))
            .Nodes.Single().Values.ShouldHaveSingleItem();

        value.Key.ShouldBe("image");
        value.Change.ShouldBe(DiffChange.Changed);
        value.Assets!.Single().ShouldBe(new AssetChange(new AssetRef("f1", 3, null, null, null), new AssetRef("f1", 4, null, null, null)));
    }

    [Fact]
    public void AWorkingCopyAgainstItsPublicationIsNotAVersionChange()
    {
        // The working copy pins nothing: the same file is the same, and the pins are not a value of their own.
        var diff = Compare(Node("i", "block.image", """{ "image": "f1", "$assets": { "f1": { "fileVersion": 3, "texts": { "en": { "alt": "x" } } } } }"""),
            Node("i", "block.image", """{ "image": "f1" }"""));

        diff.Identical.ShouldBeTrue();
    }

    [Fact]
    public void PinsAreNeverAValue() =>
        Compare(Node("i", "block.image", """{ "image": "f1", "caption": "a" }"""),
                Node("i", "block.image", """{ "image": "f2", "caption": "a", "$assets": { "f2": { "fileVersion": 1 } } }"""))
            .Nodes.Single().Values.ShouldAllBe(v => v.Key != "$assets");

    [Fact]
    public void StyleChangesAreListedApartByPath()
    {
        var node = Compare(Node("g", "block.gallery", """{ "title": "x" }""", """{ "desktop": { "span": 6 }, "mobile": { "hidden": true } }"""),
            Node("g", "block.gallery", """{ "title": "x" }""", """{ "desktop": { "span": 12 } }""")).Nodes.Single();

        node.Change.ShouldBe(DiffChange.Changed);
        node.Values.ShouldBeEmpty();
        node.Style.Select(s => (s.Path, s.Change)).ShouldBe([("desktop.span", DiffChange.Changed), ("mobile.hidden", DiffChange.Removed)]);
    }

    [Fact]
    public void WithoutFieldsTheKeysAreTheLabelsAndKindsAreGuessed()
    {
        var values = RevisionDiffer.Compare("content", "c", A, Node("x", "block.other", """{ "a": "one", "b": "<p>two</p>", "n": 1 }"""),
            B, Node("x", "block.other", """{ "a": "uno", "b": "<p>dos</p>", "n": 2 }"""), (_, _) => null, null, false);

        values.FieldsKnown.ShouldBeFalse();
        values.Nodes.Single().Values.Select(v => (v.Label, v.Kind)).ShouldBe([("a", "Text"), ("b", "RichText"), ("n", "Decimal")]);
    }

    [Fact]
    public void APostsNodesNameTheContentThatHoldsThem()
    {
        var content = Guid.NewGuid();
        var from = RevisionDiffer.RootOf(Document(Paragraph("c-1", "Old")), PostKinds.Article);
        var to = RevisionDiffer.RootOf(Document(Paragraph("c-1", "New")), PostKinds.Article);

        var diff = RevisionDiffer.Compare("post", "7", A, from, B, to, Fields, new Dictionary<string, Guid> { ["c-1"] = content });

        diff.Nodes[0].NodeId.ShouldBe(PostTranslationRules.RootId);
        diff.Nodes[0].ContentId.ShouldBeNull();
        diff.Nodes[1].ContentId.ShouldBe(content);
        diff.Nodes[1].Change.ShouldBe(DiffChange.Changed);
    }

    [Fact]
    public void TheJsonShapeIsTheContractTheDiffWindowReads()
    {
        var diff = Compare(Node("g", "block.gallery", """{ "title": "a" }"""), Node("g", "block.gallery", """{ "title": "b" }"""));

        var json = JsonSerializer.Serialize(diff, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        foreach (var name in new[] { "\"subject\"", "\"from\"", "\"to\"", "\"identical\"", "\"summary\"", "\"nodes\"", "\"nodeId\"", "\"change\"",
                     "\"moved\"", "\"fieldTitle\"", "\"values\"", "\"label\"", "\"texts\"", "\"words\"", "\"op\"", "\"style\"", "\"fieldsKnown\"" })
            json.ShouldContain(name);
    }
}

public class WordDiffTests
{
    [Fact]
    public void ALongChangeBecomesOneDeleteAndOneInsert()
    {
        var a = string.Join(' ', Enumerable.Range(0, 1200).Select(i => $"a{i}"));
        var b = string.Join(' ', Enumerable.Range(0, 1200).Select(i => $"b{i}"));

        var runs = WordDiff.Compare(a, b);

        runs.Select(r => r.Op).ShouldBe([WordChange.Delete, WordChange.Insert]);
    }

    [Fact]
    public void VisibleTextDropsTagsAndDecodesEntities() =>
        WordDiff.VisibleText("<p>Tom &amp; Jerry</p><p>run<br>fast</p>").ShouldBe("Tom & Jerry\nrun\nfast");

    [Fact]
    public void NothingToNothingIsNoRun() => WordDiff.Compare("", null).ShouldBeEmpty();
}

public class RevisionRestoreTests
{
    private static PostNode Tree() => new("g", PostKinds.Article, "block.gallery", 1, Json("""{ "title": "Now", "extra": 1 }"""), Json("{}"),
        [new PostNode("i1", PostKinds.Article, "block.image", 1, Json("""{ "caption": "Now" }"""), Json("{}"), [])]);

    private static PostNode Earlier() => new("g", PostKinds.Article, "block.gallery", 1, Json("""{ "title": "Then" }"""), Json("""{ "span": 6 }"""),
        [new PostNode("i1", PostKinds.Article, "block.image", 1, Json("""{ "caption": "Then" }"""), Json("{}"), [])]);

    [Fact]
    public void OneValueComesBackAndTheRestStays()
    {
        var restored = RevisionRestore.Node(Tree(), Earlier(), "g", "title");

        restored.Content.GetProperty("title").GetString().ShouldBe("Then");
        restored.Content.GetProperty("extra").GetInt32().ShouldBe(1);
        restored.Children[0].Content.GetProperty("caption").GetString().ShouldBe("Now");
    }

    [Fact]
    public void AValueTheEarlierRevisionLackedIsRemoved() =>
        RevisionRestore.Node(Tree(), Earlier(), "g", "extra").Content.TryGetProperty("extra", out _).ShouldBeFalse();

    [Fact]
    public void ANestedNodeComesBackWholeWithItsStyle()
    {
        var restored = RevisionRestore.Node(Tree(), Earlier(), "i1", null);

        restored.Children[0].Content.GetProperty("caption").GetString().ShouldBe("Then");
        restored.Content.GetProperty("title").GetString().ShouldBe("Now");
    }

    [Fact]
    public void ANodeThatIsGoneNeedsTheWholeRevision() =>
        Should.Throw<DomainException>(() => RevisionRestore.Node(Tree() with { Children = [] }, Earlier(), "i1", null));
}
