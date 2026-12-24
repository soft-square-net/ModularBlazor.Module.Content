using System.Net;
using System.Text.Json.Nodes;
using AngleSharp.Dom;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>
/// "Remove the style…": both pages list the styles Content holds that their field version no longer defines, apart from
/// such values, and whoever may edit the values takes one out after a question, with the same save the values are edited
/// with. A value and a style can have the same name.
/// </summary>
public abstract partial class DroppedValuesTests<TPage>
{
    /// <summary>What the page says Content refuses while such styles are there, in English and in Arabic.</summary>
    protected abstract string StyleNotice { get; }

    protected abstract string ArabicStyleNotice { get; }

    /// <summary>What the page says when somebody changed its subject before the removal of a style.</summary>
    protected abstract string StyleChangedMeanwhile { get; }

    /// <summary>What the question says a removal of a style does, in Arabic, for a draft.</summary>
    protected abstract string[] ArabicStyleEffects { get; }

    /// <summary>The list of the styles the field no longer has.</summary>
    private const string OfStyles = ".ct-dropped[data-kind=style]";

    protected static string[] ListedStyles(IRenderedComponent<TPage> page) =>
        [.. page.FindAll($"{OfStyles} .ct-dropped-list > li").Select(row => row.GetAttribute("data-key")!)];

    /// <summary>The page, once it lists these styles as ones their field no longer has.</summary>
    protected IRenderedComponent<TPage> OpenListingStyles(params string[] keys)
    {
        var page = RenderPage();
        page.WaitForAssertion(() => ListedStyles(page).ShouldBe(keys));
        return page;
    }

    protected static IElement StyleRemoveButton(IRenderedComponent<TPage> page, string key) =>
        page.Find($"{OfStyles} .ct-dropped-list > li[data-key='{key}'] > button");

    protected static void AskStyle(IRenderedComponent<TPage> page, string key) => StyleRemoveButton(page, key).Click();

    protected static IElement StyleQuestion(IRenderedComponent<TPage> page) => page.Find($"{OfStyles} [role=alertdialog]");

    protected static string[] StyleEffects(IRenderedComponent<TPage> page) =>
        [.. StyleQuestion(page).QuerySelectorAll(".ct-dropped-effects li").Select(line => line.TextContent)];

    private static string SetTo(IRenderedComponent<TPage> page, string key) =>
        page.Find($"{OfStyles} .ct-dropped-list > li[data-key='{key}'] .ct-dropped-holding").TextContent;

    /// <summary>The user's yes to a question about this style, at this version of the page's subject.</summary>
    protected static Task ConfirmedStyle(IRenderedComponent<TPage> page, string key, int version) =>
        Confirmed(page, DroppedKind.Style, key, version);

    /// <summary>Content holds these styles (and values), and its field defines the value "note" and the style "tone".</summary>
    protected void ContentHoldsStyles(string style, string values = """{"note":"x"}""")
    {
        ContentHolds(values, style);
        FieldDefines(2, ["note"], ["tone"]);
    }

    // ------------------------------------------------------------ what is listed

    [Fact]
    public void The_styles_the_field_no_longer_defines_are_listed_with_what_they_are_set_to()
    {
        ContentHoldsStyles("""
            {"tone":"calm","bleed":"full","span":{"base":"full","md":"half"},"tint":null,"gap":""}
            """);

        var page = OpenListingStyles("bleed", "span", "tint", "gap");

        page.Find($"{OfStyles} h3").TextContent.ShouldBe("Styles the field no longer has");
        page.Find($"{OfStyles} > p").TextContent.ShouldBe(StyleNotice);
        SetTo(page, "bleed").ShouldBe("full");
        SetTo(page, "span").ShouldBe("base: full, md: half");
        SetTo(page, "tint").ShouldBe("(not set)");
        SetTo(page, "gap").ShouldBe("(not set)");
        page.FindAll(OfValues).ShouldBeEmpty();
    }

    [Fact]
    public void No_style_is_listed_while_the_field_defines_every_style()
    {
        ContentHoldsStyles("""{"tone":"calm"}""", """{"note":"x","legacy":"old"}""");

        var page = OpenListing("legacy"); // the field is read

        page.FindAll(OfStyles).ShouldBeEmpty();
    }

    [Fact]
    public void A_field_without_styles_has_dropped_every_style_that_is_held()
    {
        ContentHolds("""{"note":"x"}""", """{"tone":"calm","bleed":"full"}""");
        FieldDefines(2, "note"); // answered with an empty list of styles

        OpenListingStyles("tone", "bleed");
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    public void No_style_is_called_dropped_while_DynamicFields_cannot_say(HttpStatusCode answer)
    {
        ContentHolds("""{"note":"x"}""", """{"tone":"calm","bleed":"full"}""");
        Api.Answer(HttpMethod.Get, FieldPath, _ => new HttpResponseMessage(answer));

        var page = OpenWith("Edit values");

        page.WaitForAssertion(() => Api.Calls.ShouldContain(c => c.Path == FieldPath));
        page.FindAll(".ct-dropped").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("""{"field": {"properties": [{"key": "note"}]}}""")]
    [InlineData("""{"field": {"properties": [{"key": "note"}], "style": null}}""")]
    public void No_style_is_called_dropped_on_an_answer_without_the_fields_styles(string answer)
    {
        ContentHolds("""{"note":"x","legacy":"old"}""", """{"tone":"calm","bleed":"full"}""");
        Api.Answer(HttpMethod.Get, FieldPath, _ => FakeContentApi.Ok(Values(answer)));

        var page = OpenListing("legacy"); // the answer has the field's values, so it was read

        page.FindAll(OfStyles).ShouldBeEmpty();
    }

    [Fact]
    public void A_field_version_that_could_not_be_read_is_asked_for_its_styles_again_on_Refresh()
    {
        ContentHolds("""{"note":"x"}""", """{"tone":"calm","bleed":"full"}""");
        Api.Answer(HttpMethod.Get, FieldPath, _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var page = OpenWith("Edit values");
        page.WaitForAssertion(() => Api.Calls.ShouldContain(c => c.Path == FieldPath));
        FieldDefines(2, ["note"], ["tone"]);

        Click(page, "Refresh");

        page.WaitForAssertion(() => ListedStyles(page).ShouldBe(["bleed"]));
    }

    [Fact]
    public void After_an_edit_saved_at_a_newer_version_the_styles_listed_are_that_versions()
    {
        const string values = """{"note":"x"}""";
        const string style = """{"tone":"calm","width":"wide"}""";
        ContentHolds(values, style);
        FieldDefines(2, ["note"], ["tone", "width"]);
        FieldDefines(3, ["note"], ["tone"]);
        Api.Answer(HttpMethod.Put, SavePath, _ => FakeContentApi.Ok(AtFieldVersion(3, Holding(4, Values(values), Values(style)))));
        DialogAnswers(Answer(values, version: 3, style: """{"tone":"calm"}"""));
        var page = OpenWith("Edit values");
        page.FindAll(".ct-dropped").ShouldBeEmpty();

        Click(page, "Edit values");

        page.WaitForAssertion(() => ListedStyles(page).ShouldBe(["width"]));
    }

    // ------------------------------------------------------------ who is offered it

    [Fact]
    public void Where_the_values_may_not_be_edited_the_styles_are_listed_and_nothing_is_offered()
    {
        ContentHoldsAs("""{"note":"x"}""", RefuseEditing, """{"tone":"calm","bleed":"full"}""");
        FieldDefines(2, ["note"], ["tone"]);

        var page = OpenListingStyles("bleed");

        SetTo(page, "bleed").ShouldBe("full");
        page.FindAll(".ct-dropped button").ShouldBeEmpty();
    }

    [Fact]
    public async Task Where_the_values_may_not_be_edited_no_style_is_removed()
    {
        ContentHoldsAs("""{"note":"x"}""", RefuseEditing, """{"tone":"calm","bleed":"full"}""");
        FieldDefines(2, ["note"], ["tone"]);
        var page = OpenListingStyles("bleed");

        await ConfirmedStyle(page, "bleed", 3);

        Saves().ShouldBeEmpty();
    }

    // ------------------------------------------------------------ the question, and the save

    [Fact]
    public void Nothing_is_sent_before_the_question_about_a_style_is_answered()
    {
        ContentHoldsStyles("""{"tone":"calm","bleed":"full"}""");
        var page = OpenListingStyles("bleed");

        AskStyle(page, "bleed");

        var question = StyleQuestion(page);
        question.QuerySelector("strong")!.TextContent.ShouldBe("Remove the style “bleed”?");
        question.QuerySelectorAll("dt").Select(e => e.TextContent).ShouldBe(["It is set to"]);
        question.QuerySelectorAll("dd").Select(e => e.TextContent).ShouldBe(["full"]);
        JSInterop.VerifyFocusAsyncInvoke(); // on Cancel: the button that asked is gone
        Saves().ShouldBeEmpty();
    }

    [Fact]
    public void Cancel_leaves_the_style()
    {
        ContentHoldsStyles("""{"tone":"calm","bleed":"full"}""");
        var page = OpenListingStyles("bleed");
        AskStyle(page, "bleed");

        Click(page, "Cancel");

        page.FindAll(".ct-dropped [role=alertdialog]").ShouldBeEmpty();
        SetTo(page, "bleed").ShouldBe("full");
        Saves().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("\"full\"")]
    [InlineData("\"\"")]
    [InlineData("{\"base\": \"full\", \"md\": \"half\"}")]
    [InlineData("{}")]
    [InlineData("null")]
    public void A_confirmed_removal_saves_the_values_and_the_other_styles_as_they_are(string bleed)
    {
        // Beside the style that goes: one the field has and one more it has dropped, a dropped value and the files' pins.
        const string values = """{"note":"kept","legacy":"dropped too","$assets":{"f1":{"fileVersion":3}}}""";
        const string without = """{"tone":"calm","span":{"base":"full","md":"half"}}""";
        var held = new JsonObject
        {
            ["tone"] = "calm",
            ["bleed"] = JsonNode.Parse(bleed),
            ["span"] = new JsonObject { ["base"] = "full", ["md"] = "half" },
        };
        ContentHoldsStyles(held.ToJsonString(), values);
        Api.Answer(HttpMethod.Put, SavePath, _ => FakeContentApi.Ok(Holding(4, Values(values), Values(without))));
        var page = OpenListingStyles("bleed", "span");

        AskStyle(page, "bleed");
        Click(page, "Remove the style");

        var save = TheSave(page);
        save.GetProperty("version").GetInt32().ShouldBe(3);
        FieldVersionIn(save).ShouldBe(2);
        ShouldHaveSent(save, values);
        ShouldHaveSentStyle(save, without);
        page.WaitForAssertion(() => ListedStyles(page).ShouldBe(["span"]));
        Listed(page).ShouldBe(["legacy"]);
        page.FindAll("[role=alert]").ShouldBeEmpty();
    }

    [Fact]
    public void Each_style_removal_is_saved_on_the_version_the_one_before_left()
    {
        var values = Values("""{"note":"x"}""");
        ContentHoldsStyles("""{"bleed":"full","span":"half"}""");
        var saves = 0;
        Api.Answer(HttpMethod.Put, SavePath, _ => FakeContentApi.Ok(++saves == 1
            ? Holding(4, values, Values("""{"span":"half"}"""))
            : Holding(5, values, Values("{}"))));
        var page = OpenListingStyles("bleed", "span");

        AskStyle(page, "bleed");
        Click(page, "Remove the style");
        page.WaitForAssertion(() => ListedStyles(page).ShouldBe(["span"]));
        AskStyle(page, "span");
        Click(page, "Remove the style");

        page.WaitForAssertion(() => page.FindAll(".ct-dropped").ShouldBeEmpty());
        var sent = Saves();
        sent.Select(s => s.GetProperty("version").GetInt32()).ShouldBe([3, 4]);
        ShouldHaveSentStyle(sent[1], "{}"); // the last one leaves an empty style
    }

    [Fact]
    public void In_arabic_the_styles_and_the_question_are_in_arabic()
    {
        ContentHoldsStyles("""{"tone":"calm","bleed":"full","tint":null}""");
        Api.Answer(HttpMethod.Put, SavePath, _ => FakeContentApi.Ok(Holding(4, Values("""{"note":"x"}"""), Values("""{"tone":"calm","tint":null}"""))));
        UseCulture("ar");
        var page = OpenListingStyles("bleed", "tint");

        page.Find($"{OfStyles} h3").TextContent.ShouldBe("خيارات تنسيق لم تعد في الحقل");
        page.Find($"{OfStyles} > p").TextContent.ShouldBe(ArabicStyleNotice);
        SetTo(page, "tint").ShouldBe("(غير محدد)");
        StyleRemoveButton(page, "bleed").TextContent.ShouldBe("إزالة خيار التنسيق…");
        AskStyle(page, "bleed");
        StyleQuestion(page).QuerySelector("strong")!.TextContent.ShouldBe("إزالة خيار التنسيق «bleed»؟");
        StyleQuestion(page).QuerySelector("dt")!.TextContent.ShouldBe("مضبوط على");
        StyleEffects(page).ShouldBe(ArabicStyleEffects);
        page.FindAll("button").Select(b => b.TextContent).ShouldContain("إلغاء");
        Click(page, "إزالة خيار التنسيق");

        ShouldHaveSentStyle(TheSave(page), """{"tone":"calm","tint":null}""");
        page.WaitForAssertion(() => ListedStyles(page).ShouldBe(["tint"]));
    }

    // ------------------------------------------------------------ a value and a style of the same name

    [Fact]
    public void A_dropped_value_and_a_dropped_style_of_the_same_name_are_listed_apart()
    {
        ContentHoldsStyles("""{"span":"half"}""", """{"note":"x","span":"a text"}""");

        var page = OpenListingStyles("span");

        Listed(page).ShouldBe(["span"]);
        Holds(page, "span").ShouldBe("a text");
        SetTo(page, "span").ShouldBe("half");
    }

    [Fact]
    public void A_question_about_a_style_is_not_one_about_the_value_of_the_same_name()
    {
        ContentHoldsStyles("""{"span":"half"}""", """{"note":"x","span":"a text"}""");
        var page = OpenListingStyles("span");

        AskStyle(page, "span");

        page.FindAll(".ct-dropped [role=alertdialog]").Count.ShouldBe(1);
        StyleQuestion(page).QuerySelector("dd")!.TextContent.ShouldBe("half");
        RemoveButton(page, "span").TextContent.ShouldBe("Remove the value…");
    }

    [Fact]
    public void Removing_a_style_leaves_the_value_of_the_same_name()
    {
        const string values = """{"note":"x","span":"a text"}""";
        ContentHoldsStyles("""{"tone":"calm","span":"half"}""", values);
        Api.Answer(HttpMethod.Put, SavePath, _ => FakeContentApi.Ok(Holding(4, Values(values), Values("""{"tone":"calm"}"""))));
        var page = OpenListingStyles("span");

        AskStyle(page, "span");
        Click(page, "Remove the style");

        var save = TheSave(page);
        ShouldHaveSent(save, values);
        ShouldHaveSentStyle(save, """{"tone":"calm"}""");
        page.WaitForAssertion(() => page.FindAll(OfStyles).ShouldBeEmpty());
        Holds(page, "span").ShouldBe("a text");
    }

    [Fact]
    public void Removing_a_value_leaves_the_style_of_the_same_name()
    {
        const string style = """{"tone":"calm","span":"half"}""";
        ContentHoldsStyles(style, """{"note":"x","span":"a text"}""");
        Api.Answer(HttpMethod.Put, SavePath, _ => FakeContentApi.Ok(Holding(4, Values("""{"note":"x"}"""), Values(style))));
        var page = OpenListingStyles("span");

        Ask(page, "span");
        Click(page, "Remove the value");

        var save = TheSave(page);
        ShouldHaveSent(save, """{"note":"x"}""");
        ShouldHaveSentStyle(save, style);
        page.WaitForAssertion(() => page.FindAll(OfValues).ShouldBeEmpty());
        SetTo(page, "span").ShouldBe("half");
    }

    [Fact]
    public void A_dropped_style_is_listed_although_the_field_has_a_value_of_its_name()
    {
        ContentHoldsStyles("""{"note":"half"}""");

        var page = OpenListingStyles("note");

        page.FindAll(OfValues).ShouldBeEmpty();
    }

    [Fact]
    public void A_dropped_value_is_listed_alone_when_the_field_has_a_style_of_its_name()
    {
        ContentHoldsStyles("""{"tone":"calm"}""", """{"note":"x","tone":"a text"}""");

        var page = OpenListing("tone");

        page.FindAll(OfStyles).ShouldBeEmpty();
    }

    // ------------------------------------------------------------ when it changed meanwhile, or is refused

    [Theory]
    [InlineData("""{"tone":"calm","bleed":"half"}""", "half", """{"tone":"calm"}""")] // somebody set the style to something else
    [InlineData("""{"tone":"urgent","bleed":"full"}""", "full", """{"tone":"urgent"}""")] // somebody changed another style
    public void A_409_after_someone_changed_it_removes_no_style_until_asked_again(string meanwhile, string setToNow, string without)
    {
        var theirs = Values("""{"note":"theirs"}""");
        ContentHoldsStyles("""{"tone":"calm","bleed":"full"}""");
        var saves = 0;
        Api.Answer(HttpMethod.Put, SavePath, _ =>
        {
            if (++saves > 1) return FakeContentApi.Ok(Holding(6, theirs, Values(without)));
            Api.Answer(HttpMethod.Get, ReadPath, _ => FakeContentApi.Ok(Holding(5, theirs, Values(meanwhile))));
            return FakeContentApi.Problem(HttpStatusCode.Conflict, new { title = "Conflict", status = 409, detail = "It is at version 5, not 3; reload it and try again." });
        });
        var page = OpenListingStyles("bleed");

        AskStyle(page, "bleed");
        Click(page, "Remove the style");

        page.WaitForAssertion(() => Refusal(page).ShouldBe(StyleChangedMeanwhile));
        Saves().Count.ShouldBe(1);
        page.FindAll(".ct-dropped [role=alertdialog]").ShouldBeEmpty();
        SetTo(page, "bleed").ShouldBe(setToNow);

        AskStyle(page, "bleed");
        StyleQuestion(page).QuerySelector("dd")!.TextContent.ShouldBe(setToNow);
        Click(page, "Remove the style");

        page.WaitForAssertion(() => Saves().Count.ShouldBe(2));
        var again = Saves()[1];
        again.GetProperty("version").GetInt32().ShouldBe(5);
        ShouldHaveSent(again, """{"note":"theirs"}""");
        ShouldHaveSentStyle(again, without);
        page.WaitForAssertion(() => page.FindAll(".ct-dropped").ShouldBeEmpty());
    }

    [Fact]
    public void A_409_after_someone_else_removed_the_style_leaves_none_listed()
    {
        ContentHoldsStyles("""{"tone":"calm","bleed":"full"}""");
        Api.Answer(HttpMethod.Put, SavePath, _ =>
        {
            Api.Answer(HttpMethod.Get, ReadPath, _ => FakeContentApi.Ok(Holding(5, Values("""{"note":"x"}"""), Values("""{"tone":"calm"}"""))));
            return FakeContentApi.Problem(HttpStatusCode.Conflict, new { title = "Conflict", status = 409, detail = "It is at version 5, not 3; reload it and try again." });
        });
        var page = OpenListingStyles("bleed");

        AskStyle(page, "bleed");
        Click(page, "Remove the style");

        page.WaitForAssertion(() => page.FindAll(".ct-dropped").ShouldBeEmpty());
        Refusal(page).ShouldBe(StyleChangedMeanwhile);
        Saves().Count.ShouldBe(1);
    }

    [Fact]
    public void A_409_at_the_same_version_says_what_Content_said_and_leaves_the_style()
    {
        ContentHoldsStyles("""{"tone":"calm","bleed":"full"}""");
        Api.Answer(HttpMethod.Put, SavePath, _ => FakeContentApi.Problem(HttpStatusCode.Conflict,
            new { title = "Conflict", status = 409, detail = "It is locked by Mona until 14:00." }));
        var page = OpenListingStyles("bleed");

        AskStyle(page, "bleed");
        Click(page, "Remove the style");

        page.WaitForAssertion(() => Refusal(page).ShouldBe("409: It is locked by Mona until 14:00."));
        ListedStyles(page).ShouldBe(["bleed"]);
        Saves().Count.ShouldBe(1);
    }

    [Fact]
    public void A_refused_style_removal_says_why_and_leaves_the_style()
    {
        ContentHoldsStyles("""{"tone":"calm","bleed":"full"}""");
        Api.Answer(HttpMethod.Put, SavePath, _ => FakeContentApi.Problem(HttpStatusCode.Forbidden,
            new { title = "Forbidden", status = 403, detail = "Only the Desk edits this now." }));
        var page = OpenListingStyles("bleed");

        AskStyle(page, "bleed");
        Click(page, "Remove the style");

        page.WaitForAssertion(() => Refusal(page).ShouldBe("403: Only the Desk edits this now."));
        SetTo(page, "bleed").ShouldBe("full");
        StyleRemoveButton(page, "bleed").HasAttribute("disabled").ShouldBeFalse();
    }

    [Fact]
    public void A_question_about_a_style_at_a_version_no_longer_shown_closes()
    {
        ContentHoldsStyles("""{"tone":"calm","bleed":"full"}""");
        var page = OpenListingStyles("bleed");
        AskStyle(page, "bleed");
        Api.Answer(HttpMethod.Get, ReadPath, _ => FakeContentApi.Ok(Holding(4, Values("""{"note":"x"}"""), Values("""{"tone":"calm","bleed":"half"}"""))));

        Click(page, "Refresh");

        page.WaitForAssertion(() => SetTo(page, "bleed").ShouldBe("half"));
        page.FindAll(".ct-dropped [role=alertdialog]").ShouldBeEmpty();
        Saves().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_yes_to_a_question_about_a_style_at_another_version_sends_nothing()
    {
        ContentHoldsStyles("""{"tone":"calm","bleed":"full"}""");
        var page = OpenListingStyles("bleed");

        await ConfirmedStyle(page, "bleed", 2);

        page.WaitForAssertion(() => Refusal(page).ShouldBe(StyleChangedMeanwhile));
        Saves().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("tone")] // a style the field does define: that one is cleared in the dialog
    [InlineData("gone")] // nothing at all
    [InlineData("legacy")] // a value the field no longer defines, and no style
    public async Task Only_a_style_the_field_no_longer_defines_is_removed_this_way(string key)
    {
        ContentHoldsStyles("""{"tone":"calm","bleed":"full"}""", """{"note":"x","legacy":"old"}""");
        var page = OpenListingStyles("bleed");

        await ConfirmedStyle(page, key, 3);

        page.WaitForAssertion(() => Refusal(page).ShouldBe("This style is not there any more."));
        Saves().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_dropped_style_is_not_removed_as_a_value()
    {
        ContentHoldsStyles("""{"tone":"calm","bleed":"full"}""");
        var page = OpenListingStyles("bleed");

        await Confirmed(page, "bleed", 3);

        page.WaitForAssertion(() => Refusal(page).ShouldBe("This value is not there any more."));
        Saves().ShouldBeEmpty();
    }
}

/// <summary>Removing a style of a content item: what is said about it, and what of the item stays.</summary>
public sealed partial class ContentItemDroppedValuesTests
{
    protected override string StyleNotice => "Content does not send this content for review, or publish its post, while it holds a style its field no longer has. Saving the values keeps the style.";
    protected override string ArabicStyleNotice => "لا يرسل المحتوى هذا المحتوى للمراجعة، ولا ينشر منشوره، ما دام يحمل خيار تنسيق لم يعد في حقله. حفظ المحتوى يُبقي خيار التنسيق.";
    protected override string StyleChangedMeanwhile => "Someone changed this content meanwhile; it is reloaded. Look at the style again.";
    protected override string[] ArabicStyleEffects =>
    [
        "يُزال خيار التنسيق من المحتوى، في كل منشور يستخدمه.",
        "يبقى خيار التنسيق في الصفحة المنشورة حتى يُنشر منشورها من جديد. ويحتفظ به المحتوى في المراجعات السابقة لهذا المحتوى.",
    ];

    private const string StyleTaken = "The style is taken out of the content, in every post that uses the content.";
    private const string StyleKept = "A published page keeps the style until its post is published again. Content keeps it in the content's earlier revisions.";

    [Theory]
    [InlineData("\"full\"")]
    [InlineData("{\"base\": \"full\", \"md\": \"half\"}")]
    public void The_question_says_what_the_removal_of_a_style_takes(string bleed)
    {
        // A style has no translations, a text or not.
        ContentHoldsStyles($$"""{"bleed":{{bleed}}}""");
        var page = OpenListingStyles("bleed");

        AskStyle(page, "bleed");

        StyleEffects(page).ShouldBe([StyleTaken, StyleKept]);
    }

    [Theory]
    [InlineData("accepted", true)]
    [InlineData("in-review", false)]
    [InlineData("draft", false)]
    public void The_question_about_a_style_says_when_the_content_goes_back_to_the_desk(string stage, bool goesBack)
    {
        ContentHoldsAs("""{"note":"x"}""", held => ((ContentDetail)held).Stage = stage, """{"bleed":"full"}""");
        FieldDefines(2, ["note"], ["tone"]);
        Api.Answer(HttpMethod.Get, "api/content/pipeline", _ => FakeContentApi.Ok(new PipelineInfo
        {
            Definition = new PipelineDefinition
            {
                Key = "default",
                StartStage = "draft",
                Stages =
                [
                    new PipelineStage { Key = "draft", Kind = StageKind.Work },
                    new PipelineStage { Key = "in-review", Kind = StageKind.Review },
                    new PipelineStage { Key = "accepted", Kind = StageKind.Accepted, OnEdit = "in-review" },
                ],
            },
        }));
        var page = OpenListingStyles("bleed");

        AskStyle(page, "bleed");

        string[] expected = goesBack
            ? [StyleTaken, "The content goes back to the Desk: it has to be accepted again.", StyleKept]
            : [StyleTaken, StyleKept];
        StyleEffects(page).ShouldBe(expected);
    }

    [Fact]
    public void The_items_node_and_its_nested_parts_stay_when_a_style_is_removed()
    {
        ContentHoldsAs("""{"note":"x"}""", held => ((ContentDetail)held).Values.Children =
        [
            new PostNode { NodeId = "part-1", PostKind = "news.article", SchemaId = "block.text", SchemaVersion = 1, Content = Json(new { text = "inside" }), Style = Json(new { bleed = "the part's" }) },
        ], """{"bleed":"full"}""");
        FieldDefines(2, ["note"], ["tone"]);
        var page = OpenListingStyles("bleed");

        AskStyle(page, "bleed");
        Click(page, "Remove the style");

        var node = TheSave(page).GetProperty("values");
        node.GetProperty("nodeId").GetString().ShouldBe("note-1");
        node.GetProperty("postKind").GetString().ShouldBe("news.article");
        node.GetProperty("schemaId").GetString().ShouldBe(Field);
        var part = node.GetProperty("children").EnumerateArray().Single();
        part.GetProperty("nodeId").GetString().ShouldBe("part-1");
        part.GetProperty("style").GetProperty("bleed").GetString().ShouldBe("the part's");
    }
}

/// <summary>Removing a style of a post's kind: its approval, its translations, and the post page's unsaved forms.</summary>
public sealed partial class PostRootDroppedValuesTests
{
    protected override string StyleNotice => "Content does not approve, schedule or publish this post while it holds a style its field no longer has. Saving the values keeps the style.";
    protected override string ArabicStyleNotice => "لا يعتمد المحتوى هذا المنشور ولا يجدوله ولا ينشره ما دام يحمل خيار تنسيق لم يعد في حقله. حفظ المحتوى يُبقي خيار التنسيق.";
    protected override string StyleChangedMeanwhile => "Someone changed this post meanwhile; it is reloaded. Look at the style again.";
    protected override string[] ArabicStyleEffects =>
    [
        "يُزال خيار التنسيق من المنشور.",
        "يبقى خيار التنسيق في الصفحة المنشورة حتى يُنشر المنشور من جديد. ويحتفظ به المحتوى في المراجعات السابقة للمنشور.",
    ];

    private const string StyleTaken = "The style is taken out of the post.";
    private const string StyleKept = "A published page keeps the style until the post is published again. Content keeps it in the post's earlier revisions.";

    [Theory]
    [InlineData(PostState.Draft, null)]
    [InlineData(PostState.InReview, null)]
    [InlineData(PostState.Scheduled, "Its schedule is cancelled, and the Desk has to approve the post again.")]
    [InlineData(PostState.Approved, "The Desk has to approve the post again.")]
    [InlineData(PostState.Published, "The Desk has to approve the post again.")]
    public void The_question_says_what_the_removal_of_a_style_does_to_the_posts_approval(PostState state, string? approval)
    {
        ContentHoldsAs("""{"headline":"Rain"}""", held => ((PostDetail)held).State = state, """{"bleed":"full"}""");
        FieldDefines(2, ["headline"], ["tone"]);
        var page = OpenListingStyles("bleed");

        AskStyle(page, "bleed");

        string[] expected = approval is null ? [StyleTaken, StyleKept] : [StyleTaken, approval, StyleKept];
        StyleEffects(page).ShouldBe(expected);
    }

    [Fact]
    public void A_style_takes_no_translation_of_the_value_of_its_name_with_it()
    {
        ContentHoldsAs("""{"headline":"Rain","span":"An old teaser"}""",
            held => ((PostDetail)held).Translations = [Translated("ar", "span", "مقدمة قديمة")], """{"span":"half"}""");
        FieldDefines(2, ["headline"], ["tone"]);
        var page = OpenListingStyles("span");

        AskStyle(page, "span");

        StyleQuestion(page).QuerySelectorAll("dt").Select(e => e.TextContent).ShouldBe(["It is set to"]);
        StyleQuestion(page).QuerySelectorAll("dd").Select(e => e.TextContent).ShouldBe(["half"]);
        StyleEffects(page).ShouldBe([StyleTaken, StyleKept]);
    }

    [Fact]
    public async Task A_style_removal_waits_until_the_posts_own_changes_are_saved_or_dropped()
    {
        ContentHolds("""{"headline":"Rain"}""", """{"bleed":"full"}""");
        FieldDefines(2, ["headline"], ["tone"]);
        var page = OpenListingStyles("bleed");

        page.Find("#ct-edit-title").Change("Heavy rain in Cairo");

        page.WaitForAssertion(() => StyleRemoveButton(page, "bleed").HasAttribute("disabled").ShouldBeTrue());
        page.Find(".ct-dropped[data-kind=style] [role=status]").TextContent.ShouldBe("Save your changes to this post first, or press Refresh to drop them.");
        await ConfirmedStyle(page, "bleed", 3);
        Saves().ShouldBeEmpty();
        page.Find("#ct-edit-title").GetAttribute("value").ShouldBe("Heavy rain in Cairo");

        Click(page, "Refresh");

        page.WaitForAssertion(() => StyleRemoveButton(page, "bleed").HasAttribute("disabled").ShouldBeFalse());
        page.FindAll(".ct-dropped [role=status]").ShouldBeEmpty();
    }

    [Fact]
    public void A_post_made_from_a_title_and_a_body_has_no_styles_to_call_dropped()
    {
        ServePost(Post(p =>
        {
            p.Document.SchemaId = "legacy.basic";
            p.Document.SchemaVersion = 1;
            p.Document.Content = Json(new { title = "Rain in Cairo", body = "First rain of the season." });
            p.Document.Style = Json(new { bleed = "full" });
        }));

        var page = OpenWith("Fill in the values");

        page.FindAll(".ct-dropped").ShouldBeEmpty();
        Api.Calls.ShouldNotContain(c => c.Path.StartsWith("api/dynamicfields/", StringComparison.Ordinal));
    }
}
