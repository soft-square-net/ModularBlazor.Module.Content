using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.Core.PressAggregate;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Lists;

namespace soft.square.net.WebApi.Modules.Content.IntegrationTests.Data;

/// <summary>
/// SEO phase 3 (9a): the public lists' index, kept in the same save as each change of what readers get, through the
/// database: by language, section term and concept, newest first by the day a post first went live.
/// </summary>
public sealed class PublicLists : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);
    private readonly ContentDatabase _database = new();
    private DateTimeOffset _clock = Now;
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    private DateTimeOffset Tick() => _clock = _clock.AddMinutes(1);

    private async Task SeedAsync()
    {
        await using var context = _database.For("acme");
        await new EfRepository<Press>(context).AddAsync(Press.Create("daily", "Daily"), Ct);
        await new EfRepository<Category>(context).AddAsync(Category.Create("politics", "daily", "Politics", termId: 12), Ct);
        await new EfRepository<Category>(context).AddAsync(Category.Create("economy", "daily", "Economy", termId: 13), Ct);
    }

    /// <summary>A live post in this category, with an English slug.</summary>
    private async Task<int> LiveAsync(string title, string category = "politics")
    {
        int id;
        await using (var context = _database.For("acme"))
        {
            var post = Post.Create("owner-1", await context.Categories.SingleAsync(c => c.Id == category, Ct), title, "The body of " + title, Tick());
            post.Edit(PostEditor.Owner, "owner-1", Tick(), TimeSpan.Zero,
                new PostChange(Slugs: new Dictionary<string, string> { ["en"] = title.ToLowerInvariant() }));
            post.Submit("owner-1", Tick());
            post.Assign("manager-1", "reviewer-1", Tick());
            post.Approve("reviewer-1", Tick());
            context.Add(post);
            await context.SaveChangesAsync(Ct);
            id = post.Id;
        }
        await ChangeAsync(id, p => p.Publish("desk-1", Tick(), urlPrefix: "news"));
        return id;
    }

    private async Task ChangeAsync(int id, Action<Post> change)
    {
        await using var context = _database.For("acme");
        change((await new EfRepository<Post>(context).FirstOrDefaultAsync(new PostByIdSpec(id), Ct))!);
        await context.SaveChangesAsync(Ct);
    }

    private Task TranslateAsync(int id, string language) =>
        ChangeAsync(id, p => p.Translate("desk-1", language, new Dictionary<string, IReadOnlyDictionary<string, TranslatedText>>
        {
            ["$root"] = new Dictionary<string, TranslatedText> { ["title"] = new(JsonSerializer.SerializeToElement("Translated"), "x") }
        }, Tick()));

    private async Task<ListingPage> PageAsync(ListingFilter filter, int skip = 0, int take = 20)
    {
        await using var context = _database.For("acme");
        return await new PostListingStore(context).PageAsync(filter, skip, take, Ct);
    }

    private async Task<PostListing> ListingAsync(int id)
    {
        await using var context = _database.For("acme");
        return await context.PostListings.AsNoTracking().SingleAsync(l => l.PostId == id, Ct);
    }

    [Fact]
    public async Task APostIsListedInItsLanguagesNewestFirstAndUnderItsSectionTerm()
    {
        await SeedAsync();
        var budget = await LiveAsync("Budget");
        var bonds = await LiveAsync("Bonds", "economy");
        var vote = await LiveAsync("Vote");

        (await PageAsync(new ListingFilter("en"))).ShouldBe(new ListingPage(3, [vote, bonds, budget]), ListingComparer.Instance);
        (await PageAsync(new ListingFilter("en"), skip: 1, take: 1)).PostIds.ShouldBe([bonds]);
        (await PageAsync(new ListingFilter("en"), skip: 5)).ShouldBe(new ListingPage(3, []), ListingComparer.Instance);
        (await PageAsync(new ListingFilter("en", TermId: 12))).PostIds.ShouldBe([vote, budget]);
        (await PageAsync(new ListingFilter("en", TermId: 13))).PostIds.ShouldBe([bonds]);
        (await PageAsync(new ListingFilter("ar"))).Total.ShouldBe(0);

        // A translation lists it in that language too, by the same day.
        await TranslateAsync(budget, "ar");
        (await PageAsync(new ListingFilter("ar"))).PostIds.ShouldBe([budget]);
        (await PageAsync(new ListingFilter("ar", TermId: 12))).PostIds.ShouldBe([budget]);
    }

    [Fact]
    public async Task ACorrectionKeepsItsPlaceAndATakedownTakesItOffEveryList()
    {
        await SeedAsync();
        var budget = await LiveAsync("Budget");
        var vote = await LiveAsync("Vote");
        var first = await ListingAsync(budget);
        await using (var context = _database.For("acme"))
            (await new PostListingStore(context).IndexConceptsAsync(budget, ["34"], Ct)).ShouldBeTrue();
        (await ListingAsync(budget)).ConceptsIndexed.ShouldBeTrue();

        // A new version: listed by the day it first went live; its concepts are read again.
        await ChangeAsync(budget, p => p.EditByDesk("desk-1", "Budget, corrected", "A new body", Tick()));
        await ChangeAsync(budget, p => p.Publish("desk-1", Tick(), urlPrefix: "news"));
        var relisted = await ListingAsync(budget);
        relisted.SortAt.ShouldBe(first.SortAt);
        relisted.ConceptsIndexed.ShouldBeFalse();
        (await PageAsync(new ListingFilter("en"))).PostIds.ShouldBe([vote, budget]);

        await ChangeAsync(budget, p => p.Unpublish("desk-1", PostRemovalReasons.Takedown, "A court order", Tick()));
        (await PageAsync(new ListingFilter("en"))).PostIds.ShouldBe([vote]);
        (await PageAsync(new ListingFilter("en", ConceptId: "34"))).Total.ShouldBe(0);
        await using var reader = _database.For("acme");
        (await reader.PostListings.AnyAsync(l => l.PostId == budget, Ct)).ShouldBeFalse();
        (await reader.PostListingConcepts.AnyAsync(l => l.PostId == budget, Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task AConceptsListHasThePostsThatNameItOnceTheirConceptsAreRead()
    {
        await SeedAsync();
        var budget = await LiveAsync("Budget");
        var vote = await LiveAsync("Vote");

        await using (var context = _database.For("acme"))
        {
            var store = new PostListingStore(context);
            (await store.UnindexedAsync(10, Ct)).ShouldBe([budget, vote]);
            (await store.IndexConceptsAsync(budget, ["34", "7"], Ct)).ShouldBeTrue();
            (await store.IndexConceptsAsync(vote, ["34"], Ct)).ShouldBeTrue();
            (await store.IndexConceptsAsync(vote, ["99"], Ct)).ShouldBeFalse(); // already read
            (await store.UnindexedAsync(10, Ct)).ShouldBeEmpty();
        }
        (await PageAsync(new ListingFilter("en", ConceptId: "34"))).PostIds.ShouldBe([vote, budget]);
        (await PageAsync(new ListingFilter("en", ConceptId: "7"))).PostIds.ShouldBe([budget]);
        (await PageAsync(new ListingFilter("en", TermId: 12, ConceptId: "7"))).PostIds.ShouldBe([budget]);
        (await PageAsync(new ListingFilter("en", TermId: 13, ConceptId: "7"))).Total.ShouldBe(0);
    }

    [Fact]
    public async Task AnAuthorsListHasThePostsWithTheirBylineOnceTheyAreRead()
    {
        await SeedAsync();
        var budget = await LiveAsync("Budget");
        var vote = await LiveAsync("Vote");

        await using (var context = _database.For("acme"))
        {
            var store = new PostListingStore(context);
            (await store.UnindexedAuthorsAsync(10, Ct)).ShouldBe([budget, vote]);
            (await store.IndexAuthorsAsync(budget, ["s:mona-ali", "u:user-7"], Ct)).ShouldBeTrue();
            (await store.IndexAuthorsAsync(vote, ["s:sami"], Ct)).ShouldBeTrue();
            (await store.UnindexedAuthorsAsync(10, Ct)).ShouldBeEmpty();
        }
        // A post with both keys is listed once.
        var mona = await PageAsync(new ListingFilter("en", AuthorKeys: ["s:mona-ali", "u:user-7"]));
        (mona.Total, mona.PostIds).ShouldBe((1, mona.PostIds));
        mona.PostIds.ShouldBe([budget]);
        (await PageAsync(new ListingFilter("en", AuthorKeys: ["s:nobody"]))).Total.ShouldBe(0);
    }

    [Fact]
    public async Task PostsPublishedBeforeTheListsAreListedByTheBackfill()
    {
        await SeedAsync();
        var budget = await LiveAsync("Budget");
        var vote = await LiveAsync("Vote");
        await TranslateAsync(vote, "ar");
        await using (var context = _database.For("acme"))
        {
            context.PostListingLanguages.RemoveRange(context.PostListingLanguages);
            context.PostListings.RemoveRange(context.PostListings);
            await context.SaveChangesAsync(Ct);
        }
        (await PageAsync(new ListingFilter("en"))).Total.ShouldBe(0);

        await using (var context = _database.For("acme"))
            (await ContentBackfill.RecordListingsAsync(context, Ct)).ShouldBe(2);

        (await PageAsync(new ListingFilter("en"))).PostIds.ShouldBe([vote, budget]);
        (await PageAsync(new ListingFilter("ar"))).PostIds.ShouldBe([vote]);
        (await ListingAsync(budget)).ConceptsIndexed.ShouldBeFalse();
        await using (var context = _database.For("acme"))
            (await ContentBackfill.RecordListingsAsync(context, Ct)).ShouldBe(0); // once
    }

    [Fact]
    public async Task AKindsListHasItsPostsOnlyAndTheTypesSettingsAreKeptPerTenant()
    {
        await SeedAsync();
        var budget = await LiveAsync("Budget"); // an article
        var vote = await LiveAsync("Vote");

        (await PageAsync(new ListingFilter("en", PostKind: PostKinds.Article))).PostIds.ShouldBe([vote, budget]);
        (await PageAsync(new ListingFilter("en", PostKind: PostKinds.News))).Total.ShouldBe(0);

        await using (var context = _database.For("acme"))
        {
            var row = PostKindSettings.Create(PostKinds.News);
            row.Set(true, new Dictionary<string, string> { ["ar"] = "أخبار" }, "news", ["daily"], "admin", Now);
            var store = new ContentStore(context);
            store.Add(row);
            await store.SaveChangesAsync(Ct);
        }
        await using (var context = _database.For("acme"))
        {
            var row = (await new ContentStore(context).PostKindSettingsAsync(Ct)).ShouldHaveSingleItem();
            (row.ListPage, row.UrlPrefix, row.Names["ar"], row.PressIds.Single()).ShouldBe((true, "news", "أخبار", "daily"));
        }
        await using (var other = _database.For("globex"))
            (await new ContentStore(other).PostKindSettingsAsync(Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task EachTenantListsItsOwnPosts()
    {
        await SeedAsync();
        await LiveAsync("Budget");
        await using var other = _database.For("globex");
        (await new PostListingStore(other).PageAsync(new ListingFilter("en"), 0, 20, Ct)).Total.ShouldBe(0);
    }

    private sealed class ListingComparer : IEqualityComparer<ListingPage>
    {
        public static readonly ListingComparer Instance = new();
        public bool Equals(ListingPage? x, ListingPage? y) => x!.Total == y!.Total && x.PostIds.SequenceEqual(y.PostIds);
        public int GetHashCode(ListingPage obj) => obj.Total;
    }
}
