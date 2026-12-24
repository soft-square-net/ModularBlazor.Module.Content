using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Components;
using soft.square.net.Module.Content.Pages;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>
/// "Edit values" on values and styles Content holds but their field version no longer defines. DynamicFields' edit-content
/// dialog builds its answer from the values and styles its field version has, so such a value or style is in none of its
/// answers, and the page saves it as Content holds it. One the version does define is still removed by leaving it out. Run
/// for both pages that save the dialog's answer: a content item's, and a post's root.
/// </summary>
public abstract partial class DroppedValuesTests<TPage> : ContentPageHost
    where TPage : class, IComponent
{
    private const string EditContent = "Module.DynamicFields/edit-content";

    /// <summary>Every opening of the dialog: its parameters (as the host would send them) and options.</summary>
    private readonly List<(JsonElement Parameters, DialogOptions? Options)> _opened = [];

    protected DroppedValuesTests()
    {
        Dialogs.IsAvailable(EditContent).Returns(true);
        Dialogs.When(d => d.ShowAsync(EditContent, Arg.Any<object?>(), Arg.Any<DialogOptions?>(), Arg.Any<CancellationToken>()))
            .Do(call => _opened.Add((DialogResult.ToJson(call.ArgAt<object?>(1))!.Value, call.ArgAt<DialogOptions?>(2))));
    }

    /// <summary>The field the values are of, at its version 2.</summary>
    protected abstract string Field { get; }

    /// <summary>Where the page reads what it edits.</summary>
    protected abstract string ReadPath { get; }

    /// <summary>Where the page saves the values.</summary>
    protected abstract string SavePath { get; }

    /// <summary>
    /// What Content answers with: the page's subject at <paramref name="version"/>, holding <paramref name="values"/> and
    /// <paramref name="style"/>.
    /// </summary>
    protected abstract object Holding(int version, JsonElement values, JsonElement style);

    private object Holding(int version, JsonElement values) => Holding(version, values, Values("{}"));

    /// <summary>Everything else the page reads when it opens.</summary>
    protected abstract void ServePage();

    protected abstract IRenderedComponent<TPage> RenderPage();

    /// <summary>The values a save sent.</summary>
    protected abstract JsonElement ValuesIn(JsonElement save);

    /// <summary>The style a save sent.</summary>
    protected abstract JsonElement StyleIn(JsonElement save);

    /// <summary>The field version a save sent them at.</summary>
    protected abstract int FieldVersionIn(JsonElement save);

    protected static JsonElement Values(string json) => JsonDocument.Parse(json).RootElement.Clone();

    /// <summary>Content holds these values and styles, at version 3 of the page's subject, and takes a save of them.</summary>
    protected void ContentHolds(string values, string style = "{}")
    {
        ServePage();
        Api.Answer(HttpMethod.Get, ReadPath, _ => FakeContentApi.Ok(Holding(3, Values(values), Values(style))));
        Api.Answer(HttpMethod.Put, SavePath, _ => FakeContentApi.Ok(Holding(4, Values(values), Values(style))));
    }

    /// <summary>DynamicFields' answer for a version of the field: the values it defines, and no styles.</summary>
    protected void FieldDefines(int version, params string[] keys) => FieldDefines(version, keys, []);

    /// <summary>DynamicFields' answer for a version of the field: the values and the styles it defines.</summary>
    protected void FieldDefines(int version, string[] keys, string[] styles) =>
        Api.Answer(HttpMethod.Get, $"api/dynamicfields/fields/{Field}/versions/{version}", _ => FakeContentApi.Ok(new
        {
            field = new
            {
                key = Field,
                version,
                properties = keys.Select(k => new { key = k, label = k, kind = "Text" }).ToArray(),
                style = styles.Select(k => new { key = k, label = k }).ToArray(),
            },
        }));

    protected static DialogResult Answer(string values, int version = 2, string style = "{}") =>
        DialogResult.Ok(new { version, content = Values(values), style = Values(style) });

    protected int FieldReads() => Api.Calls.Count(c => c.Path.StartsWith("api/dynamicfields/", StringComparison.Ordinal));

    protected void DialogAnswers(params DialogResult[] answers) =>
        Dialogs.ShowAsync(EditContent, Arg.Any<object?>(), Arg.Any<DialogOptions?>(), Arg.Any<CancellationToken>())
            .Returns(answers[0], answers[1..]);

    protected IRenderedComponent<TPage> OpenWith(string button)
    {
        var page = RenderPage();
        page.WaitForAssertion(() => page.FindAll("button").Single(b => b.TextContent == button));
        return page;
    }

    protected static void Click(IRenderedComponent<TPage> page, string button) =>
        page.FindAll("button").Single(b => b.TextContent == button).Click();

    protected IRenderedComponent<TPage> EditValues()
    {
        var page = OpenWith("Edit values");
        Click(page, "Edit values");
        return page;
    }

    protected List<JsonElement> Saves() => [.. Api.BodiesOf(HttpMethod.Put, SavePath).Select(body => Values(body!))];

    protected JsonElement TheSave(IRenderedComponent<TPage> page)
    {
        page.WaitForAssertion(() => Saves().Count.ShouldBe(1));
        return Saves()[0];
    }

    protected void ShouldHaveSent(JsonElement save, string values) =>
        JsonElement.DeepEquals(ValuesIn(save), Values(values)).ShouldBeTrue($"sent {ValuesIn(save).GetRawText()}, expected {values}");

    protected void ShouldHaveSentStyle(JsonElement save, string style) =>
        JsonElement.DeepEquals(StyleIn(save), Values(style)).ShouldBeTrue($"sent the style {StyleIn(save).GetRawText()}, expected {style}");

    [Theory]
    [InlineData("\"keep me\"")]
    [InlineData("[\"Cairo\", \"Giza\"]")]
    [InlineData("{\"key\": \"7\", \"text\": \"Weather\", \"path\": [{\"key\": \"1\", \"text\": \"Egypt\"}]}")]
    [InlineData("0")]
    [InlineData("false")]
    [InlineData("null")]
    public void A_value_the_field_no_longer_defines_is_still_there_after_an_edit(string legacy)
    {
        string With(string note) => new JsonObject { ["note"] = note, ["legacy"] = JsonNode.Parse(legacy) }.ToJsonString();
        ContentHolds(With("old"));
        FieldDefines(2, "note");
        DialogAnswers(Answer("""{"note":"new"}"""));

        var page = EditValues();

        ShouldHaveSent(TheSave(page), With("new"));
    }

    [Fact]
    public void A_value_the_field_defines_is_removed_by_leaving_it_out()
    {
        ContentHolds("""{"note":"old","summary":"remove me","legacy":"keep me"}""");
        FieldDefines(2, "note", "summary");
        DialogAnswers(Answer("""{"note":"new"}"""));

        var page = EditValues();

        ShouldHaveSent(TheSave(page), """{"note":"new","legacy":"keep me"}""");
    }

    [Fact]
    public void Emptying_every_value_of_the_field_leaves_the_ones_it_no_longer_defines()
    {
        ContentHolds("""{"note":"old","legacy":"keep me"}""");
        FieldDefines(2, "note");
        DialogAnswers(Answer("{}"));

        var page = EditValues();

        ShouldHaveSent(TheSave(page), """{"legacy":"keep me"}""");
    }

    [Fact]
    public void A_value_that_the_newer_version_answered_no_longer_defines_is_still_there()
    {
        ContentHolds("""{"note":"old","teaser":"from version 2"}""");
        FieldDefines(2, "note", "teaser");
        FieldDefines(3, "note");
        DialogAnswers(Answer("""{"note":"new"}""", version: 3));

        var page = EditValues();

        var save = TheSave(page);
        FieldVersionIn(save).ShouldBe(3);
        ShouldHaveSent(save, """{"note":"new","teaser":"from version 2"}""");
    }

    [Fact]
    public void A_value_that_the_newer_version_answered_does_define_is_removed_by_leaving_it_out()
    {
        ContentHolds("""{"note":"old","teaser":"remove me"}""");
        FieldDefines(2, "note");
        FieldDefines(3, "note", "teaser");
        DialogAnswers(Answer("""{"note":"new"}""", version: 3));

        var page = EditValues();

        ShouldHaveSent(TheSave(page), """{"note":"new"}""");
    }

    [Fact]
    public void An_edit_that_leaves_nothing_out_is_saved_without_asking_DynamicFields()
    {
        ContentHolds("""{"note":"old"}""");
        FieldDefines(2, "note");
        DialogAnswers(Answer("""{"note":"new"}"""));
        var page = OpenWith("Edit values");
        var readToOpen = FieldReads(); // the item's page reads its field for the labels

        Click(page, "Edit values");

        ShouldHaveSent(TheSave(page), """{"note":"new"}""");
        FieldReads().ShouldBe(readToOpen);
    }

    [Fact]
    public void Nothing_is_saved_while_DynamicFields_cannot_say_which_values_the_field_has()
    {
        ContentHolds("""{"note":"old","legacy":"keep me"}""");
        Api.Answer(HttpMethod.Get, $"api/dynamicfields/fields/{Field}/versions/2", _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        DialogAnswers(Answer("""{"note":"new"}"""), DialogResult.Cancel());

        var page = EditValues();

        page.WaitForAssertion(() => _opened.Count.ShouldBe(2));
        Saves().ShouldBeEmpty();
        var (again, options) = _opened[1];
        options!.Title.ShouldBe("Not saved: Dynamic Fields could not say which values this field has, and saving without that could delete some. Try again. (Dynamic Fields answered 503.)");
        again.GetProperty("content").GetProperty("note").GetString().ShouldBe("new"); // what was typed
    }

    [Fact]
    public void In_arabic_the_reason_nothing_is_saved_is_in_arabic()
    {
        ContentHolds("""{"note":"old","legacy":"keep me"}""");
        Api.Answer(HttpMethod.Get, $"api/dynamicfields/fields/{Field}/versions/2", _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        DialogAnswers(Answer("""{"note":"new"}"""), DialogResult.Cancel());
        UseCulture("ar");

        var page = OpenWith("تعديل المحتوى");
        Click(page, "تعديل المحتوى");

        page.WaitForAssertion(() => _opened.Count.ShouldBe(2));
        Saves().ShouldBeEmpty();
        _opened[1].Options!.Title.ShouldBe("لم يُحفظ: تعذّرت معرفة قيم هذا الحقل من وحدة الحقول الديناميكية، والحفظ دون ذلك قد يحذف بعضها. حاول مرة أخرى. (ردت وحدة الحقول الديناميكية بالرمز 503.)");
    }

    [Theory]
    [InlineData("""{"note":"theirs","legacy":"changed meanwhile"}""", """{"note":"mine","legacy":"changed meanwhile"}""")]
    [InlineData("""{"note":"theirs"}""", """{"note":"mine"}""")]
    public void After_a_refused_save_what_is_kept_is_what_Content_holds_now(string meanwhile, string second)
    {
        ContentHolds("""{"note":"old","legacy":"keep me"}""");
        FieldDefines(2, "note");
        var saves = 0;
        Api.Answer(HttpMethod.Put, SavePath, _ =>
        {
            if (++saves > 1) return FakeContentApi.Ok(Holding(6, Values(second)));
            Api.Answer(HttpMethod.Get, ReadPath, _ => FakeContentApi.Ok(Holding(5, Values(meanwhile))));
            return FakeContentApi.Problem(HttpStatusCode.Conflict, new { title = "Conflict", status = 409, detail = "Changed meanwhile." });
        });
        DialogAnswers(Answer("""{"note":"mine"}"""), Answer("""{"note":"mine"}"""));

        var page = EditValues();

        page.WaitForAssertion(() => Saves().Count.ShouldBe(2));
        var sent = Saves();
        ShouldHaveSent(sent[0], """{"note":"mine","legacy":"keep me"}""");
        sent[1].GetProperty("version").GetInt32().ShouldBe(5);
        ShouldHaveSent(sent[1], second);
    }

    // ------------------------------------------------------------ styles

    [Theory]
    [InlineData("\"full\"")]
    [InlineData("{\"base\": \"full\", \"md\": \"half\"}")]
    [InlineData("null")]
    public void A_style_the_field_no_longer_defines_is_still_there_after_an_edit(string bleed)
    {
        var held = new JsonObject { ["tone"] = "calm", ["bleed"] = JsonNode.Parse(bleed) }.ToJsonString();
        ContentHolds("""{"note":"old"}""", held);
        FieldDefines(2, ["note"], ["tone"]);
        DialogAnswers(Answer("""{"note":"new"}""", style: """{"tone":"calm"}""")); // only the note was changed

        var page = EditValues();

        ShouldHaveSentStyle(TheSave(page), held);
    }

    [Fact]
    public void A_style_the_field_defines_is_removed_by_leaving_it_out()
    {
        ContentHolds("""{"note":"old"}""", """{"tone":"calm","width":"wide","bleed":"full"}""");
        FieldDefines(2, ["note"], ["tone", "width"]);
        DialogAnswers(Answer("""{"note":"old"}""", style: """{"tone":"urgent"}"""));

        var page = EditValues();

        ShouldHaveSentStyle(TheSave(page), """{"tone":"urgent","bleed":"full"}""");
    }

    [Fact]
    public void Clearing_every_style_of_the_field_leaves_the_ones_it_no_longer_defines()
    {
        ContentHolds("""{"note":"old"}""", """{"tone":"calm","bleed":"full"}""");
        FieldDefines(2, ["note"], ["tone"]);
        DialogAnswers(Answer("""{"note":"old"}"""));

        var page = EditValues();

        ShouldHaveSentStyle(TheSave(page), """{"bleed":"full"}""");
    }

    [Fact]
    public void A_style_that_the_newer_version_answered_no_longer_defines_is_still_there()
    {
        ContentHolds("""{"note":"old"}""", """{"tone":"calm","width":"wide"}""");
        FieldDefines(2, ["note"], ["tone", "width"]);
        FieldDefines(3, ["note"], ["tone"]);
        DialogAnswers(Answer("""{"note":"new"}""", version: 3, style: """{"tone":"calm"}"""));

        var page = EditValues();

        var save = TheSave(page);
        FieldVersionIn(save).ShouldBe(3);
        ShouldHaveSentStyle(save, """{"tone":"calm","width":"wide"}""");
    }

    [Fact]
    public void A_style_that_the_newer_version_answered_does_define_is_removed_by_leaving_it_out()
    {
        ContentHolds("""{"note":"old"}""", """{"tone":"calm","width":"wide"}""");
        FieldDefines(2, ["note"], ["tone"]);
        FieldDefines(3, ["note"], ["tone", "width"]);
        DialogAnswers(Answer("""{"note":"new"}""", version: 3, style: """{"tone":"calm"}"""));

        var page = EditValues();

        ShouldHaveSentStyle(TheSave(page), """{"tone":"calm"}""");
    }

    [Fact]
    public void A_value_and_a_style_of_the_same_name_are_told_apart()
    {
        // The field has a value "tone" and a style "width". Content also holds a style "tone" and a value "width".
        ContentHolds("""{"tone":"remove me","width":"keep me"}""", """{"tone":"calm","width":"wide"}""");
        FieldDefines(2, ["tone"], ["width"]);
        DialogAnswers(Answer("{}"));

        var page = EditValues();

        var save = TheSave(page);
        ShouldHaveSent(save, """{"width":"keep me"}""");
        ShouldHaveSentStyle(save, """{"tone":"calm"}""");
    }

    [Fact]
    public void A_value_and_a_style_the_field_no_longer_defines_are_kept_with_one_question_to_DynamicFields()
    {
        ContentHolds("""{"note":"old","legacy":"keep me"}""", """{"bleed":"full"}""");
        FieldDefines(2, "note");
        DialogAnswers(Answer("""{"note":"new"}"""));
        var page = OpenWith("Edit values");
        var readToOpen = FieldReads();

        Click(page, "Edit values");

        var save = TheSave(page);
        ShouldHaveSent(save, """{"note":"new","legacy":"keep me"}""");
        ShouldHaveSentStyle(save, """{"bleed":"full"}""");
        FieldReads().ShouldBe(readToOpen + 1);
    }

    [Fact]
    public void An_edit_that_leaves_no_style_out_is_saved_without_asking_DynamicFields()
    {
        ContentHolds("""{"note":"old"}""", """{"tone":"calm"}""");
        FieldDefines(2, ["note"], ["tone"]);
        DialogAnswers(Answer("""{"note":"new"}""", style: """{"tone":"urgent"}"""));
        var page = OpenWith("Edit values");
        var readToOpen = FieldReads();

        Click(page, "Edit values");

        ShouldHaveSentStyle(TheSave(page), """{"tone":"urgent"}""");
        FieldReads().ShouldBe(readToOpen);
    }

    [Fact]
    public void Nothing_is_saved_while_DynamicFields_cannot_say_which_styles_the_field_has()
    {
        ContentHolds("""{"note":"old"}""", """{"tone":"calm","bleed":"full"}""");
        Api.Answer(HttpMethod.Get, $"api/dynamicfields/fields/{Field}/versions/2", _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        DialogAnswers(Answer("""{"note":"new"}""", style: """{"tone":"urgent"}"""), DialogResult.Cancel());

        var page = EditValues();

        page.WaitForAssertion(() => _opened.Count.ShouldBe(2));
        Saves().ShouldBeEmpty();
        var (again, options) = _opened[1];
        options!.Title.ShouldBe("Not saved: Dynamic Fields could not say which styles this field has, and saving without that could delete some. Try again. (Dynamic Fields answered 503.)");
        again.GetProperty("content").GetProperty("note").GetString().ShouldBe("new"); // what was typed
        again.GetProperty("style").GetProperty("tone").GetString().ShouldBe("urgent"); // and what was chosen
    }

    [Theory]
    [InlineData("""{"field": {"properties": [{"key": "note"}]}}""")]
    [InlineData("""{"field": {"properties": [{"key": "note"}], "style": null}}""")]
    public void Nothing_is_saved_when_DynamicFields_answers_without_the_fields_styles(string answer)
    {
        ContentHolds("""{"note":"old"}""", """{"tone":"calm","bleed":"full"}""");
        Api.Answer(HttpMethod.Get, $"api/dynamicfields/fields/{Field}/versions/2", _ => FakeContentApi.Ok(Values(answer)));
        DialogAnswers(Answer("""{"note":"new"}""", style: """{"tone":"urgent"}"""), DialogResult.Cancel());

        var page = EditValues();

        page.WaitForAssertion(() => _opened.Count.ShouldBe(2));
        Saves().ShouldBeEmpty();
        _opened[1].Options!.Title.ShouldBe("Not saved: Dynamic Fields could not say which styles this field has, and saving without that could delete some. Try again. (Dynamic Fields answered without the field's styles.)");
    }

    [Fact]
    public void In_arabic_the_reason_nothing_is_saved_for_a_style_is_in_arabic()
    {
        ContentHolds("""{"note":"old"}""", """{"tone":"calm","bleed":"full"}""");
        Api.Answer(HttpMethod.Get, $"api/dynamicfields/fields/{Field}/versions/2", _ => FakeContentApi.Ok(Values("""{"field": {}}""")));
        DialogAnswers(Answer("""{"note":"new"}""", style: """{"tone":"urgent"}"""), DialogResult.Cancel());
        UseCulture("ar");

        var page = OpenWith("تعديل المحتوى");
        Click(page, "تعديل المحتوى");

        page.WaitForAssertion(() => _opened.Count.ShouldBe(2));
        Saves().ShouldBeEmpty();
        _opened[1].Options!.Title.ShouldBe("لم يُحفظ: تعذّرت معرفة خيارات التنسيق في هذا الحقل من وحدة الحقول الديناميكية، والحفظ دون ذلك قد يحذف بعضها. حاول مرة أخرى. (ردت وحدة الحقول الديناميكية دون خيارات التنسيق في الحقل.)");
    }

    [Theory]
    // Somebody changed the dropped style meanwhile, removed it, or added it.
    [InlineData("""{"tone":"calm","bleed":"full"}""", """{"tone":"calm","bleed":"half"}""", """{"tone":"urgent","bleed":"full"}""", """{"tone":"urgent","bleed":"half"}""")]
    [InlineData("""{"tone":"calm","bleed":"full"}""", """{"tone":"calm"}""", """{"tone":"urgent","bleed":"full"}""", """{"tone":"urgent"}""")]
    [InlineData("""{"tone":"calm"}""", """{"tone":"calm","bleed":"full"}""", """{"tone":"urgent"}""", """{"tone":"urgent","bleed":"full"}""")]
    public void After_a_refused_save_the_styles_kept_are_what_Content_holds_now(string held, string meanwhile, string first, string second)
    {
        var values = Values("""{"note":"old"}""");
        ContentHolds("""{"note":"old"}""", held);
        FieldDefines(2, ["note"], ["tone"]);
        var saves = 0;
        Api.Answer(HttpMethod.Put, SavePath, _ =>
        {
            if (++saves > 1) return FakeContentApi.Ok(Holding(6, values, Values(second)));
            Api.Answer(HttpMethod.Get, ReadPath, _ => FakeContentApi.Ok(Holding(5, values, Values(meanwhile))));
            return FakeContentApi.Problem(HttpStatusCode.Conflict, new { title = "Conflict", status = 409, detail = "Changed meanwhile." });
        });
        var mine = Answer("""{"note":"old"}""", style: """{"tone":"urgent"}""");
        DialogAnswers(mine, mine);

        var page = EditValues();

        page.WaitForAssertion(() => Saves().Count.ShouldBe(2));
        _opened[1].Options!.Title.ShouldBe("Not saved: 409: Changed meanwhile. Someone else changed these values meanwhile: saving again replaces theirs.");
        var sent = Saves();
        sent[0].GetProperty("version").GetInt32().ShouldBe(3);
        ShouldHaveSentStyle(sent[0], first);
        sent[1].GetProperty("version").GetInt32().ShouldBe(5);
        ShouldHaveSentStyle(sent[1], second);
    }
}

/// <summary>A content item's values (PUT /contents/{id}).</summary>
public sealed partial class ContentItemDroppedValuesTests : DroppedValuesTests<ContentItemPage>
{
    private static readonly Guid ItemId = Guid.Parse("0f5d6f2e-3b0a-4c7e-9a51-2a0a3c6d9b14");

    protected override string Field => "block.note";
    protected override string ReadPath => $"api/content/contents/{ItemId:D}";
    protected override string SavePath => ReadPath;

    protected override object Holding(int version, JsonElement values, JsonElement style) => new ContentDetail
    {
        Id = ItemId,
        NodeId = "note-1",
        FieldKey = Field,
        FieldVersion = 2,
        PostKind = "news.article",
        PressId = "press-1",
        CategoryId = "cat-1",
        CreatedBy = "u-owner",
        Stage = "draft",
        Revision = 1,
        Version = version,
        Title = "A note",
        CanEdit = true,
        Values = new PostNode
        {
            NodeId = "note-1",
            PostKind = "news.article",
            SchemaId = Field,
            SchemaVersion = 2,
            Content = values,
            Style = style,
        },
    };

    protected override void ServePage()
    {
        Api.Answer(HttpMethod.Get, "api/content/kinds", _ => FakeContentApi.Ok(Array.Empty<PostKindInfo>()));
        Api.Answer(HttpMethod.Get, "api/content/pipeline", _ => FakeContentApi.Ok(new PipelineInfo()));
        Api.Answer(HttpMethod.Get, "api/content/categories", _ => FakeContentApi.Ok(Array.Empty<CategoryDto>()));
        Api.Answer(HttpMethod.Get, "api/content/presses", _ => FakeContentApi.Ok(Array.Empty<PressDto>()));
    }

    protected override IRenderedComponent<ContentItemPage> RenderPage() => Render<ContentItemPage>(p => p.Add(x => x.Id, ItemId));

    protected override JsonElement ValuesIn(JsonElement save) => save.GetProperty("values").GetProperty("content");

    protected override JsonElement StyleIn(JsonElement save) => save.GetProperty("values").GetProperty("style");

    protected override int FieldVersionIn(JsonElement save) => save.GetProperty("values").GetProperty("schemaVersion").GetInt32();
}

/// <summary>A post's root values, those of its kind (PUT /posts/{id}/root).</summary>
public sealed partial class PostRootDroppedValuesTests : DroppedValuesTests<PostPage>
{
    protected override string Field => "news.article";
    protected override string ReadPath => $"api/content/posts/{PostId}";
    protected override string SavePath => $"api/content/posts/{PostId}/root";

    protected override object Holding(int version, JsonElement values, JsonElement style) => Post(p =>
    {
        p.Version = version;
        p.Document.Content = values;
        p.Document.Style = style;
    });

    protected override void ServePage() => ServePost(Post());

    protected override IRenderedComponent<PostPage> RenderPage() => Render<PostPage>(p => p.Add(x => x.Id, PostId));

    protected override JsonElement ValuesIn(JsonElement save) => save.GetProperty("content");

    protected override JsonElement StyleIn(JsonElement save) => save.GetProperty("style");

    protected override int FieldVersionIn(JsonElement save) => save.GetProperty("fieldVersion").GetInt32();

    [Fact]
    public void A_post_made_from_a_title_and_a_body_is_given_only_what_the_dialog_answered()
    {
        // Its old root (title, body) is no field's: Content moves it itself and refuses a root that would still hold it.
        ServePost(Post(p =>
        {
            p.Document.SchemaId = "legacy.basic";
            p.Document.SchemaVersion = 1;
            p.Document.Content = Json(new { title = "Rain in Cairo", body = "First rain of the season." });
        }));
        Api.Answer(HttpMethod.Put, SavePath, _ => FakeContentApi.Ok(Post(p => p.Version = 4)));
        FieldDefines(2, "headline");
        DialogAnswers(Answer("""{"headline":"Rain in Cairo"}"""));

        var page = OpenWith("Fill in the values");
        Click(page, "Fill in the values");

        ShouldHaveSent(TheSave(page), """{"headline":"Rain in Cairo"}""");
        // Up to the save: the saved post is of its kind, so the page reads that field afterwards.
        Api.Calls.TakeWhile(c => c.Method != HttpMethod.Put)
            .ShouldNotContain(c => c.Path.StartsWith("api/dynamicfields/", StringComparison.Ordinal));
    }
}
