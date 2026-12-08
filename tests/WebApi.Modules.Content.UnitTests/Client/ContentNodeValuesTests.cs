using System.Globalization;
using System.Text.Json;
using soft.square.net.Module.Content;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Client;

/// <summary>
/// The content item page's values: under their field's labels in the UI language, each as its kind reads (a date in the
/// UI language, a choice by its option's label), not as raw keys and stored values.
/// </summary>
public class ContentNodeValuesTests
{
    /// <summary>The correction block of DynamicFields' starter library, as its field version answers.</summary>
    private const string Correction = """
        {"field":{"key":"block.correction","version":1,"title":"Correction","children":[],"properties":[
          {"key":"kind","label":"Kind","kind":"Choice","required":true,"options":["correction","update","clarification"]},
          {"key":"text","label":"Note","kind":"Text","required":true},
          {"key":"date","label":"Date","kind":"Date"}]}}
        """;

    private static readonly Dictionary<string, string> Arabic = new()
    {
        ["Kind"] = "النوع", ["Note"] = "ملاحظة", ["Date"] = "تاريخ", ["option: update"] = "تحديث", ["Yes"] = "نعم",
        ["Correction"] = "تصحيح",
    };

    private static string? InArabic(string english) => Arabic.GetValueOrDefault(english);

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact]
    public void AFieldVersionGivesItsValues()
    {
        var properties = BlockKinds.Read(Correction)!.Properties;

        properties.Select(p => (p.Key, p.Label, p.Kind)).ShouldBe([("kind", "Kind", "Choice"), ("text", "Note", "Text"), ("date", "Date", "Date")]);
        properties[0].Options.ShouldBe(["correction", "update", "clarification"]);
        BlockKinds.Read("""{"field":{"title":"X","children":[]}}""")!.Properties.ShouldBeEmpty();
    }

    [Fact]
    public void ACorrectionShowsInArabicUnderItsLabels()
    {
        var rows = NodeValues.Of(Json("""{"kind":"update","text":"<p>The date was <b>wrong</b>.</p>","date":"2026-12-08"}"""),
            BlockKinds.Read(Correction)!.Properties, InArabic, new CultureInfo("ar-EG"));

        rows.Select(r => r.Name).ShouldBe(["النوع", "ملاحظة", "تاريخ"]);
        rows[0].Text.ShouldBe("تحديث");
        rows[1].Text.ShouldBe("The date was wrong.");
        rows[2].Text.ShouldBe(ContentNames.Day("2026-12-08", new CultureInfo("ar-EG")));
        rows[2].Text.ShouldNotBe("2026-12-08");
    }

    [Fact]
    public void InEnglishTheLabelsAndDatesAreEnglish()
    {
        var rows = NodeValues.Of(Json("""{"kind":"clarification","text":"x","date":"2026-12-08"}"""),
            BlockKinds.Read(Correction)!.Properties, _ => null, new CultureInfo("en-US"));

        rows.ShouldBe([new NodeValues.Row("Kind", "Clarification"), new NodeValues.Row("Note", "x"), new NodeValues.Row("Date", "8 December 2026")]);
    }

    [Fact]
    public void AnOptionWithoutATranslationShowsAsStored() =>
        NodeValues.Text(Json("\"breaking\""), "Choice", _ => null, CultureInfo.InvariantCulture).ShouldBe("breaking");

    [Fact]
    public void EmptyValuesAreLeftOutAndUnknownOnesFollowUnderTheirKeys()
    {
        var rows = NodeValues.Of(Json("""{"extra":true,"kind":"update","text":"","date":null}"""),
            BlockKinds.Read(Correction)!.Properties, InArabic, new CultureInfo("ar"));

        rows.ShouldBe([new NodeValues.Row("النوع", "تحديث"), new NodeValues.Row("extra", "نعم")]);
    }

    [Fact]
    public void WithoutTheFieldEveryValueShowsUnderItsKey() =>
        NodeValues.Of(Json("""{"kind":"update","items":["a","<i>b</i>"]}"""), null, _ => null, CultureInfo.InvariantCulture)
            .ShouldBe([new NodeValues.Row("kind", "update"), new NodeValues.Row("items", "a · b")]);

    [Fact]
    public void LookupsUsersAndNumbersReadAsTheirKind()
    {
        NodeValues.Text(Json("""{"key":"35","text":"Post 35"}"""), "Reference", _ => null, CultureInfo.InvariantCulture).ShouldBe("Post 35");
        NodeValues.Text(Json("\"u1\""), "User", _ => null, CultureInfo.InvariantCulture, id => id == "u1" ? "Wafa Writer" : null)
            .ShouldBe("Wafa Writer");
        NodeValues.Text(Json("\"u2\""), "User", _ => null, CultureInfo.InvariantCulture, _ => null).ShouldBe("u2");
        NodeValues.Text(Json("2.5"), "Decimal", _ => null, new CultureInfo("de-DE")).ShouldBe("2,5");
        NodeValues.Text(Json("false"), "Boolean", _ => null, CultureInfo.InvariantCulture).ShouldBe("No");
    }

    [Fact]
    public void ADateAndTimeIsWrittenInTheUiLanguage()
    {
        var text = NodeValues.Text(Json("\"2026-12-08T13:50:27.3962250+00:00\""), "DateTime", _ => null, new CultureInfo("en-US"));

        text.ShouldContain("December 2026");
        text.ShouldNotContain("T13:50");
        NodeValues.Text(Json("\"not a date\""), "DateTime", _ => null, new CultureInfo("en-US")).ShouldBe("not a date");
    }
}
