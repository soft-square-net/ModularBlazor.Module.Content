using System.Text.Json;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.Common;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Create;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Root;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Translate;
using soft.square.net.WebApi.Modules.Content.UseCases.Revisions;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

/// <summary>
/// Rich text permissions (E1b) through the save paths: who may change what, the writer's own work, and nothing stripped.
/// </summary>
public class RichTextHandlers
{
    private const string Linked = "<p>See <a href=\"https://example.com/x\" rel=\"noopener\">the report</a> today.</p>";
    private readonly PostFixture _fixture = new(PostBuilder.Owner);
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public RichTextHandlers() => _fixture.KindCatalog.RichText["block.paragraph"] = ["text"];

    private async Task<Post> CreateAsync(params PostNode[] children)
    {
        var categories = Substitute.For<IReadRepository<Category>>();
        categories.GetByIdAsync("politics", Arg.Any<CancellationToken>()).Returns(PostBuilder.Category());
        _fixture.Allow(ContentPermissions.Author);
        Post? saved = null;
        _fixture.Posts.AddAsync(Arg.Any<Post>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            saved = WithId(call.Arg<Post>(), 1);
            _fixture.Stored(saved);
            return saved;
        });
        var handler = new CreatePostHandler(categories, _fixture.Posts, _fixture.Store, _fixture.Split, _fixture.PostAccess, _fixture.Details,
            _fixture.Kinds, _fixture.Publisher, _fixture.Guard);
        (await handler.Handle(new CreatePostCommand("politics", "A title", "", PostKinds.News, Document(children)), Ct)).IsSuccess.ShouldBeTrue();
        return saved!;
    }

    private ContentItem Content(string nodeId) => _fixture.Store.Contents.Single(c => c.NodeId == nodeId);

    private string Text(string nodeId) => Content(nodeId).Node.Content.GetProperty("text").GetString()!;

    /// <summary>A post's paragraph holding this value as Content already stored it (written before the checks, or imported).</summary>
    private async Task<ContentItem> SeededAsync(string html)
    {
        await CreateAsync(Paragraph("p1", "seed"));
        var content = Content("p1");
        var stage = (await _fixture.Pipelines.CurrentAsync(Ct)).Stage(content.Stage);
        content.Edit(PostBuilder.Owner, content.Node with { Content = JsonSerializer.SerializeToElement(new { text = html }) }, stage,
            _fixture.Clock.GetUtcNow());
        return content;
    }

    /// <summary>A post's paragraph handed in by its writer, and a Desk editor signed in with these permissions.</summary>
    private async Task<ContentItem> SubmittedAsync(string html, params string[] permissions)
    {
        var content = await SeededAsync(html);
        content.Act(PostBuilder.Owner, _fixture.Pipelines.CurrentAsync(Ct).Result.Action("submit"), null, _fixture.Clock.GetUtcNow());
        _fixture.SignIn("desk");
        _fixture.Allow(ContentPermissions.Publish);
        foreach (var permission in permissions) _fixture.Allow(permission);
        _fixture.ContentReader.FirstOrDefaultAsync(Arg.Any<ContentDetailSpec>(), Arg.Any<CancellationToken>()).Returns(content);
        return content;
    }

    private async Task<Ardalis.Result.Result<ContentDetail>> EditAsync(ContentItem content, string html) =>
        await new EditContentHandler(_fixture.ContentChanges, _fixture.ContentAccess, _fixture.Pipelines, _fixture.RichText, _fixture.Guard)
            .Handle(new EditContentCommand(content.Id, content.Version, content.Node with
            {
                Content = JsonSerializer.SerializeToElement(new { text = html })
            }), Ct);

    [Theory]
    // no rich text right: not even the words
    [InlineData(null, "<p>Old <b>words</b></p>", "<p>New <b>words</b></p>", false)]
    // basic: words and basic marks
    [InlineData(ContentPermissions.RichTextBasic, "Old words", "New <strong>words</strong><br><u>here</u>", true)]
    [InlineData(ContentPermissions.RichTextBasic, "Old words", "<a href=\"/x\">New</a> words", false)]
    [InlineData(ContentPermissions.RichTextBasic, "Old words", "<h2>Heading</h2>", false)]
    [InlineData(ContentPermissions.RichTextBasic, "Old words", "<ul><li>One</li></ul>", false)]
    [InlineData(ContentPermissions.RichTextBasic, "Old words", "<blockquote>Said</blockquote>", false)]
    // basic with full formatting already there: the words may change, the formatting stays
    [InlineData(ContentPermissions.RichTextBasic, Linked, "<p>Read <a href=\"https://example.com/x\" rel=\"noopener\">the whole report</a> now.</p>", true)]
    [InlineData(ContentPermissions.RichTextBasic, Linked, "<p>See the report today.</p>", false)]
    [InlineData(ContentPermissions.RichTextBasic, Linked, "<p>See <a href=\"https://elsewhere.example\">the report</a> today.</p>", false)]
    [InlineData(ContentPermissions.RichTextBasic, Linked, "<p>See <a href=\"https://example.com/x\" rel=\"noopener\"></a> today.</p>", false)]
    // full: everything
    [InlineData(ContentPermissions.RichTextFull, "Old words", "<h2>Heading</h2><ul><li><a href=\"/x\">One</a></li></ul>", true)]
    [InlineData(ContentPermissions.RichTextFull, Linked, "<p>See the report today.</p>", true)]
    public async Task ASubmittedContentsRichTextIsChangedOnlyAsFarAsTheRightGoes(string? permission, string before, string after, bool saved)
    {
        var content = await SubmittedAsync(before, permission is null ? [] : [permission]);

        var result = await EditAsync(content, after);

        if (saved)
        {
            result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors));
            Text("p1").ShouldBe(after);
        }
        else
        {
            result.Status.ShouldBe(ResultStatus.Forbidden);
            Text("p1").ShouldBe(before);
        }
    }

    [Fact]
    public async Task AWriterFormatsTheirOwnWorkUntilTheyHandItIn()
    {
        await CreateAsync(Paragraph("p1", "Old words"));
        var content = Content("p1");
        _fixture.ContentReader.FirstOrDefaultAsync(Arg.Any<ContentDetailSpec>(), Arg.Any<CancellationToken>()).Returns(content);

        var result = await EditAsync(content, "<h2>Heading</h2><p><a href=\"/x\">link</a></p>");

        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors));
        result.Value.RichText.ShouldBe("full");
    }

    [Theory]
    [InlineData(null, "none")]
    [InlineData(ContentPermissions.RichTextBasic, "basic")]
    [InlineData(ContentPermissions.RichTextFull, "full")]
    public async Task APostSaysWhatTheCallerMayFormatInEachContent(string? permission, string level)
    {
        var content = await SubmittedAsync("Old", permission is null ? [] : [permission]);

        var detail = await _fixture.Details.GetAsync(1, Ct, seen: true);

        detail.Value.Contents.Single(c => c.ContentId == content.Id).RichText.ShouldBe(level);
    }

    [Fact]
    public async Task WhatIsPastedBeyondTheFormattingIsCleanedAway()
    {
        var content = await SubmittedAsync("Old", ContentPermissions.RichTextFull);

        (await EditAsync(content, "<p class=\"MsoNormal\" onclick=\"x()\"><span style=\"color:red\">New</span><script>alert(1)</script> <a href=\"javascript:alert(1)\">bad</a></p>"))
            .IsSuccess.ShouldBeTrue();

        Text("p1").ShouldBe("<p>New <a>bad</a></p>");
    }

    [Fact]
    public async Task ATagTheValueAlreadyHadIsKept()
    {
        var content = await SubmittedAsync("H<sub>2</sub>O", ContentPermissions.RichTextBasic);

        (await EditAsync(content, "Water is H<sub>2</sub>O")).IsSuccess.ShouldBeTrue();

        Text("p1").ShouldBe("Water is H<sub>2</sub>O");
    }

    [Fact]
    public async Task PlainValuesNeedNoRichTextRight()
    {
        _fixture.KindCatalog.RichText.Clear();
        var content = await SubmittedAsync("Old words");

        (await EditAsync(content, "New words")).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task AFieldDynamicFieldsDoesNotKnowCountsAsRichWhereItHoldsMarkup()
    {
        _fixture.KindCatalog.UnknownFields.Add("block.paragraph");
        var content = await SubmittedAsync("<p>Old</p>");

        (await EditAsync(content, "<p>New</p>")).Status.ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public async Task ASaveFailsWhileDynamicFieldsCannotSayWhatIsRichText()
    {
        var content = await SubmittedAsync("Old", ContentPermissions.RichTextBasic);
        _fixture.KindCatalog.Down = true;

        (await EditAsync(content, "<b>New</b>")).Status.ShouldBe(ResultStatus.Unavailable);
        Text("p1").ShouldBe("Old");
    }

    [Fact]
    public async Task ARestoreThatWouldBringBackALinkNeedsTheFullRight()
    {
        var content = await SubmittedAsync(Linked, ContentPermissions.RichTextFull);
        (await EditAsync(content, "<p>See the report today.</p>")).IsSuccess.ShouldBeTrue();
        _fixture.Access.HasPermissionAsync(ContentPermissions.RichTextFull, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns(false);
        _fixture.Allow(ContentPermissions.RichTextBasic);
        var restore = new RestoreContentRevisionHandler(_fixture.ContentChanges, _fixture.Store, _fixture.ContentAccess, _fixture.Pipelines,
            _fixture.RichText, _fixture.Guard);

        (await restore.Handle(new RestoreContentRevisionCommand(content.Id, content.Version, 2), Ct)).Status.ShouldBe(ResultStatus.Forbidden);

        _fixture.Allow(ContentPermissions.RichTextFull);
        (await restore.Handle(new RestoreContentRevisionCommand(content.Id, content.Version, 2), Ct)).IsSuccess.ShouldBeTrue();
        Text("p1").ShouldBe(Linked);
    }

    [Fact]
    public async Task AnothersPostRootAndTranslationsAreCheckedToo()
    {
        _fixture.KindCatalog.RichText[PostKinds.News] = ["description"];
        _fixture.KindCatalog.Values[PostKinds.News] = ["headline", "description"];
        var post = await CreateAsync();
        var now = _fixture.Clock.GetUtcNow();
        post.Submit(PostBuilder.Owner, now);
        post.Accept(PostBuilder.Manager, PostBuilder.Shift, now);
        post.Assign(PostBuilder.Manager, "reviewer", now);
        _fixture.SignIn("reviewer");
        _fixture.Allow(ContentPermissions.Review);
        var root = new ChangePostRootHandler(_fixture.Changes, _fixture.PostAccess, _fixture.Editors, _fixture.Kinds, _fixture.RichText, _fixture.Guard);
        var values = JsonSerializer.SerializeToElement(new { headline = "A title", description = "A <a href=\"/x\">summary</a>" });

        (await root.Handle(new ChangePostRootCommand(post.Id, post.Version, 1, values, null), Ct)).Status.ShouldBe(ResultStatus.Forbidden);

        _fixture.Allow(ContentPermissions.RichTextFull);
        var saved = await root.Handle(new ChangePostRootCommand(post.Id, post.Version, 1, values, null), Ct);
        saved.IsSuccess.ShouldBeTrue($"{saved.Status}: {string.Join("; ", saved.Errors)} {string.Join("; ", saved.ValidationErrors.Select(v => v.ErrorMessage))}");
        saved.Value.RichText.ShouldBe("full");
    }

    [Fact]
    public async Task ABasicTranslatorKeepsTheSourcesLinks()
    {
        var post = await CreateAsync(Paragraph("p1", Linked.Replace("\"", "\\\"")));
        var guard = _fixture.Guard;
        var source = post.Working.Children[0].NodeId;
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, TranslatedText>> Nodes(string html) =>
            new Dictionary<string, IReadOnlyDictionary<string, TranslatedText>>
            {
                [source] = new Dictionary<string, TranslatedText> { ["text"] = new(JsonSerializer.SerializeToElement(html), "hash") }
            };

        (await guard.TranslationAsync(post, "ar", Nodes("<p>انظر <a href=\"https://example.com/x\">التقرير</a>.</p>"), RichTextLevel.Basic, Ct))
            .IsSuccess.ShouldBeTrue();
        (await guard.TranslationAsync(post, "ar", Nodes("<p>انظر التقرير.</p>"), RichTextLevel.Basic, Ct))
            .Status.ShouldBe(ResultStatus.Forbidden);
        (await guard.TranslationAsync(post, "ar", Nodes("<p>انظر التقرير.</p>"), RichTextLevel.None, Ct))
            .Status.ShouldBe(ResultStatus.Forbidden);
        var cleaned = await guard.TranslationAsync(post, "ar", Nodes("<p onclick=\"x\">انظر</p>"), RichTextLevel.Full, Ct);
        cleaned.Value[source]["text"].Value.GetString().ShouldBe("<p>انظر</p>");
    }

    [Theory]
    [InlineData("a < b and c > d")]
    [InlineData("<p>One<br/>two</p>")]
    [InlineData("<p><a href='https://example.com'>x</a></p>")]
    public void AValueThatNeedsNoCleaningComesBackAsItWas(string html) => RichTextHtml.Clean(html).ShouldBe(html);

    [Theory]
    [InlineData("<img src=x onerror=alert(1)>hi", "hi")]
    [InlineData("a<!-- secret -->b", "ab")]
    [InlineData("<style>p{}</style><p>x</p>", "<p>x</p>")]
    [InlineData("<a href=\"//evil.example\">x</a>", "<a>x</a>")]
    [InlineData("<a href=\"https://ok.example\" target=\"_blank\">x</a>", "<a href=\"https://ok.example\" rel=\"noopener\">x</a>")]
    [InlineData("x <img src=\"unclosed", "x &lt;img src=\"unclosed")]
    public void CleaningDropsWhatARichTextValueMayNotHold(string html, string cleaned) => RichTextHtml.Clean(html).ShouldBe(cleaned);
}
