using System.Text.Json;
using Ardalis.Result;
using Microsoft.EntityFrameworkCore;
using soft.square.net.Content.Contracts;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Data.Messaging;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.Core.PressAggregate;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Data;
using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.ListPublished;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Resolve;

namespace soft.square.net.WebApi.Modules.Content.IntegrationTests.Data;

/// <summary>
/// Per-kind URL patterns through the database: a dated news address resolves, the sitemap and the events carry it, a post
/// published under its slug before moves there with a permanent redirect, and old posts get their first publish date.
/// </summary>
public sealed class DatedAddresses : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);
    private readonly ContentDatabase _database = new();
    private DateTimeOffset _clock = Now;
    private string _tenant = "acme";
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    private DateTimeOffset Tick(TimeSpan? step = null) => _clock = _clock.Add(step ?? TimeSpan.FromMinutes(1));

    private async Task SeedAsync()
    {
        await using var context = _database.For(_tenant);
        await new EfRepository<Press>(context).AddAsync(Press.Create("daily", "Daily"), Ct);
        await new EfRepository<Category>(context).AddAsync(Category.Create("politics", "daily", "Politics"), Ct);
    }

    private async Task<int> ApprovedAsync(string title, params (string Culture, string Slug)[] slugs)
    {
        await using var context = _database.For(_tenant);
        var category = await context.Categories.SingleAsync(c => c.Id == "politics", Ct);
        var post = Post.Create("owner-1", category, title, "The body of " + title, Tick(), PostKinds.News);
        if (slugs.Length > 0)
            post.Edit(PostEditor.Owner, "owner-1", Tick(), TimeSpan.Zero,
                new PostChange(Slugs: slugs.ToDictionary(s => s.Culture, s => s.Slug)));
        post.Submit("owner-1", Tick());
        post.Assign("manager-1", "reviewer-1", Tick());
        post.Approve("reviewer-1", Tick());
        context.Add(post);
        await context.SaveChangesAsync(Ct);
        return post.Id;
    }

    private async Task<Post> ChangeAsync(int id, Action<Post> change)
    {
        await using var context = _database.For(_tenant);
        var post = (await new EfRepository<Post>(context).FirstOrDefaultAsync(new PostByIdSpec(id), Ct))!;
        change(post);
        await context.SaveChangesAsync(Ct);
        return post;
    }

    private Task<Post> PublishAsync(int id, string? pattern, TimeSpan? after = null) =>
        ChangeAsync(id, p => p.Publish("desk-1", Tick(after), urlPrefix: "news", urlPattern: pattern));

    /// <summary>A translation of the live post's title, live at once (the desk's).</summary>
    private Task<Post> TranslateAsync(int id, string language) =>
        ChangeAsync(id, p => p.Translate("desk-1", language, new Dictionary<string, IReadOnlyDictionary<string, TranslatedText>>
        {
            ["$root"] = new Dictionary<string, TranslatedText> { ["title"] = new(JsonSerializer.SerializeToElement("Budget"), "x") }
        }, Tick()));

    private Task<Post> EditAsync(int id, string title) => ChangeAsync(id, p => p.EditByDesk("desk-1", title, "A body", Tick()));

    private async Task<Result<ResolvedAddress>> ResolveAsync(string prefix, string slug, string? culture = null)
    {
        await using var context = _database.For(_tenant);
        return await new ResolveAddressHandler(new EfRepository<Post>(context), new ContentStore(context),
                new PublishedFieldRules(Substitute.For<IPublishedFields>(), NullLogger<PublishedFieldRules>.Instance))
            .Handle(new ResolveAddressQuery(prefix, slug, culture), Ct);
    }

    private async Task<ResolvedAddress> FoundAsync(string prefix, string slug, string? culture = null)
    {
        var result = await ResolveAsync(prefix, slug, culture);
        result.IsSuccess.ShouldBeTrue($"/{prefix}/{slug}: {string.Join(" ", result.Errors)}");
        return result.Value;
    }

    private async Task<PublishedPage> ListAsync(string? prefix = null)
    {
        await using var context = _database.For(_tenant);
        return (await new ListPublishedHandler(new EfRepository<Post>(context)).Handle(new ListPublishedQuery(1, 100, prefix), Ct)).Value;
    }

    private async Task<List<PostPublication>> EventsAsync(string type)
    {
        await using var reader = _database.For(_tenant);
        var rows = await reader.Set<OutboxMessage>().AsNoTracking().Where(o => o.Type == type).ToListAsync(Ct);
        return rows.Select(o => JsonDocument.Parse(o.Envelope).RootElement.GetProperty("data").Deserialize<PostPublication>(JsonSerializerOptions.Web)!)
            .OrderBy(e => e.Version).ToList();
    }

    [Fact]
    public async Task ADatedNewsAddressResolvesInEveryLanguageAndIsInTheSitemapAndTheEvent()
    {
        await SeedAsync();
        var id = await ApprovedAsync("Budget", ("en", "budget"), ("ar", "الميزانية"));
        var post = await PublishAsync(id, UrlPatterns.Dated);
        await TranslateAsync(id, "en");
        var path = $"/news/2026/12/02/{post.PublicId}";

        // One address for every language, each in its subfolder; the post is written in Arabic (its first slug's culture).
        var english = await FoundAsync("en/news/2026/12/02", post.PublicId);
        english.Status.ShouldBe(AddressStatus.Found);
        english.Post!.CanonicalPath.ShouldBe("/en" + path);
        (await FoundAsync("ar/news/2026/12/02", post.PublicId)).Post!.CanonicalPath.ShouldBe("/ar" + path);
        (await FoundAsync("news/2026/12/02", post.PublicId)).Location.ShouldBe("/ar" + path); // from before subfolders
        (await FoundAsync("news/2026/12/02", post.PublicId, "en")).Location.ShouldBe("/en" + path); // ?lang=en
        (await ResolveAsync("fr/news/2026/12/02", post.PublicId)).Status.ShouldBe(ResultStatus.NotFound);
        (await ResolveAsync("news", "budget")).Status.ShouldBe(ResultStatus.NotFound); // never had a slug address
        (await ResolveAsync("en/news/2026/12/03", post.PublicId)).Status.ShouldBe(ResultStatus.NotFound); // another day

        var item = (await ListAsync(prefix: "news")).Items.ShouldHaveSingleItem(); // the kind's prefix still narrows
        item.CanonicalPath.ShouldBe("/ar" + path);
        item.UrlPrefix.ShouldBe("news");
        item.Addresses.ShouldBe([new PublishedAddress("ar", "/ar" + path), new PublishedAddress("en", "/en" + path)]);

        var published = (await EventsAsync(ContentEventTypes.PostPublished)).ShouldHaveSingleItem();
        published.Permalink.ShouldBe(path);
        published.Addresses.ShouldBe([new PostAddressRef(null, path)]);
    }

    [Fact]
    public async Task APostKeepsTheDefaultLanguageItFirstWentLiveIn()
    {
        await SeedAsync();
        var id = await ApprovedAsync("Budget");
        await ChangeAsync(id, p => p.FollowDefaultLanguage("ar"));
        var post = await PublishAsync(id, UrlPatterns.Dated);
        var path = $"/ar/news/2026/12/02/{post.PublicId}";

        (await FoundAsync("ar/news/2026/12/02", post.PublicId)).Post!.CanonicalPath.ShouldBe(path);
        (await FoundAsync("news/2026/12/02", post.PublicId)).Location.ShouldBe(path);

        await EditAsync(id, "Budget, revised");
        await ChangeAsync(id, p => p.FollowDefaultLanguage("fr")); // the tenant's default changed since
        await PublishAsync(id, UrlPatterns.Dated);

        (await FoundAsync("ar/news/2026/12/02", post.PublicId)).Post!.CanonicalPath.ShouldBe(path);
    }

    [Fact]
    public async Task ARepublishedNewsPostKeepsTheDayItFirstWentLive()
    {
        await SeedAsync();
        var id = await ApprovedAsync("Budget");
        var first = await PublishAsync(id, UrlPatterns.Dated);
        var path = first.CanonicalPath();

        await EditAsync(id, "Budget, revised");
        var again = await PublishAsync(id, UrlPatterns.Dated, after: TimeSpan.FromDays(3));

        again.CanonicalPath().ShouldBe(path);
        again.FirstPublishedAt.ShouldBe(first.FirstPublishedAt);
        (await FoundAsync("en/news/2026/12/02", first.PublicId)).Status.ShouldBe(AddressStatus.Found);
        (await ResolveAsync("en/news/2026/12/05", first.PublicId)).Status.ShouldBe(ResultStatus.NotFound);
        (await EventsAsync(ContentEventTypes.PostUpdated)).ShouldHaveSingleItem().RedirectsFrom.ShouldBeEmpty();
    }

    [Fact]
    public async Task APostPublishedUnderItsSlugKeepsItUntilNextPublishedThenItRedirectsToTheDatedOne()
    {
        await SeedAsync();
        var id = await ApprovedAsync("Budget", ("en", "budget"));
        var post = await PublishAsync(id, pattern: null); // as before kinds had patterns
        (await FoundAsync("en/news", "budget")).Status.ShouldBe(AddressStatus.Found);

        await EditAsync(id, "Budget, revised"); // an edit alone changes nothing public
        (await FoundAsync("en/news", "budget")).Status.ShouldBe(AddressStatus.Found);

        await PublishAsync(id, UrlPatterns.Dated, after: TimeSpan.FromDays(10));

        var dated = $"/news/2026/12/02/{post.PublicId}"; // the first publication's day, not today's
        (await FoundAsync("en/news", "budget")).ShouldBe(new ResolvedAddress(AddressStatus.Moved, post.PublicId, "/en" + dated, Language: "en"));
        (await FoundAsync("news", "budget")).ShouldBe(new ResolvedAddress(AddressStatus.Moved, post.PublicId, "/en" + dated, Language: "en"));
        (await FoundAsync("en/news/2026/12/02", post.PublicId)).Status.ShouldBe(AddressStatus.Found);
        (await ListAsync()).Items.ShouldHaveSingleItem().CanonicalPath.ShouldBe("/en" + dated);
        var updated = (await EventsAsync(ContentEventTypes.PostUpdated)).ShouldHaveSingleItem();
        updated.Permalink.ShouldBe(dated);
        updated.RedirectsFrom.ShouldBe([new PostAddressRef("en", "/news/budget")]);
    }

    /// <summary>The tenant's news pattern now, as publishing reads it (its own row, else the default).</summary>
    private async Task<string> NewsPatternAsync()
    {
        await using var context = _database.For(_tenant);
        return await new PostKindRules(new NoCatalog(), new ContentStore(context), TimeProvider.System, NullLoggerFactory.Instance)
            .UrlPatternAsync(PostKinds.News, Ct);
    }

    private sealed class NoCatalog : IPostKindCatalog
    {
        public Task<IReadOnlyList<PostKindInfo>> ListAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> ValueKeysAsync(string key, int version, CancellationToken ct) => throw new NotSupportedException();
        public Task<PostDefaultKeys> DefaultsAsync(string key, int version, CancellationToken ct) => throw new NotSupportedException();
        public Task<int?> BodyVersionAsync(string key, int version, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlySet<string>?> RichTextKeysAsync(string key, int version, CancellationToken ct) => throw new NotSupportedException();
    }

    [Fact]
    public async Task ATenantThatAlreadyHadNewsKeepsSlugAddressesAndOptingInRedirectsThemOnNextPublish()
    {
        await SeedAsync();
        await using (var context = _database.For(_tenant)) // as the ExistingNewsKeepSlugs migration leaves it
        {
            context.PostKindUrls.Add(PostKindUrl.Create(PostKinds.News, UrlPatterns.Default, "content:existing-news", Now));
            await context.SaveChangesAsync(Ct);
        }
        var id = await ApprovedAsync("Budget", ("en", "budget"));

        var post = await PublishAsync(id, await NewsPatternAsync());
        (await FoundAsync("en/news", "budget")).Status.ShouldBe(AddressStatus.Found);
        (await ListAsync()).Items.ShouldHaveSingleItem().CanonicalPath.ShouldBe("/en/news/budget");

        await using (var context = _database.For(_tenant)) // an admin opts in on the kinds page
        {
            (await context.PostKindUrls.SingleAsync(Ct)).Set(UrlPatterns.Dated, "admin-1", Tick());
            await context.SaveChangesAsync(Ct);
        }
        (await FoundAsync("en/news", "budget")).Status.ShouldBe(AddressStatus.Found); // nothing moves until it is published

        await EditAsync(id, "Budget, revised");
        await PublishAsync(id, await NewsPatternAsync(), after: TimeSpan.FromDays(3));

        var dated = $"/news/2026/12/02/{post.PublicId}"; // dated by its first publication
        (await FoundAsync("en/news", "budget")).ShouldBe(new ResolvedAddress(AddressStatus.Moved, post.PublicId, "/en" + dated, Language: "en"));
        (await FoundAsync("en/news/2026/12/02", post.PublicId)).Status.ShouldBe(AddressStatus.Found);
        (await EventsAsync(ContentEventTypes.PostUpdated)).ShouldHaveSingleItem().RedirectsFrom
            .ShouldBe([new PostAddressRef("en", "/news/budget")]);
    }

    [Fact]
    public async Task ATenantWithoutThatRowGetsDatedNewsAddresses()
    {
        _tenant = "globex"; // a new tenant: no pattern row
        await SeedAsync();
        (await NewsPatternAsync()).ShouldBe(UrlPatterns.Dated);
        var id = await ApprovedAsync("Budget", ("en", "budget"));

        var post = await PublishAsync(id, await NewsPatternAsync());

        (await FoundAsync("en/news/2026/12/02", post.PublicId)).Status.ShouldBe(AddressStatus.Found);
        (await ListAsync()).Items.ShouldHaveSingleItem().CanonicalPath.ShouldBe($"/en/news/2026/12/02/{post.PublicId}");
        (await ResolveAsync("news", "budget")).IsSuccess.ShouldBeFalse();
    }

    [Fact]
    public async Task PostsPublishedBeforeTheDateWasKeptGetItFromTheirHistory()
    {
        await SeedAsync();
        var id = await ApprovedAsync("Old");
        await PublishAsync(id, pattern: null);
        await EditAsync(id, "Old, revised");
        await PublishAsync(id, pattern: null, after: TimeSpan.FromDays(4));
        await using (var context = _database.For(_tenant)) // as a post published before this change is stored
            await context.Posts.ExecuteUpdateAsync(s => s.SetProperty(p => p.FirstPublishedAt, (DateTimeOffset?)null), Ct);

        await using (var context = _database.For(_tenant))
            (await ContentBackfill.RecordFirstPublishedAsync(context, Ct)).ShouldBe(1);
        await using (var context = _database.For(_tenant))
            (await ContentBackfill.RecordFirstPublishedAsync(context, Ct)).ShouldBe(0);

        await using (var context = _database.For(_tenant))
        {
            var post = await context.Posts.SingleAsync(p => p.Id == id, Ct);
            post.FirstPublishedAt!.Value.Date.ShouldBe(new DateTime(2026, 12, 2)); // the first publication, four days before the last
            post.PublishedAt!.Value.Date.ShouldBe(new DateTime(2026, 12, 6));
        }
    }

    [Fact]
    public async Task AKindsOwnPatternIsStoredOncePerKind()
    {
        await using (var context = _database.For(_tenant))
        {
            context.PostKindUrls.Add(PostKindUrl.Create(PostKinds.Article, "{urlPrefix}/{year}/{slug}", "admin", Now));
            await context.SaveChangesAsync(Ct);
        }

        await using (var context = _database.For(_tenant))
        {
            (await new ContentStore(context).PostKindUrlsAsync(Ct)).ShouldHaveSingleItem().Pattern.ShouldBe("{urlPrefix}/{year}/{slug}");
            context.PostKindUrls.Add(PostKindUrl.Create(PostKinds.Article, UrlPatterns.Default, "admin", Now));
            await Should.ThrowAsync<DbUpdateException>(() => context.SaveChangesAsync(Ct));
        }
        await using (var other = _database.For("globex"))
            (await new ContentStore(other).PostKindUrlsAsync(Ct)).ShouldBeEmpty(); // a tenant's own
    }
}
