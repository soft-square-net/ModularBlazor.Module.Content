using System.Net;
using System.Text.Json.Nodes;
using AngleSharp.Dom;
using soft.square.net.Module.Content.Pages;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>
/// "Remove the value…": both pages list the values Content holds that their field version no longer defines, and whoever
/// may edit the values takes one out after a question, with the same save the values are edited with.
/// </summary>
public abstract partial class DroppedValuesTests<TPage>
{
    /// <summary>Makes what <see cref="Holding"/> gave say that the user may not edit its values.</summary>
    protected abstract void RefuseEditing(object held);

    /// <summary>What <see cref="Holding"/> gave, with its values at another version of the field.</summary>
    protected abstract object AtFieldVersion(int fieldVersion, object held);

    /// <summary><see cref="ContentHolds"/>, with what the page reads changed by <paramref name="change"/>.</summary>
    protected void ContentHoldsAs(string values, Action<object> change, string style = "{}")
    {
        ContentHolds(values, style);
        Api.Answer(HttpMethod.Get, ReadPath, _ =>
        {
            var held = Holding(3, Values(values), Values(style));
            change(held);
            return FakeContentApi.Ok(held);
        });
    }

    /// <summary>What the page says Content refuses while such values are there, in English and in Arabic.</summary>
    protected abstract string Notice { get; }

    protected abstract string ArabicNotice { get; }

    /// <summary>What the page says when somebody changed its subject before the removal.</summary>
    protected abstract string ChangedMeanwhile { get; }

    /// <summary>What the question says a removal of a text does, in Arabic, for a draft without translations.</summary>
    protected abstract string[] ArabicEffects { get; }

    private string FieldPath => $"api/dynamicfields/fields/{Field}/versions/2";

    /// <summary>The list of the values the field no longer has; the styles it no longer has are listed beside them.</summary>
    private const string OfValues = ".ct-dropped[data-kind=value]";

    protected static string[] Listed(IRenderedComponent<TPage> page) =>
        [.. page.FindAll($"{OfValues} .ct-dropped-list > li").Select(row => row.GetAttribute("data-key")!)];

    /// <summary>The page, once it lists these values as ones their field no longer has.</summary>
    protected IRenderedComponent<TPage> OpenListing(params string[] keys)
    {
        var page = RenderPage();
        page.WaitForAssertion(() => Listed(page).ShouldBe(keys));
        return page;
    }

    protected static IElement RemoveButton(IRenderedComponent<TPage> page, string key) =>
        page.Find($"{OfValues} .ct-dropped-list > li[data-key='{key}'] > button");

    protected static void Ask(IRenderedComponent<TPage> page, string key) => RemoveButton(page, key).Click();

    protected static IElement Question(IRenderedComponent<TPage> page) => page.Find($"{OfValues} [role=alertdialog]");

    protected static string[] Effects(IRenderedComponent<TPage> page) =>
        [.. Question(page).QuerySelectorAll(".ct-dropped-effects li").Select(line => line.TextContent)];

    private static string Holds(IRenderedComponent<TPage> page, string key) =>
        page.Find($"{OfValues} .ct-dropped-list > li[data-key='{key}'] .ct-dropped-holding").TextContent;

    private static string Refusal(IRenderedComponent<TPage> page) => page.Find(".ct-error[role=alert]").TextContent;

    /// <summary>The user's yes to a question about this value, at this version of the page's subject.</summary>
    protected static Task Confirmed(IRenderedComponent<TPage> page, string key, int version) => Confirmed(page, DroppedKind.Value, key, version);

    private static Task Confirmed(IRenderedComponent<TPage> page, DroppedKind kind, string key, int version)
    {
        var list = page.FindComponents<DroppedValuesList>().Single(l => l.Instance.Kind == kind).Instance;
        return page.InvokeAsync(() => list.OnRemove.InvokeAsync(new DroppedValueRemoval(key, version)));
    }

    // ------------------------------------------------------------ what is listed

    [Fact]
    public void The_values_the_field_no_longer_defines_are_listed_with_what_they_hold()
    {
        ContentHolds("""
            {"note":"x","teaser":"<b>Old</b> teaser","cities":["Cairo","Giza"],"topic":{"key":"7","text":"Weather"},"count":0,"source":null}
            """);
        FieldDefines(2, "note");

        var page = OpenListing("teaser", "cities", "topic", "count", "source");

        page.Find(".ct-dropped h3").TextContent.ShouldBe("Values the field no longer has");
        page.Find(".ct-dropped > p").TextContent.ShouldBe(Notice);
        Holds(page, "teaser").ShouldBe("Old teaser");
        Holds(page, "cities").ShouldBe("Cairo, Giza");
        Holds(page, "topic").ShouldBe("Weather");
        Holds(page, "count").ShouldBe("0");
        Holds(page, "source").ShouldBe("(empty)");
    }

    [Fact]
    public void Nothing_shows_while_the_field_defines_every_value()
    {
        ContentHolds("""{"note":"x"}""");
        FieldDefines(2, "note");

        var page = OpenWith("Edit values");

        page.WaitForAssertion(() => Api.Calls.ShouldContain(c => c.Path == FieldPath));
        page.FindAll(".ct-dropped").ShouldBeEmpty();
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    public void No_value_is_called_dropped_while_DynamicFields_cannot_say(HttpStatusCode answer)
    {
        ContentHolds("""{"note":"x","legacy":"old"}""");
        Api.Answer(HttpMethod.Get, FieldPath, _ => new HttpResponseMessage(answer));

        var page = OpenWith("Edit values");

        page.WaitForAssertion(() => Api.Calls.ShouldContain(c => c.Path == FieldPath));
        page.FindAll(".ct-dropped").ShouldBeEmpty();
    }

    [Fact]
    public void No_value_is_called_dropped_on_an_answer_without_the_fields_values()
    {
        ContentHolds("""{"note":"x","legacy":"old"}""");
        Api.Answer(HttpMethod.Get, FieldPath, _ => FakeContentApi.Ok(new { field = new { key = Field, version = 2 } }));

        var page = OpenWith("Edit values");

        page.WaitForAssertion(() => Api.Calls.ShouldContain(c => c.Path == FieldPath));
        page.FindAll(".ct-dropped").ShouldBeEmpty();
    }

    [Fact]
    public void A_field_version_that_could_not_be_read_is_asked_for_again_on_Refresh()
    {
        ContentHolds("""{"note":"x","legacy":"old"}""");
        Api.Answer(HttpMethod.Get, FieldPath, _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var page = OpenWith("Edit values");
        page.WaitForAssertion(() => Api.Calls.ShouldContain(c => c.Path == FieldPath));
        FieldDefines(2, "note");

        Click(page, "Refresh");

        page.WaitForAssertion(() => Listed(page).ShouldBe(["legacy"]));
    }

    [Fact]
    public void What_is_pinned_of_the_files_is_no_value_of_the_fields_to_remove()
    {
        ContentHolds("""{"note":"x","legacy":"old","$assets":{"f1":{"fileVersion":3}}}""");
        FieldDefines(2, "note");

        OpenListing("legacy");
    }

    [Fact]
    public void After_an_edit_saved_at_a_newer_version_the_list_is_that_versions()
    {
        ContentHolds("""{"note":"old","teaser":"from version 2"}""");
        FieldDefines(2, "note", "teaser");
        FieldDefines(3, "note");
        var saved = Values("""{"note":"new","teaser":"from version 2"}""");
        Api.Answer(HttpMethod.Put, SavePath, _ => FakeContentApi.Ok(AtFieldVersion(3, Holding(4, saved))));
        DialogAnswers(Answer("""{"note":"new"}""", version: 3));
        var page = OpenWith("Edit values");
        page.FindAll(".ct-dropped").ShouldBeEmpty();

        Click(page, "Edit values");

        page.WaitForAssertion(() => Listed(page).ShouldBe(["teaser"]));
    }

    // ------------------------------------------------------------ who is offered it

    [Fact]
    public void Where_the_values_may_not_be_edited_they_are_listed_and_nothing_is_offered()
    {
        ContentHoldsAs("""{"note":"x","legacy":"old"}""", RefuseEditing);
        FieldDefines(2, "note");

        var page = OpenListing("legacy");

        Holds(page, "legacy").ShouldBe("old");
        page.FindAll(".ct-dropped button").ShouldBeEmpty();
    }

    [Fact]
    public async Task Where_the_values_may_not_be_edited_nothing_is_sent()
    {
        ContentHoldsAs("""{"note":"x","legacy":"old"}""", RefuseEditing);
        FieldDefines(2, "note");
        var page = OpenListing("legacy");

        await Confirmed(page, "legacy", 3);

        Saves().ShouldBeEmpty();
    }

    // ------------------------------------------------------------ the question, and the save

    [Fact]
    public void Nothing_is_sent_before_the_question_is_answered()
    {
        ContentHolds("""{"note":"x","legacy":"an old teaser"}""");
        FieldDefines(2, "note");
        var page = OpenListing("legacy");

        Ask(page, "legacy");

        var question = Question(page);
        question.QuerySelector("strong")!.TextContent.ShouldBe("Remove the value “legacy”?");
        question.QuerySelector("dt")!.TextContent.ShouldBe("It holds");
        question.QuerySelector("dd")!.TextContent.ShouldBe("an old teaser");
        JSInterop.VerifyFocusAsyncInvoke(); // on Cancel: the button that asked is gone
        Saves().ShouldBeEmpty();
    }

    [Fact]
    public void Cancel_leaves_the_value()
    {
        ContentHolds("""{"note":"x","legacy":"an old teaser"}""");
        FieldDefines(2, "note");
        var page = OpenListing("legacy");
        Ask(page, "legacy");

        Click(page, "Cancel");

        page.FindAll(".ct-dropped [role=alertdialog]").ShouldBeEmpty();
        Holds(page, "legacy").ShouldBe("an old teaser");
        Saves().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("\"drop me\"")]
    [InlineData("\"\"")]
    [InlineData("[\"Cairo\", \"Giza\"]")]
    [InlineData("{\"key\": \"7\", \"text\": \"Weather\", \"path\": [{\"key\": \"1\", \"text\": \"Egypt\"}]}")]
    [InlineData("0")]
    [InlineData("false")]
    [InlineData("null")]
    public void A_confirmed_removal_saves_the_other_values_as_they_are(string legacy)
    {
        ContentHolds(new JsonObject { ["note"] = "kept", ["legacy"] = JsonNode.Parse(legacy), ["teaser"] = "dropped too" }.ToJsonString());
        FieldDefines(2, "note");
        const string without = """{"note":"kept","teaser":"dropped too"}""";
        Api.Answer(HttpMethod.Put, SavePath, _ => FakeContentApi.Ok(Holding(4, Values(without))));
        var page = OpenListing("legacy", "teaser");

        Ask(page, "legacy");
        Click(page, "Remove the value");

        var save = TheSave(page);
        save.GetProperty("version").GetInt32().ShouldBe(3);
        FieldVersionIn(save).ShouldBe(2);
        ShouldHaveSent(save, without);
        page.WaitForAssertion(() => Listed(page).ShouldBe(["teaser"]));
        page.FindAll("[role=alert]").ShouldBeEmpty();
    }

    [Fact]
    public void A_removal_saves_the_style_as_it_is_a_style_the_field_no_longer_defines_too()
    {
        const string style = """{"tone":"calm","bleed":"full"}""";
        ContentHolds("""{"note":"kept","legacy":"drop me"}""", style);
        FieldDefines(2, ["note"], ["tone"]);
        var page = OpenListing("legacy");

        Ask(page, "legacy");
        Click(page, "Remove the value");

        ShouldHaveSentStyle(TheSave(page), style);
    }

    [Fact]
    public void Each_removal_is_saved_on_the_version_the_one_before_left()
    {
        ContentHolds("""{"note":"x","legacy":"old","teaser":"older"}""");
        FieldDefines(2, "note");
        var saves = 0;
        Api.Answer(HttpMethod.Put, SavePath, _ => FakeContentApi.Ok(++saves == 1
            ? Holding(4, Values("""{"note":"x","teaser":"older"}"""))
            : Holding(5, Values("""{"note":"x"}"""))));
        var page = OpenListing("legacy", "teaser");

        Ask(page, "legacy");
        Click(page, "Remove the value");
        page.WaitForAssertion(() => Listed(page).ShouldBe(["teaser"]));
        Ask(page, "teaser");
        Click(page, "Remove the value");

        page.WaitForAssertion(() => page.FindAll(".ct-dropped").ShouldBeEmpty());
        var sent = Saves();
        sent.Select(s => s.GetProperty("version").GetInt32()).ShouldBe([3, 4]);
        ShouldHaveSent(sent[1], """{"note":"x"}""");
    }

    [Fact]
    public void In_arabic_the_list_and_the_question_are_in_arabic()
    {
        ContentHolds("""{"note":"x","legacy":"old"}""");
        FieldDefines(2, "note");
        Api.Answer(HttpMethod.Put, SavePath, _ => FakeContentApi.Ok(Holding(4, Values("""{"note":"x"}"""))));
        UseCulture("ar");
        var page = OpenListing("legacy");

        page.Find(".ct-dropped h3").TextContent.ShouldBe("قيم لم تعد في الحقل");
        page.Find(".ct-dropped > p").TextContent.ShouldBe(ArabicNotice);
        Click(page, "إزالة القيمة…");
        Question(page).QuerySelector("strong")!.TextContent.ShouldBe("إزالة القيمة «legacy»؟");
        Question(page).QuerySelector("dt")!.TextContent.ShouldBe("ما فيها");
        Effects(page).ShouldBe(ArabicEffects);
        page.FindAll("button").Select(b => b.TextContent).ShouldContain("إلغاء");
        Click(page, "إزالة القيمة");

        ShouldHaveSent(TheSave(page), """{"note":"x"}""");
        page.WaitForAssertion(() => page.FindAll(".ct-dropped").ShouldBeEmpty());
    }

    // ------------------------------------------------------------ when it changed meanwhile, or is refused

    [Theory]
    [InlineData("""{"note":"theirs","legacy":"changed meanwhile"}""", "changed meanwhile")]
    [InlineData("""{"note":"theirs","legacy":"old"}""", "old")]
    public void A_409_after_someone_changed_it_removes_nothing_until_asked_again(string meanwhile, string holdsNow)
    {
        ContentHolds("""{"note":"x","legacy":"old"}""");
        FieldDefines(2, "note");
        var saves = 0;
        Api.Answer(HttpMethod.Put, SavePath, _ =>
        {
            if (++saves > 1) return FakeContentApi.Ok(Holding(6, Values("""{"note":"theirs"}""")));
            Api.Answer(HttpMethod.Get, ReadPath, _ => FakeContentApi.Ok(Holding(5, Values(meanwhile))));
            return FakeContentApi.Problem(HttpStatusCode.Conflict, new { title = "Conflict", status = 409, detail = "It is at version 5, not 3; reload it and try again." });
        });
        var page = OpenListing("legacy");

        Ask(page, "legacy");
        Click(page, "Remove the value");

        page.WaitForAssertion(() => Refusal(page).ShouldBe(ChangedMeanwhile));
        Saves().Count.ShouldBe(1);
        page.FindAll(".ct-dropped [role=alertdialog]").ShouldBeEmpty();
        Holds(page, "legacy").ShouldBe(holdsNow);

        Ask(page, "legacy");
        Question(page).QuerySelector("dd")!.TextContent.ShouldBe(holdsNow);
        Click(page, "Remove the value");

        page.WaitForAssertion(() => Saves().Count.ShouldBe(2));
        var again = Saves()[1];
        again.GetProperty("version").GetInt32().ShouldBe(5);
        ShouldHaveSent(again, """{"note":"theirs"}""");
        page.WaitForAssertion(() => page.FindAll(".ct-dropped").ShouldBeEmpty());
    }

    [Fact]
    public void A_409_after_someone_else_removed_it_leaves_nothing_listed()
    {
        ContentHolds("""{"note":"x","legacy":"old"}""");
        FieldDefines(2, "note");
        Api.Answer(HttpMethod.Put, SavePath, _ =>
        {
            Api.Answer(HttpMethod.Get, ReadPath, _ => FakeContentApi.Ok(Holding(5, Values("""{"note":"x"}"""))));
            return FakeContentApi.Problem(HttpStatusCode.Conflict, new { title = "Conflict", status = 409, detail = "It is at version 5, not 3; reload it and try again." });
        });
        var page = OpenListing("legacy");

        Ask(page, "legacy");
        Click(page, "Remove the value");

        page.WaitForAssertion(() => page.FindAll(".ct-dropped").ShouldBeEmpty());
        Refusal(page).ShouldBe(ChangedMeanwhile);
        Saves().Count.ShouldBe(1);
    }

    [Fact]
    public void A_409_at_the_same_version_says_what_Content_said()
    {
        ContentHolds("""{"note":"x","legacy":"old"}""");
        FieldDefines(2, "note");
        Api.Answer(HttpMethod.Put, SavePath, _ => FakeContentApi.Problem(HttpStatusCode.Conflict,
            new { title = "Conflict", status = 409, detail = "It is locked by Mona until 14:00." }));
        var page = OpenListing("legacy");

        Ask(page, "legacy");
        Click(page, "Remove the value");

        page.WaitForAssertion(() => Refusal(page).ShouldBe("409: It is locked by Mona until 14:00."));
        Listed(page).ShouldBe(["legacy"]);
        Saves().Count.ShouldBe(1);
    }

    [Fact]
    public void A_409_that_cannot_be_looked_into_says_what_Content_said()
    {
        ContentHolds("""{"note":"x","legacy":"old"}""");
        FieldDefines(2, "note");
        Api.Answer(HttpMethod.Put, SavePath, _ =>
        {
            Api.Answer(HttpMethod.Get, ReadPath, _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            return FakeContentApi.Problem(HttpStatusCode.Conflict, new { title = "Conflict", status = 409, detail = "It is at version 5, not 3; reload it and try again." });
        });
        var page = OpenListing("legacy");

        Ask(page, "legacy");
        Click(page, "Remove the value");

        page.WaitForAssertion(() => Refusal(page).ShouldBe("409: It is at version 5, not 3; reload it and try again."));
        Listed(page).ShouldBe(["legacy"]);
        Saves().Count.ShouldBe(1);
    }

    [Fact]
    public void A_refused_removal_says_why_and_leaves_the_value()
    {
        ContentHolds("""{"note":"x","legacy":"old"}""");
        FieldDefines(2, "note");
        Api.Answer(HttpMethod.Put, SavePath, _ => FakeContentApi.Problem(HttpStatusCode.Forbidden,
            new { title = "Forbidden", status = 403, detail = "Only the Desk edits this now." }));
        var page = OpenListing("legacy");

        Ask(page, "legacy");
        Click(page, "Remove the value");

        page.WaitForAssertion(() => Refusal(page).ShouldBe("403: Only the Desk edits this now."));
        Holds(page, "legacy").ShouldBe("old");
        RemoveButton(page, "legacy").HasAttribute("disabled").ShouldBeFalse();
    }

    [Fact]
    public void A_question_about_a_version_no_longer_shown_closes()
    {
        ContentHolds("""{"note":"x","legacy":"old"}""");
        FieldDefines(2, "note");
        var page = OpenListing("legacy");
        Ask(page, "legacy");
        Api.Answer(HttpMethod.Get, ReadPath, _ => FakeContentApi.Ok(Holding(4, Values("""{"note":"x","legacy":"changed meanwhile"}"""))));

        Click(page, "Refresh");

        page.WaitForAssertion(() => Holds(page, "legacy").ShouldBe("changed meanwhile"));
        page.FindAll(".ct-dropped [role=alertdialog]").ShouldBeEmpty();
        Saves().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_yes_to_a_question_about_another_version_sends_nothing()
    {
        ContentHolds("""{"note":"x","legacy":"old"}""");
        FieldDefines(2, "note");
        var page = OpenListing("legacy");

        await Confirmed(page, "legacy", 2);

        page.WaitForAssertion(() => Refusal(page).ShouldBe(ChangedMeanwhile));
        Saves().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("note")] // a value the field does define: that one is emptied in the dialog
    [InlineData("gone")] // no value at all
    public async Task Only_a_value_the_field_no_longer_defines_is_removed_this_way(string key)
    {
        ContentHolds("""{"note":"x","legacy":"old"}""");
        FieldDefines(2, "note");
        var page = OpenListing("legacy");

        await Confirmed(page, key, 3);

        page.WaitForAssertion(() => Refusal(page).ShouldBe("This value is not there any more."));
        Saves().ShouldBeEmpty();
    }
}

/// <summary>Removing a value of a content item: what is said about it, and what of the item stays.</summary>
public sealed partial class ContentItemDroppedValuesTests
{
    protected override void RefuseEditing(object held) => ((ContentDetail)held).CanEdit = false;

    protected override object AtFieldVersion(int fieldVersion, object held)
    {
        var item = (ContentDetail)held;
        item.FieldVersion = item.Values.SchemaVersion = fieldVersion;
        return item;
    }

    private void ItemHolds(string values, Action<ContentDetail> change) => ContentHoldsAs(values, held => change((ContentDetail)held));

    protected override string Notice => "Content does not send this content for review, or publish its post, while it holds a value its field no longer has. Saving the values keeps them.";
    protected override string ArabicNotice => "لا يرسل المحتوى هذا المحتوى للمراجعة، ولا ينشر منشوره، ما دام يحمل قيمة لم تعد في حقله. حفظ المحتوى يُبقيها.";
    protected override string ChangedMeanwhile => "Someone changed this content meanwhile; it is reloaded. Look at the value again.";
    protected override string[] ArabicEffects =>
    [
        "تُزال من المحتوى مع أي ترجمات لها، في كل منشور يستخدمه.",
        "تبقى في الصفحة المنشورة حتى يُنشر منشورها من جديد. ويحتفظ بها المحتوى في المراجعات السابقة لهذا المحتوى.",
    ];

    private const string Kept = "A published page keeps it until its post is published again. Content keeps it in the content's earlier revisions.";

    [Fact]
    public void A_value_the_field_no_longer_defines_is_listed_once_and_not_among_the_fields_values()
    {
        ContentHolds("""{"note":"a note","legacy":"an old teaser"}""");
        FieldDefines(2, "note");

        var page = OpenListing("legacy");

        page.FindAll(".ct-values dt").Select(row => row.TextContent).ShouldBe(["note"]);
    }

    [Fact]
    public void While_the_field_cannot_be_read_every_value_shows_under_its_key()
    {
        ContentHolds("""{"note":"a note","legacy":"an old teaser"}""");

        var page = OpenWith("Edit values");

        page.FindAll(".ct-values dt").Select(row => row.TextContent).ShouldBe(["note", "legacy"]);
    }

    [Fact]
    public void An_item_with_only_such_values_does_not_say_it_has_none()
    {
        ContentHolds("""{"legacy":"an old teaser"}""");
        FieldDefines(2, "note");

        var page = OpenListing("legacy");

        page.Markup.ShouldNotContain("No values yet.");
    }

    [Theory]
    [InlineData("\"a text\"", "It is taken out of the content with any translations of it, in every post that uses the content.")]
    [InlineData("[\"Cairo\", \"Giza\"]", "It is taken out of the content with any translations of it, in every post that uses the content.")]
    [InlineData("\"\"", "It is taken out of the content, in every post that uses the content.")]
    [InlineData("7", "It is taken out of the content, in every post that uses the content.")]
    [InlineData("{\"key\": \"7\", \"text\": \"Weather\"}", "It is taken out of the content, in every post that uses the content.")]
    public void The_question_says_what_the_removal_takes(string legacy, string taken)
    {
        ContentHolds($$"""{"note":"x","legacy":{{legacy}}}""");
        FieldDefines(2, "note");
        var page = OpenListing("legacy");

        Ask(page, "legacy");

        Effects(page).ShouldBe([taken, Kept]);
    }

    [Theory]
    [InlineData("accepted", true)]
    [InlineData("in-review", false)]
    [InlineData("draft", false)]
    public void The_question_says_when_the_content_goes_back_to_the_desk(string stage, bool goesBack)
    {
        ItemHolds("""{"note":"x","legacy":7}""", item => item.Stage = stage);
        FieldDefines(2, "note");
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
        var page = OpenListing("legacy");

        Ask(page, "legacy");

        string[] expected = goesBack
            ? ["It is taken out of the content, in every post that uses the content.", "The content goes back to the Desk: it has to be accepted again.", Kept]
            : ["It is taken out of the content, in every post that uses the content.", Kept];
        Effects(page).ShouldBe(expected);
    }

    [Fact]
    public void The_items_node_and_its_nested_parts_stay()
    {
        ItemHolds("""{"note":"x","legacy":"old"}""", item => item.Values.Children =
        [
            new PostNode { NodeId = "part-1", PostKind = "news.article", SchemaId = "block.text", SchemaVersion = 1, Content = Json(new { text = "inside" }), Style = Json(new { }) },
        ]);
        FieldDefines(2, "note");
        var page = OpenListing("legacy");

        Ask(page, "legacy");
        Click(page, "Remove the value");

        var node = TheSave(page).GetProperty("values");
        node.GetProperty("nodeId").GetString().ShouldBe("note-1");
        node.GetProperty("postKind").GetString().ShouldBe("news.article");
        node.GetProperty("schemaId").GetString().ShouldBe(Field);
        node.GetProperty("children").EnumerateArray().Single().GetProperty("nodeId").GetString().ShouldBe("part-1");
    }
}

/// <summary>Removing a value of a post's kind: its translations, its approval, and the post page's unsaved forms.</summary>
public sealed partial class PostRootDroppedValuesTests
{
    protected override void RefuseEditing(object held) => ((PostDetail)held).Actions.EditValues = false;

    protected override object AtFieldVersion(int fieldVersion, object held)
    {
        var post = (PostDetail)held;
        post.SchemaVersion = post.Document.SchemaVersion = fieldVersion;
        return post;
    }

    private void PostHolds(string values, Action<PostDetail> change) => ContentHoldsAs(values, held => change((PostDetail)held));

    protected override string Notice => "Content does not approve, schedule or publish this post while it holds a value its field no longer has. Saving the values keeps them.";
    protected override string ArabicNotice => "لا يعتمد المحتوى هذا المنشور ولا يجدوله ولا ينشره ما دام يحمل قيمة لم تعد في حقله. حفظ المحتوى يُبقيها.";
    protected override string ChangedMeanwhile => "Someone changed this post meanwhile; it is reloaded. Look at the value again.";
    protected override string[] ArabicEffects =>
    [
        "تُزال من المنشور.",
        "تبقى في الصفحة المنشورة حتى يُنشر المنشور من جديد. ويحتفظ بها المحتوى في المراجعات السابقة للمنشور.",
    ];

    private const string Kept = "A published page keeps it until the post is published again. Content keeps it in the post's earlier revisions.";

    private static PostTranslation Translated(string language, string key, object value) => new()
    {
        Language = language,
        UpdatedBy = "u-owner",
        UpdatedAt = DateTimeOffset.UnixEpoch,
        Nodes = new Dictionary<string, IDictionary<string, TranslatedText>>
        {
            ["$root"] = new Dictionary<string, TranslatedText> { [key] = new() { Value = Json(value), SourceHash = "h" } },
        },
    };

    [Fact]
    public void The_question_shows_the_translations_that_go_with_the_value()
    {
        PostHolds("""{"headline":"Rain","legacy":"An old teaser"}""",
            post => post.Translations = [Translated("fr", "legacy", "Un ancien chapô"), Translated("ar", "legacy", "مقدمة قديمة"), Translated("de", "headline", "Regen")]);
        FieldDefines(2, "headline");
        var page = OpenListing("legacy");

        Ask(page, "legacy");

        Question(page).QuerySelectorAll("dt").Select(e => e.TextContent).ShouldBe(["It holds", "Translation (ar)", "Translation (fr)"]);
        Question(page).QuerySelectorAll("dd").Select(e => e.TextContent).ShouldBe(["An old teaser", "مقدمة قديمة", "Un ancien chapô"]);
        Effects(page).ShouldBe(["It is taken out of the post with its translations.", Kept]);
    }

    [Fact]
    public void A_dropped_body_beside_the_plain_body_leaves_its_translated_text_behind()
    {
        PostHolds("""{"headline":"Rain","body":"What the body value held"}""",
            post => post.Translations = [Translated("ar", "body", "أول مطر في الموسم")]);
        FieldDefines(2, "headline");
        var page = OpenListing("body");

        Ask(page, "body");

        Question(page).QuerySelectorAll("dt").Select(e => e.TextContent).ShouldBe(["It holds"]);
        Effects(page).ShouldBe(["It is taken out of the post.", Kept]);
    }

    [Fact]
    public void A_dropped_body_of_a_post_without_a_plain_body_takes_its_translation_with_it()
    {
        PostHolds("""{"headline":"Rain","body":"What the body value held"}""", post =>
        {
            post.Body = null;
            post.Translations = [Translated("ar", "body", "أول مطر في الموسم")];
        });
        FieldDefines(2, "headline");
        var page = OpenListing("body");

        Ask(page, "body");

        Question(page).QuerySelectorAll("dt").Select(e => e.TextContent).ShouldBe(["It holds", "Translation (ar)"]);
        Effects(page).ShouldBe(["It is taken out of the post with its translations.", Kept]);
    }

    [Theory]
    [InlineData(PostState.Draft, null)]
    [InlineData(PostState.InReview, null)]
    [InlineData(PostState.Scheduled, "Its schedule is cancelled, and the Desk has to approve the post again.")]
    [InlineData(PostState.Approved, "The Desk has to approve the post again.")]
    [InlineData(PostState.Published, "The Desk has to approve the post again.")]
    public void The_question_says_what_the_removal_does_to_the_posts_approval(PostState state, string? approval)
    {
        PostHolds("""{"headline":"Rain","legacy":7}""", post => post.State = state);
        FieldDefines(2, "headline");
        var page = OpenListing("legacy");

        Ask(page, "legacy");

        string[] expected = approval is null ? ["It is taken out of the post.", Kept] : ["It is taken out of the post.", approval, Kept];
        Effects(page).ShouldBe(expected);
    }

    [Fact]
    public async Task A_removal_waits_until_the_posts_own_changes_are_saved_or_dropped()
    {
        ContentHolds("""{"headline":"Rain","legacy":"old"}""");
        FieldDefines(2, "headline");
        var page = OpenListing("legacy");

        page.Find("#ct-edit-title").Change("Heavy rain in Cairo");

        page.WaitForAssertion(() => RemoveButton(page, "legacy").HasAttribute("disabled").ShouldBeTrue());
        page.Find(".ct-dropped [role=status]").TextContent.ShouldBe("Save your changes to this post first, or press Refresh to drop them.");
        await Confirmed(page, "legacy", 3);
        Saves().ShouldBeEmpty();
        page.Find("#ct-edit-title").GetAttribute("value").ShouldBe("Heavy rain in Cairo");

        Click(page, "Refresh");

        page.WaitForAssertion(() => RemoveButton(page, "legacy").HasAttribute("disabled").ShouldBeFalse());
        page.FindAll(".ct-dropped [role=status]").ShouldBeEmpty();
    }

    [Fact]
    public void A_post_made_from_a_title_and_a_body_has_no_values_to_call_dropped()
    {
        ServePost(Post(p =>
        {
            p.Document.SchemaId = "legacy.basic";
            p.Document.SchemaVersion = 1;
            p.Document.Content = Json(new { title = "Rain in Cairo", body = "First rain of the season." });
        }));

        var page = OpenWith("Fill in the values");

        page.FindAll(".ct-dropped").ShouldBeEmpty();
        Api.Calls.ShouldNotContain(c => c.Path.StartsWith("api/dynamicfields/", StringComparison.Ordinal));
    }
}
