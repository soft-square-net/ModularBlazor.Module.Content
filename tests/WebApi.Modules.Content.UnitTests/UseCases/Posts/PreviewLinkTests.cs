using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.PreviewLink;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

/// <summary>The shareable preview link: its secret, the post's note of it, who makes it, and what a stranger with it may not do.</summary>
public class PreviewLinkTests
{
    private readonly PostFixture _fixture = new(PostBuilder.Owner);
    private CancellationToken Ct => TestContext.Current.CancellationToken;
    private DateTimeOffset Now => _fixture.Clock.Now;

    private Post Draft()
    {
        var post = WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "A title", "", Now, PostKinds.News), 7);
        _fixture.Stored(post);
        return post;
    }

    private IOptions<ContentOptions> Options(string site = "") => Microsoft.Extensions.Options.Options.Create(new ContentOptions { Render = { SiteBaseUrl = site } });

    private CreatePreviewLinkHandler Create(string site = "") => new(_fixture.Changes, _fixture.PostAccess, _fixture.DetailsOf(null), Options(site));

    [Fact]
    public void ASecretIs48HexCharactersAndOnlyItsHashIsKept()
    {
        var a = PreviewTokens.New();
        var b = PreviewTokens.New();

        a.ShouldNotBe(b);
        PreviewTokens.Looks(a).ShouldBeTrue();
        PreviewTokens.Hash(a).ShouldNotContain(a);
        PreviewTokens.Hash(a).ShouldBe(PreviewTokens.Hash(a));
        PreviewTokens.Hash(a).Length.ShouldBe(64); // fits the column
        PreviewTokens.Looks("short").ShouldBeFalse();
        PreviewTokens.Looks(null).ShouldBeFalse();
        PreviewTokens.Looks(new string('G', 48)).ShouldBeFalse();
    }

    [Fact]
    public void TheLinkIsANoteOnThePost_ItKeepsItsVersionAndWorksUntilItEnds()
    {
        var post = Draft();
        var version = post.Version;

        post.CreatePreviewLink(PostBuilder.Owner, "hash", Now.AddHours(2), Now);

        post.Version.ShouldBe(version);
        post.HasPreviewLink(Now.AddHours(1)).ShouldBeTrue();
        post.HasPreviewLink(Now.AddHours(3)).ShouldBeFalse();
        post.History.ShouldContain(e => e.Action == Post.PreviewLinkCreatedAction);
    }

    [Fact]
    public void ALinkMustEndInTheFutureAndWithinFourteenDays()
    {
        var post = Draft();

        Should.Throw<DomainException>(() => post.CreatePreviewLink(PostBuilder.Owner, "hash", Now.AddMinutes(-1), Now));
        Should.Throw<DomainException>(() => post.CreatePreviewLink(PostBuilder.Owner, "hash", Now.AddDays(15), Now));
        post.PreviewTokenHash.ShouldBeNull();
    }

    [Fact]
    public void ANewLinkReplacesTheOldOne_AndRevokingEndsIt()
    {
        var post = Draft();
        post.CreatePreviewLink(PostBuilder.Owner, "first", Now.AddDays(1), Now);
        post.CreatePreviewLink(PostBuilder.Owner, "second", Now.AddDays(1), Now);

        post.PreviewTokenHash.ShouldBe("second");

        post.RevokePreviewLink(PostBuilder.Owner, Now);

        post.PreviewTokenHash.ShouldBeNull();
        post.PreviewExpiresAt.ShouldBeNull();
        post.History.Count(e => e.Action == Post.PreviewLinkRevokedAction).ShouldBe(1);
        post.RevokePreviewLink(PostBuilder.Owner, Now); // nothing to end: no second entry
        post.History.Count(e => e.Action == Post.PreviewLinkRevokedAction).ShouldBe(1);
    }

    [Fact]
    public async Task TheHandlerMakesTheLinkAndGivesItsAddressOnTheSite()
    {
        var post = Draft();

        var result = await Create("https://news.example/").Handle(new CreatePreviewLinkCommand(post.Id, post.Version, null), Ct);

        result.IsSuccess.ShouldBeTrue(string.Join(" ", result.Errors));
        result.Value.Url.ShouldBe("https://news.example/preview/" + result.Value.Token);
        PreviewTokens.Looks(result.Value.Token).ShouldBeTrue();
        post.PreviewTokenHash.ShouldBe(PreviewTokens.Hash(result.Value.Token));
        (result.Value.ExpiresAt - Now).ShouldBe(TimeSpan.FromHours(CreatePreviewLinkHandler.DefaultHours));
        result.Value.Post.PreviewLinkExpiresAt.ShouldBe(result.Value.ExpiresAt);
    }

    [Fact]
    public async Task WithoutASiteAddressTheLinkIsAPath_AndBadHoursAreRefused()
    {
        var post = Draft();

        var made = await Create().Handle(new CreatePreviewLinkCommand(post.Id, post.Version, 24), Ct);
        var bad = await Create().Handle(new CreatePreviewLinkCommand(post.Id, post.Version, 24 * 15), Ct);

        made.Value.Url.ShouldStartWith("/preview/");
        bad.Status.ShouldBe(ResultStatus.Invalid);
    }

    [Fact]
    public async Task SomeoneWhoDoesNotSeeThePostCannotMakeALinkToIt()
    {
        var post = Draft();
        _fixture.SignIn("a-stranger");

        var result = await Create().Handle(new CreatePreviewLinkCommand(post.Id, post.Version, null), Ct);

        result.Status.ShouldBe(ResultStatus.NotFound);
        post.PreviewTokenHash.ShouldBeNull();
    }

    [Fact]
    public async Task AnUnknownOrMalformedSecretIsNotFound_WithoutTouchingTheRenderer()
    {
        var handler = new RenderPreviewHandler(_fixture.Reader, rendering: null!, TimeProvider.System);

        (await handler.Handle(new RenderPreviewQuery("nonsense"), Ct)).Status.ShouldBe(ResultStatus.NotFound);
        (await handler.Handle(new RenderPreviewQuery(PreviewTokens.New()), Ct)).Status.ShouldBe(ResultStatus.NotFound); // none stored
    }
}
