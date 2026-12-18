using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PressAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Create;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Edit;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

/// <summary>
/// Content types: a kind's list page, names and presses; a press that does not offer a kind gets no post of it, and a
/// post's root is made of its kind.
/// </summary>
public class ContentTypeHandlers
{
    private readonly PostFixture _fixture = new(PostBuilder.Owner);
    private readonly IReadRepository<Press> _presses = Substitute.For<IReadRepository<Press>>();
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<Result<PostKindSettingsDto>> SetAsync(string kind, bool listPage = false, Dictionary<string, string>? names = null,
        params string[] presses)
    {
        _presses.ListAsync(Arg.Any<CancellationToken>()).Returns([Press.Create("daily", "Daily"), Press.Create("weekly", "Weekly")]);
        return new SetPostKindSettingsHandler(_fixture.Store, _fixture.PostAccess, _fixture.Kinds, _presses)
            .Handle(new SetPostKindSettingsCommand(kind, listPage, names, presses), Ct).AsTask();
    }

    private async Task<IReadOnlyList<PublicPostKind>> PublicAsync() =>
        (await new ListPublicPostKindsHandler(_fixture.Store).Handle(new ListPublicPostKindsQuery(), Ct)).Value;

    private void AllowManage() =>
        _fixture.Access.ScopesAsync(ContentPermissions.Manage, Arg.Any<CancellationToken>()).Returns([AccessScope.Tenant]);

    private Task<Result<PostDetail>> CreateAsync(string kind, PostDocument? document = null)
    {
        var categories = Substitute.For<IReadRepository<Category>>();
        categories.GetByIdAsync("politics", Arg.Any<CancellationToken>()).Returns(PostBuilder.Category());
        _fixture.Allow(ContentPermissions.Author);
        _fixture.Posts.AddAsync(Arg.Any<Post>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var saved = WithId(call.Arg<Post>(), 1);
            _fixture.Stored(saved);
            return saved;
        });
        return new CreatePostHandler(categories, _fixture.Posts, _fixture.Store, _fixture.Split, _fixture.PostAccess, _fixture.Details,
                _fixture.Kinds, _fixture.Publisher, _fixture.Guard)
            .Handle(new CreatePostCommand("politics", "A title", "", kind, document), Ct).AsTask();
    }

    private static PostDocument Document(string schema) => PostDocument.NewRoot(schema, 1, hasHeadline: true, "A title");

    [Fact]
    public async Task ASavedTypeWithAListPageIsPublicWithItsPrefixAndNames()
    {
        AllowManage();

        var saved = await SetAsync("News", listPage: true, new() { ["AR"] = " أخبار ", ["en-GB"] = "News", ["fr"] = "  " });

        saved.IsSuccess.ShouldBeTrue(string.Join(" ", saved.ValidationErrors.Select(e => e.ErrorMessage)));
        saved.Value.UrlPrefix.ShouldBe("news"); // copied from the field
        var kind = (await PublicAsync()).ShouldHaveSingleItem();
        kind.Key.ShouldBe(PostKinds.News);
        kind.UrlPrefix.ShouldBe("news");
        kind.Names.ShouldBe(new Dictionary<string, string> { ["ar"] = "أخبار", ["en-gb"] = "News" });

        await SetAsync(PostKinds.News); // off again

        (await PublicAsync()).ShouldBeEmpty();
        _fixture.Store.KindSettings.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task OnlyATenantWideContentManagerSetsAType()
    {
        (await SetAsync(PostKinds.News, listPage: true)).Status.ShouldBe(ResultStatus.Forbidden);
        _fixture.Store.KindSettings.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("post.video", true, "daily", "en")] // no published field
    [InlineData("post.news", false, "monthly", "en")] // no such press
    [InlineData("post.news", false, "daily", "not a language")]
    public async Task WhatIsNotThereIsRefused(string kind, bool listPage, string press, string language)
    {
        AllowManage();

        var result = await SetAsync(kind, listPage, new() { [language] = "Name" }, press);

        result.IsSuccess.ShouldBeFalse();
        _fixture.Store.KindSettings.ShouldBeEmpty();
    }

    [Fact]
    public async Task ARetiredTypeKeepsItsPrefixAndCanLoseItsListPageOnly()
    {
        AllowManage();
        await SetAsync(PostKinds.News, listPage: true);
        _fixture.KindCatalog.Kinds.RemoveAll(k => k.Key == PostKinds.News);

        (await SetAsync(PostKinds.News, listPage: true)).IsSuccess.ShouldBeFalse();
        var off = await SetAsync(PostKinds.News);

        off.IsSuccess.ShouldBeTrue();
        off.Value.UrlPrefix.ShouldBe("news");
        (await PublicAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task SettingATypeIsUnavailableWhileDynamicFieldsIsDown()
    {
        AllowManage();
        _fixture.KindCatalog.Down = true;

        (await SetAsync(PostKinds.News)).Status.ShouldBe(ResultStatus.Unavailable);
    }

    [Fact]
    public async Task APressGetsNoPostOfATypeItDoesNotOffer()
    {
        AllowManage();
        await SetAsync(PostKinds.News, presses: "weekly"); // the category is the daily's

        var refused = await CreateAsync(PostKinds.News);

        refused.Status.ShouldBe(ResultStatus.Invalid);
        refused.ValidationErrors.ShouldHaveSingleItem().ErrorMessage.ShouldContain("does not offer the content type 'post.news'");
        await _fixture.Posts.DidNotReceiveWithAnyArgs().AddAsync(default!, Ct);
        (await CreateAsync(PostKinds.Article)).IsSuccess.ShouldBeTrue(); // no settings: every press
    }

    [Fact]
    public async Task APressThatIsNamedOffersTheType()
    {
        AllowManage();
        await SetAsync(PostKinds.News, presses: "daily");

        (await CreateAsync(PostKinds.News)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task APostsRootIsMadeOfItsKind()
    {
        var refused = await CreateAsync(PostKinds.News, Document(PostKinds.Article));

        refused.Status.ShouldBe(ResultStatus.Invalid);
        refused.ValidationErrors.ShouldHaveSingleItem().ErrorMessage.ShouldContain("its root schema id must be the kind");
        await _fixture.Posts.DidNotReceiveWithAnyArgs().AddAsync(default!, Ct);
        (await CreateAsync(PostKinds.News, Document(PostKinds.News))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task AnEditDoesNotGiveTheRootAnotherSchema()
    {
        var post = (await CreateAsync(PostKinds.News, Document(PostKinds.News))).Value;

        var edited = await new EditPostHandler(_fixture.Changes, _fixture.PostAccess, _fixture.Editors, _fixture.Split, _fixture.PostContents,
                _fixture.RichText, _fixture.Guard)
            .Handle(new EditPostCommand(post.Id, post.Version, "A title", "", Document(PostKinds.Article)), Ct);

        edited.Status.ShouldBe(ResultStatus.Invalid);
    }
}
