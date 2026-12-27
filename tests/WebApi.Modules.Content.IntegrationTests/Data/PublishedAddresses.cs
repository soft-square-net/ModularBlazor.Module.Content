using System.Text.Json;
using Ardalis.Result;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.Content.Contracts;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Data.Messaging;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.Core.PressAggregate;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.ListPublished;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Resolve;

namespace soft.square.net.WebApi.Modules.Content.IntegrationTests.Data;

/// <summary>
/// Wave 6 B1: the public addresses of posts (resolve, redirects, gone, the published list) and the events that tell what
/// readers get, through the database and the outbox.
/// </summary>
public sealed class PublishedAddresses : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 9, 0, 0, TimeSpan.Zero);
    private readonly ContentDatabase _database = new();
    private DateTimeOffset _clock = Now;
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    /// <summary>Each change is a minute after the one before it.</summary>
    private DateTimeOffset Tick() => _clock = _clock.AddMinutes(1);

    private static Dictionary<string, string> Slugs(params (string Culture, string Slug)[] slugs) =>
        slugs.ToDictionary(s => s.Culture, s => s.Slug);

    private async Task SeedAsync()
    {
        await using var context = _database.For("acme");
        await new EfRepository<Press>(context).AddAsync(Press.Create("daily", "Daily"), Ct);
        await new EfRepository<Category>(context).AddAsync(Category.Create("politics", "daily", "Politics"), Ct);
        await new EfRepository<Category>(context).AddAsync(Category.Create("economy", "daily", "Economy"), Ct);
    }

    /// <summary>An approved post with these slugs.</summary>
    private async Task<int> ApprovedAsync(string title, params (string Culture, string Slug)[] slugs)
    {
        await using var context = _database.For("acme");
        var category = await context.Categories.SingleAsync(c => c.Id == "politics", Ct);
        var post = Post.Create("owner-1", category, title, "The body of " + title, Tick());
        if (slugs.Length > 0)
            post.Edit(PostEditor.Owner, "owner-1", Tick(), TimeSpan.Zero, new PostChange(Slugs: Slugs(slugs)));
        post.Submit("owner-1", Tick());
        post.Assign("manager-1", "reviewer-1", Tick());
        post.Approve("reviewer-1", Tick());
        context.Add(post);
        await context.SaveChangesAsync(Ct);
        return post.Id;
    }

    /// <summary>One change of a post, loaded and saved as a use case does.</summary>
    private async Task<string> ChangeAsync(int id, Action<Post> change)
    {
        await using var context = _database.For("acme");
        var post = (await new EfRepository<Post>(context).FirstOrDefaultAsync(new PostByIdSpec(id), Ct))!;
        change(post);
        await context.SaveChangesAsync(Ct);
        return post.PublicId;
    }

    private Task<string> PublishAsync(int id, string prefix = "news") => ChangeAsync(id, p => p.Publish("desk-1", Tick(), urlPrefix: prefix));

    private Task<string> SlugAsync(int id, params (string Culture, string Slug)[] slugs) =>
        ChangeAsync(id, p => p.Edit(PostEditor.Desk, "desk-1", Tick(), TimeSpan.Zero, new PostChange(Slugs: Slugs(slugs))));

    private async Task<Result<ResolvedAddress>> ResolveAsync(string prefix, string slug, string? culture = null, string tenant = "acme")
    {
        await using var context = _database.For(tenant);
        return await new ResolveAddressHandler(new EfRepository<Post>(context), new ContentStore(context),
                new PublishedFieldRules(Substitute.For<IPublishedFields>(), NullLogger<PublishedFieldRules>.Instance),
                corrections: new PublicCorrections(new EfRepository<Post>(context), NullLogger<PublicCorrections>.Instance))
            .Handle(new ResolveAddressQuery(prefix, slug, culture), Ct);
    }

    private async Task<ResolvedAddress> FoundAsync(string prefix, string slug, string? culture = null)
    {
        var result = await ResolveAsync(prefix, slug, culture);
        result.IsSuccess.ShouldBeTrue($"/{prefix}/{slug}: {string.Join(" ", result.Errors)}");
        return result.Value;
    }

    private async Task<PublishedPage> ListAsync(int page = 1, int pageSize = 100, string? prefix = null)
    {
        await using var context = _database.For("acme");
        return (await new ListPublishedHandler(new EfRepository<Post>(context)).Handle(new ListPublishedQuery(page, pageSize, prefix), Ct)).Value;
    }

    /// <summary>The data of the events of one type, oldest version first.</summary>
    private async Task<List<T>> EventsAsync<T>(string type, Func<T, int> order)
    {
        await using var reader = _database.For("acme");
        var rows = await reader.Set<OutboxMessage>().AsNoTracking().Where(o => o.Type == type).ToListAsync(Ct);
        return rows.Select(o => JsonDocument.Parse(o.Envelope).RootElement.GetProperty("data").Deserialize<T>(JsonSerializerOptions.Web)!)
            .OrderBy(order).ToList();
    }

    private Task<List<PostPublication>> Published() => EventsAsync<PostPublication>(ContentEventTypes.PostPublished, e => e.Version);
    private Task<List<PostPublication>> Updated() => EventsAsync<PostPublication>(ContentEventTypes.PostUpdated, e => e.Version);
    private Task<List<PostUnpublished>> Removed() => EventsAsync<PostUnpublished>(ContentEventTypes.PostUnpublished, e => e.Version);

    [Fact]
    public async Task APublishedPostResolvesAtEachOfItsAddressesInItsLanguagesSubfolder()
    {
        await SeedAsync();
        var id = await ApprovedAsync("Budget", ("en", "budget"), ("ar", "الميزانية"));
        (await ResolveAsync("en/news", "budget")).Status.ShouldBe(ResultStatus.NotFound); // not published yet
        var publicId = await PublishAsync(id);

        var english = await FoundAsync("en/news", "budget");
        english.Status.ShouldBe(AddressStatus.Found);
        english.PublicId.ShouldBe(publicId);
        english.Language.ShouldBe("en");
        english.Post!.Title.ShouldBe("Budget");
        english.Post.CanonicalPath.ShouldBe("/en/news/budget");
        english.Post.Language.ShouldBe("en");
        english.Post.Addresses.ShouldBe([new PublishedAddress("ar", "/ar/news/الميزانية"), new PublishedAddress("en", "/en/news/budget")]);

        var arabic = await FoundAsync("/ar/news/", "الميزانية", "ar-EG"); // the asked culture fits the path's language
        arabic.Status.ShouldBe(AddressStatus.Found);
        arabic.Post!.CanonicalPath.ShouldBe("/ar/news/الميزانية");
        (await FoundAsync("ar/news", "الميزانية")).Post!.CanonicalPath.ShouldBe("/ar/news/الميزانية");

        (await ResolveAsync("en/news", "Budget")).Status.ShouldBe(ResultStatus.NotFound); // character for character
        (await ResolveAsync("en/sport", "budget")).Status.ShouldBe(ResultStatus.NotFound);
        (await ResolveAsync("fr/news", "budget")).Status.ShouldBe(ResultStatus.NotFound); // not a language of the post
        (await ResolveAsync("en/news", "budget", tenant: "other")).Status.ShouldBe(ResultStatus.NotFound);

        var published = (await Published()).ShouldHaveSingleItem();
        published.PublicId.ShouldBe(publicId);
        published.Change.ShouldBe(PostPublicationChanges.Published);
        published.Permalink.ShouldBe("/news/الميزانية"); // the first culture
        published.PublicPath.ShouldBe($"/api/content/public/{publicId}");
        published.Addresses.ShouldBe([new PostAddressRef("en", "/news/budget"), new PostAddressRef("ar", "/news/الميزانية")], ignoreOrder: true);
        published.RedirectsFrom.ShouldBeEmpty();
        published.Categories.ShouldBe(["politics"]);
        published.OwnerId.ShouldBe("owner-1");
        (await Updated()).ShouldBeEmpty();
    }

    [Fact]
    public async Task EveryOtherWayToTheAddressAnswersMovedToTheLanguagesSubfolder()
    {
        await SeedAsync();
        var publicId = await PublishAsync(await ApprovedAsync("Budget", ("en", "budget"), ("ar", "الميزانية")));
        ResolvedAddress Moved(string location) => new(AddressStatus.Moved, publicId, location, Language: location.Split('/')[1]);

        // The addresses from before subfolders: to the same address in its own language, or in the one asked (?lang=).
        (await FoundAsync("news", "budget")).ShouldBe(Moved("/en/news/budget"));
        (await FoundAsync("news", "الميزانية")).ShouldBe(Moved("/ar/news/الميزانية"));
        (await FoundAsync("news", "budget", "ar")).ShouldBe(Moved("/ar/news/الميزانية"));
        (await FoundAsync("news", "budget", "fr")).ShouldBe(Moved("/en/news/budget")); // a language it has not: the address's
        // A language that has an address of its own, another one asked besides the path, a parent tag, another letter case.
        (await FoundAsync("ar/news", "budget")).ShouldBe(Moved("/ar/news/الميزانية"));
        (await FoundAsync("en/news", "budget", "ar")).ShouldBe(Moved("/ar/news/الميزانية"));
        (await FoundAsync("en-GB/news", "budget")).ShouldBe(Moved("/en/news/budget"));
        (await FoundAsync("EN/news", "budget")).ShouldBe(Moved("/en/news/budget"));
        // The asked culture that is the path's own changes nothing.
        (await FoundAsync("en/news", "budget", "en-US")).Status.ShouldBe(AddressStatus.Found);
    }

    [Fact]
    public async Task APostWithoutSlugsIsAddressedByItsPublicId()
    {
        await SeedAsync();
        var publicId = await PublishAsync(await ApprovedAsync("Plain"));

        (await FoundAsync("en/news", publicId)).Status.ShouldBe(AddressStatus.Found);
        (await FoundAsync("news", publicId, "en")).Location.ShouldBe($"/en/news/{publicId}");
        (await Published()).ShouldHaveSingleItem().Addresses.ShouldBe([new PostAddressRef(null, $"/news/{publicId}")]);
    }

    [Fact]
    public async Task ADraftSlugChangesNothingPublicUntilItIsPublishedThenTheOldAddressRedirects()
    {
        await SeedAsync();
        var id = await ApprovedAsync("Budget", ("en", "budget"));
        var publicId = await PublishAsync(id);

        await SlugAsync(id, ("en", "budget-2027"));

        (await FoundAsync("en/news", "budget")).Post!.CanonicalPath.ShouldBe("/en/news/budget");
        (await ResolveAsync("en/news", "budget-2027")).Status.ShouldBe(ResultStatus.NotFound);
        (await ListAsync()).Items.ShouldHaveSingleItem().CanonicalPath.ShouldBe("/en/news/budget");

        await PublishAsync(id);

        var old = await FoundAsync("en/news", "budget");
        old.ShouldBe(new ResolvedAddress(AddressStatus.Moved, publicId, "/en/news/budget-2027", Language: "en"));
        (await FoundAsync("news", "budget")).Location.ShouldBe("/en/news/budget-2027"); // and from before subfolders
        (await FoundAsync("en/news", "budget-2027")).Status.ShouldBe(AddressStatus.Found);
        var updated = (await Updated()).ShouldHaveSingleItem();
        updated.Change.ShouldBe(PostPublicationChanges.Republished);
        updated.RedirectsFrom.ShouldBe([new PostAddressRef("en", "/news/budget")]);

        // A changed prefix, at the next publication: both earlier addresses redirect straight to the current one.
        await SlugAsync(id, ("en", "budget-2027"));
        await PublishAsync(id, "economy");
        (await FoundAsync("en/news", "budget")).Location.ShouldBe("/en/economy/budget-2027");
        (await FoundAsync("en/news", "budget-2027")).Location.ShouldBe("/en/economy/budget-2027");

        // Back to an earlier address: it is live again, and nothing loops.
        await SlugAsync(id, ("en", "budget"));
        await PublishAsync(id);
        (await FoundAsync("en/news", "budget")).Status.ShouldBe(AddressStatus.Found);
        (await FoundAsync("en/economy", "budget-2027")).Location.ShouldBe("/en/news/budget");
    }

    [Fact]
    public async Task ALiveAddressWinsOverAnEarlierPostsRedirectFromIt()
    {
        await SeedAsync();
        var first = await ApprovedAsync("First", ("en", "budget"));
        var firstId = await PublishAsync(first);
        await SlugAsync(first, ("en", "budget-2027"));
        // The first post's live version still has /news/budget, though its working slug moved on.
        await using (var context = _database.For("acme"))
            (await new ContentStore(context).SlugOwnerAsync("en", "budget", exceptPostId: 0, Ct)).ShouldBe(first);
        await PublishAsync(first);
        await using (var context = _database.For("acme"))
            (await new ContentStore(context).SlugOwnerAsync("en", "budget", exceptPostId: 0, Ct)).ShouldBeNull();

        var second = await ApprovedAsync("Second", ("en", "budget"));
        // Not published yet: the redirect stands.
        (await FoundAsync("en/news", "budget")).Location.ShouldBe("/en/news/budget-2027");
        var secondId = await PublishAsync(second);

        var taken = await FoundAsync("en/news", "budget");
        taken.Status.ShouldBe(AddressStatus.Found);
        taken.PublicId.ShouldBe(secondId);

        // The first post's next event no longer claims it.
        await ChangeAsync(first, p => p.Translate("desk-1", "fr",
            new Dictionary<string, IReadOnlyDictionary<string, TranslatedText>>
            {
                ["$root"] = new Dictionary<string, TranslatedText> { ["title"] = new(JsonSerializer.SerializeToElement("Premier"), "x") }
            }, Tick()));
        var translated = (await Updated()).Last(e => e.PublicId == firstId);
        translated.Change.ShouldBe(PostPublicationChanges.Translations);
        translated.Languages.ShouldBe(["fr"]);
        translated.RedirectsFrom.ShouldBeEmpty();

        // And once the second is taken down, its address is gone: it was the last to hold it.
        await ChangeAsync(second, p => p.Unpublish("desk-1", PostRemovalReasons.Unpublished, null, Tick()));
        (await FoundAsync("en/news", "budget")).ShouldBe(new ResolvedAddress(AddressStatus.Gone, secondId) { GoneReason = PostRemovalReasons.Unpublished });
        (await FoundAsync("news", "budget")).ShouldBe(new ResolvedAddress(AddressStatus.Gone, secondId) { GoneReason = PostRemovalReasons.Unpublished });
        (await FoundAsync("en/news", "budget-2027")).PublicId.ShouldBe(firstId);
    }

    [Fact]
    public async Task APostPutOutAgainAfterACorrectionTellsReadersWhenAndAnUncorrectedOneDoesNot()
    {
        await SeedAsync();
        var id = await ApprovedAsync("Budget", ("en", "budget"));
        await PublishAsync(id);
        (await FoundAsync("en/news", "budget")).Post!.CorrectedAt.ShouldBeNull();

        await ChangeAsync(id, p => p.AskCorrection("owner-1", "The date is wrong", Tick()));
        await ChangeAsync(id, p => p.AcceptCorrection("desk-1", null, Tick()));
        // Back with its owner, the old version is still live and nothing is corrected yet.
        (await FoundAsync("en/news", "budget")).Post!.CorrectedAt.ShouldBeNull();

        await ChangeAsync(id, p => p.Submit("owner-1", Tick()));
        await ChangeAsync(id, p => p.Assign("manager-1", "reviewer-1", Tick()));
        await ChangeAsync(id, p => p.Approve("reviewer-1", Tick()));
        var again = Tick();
        await ChangeAsync(id, p => p.Publish("desk-1", again, urlPrefix: "news"));
        (await FoundAsync("en/news", "budget")).Post!.CorrectedAt.ShouldBe(again);
    }

    [Fact]
    public async Task ATakedownMakesEveryAddressGoneUntilThePostIsPublishedAgain()
    {
        await SeedAsync();
        var id = await ApprovedAsync("Budget", ("en", "budget"));
        await PublishAsync(id);
        await SlugAsync(id, ("en", "budget-2027"));
        var publicId = await PublishAsync(id);

        await ChangeAsync(id, p => p.Unpublish("desk-1", PostRemovalReasons.Takedown, "A court order", Tick()));

        foreach (var slug in new[] { "budget", "budget-2027" })
        {
            (await FoundAsync("en/news", slug)).ShouldBe(new ResolvedAddress(AddressStatus.Gone, publicId) { GoneReason = PostRemovalReasons.Takedown });
            (await FoundAsync("news", slug)).ShouldBe(new ResolvedAddress(AddressStatus.Gone, publicId) { GoneReason = PostRemovalReasons.Takedown });
        }
        (await ListAsync()).Total.ShouldBe(0);
        await using (var context = _database.For("acme"))
        {
            (await new EfRepository<Post>(context).FirstOrDefaultAsync(new PublishedPostByPublicIdSpec(publicId), Ct)).ShouldBeNull();
            var post = await context.Posts.AsNoTracking().Include(p => p.History).SingleAsync(p => p.Id == id, Ct);
            post.State.ShouldBe(PostState.AwaitingDeskReapproval);
            post.PublishedDocumentJson.ShouldBeNull();
            post.PublishedTitle.ShouldBeNull();
            post.History.OrderBy(h => h.At).Last().ShouldSatisfyAllConditions(
                h => h.Action.ShouldBe("taken down"), h => h.Detail.ShouldBe("A court order"));
        }

        var removed = (await Removed()).ShouldHaveSingleItem();
        removed.Reason.ShouldBe(PostRemovalReason.Takedown);
        removed.Permalink.ShouldBe("/news/budget-2027");
        removed.Addresses.Select(a => a.Path).ShouldBe(["/news/budget", "/news/budget-2027"]);
        await using (var reader = _database.For("acme"))
            (await reader.Set<OutboxMessage>().AsNoTracking().Select(o => o.Envelope).ToListAsync(Ct))
                .ShouldAllBe(envelope => !envelope.Contains("A court order")); // the note is for the history only

        await PublishAsync(id);
        (await FoundAsync("en/news", "budget-2027")).Status.ShouldBe(AddressStatus.Found);
        (await FoundAsync("en/news", "budget")).Location.ShouldBe("/en/news/budget-2027");
        (await Published()).Count.ShouldBe(2); // published again after the takedown
    }

    [Fact]
    public async Task FilingALivePostTellsItsNewCategories()
    {
        await SeedAsync();
        var id = await ApprovedAsync("Budget", ("en", "budget"));
        await using (var context = _database.For("acme"))
        {
            var categories = await context.Categories.ToListAsync(Ct);
            var post = (await new EfRepository<Post>(context).FirstOrDefaultAsync(new PostByIdSpec(id), Ct))!;
            post.ChangeCategories("desk-1", categories.Single(c => c.Id == "economy"), [], Tick()); // not live: nothing to tell
            await context.SaveChangesAsync(Ct);
        }
        (await Updated()).ShouldBeEmpty();
        await PublishAsync(id);
        await using (var context = _database.For("acme"))
        {
            var categories = await context.Categories.ToListAsync(Ct);
            var post = (await new EfRepository<Post>(context).FirstOrDefaultAsync(new PostByIdSpec(id), Ct))!;
            post.ChangeCategories("desk-1", categories.Single(c => c.Id == "politics"), categories, Tick());
            await context.SaveChangesAsync(Ct);
        }

        var filed = (await Updated()).ShouldHaveSingleItem();
        filed.Change.ShouldBe(PostPublicationChanges.Filing);
        filed.Categories.ShouldBe(["politics", "economy"]);
        filed.UpdatedAt.ShouldBeGreaterThan(filed.PublishedAt);
        (await ListAsync()).Items.ShouldHaveSingleItem().UpdatedAt.ShouldBe(filed.UpdatedAt);
    }

    [Fact]
    public async Task ThePublishedListPagesInAStableOrderAndNarrowsByPrefix()
    {
        await SeedAsync();
        var ids = new List<string>();
        foreach (var n in Enumerable.Range(1, 5))
            ids.Add(await PublishAsync(await ApprovedAsync($"Post {n}", ("en", $"post-{n}")), n == 5 ? "sport" : "news"));
        await ApprovedAsync("Never published", ("en", "never"));

        var first = await ListAsync(1, 2);
        first.Total.ShouldBe(5);
        first.Items.Select(i => i.PublicId).ShouldBe(ids.Take(2));
        (await ListAsync(3, 2)).Items.Select(i => i.PublicId).ShouldBe(ids.Skip(4));
        (await ListAsync(4, 2)).Items.ShouldBeEmpty();
        (await ListAsync(int.MaxValue, 500)).Items.ShouldBeEmpty();
        var sport = await ListAsync(prefix: "sport");
        sport.Total.ShouldBe(1);
        sport.Items.ShouldHaveSingleItem().Addresses.ShouldBe([new PublishedAddress("en", "/en/sport/post-5")]);

        await using var context = _database.For("acme");
        var handler = new ListPublishedHandler(new EfRepository<Post>(context));
        (await handler.Handle(new ListPublishedQuery(0), Ct)).Status.ShouldBe(ResultStatus.Invalid);
        (await handler.Handle(new ListPublishedQuery(1, 501), Ct)).Status.ShouldBe(ResultStatus.Invalid);
    }

    [Fact]
    public async Task PostsPublishedBeforeAddressesWereKeptGetTheirLiveOnes()
    {
        await SeedAsync();
        var id = await ApprovedAsync("Old", ("en", "old"));
        await PublishAsync(id);
        await using (var context = _database.For("acme"))
            await context.PostAddresses.ExecuteDeleteAsync(Ct); // as a post published before this change is stored
        (await ResolveAsync("en/news", "old")).Status.ShouldBe(ResultStatus.NotFound);
        (await ListAsync()).Items.ShouldHaveSingleItem().CanonicalPath.ShouldBe("/en/news/old");

        await using (var context = _database.For("acme"))
            (await ContentBackfill.RecordAddressesAsync(context, Ct)).ShouldBe(1);
        await using (var context = _database.For("acme"))
            (await ContentBackfill.RecordAddressesAsync(context, Ct)).ShouldBe(0);

        (await FoundAsync("en/news", "old")).Status.ShouldBe(AddressStatus.Found);
        (await Published()).Count.ShouldBe(1); // recording them is not a change of the post
        (await Updated()).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_pages_of_shared_contents_are_the_live_posts_among_their_origins()
    {
        await SeedAsync();
        var live = await ApprovedAsync("Live", ("en", "live-story"));
        var draft = await ApprovedAsync("Not live");
        var liveId = await PublishAsync(live);
        await using (var context = _database.For("acme"))
        {
            // A post from before public ids: its permanent id is legacy-{id}.
            var category = await context.Categories.SingleAsync(c => c.Id == "politics", Ct);
            var legacy = Post.Create("owner-1", category, "Legacy", "", Tick(), publicId: "");
            legacy.Submit("owner-1", Tick());
            legacy.Assign("manager-1", "reviewer-1", Tick());
            legacy.Approve("reviewer-1", Tick());
            context.Add(legacy);
            await context.SaveChangesAsync(Ct);
            legacy.Publish("desk-1", Tick(), urlPrefix: "news");
            await context.SaveChangesAsync(Ct);
        }
        var draftId = await ChangeAsync(draft, _ => { });

        await using var read = _database.For("acme");
        var legacyId = (await read.Posts.SingleAsync(p => p.Title == "Legacy", Ct)).Id;
        var found = await new EfRepository<Post>(read).ListAsync(
            new PublishedPostsByPublicIdsSpec([liveId, draftId, "nobody"], [legacyId, draft]), Ct);

        Assert.Equal(new[] { $"legacy-{legacyId}", liveId }.Order(StringComparer.Ordinal), found.Select(p => p.StablePublicId).Order(StringComparer.Ordinal));
        Assert.Equal("/news/live-story", found.Single(p => p.PublicId == liveId).CanonicalPath(["en"]));
    }
}
