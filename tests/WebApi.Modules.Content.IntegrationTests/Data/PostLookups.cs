using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.Core.PressAggregate;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Data;

namespace soft.square.net.WebApi.Modules.Content.IntegrationTests.Data;

/// <summary>
/// The sources of the <c>content.posts</c> lookup (<see cref="PostLookupRows"/>) through the database. The platform's
/// engine is internal to the host, so these queries compose the sources the way it does: a search lowers both sides and
/// uses Contains, a filter compares the projected property, the order is the newest first then the key, a page is
/// take + 1 rows, and keys are an IN list. Each must translate to SQL (no client evaluation).
/// </summary>
public sealed class PostLookups : IDisposable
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
        await new EfRepository<Category>(context).AddAsync(Category.Create("politics", "daily", "Politics", "سياسة", termId: 12), Ct);
        await new EfRepository<Category>(context).AddAsync(Category.Create("economy", "daily", "Economy", "اقتصاد", termId: 13), Ct);
    }

    /// <summary>An approved post in this category, with a slug in <paramref name="language"/>.</summary>
    private async Task<int> ApprovedAsync(string title, string category = "politics", string language = "en", string kind = PostKinds.Article)
    {
        await using var context = _database.For("acme");
        var post = Post.Create("owner-1", await context.Categories.SingleAsync(c => c.Id == category, Ct), title, "The body of " + title, Tick(), kind);
        post.Edit(PostEditor.Owner, "owner-1", Tick(), TimeSpan.Zero,
            new PostChange(Slugs: new Dictionary<string, string> { [language] = "slug-" + title.ToLowerInvariant().Replace(' ', '-') }));
        post.Submit("owner-1", Tick());
        post.Assign("manager-1", "reviewer-1", Tick());
        post.Approve("reviewer-1", Tick());
        context.Add(post);
        await context.SaveChangesAsync(Ct);
        return post.Id;
    }

    private async Task<int> LiveAsync(string title, string category = "politics", string language = "en", string kind = PostKinds.Article)
    {
        var id = await ApprovedAsync(title, category, language, kind);
        await ChangeAsync(id, p => p.Publish("desk-1", Tick(), urlPrefix: "news"));
        return id;
    }

    private async Task ChangeAsync(int id, Action<Post> change)
    {
        await using var context = _database.For("acme");
        change((await new EfRepository<Post>(context).FirstOrDefaultAsync(new PostByIdSpec(id), Ct))!);
        await context.SaveChangesAsync(Ct);
    }

    /// <summary>A search or query page, as the engine runs it on the live source.</summary>
    private async Task<(List<PostLookupRow> Items, bool HasMore)> SearchAsync(
        string? q = null, Func<IQueryable<PostLookupRow>, IQueryable<PostLookupRow>>? filter = null, int skip = 0, int take = 20, string tenant = "acme")
    {
        await using var context = _database.For(tenant);
        var rows = PostLookupRows.Live(context);
        if (filter is not null) rows = filter(rows);
        if (q is not null)
        {
            var term = q.ToLowerInvariant();
            rows = rows.Where(r => (r.Title != null && r.Title.ToLower().Contains(term)) || (r.PublicId != null && r.PublicId.ToLower().Contains(term)));
        }
        var page = await rows.OrderByDescending(r => r.PublishedAt).ThenBy(r => r.Id).Skip(skip).Take(take + 1).ToListAsync(Ct);
        return (page.Take(take).ToList(), page.Count > take);
    }

    /// <summary>Resolving keys, as the engine runs it on the source of everything ever published.</summary>
    private async Task<List<PostLookupRow>> ResolveAsync(params int[] keys)
    {
        await using var context = _database.For("acme");
        var list = keys.ToList();
        return await PostLookupRows.EverPublished(context).Where(r => list.Contains(r.Id)).OrderBy(r => r.Id).ToListAsync(Ct);
    }

    [Fact]
    public async Task ListsLivePostsNewestFirstWithTheirHeadlineDateAndLanguage()
    {
        await SeedAsync();
        var budget = await LiveAsync("Budget");
        var draft = await ApprovedAsync("Not yet");
        var vote = await LiveAsync("Vote", language: "ar");

        var (items, hasMore) = await SearchAsync();
        items.Select(i => i.Id).ShouldBe([vote, budget]);
        hasMore.ShouldBeFalse();
        items.ShouldAllBe(i => i.Live);
        items.ShouldNotContain(i => i.Id == draft);

        var row = items.Single(i => i.Id == budget);
        row.Title.ShouldBe("Budget");
        row.Kind.ShouldBe(PostKinds.Article);
        row.CategoryId.ShouldBe("politics");
        row.Language.ShouldBe("en");
        row.PublicId.ShouldNotBeNullOrWhiteSpace();
        items.Single(i => i.Id == vote).Language.ShouldBe("ar");
        items.Single(i => i.Id == vote).PublishedAt.ShouldBeGreaterThan(row.PublishedAt);
    }

    [Fact]
    public async Task SearchesTheHeadlineAndThePublicId()
    {
        await SeedAsync();
        var budget = await LiveAsync("Budget passes");
        var vote = await LiveAsync("Vote count");

        (await SearchAsync("BUDGET")).Items.Select(i => i.Id).ShouldBe([budget]);
        (await SearchAsync("count")).Items.Select(i => i.Id).ShouldBe([vote]);
        (await SearchAsync("nothing like it")).Items.ShouldBeEmpty();

        string publicId;
        await using (var context = _database.For("acme"))
            publicId = await context.Posts.Where(p => p.Id == vote).Select(p => p.PublicId).SingleAsync(Ct);
        (await SearchAsync(publicId[..12])).Items.Select(i => i.Id).ShouldBe([vote]);
    }

    [Fact]
    public async Task FiltersOnKindCategoryLanguageAndPublishedDate()
    {
        await SeedAsync();
        var budget = await LiveAsync("Budget", "economy");
        var from = Tick(); // after Budget went live
        var vote = await LiveAsync("Vote", language: "ar", kind: PostKinds.News);
        var until = Tick(); // before Bonds
        var bonds = await LiveAsync("Bonds", "economy", language: "ar");

        (await SearchAsync(filter: r => r.Where(i => i.Kind == PostKinds.News))).Items.Select(i => i.Id).ShouldBe([vote]);
        (await SearchAsync(filter: r => r.Where(i => i.CategoryId == "economy"))).Items.Select(i => i.Id).ShouldBe([bonds, budget]);
        (await SearchAsync(filter: r => r.Where(i => i.Language == "ar"))).Items.Select(i => i.Id).ShouldBe([bonds, vote]);
        (await SearchAsync(filter: r => r.Where(i => i.PublishedAt >= from && i.PublishedAt <= until))).Items.Select(i => i.Id).ShouldBe([vote]);
        (await SearchAsync("bo", r => r.Where(i => i.CategoryId == "economy" && i.Language == "ar"))).Items.Select(i => i.Id).ShouldBe([bonds]);
    }

    [Fact]
    public async Task PagesNewestFirstWithTakePlusOne()
    {
        await SeedAsync();
        var ids = new List<int>();
        foreach (var title in new[] { "One", "Two", "Three", "Four", "Five" }) ids.Add(await LiveAsync(title));
        ids.Reverse(); // newest first

        var first = await SearchAsync(take: 2);
        first.Items.Select(i => i.Id).ShouldBe(ids.Take(2));
        first.HasMore.ShouldBeTrue();
        var last = await SearchAsync(skip: 4, take: 2);
        last.Items.Select(i => i.Id).ShouldBe([ids[4]]);
        last.HasMore.ShouldBeFalse();
    }

    [Fact]
    public async Task ATranslationKeepsTheLanguageItWasWrittenIn()
    {
        await SeedAsync();
        var budget = await LiveAsync("Budget");
        await ChangeAsync(budget, p => p.Translate("desk-1", "ar", new Dictionary<string, IReadOnlyDictionary<string, TranslatedText>>
        {
            ["$root"] = new Dictionary<string, TranslatedText> { ["title"] = new(JsonSerializer.SerializeToElement("الميزانية"), "x") }
        }, Tick()));

        (await SearchAsync(filter: r => r.Where(i => i.Language == "en"))).Items.Select(i => i.Id).ShouldBe([budget]);
    }

    [Fact]
    public async Task AnUnpublishedOrTakenDownPostLeavesTheListButStillResolvesMarkedAsGone()
    {
        await SeedAsync();
        var budget = await LiveAsync("Budget");
        var vote = await LiveAsync("Vote");
        var bonds = await LiveAsync("Bonds");
        var draft = await ApprovedAsync("Never published");

        // A correction in the studio, not published: readers never saw this title.
        await ChangeAsync(budget, p => p.EditByDesk("desk-1", "Budget, secret working title", "A new body", Tick()));
        await ChangeAsync(budget, p => p.Unpublish("desk-1", PostRemovalReasons.Unpublished, null, Tick()));
        await ChangeAsync(vote, p => p.Unpublish("desk-1", PostRemovalReasons.Takedown, "A court order", Tick()));

        (await SearchAsync()).Items.Select(i => i.Id).ShouldBe([bonds]);
        (await SearchAsync("budget")).Items.ShouldBeEmpty();

        var resolved = await ResolveAsync(budget, vote, bonds, draft, 9999);
        resolved.Select(r => r.Id).ShouldBe([budget, vote, bonds]); // never published and unknown keys are simply absent
        var gone = resolved.Single(r => r.Id == budget);
        gone.Live.ShouldBeFalse();
        gone.Title.ShouldBe("Budget"); // the last headline readers got, not the working one
        resolved.Single(r => r.Id == vote).Live.ShouldBeFalse();
        resolved.Single(r => r.Id == vote).Title.ShouldBe("Vote");
        resolved.Single(r => r.Id == bonds).Live.ShouldBeTrue();
        resolved.Single(r => r.Id == bonds).Language.ShouldBe("en");

        // Published again by the desk: back in the list.
        await ChangeAsync(vote, p => p.Publish("desk-1", Tick(), urlPrefix: "news"));
        (await SearchAsync()).Items.Select(i => i.Id).ShouldContain(vote);
        (await ResolveAsync(vote)).Single().Live.ShouldBeTrue();
    }

    [Fact]
    public async Task AnotherTenantsPostsAreNeverListedNorResolved()
    {
        await SeedAsync();
        var budget = await LiveAsync("Budget");

        (await SearchAsync(tenant: "other")).Items.ShouldBeEmpty();
        await using var context = _database.For("other");
        (await PostLookupRows.EverPublished(context).Where(r => r.Id == budget).ToListAsync(Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task TheBackfillListsAgainAPostListedBeforeItsLanguageWasKept()
    {
        await SeedAsync();
        var budget = await LiveAsync("Budget");
        await using (var context = _database.For("acme"))
            await context.Database.ExecuteSqlRawAsync("UPDATE post_listings SET Language = NULL", Ct);
        (await SearchAsync(filter: r => r.Where(i => i.Language == "en"))).Items.ShouldBeEmpty();

        await using (var context = _database.For("acme"))
            (await ContentBackfill.RecordListingsAsync(context, Ct)).ShouldBe(1);
        (await SearchAsync(filter: r => r.Where(i => i.Language == "en"))).Items.Select(i => i.Id).ShouldBe([budget]);
    }
}
