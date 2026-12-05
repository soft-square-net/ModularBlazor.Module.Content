using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using soft.square.net.Content.Contracts;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Data.Messaging;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PressAggregate;
using soft.square.net.WebApi.Modules.Content.Core.WithdrawalAggregate;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;
using soft.square.net.WebApi.Modules.Content.UseCases.Withdrawals;

namespace soft.square.net.WebApi.Modules.Content.IntegrationTests.Data;

/// <summary>
/// MD3: Storage's withdrawal event, handled as the platform's inbox does (one transaction, then the save), on a real
/// database: the corrected revision, the events, the work item and the holds. Storage and DynamicFields are fakes.
/// </summary>
public sealed class AssetWithdrawals : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Photo = Guid.Parse("0193a000-0000-7000-8000-000000000001");
    private static readonly Guid Other = Guid.Parse("0193a000-0000-7000-8000-000000000002");
    private readonly ContentDatabase _database = new();
    private readonly Fakes _fakes = new();
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    private static PostDocument Document() => PostDocument.NewRoot(PostKinds.News, 1, hasHeadline: true, "Bridge opens") with
    {
        Content = JsonSerializer.Deserialize<JsonElement>($$"""
            { "headline": "Bridge opens", "image": "{{Photo}}", "imageCaption": "The bridge", "imageAlt": "A bridge",
              "gallery": ["{{Other}}"],
              "$assets": { "{{Photo}}": { "fileVersion": 2, "width": 1200, "height": 675 }, "{{Other}}": { "fileVersion": 1 } } }
            """)
    };

    private async Task<int> PublishedPostAsync()
    {
        await using var context = _database.For("acme");
        var category = Category.Create("politics", "daily", "Politics");
        await new EfRepository<Press>(context).AddAsync(Press.Create("daily", "Daily"), Ct);
        await new EfRepository<Category>(context).AddAsync(category, Ct);
        var post = Post.Create("owner-1", category, "Bridge opens", "", Now, PostKinds.News, Document());
        context.Posts.Add(post);
        await context.SaveChangesAsync(Ct);
        post.Publish("desk-1", Now.AddMinutes(1), new PublishPlan(new Dictionary<Guid, int>(), Document()), urlPrefix: "news", byRun: true);
        await context.SaveChangesAsync(Ct);
        _fakes.Holders = [post.Id];
        return post.Id;
    }

    private static IntegrationEnvelope Envelope(string type, object data) =>
        new(Guid.NewGuid(), type, "acme", "storage:file", Now.AddHours(1), Guid.NewGuid().ToString("n"), "storage",
            JsonSerializer.SerializeToElement(data, data.GetType(), IntegrationEnvelope.JsonOptions), null, null);

    /// <summary>As the inbox: the handler in a transaction, the save, the commit.</summary>
    private async Task DeliverAsync(Func<IContentStore, IIntegrationEventHandler> handler, IntegrationEnvelope envelope)
    {
        await using var context = _database.For("acme", assets: _fakes);
        var store = new ContentStore(context);
        await store.InTransactionAsync(async () =>
        {
            await handler(store).HandleAsync(envelope, Ct);
            await store.SaveChangesAsync(Ct);
        }, Ct);
    }

    private Task WithdrawAsync(int? version = null)
    {
        var tenant = Substitute.For<ITenantContext>();
        tenant.TenantId.Returns("acme");
        return DeliverAsync(store => new FileWithdrawnHandler(store, _fakes, _fakes,
                new PostRenderCache(Options.Create(new ContentOptions()), TimeProvider.System), tenant, TimeProvider.System,
                NullLogger<FileWithdrawnHandler>.Instance),
            Envelope(FileWithdrawnHandler.Type, new { tenantId = "acme", itemId = Photo, version, reason = "legal", at = Now.AddHours(1) }));
    }

    private Task ReinstateAsync() => DeliverAsync(store => new FileReinstatedHandler(store, TimeProvider.System),
        Envelope(FileReinstatedHandler.Type, new { tenantId = "acme", itemId = Photo, at = Now.AddHours(2) }));

    private async Task<(Post Post, JsonElement Live)> PostAsync(int id)
    {
        await using var context = _database.For("acme");
        var post = await context.Posts.AsNoTracking().SingleAsync(p => p.Id == id, Ct);
        return (post, JsonSerializer.Deserialize<PostDocument>(post.PublishedDocumentJson!, JsonSerializerOptions.Web)!.Content);
    }

    private async Task<List<(string Type, JsonElement Data)>> OutboxAsync()
    {
        await using var context = _database.For("acme");
        return (await context.Set<OutboxMessage>().AsNoTracking().ToListAsync(Ct))
            .Select(m => (m.Type, JsonDocument.Parse(m.Envelope).RootElement.GetProperty("data").Clone())).ToList();
    }

    private async Task<AssetWithdrawal> WithdrawalAsync()
    {
        await using var context = _database.For("acme");
        return await context.AssetWithdrawals.AsNoTracking().SingleAsync(Ct);
    }

    [Fact]
    public async Task AWithdrawnFileBecomesAPlaceholderWithAnEventAndAWorkItemOnce()
    {
        var id = await PublishedPostAsync();
        var (before, _) = await PostAsync(id);

        await WithdrawAsync();
        await WithdrawAsync(); // delivered again: nothing is left to correct

        var (post, live) = await PostAsync(id);
        var image = live.GetProperty("image");
        image.GetProperty("withdrawn").GetProperty("reason").GetString().ShouldBe("legal");
        image.GetProperty("itemId").GetString().ShouldBe(Photo.ToString("D"));
        image.GetProperty("width").GetInt32().ShouldBe(1200);
        image.GetProperty("height").GetInt32().ShouldBe(675);
        live.TryGetProperty("imageCaption", out _).ShouldBeFalse();
        live.TryGetProperty("imageAlt", out _).ShouldBeFalse();
        live.GetProperty("headline").GetString().ShouldBe("Bridge opens");
        live.GetProperty("gallery")[0].GetString().ShouldBe(Other.ToString());
        live.GetProperty("$assets").TryGetProperty(Photo.ToString(), out _).ShouldBeFalse();
        post.State.ShouldBe(PostState.Published); // outside the desk pipeline
        post.Version.ShouldBe(before.Version + 1);

        await using (var context = _database.For("acme"))
        {
            var revisions = await new ContentStore(context).PostRevisionsAsync(id, Ct);
            var correction = revisions.Where(r => r.Action == Post.AssetWithdrawnAction && r.Kind == PostRevision.Published).ShouldHaveSingleItem();
            correction.By.ShouldBe("legal-1");
        }

        var outbox = await OutboxAsync();
        var updated = outbox.Where(o => o.Type == ContentEventTypes.PostUpdated).ShouldHaveSingleItem().Data;
        updated.GetProperty("change").GetString().ShouldBe(PostPublicationChanges.AssetWithdrawn);

        var withdrawal = await WithdrawalAsync();
        withdrawal.State.ShouldBe(AssetWithdrawalStates.Open);
        withdrawal.OwnerId.ShouldBe("owner-1");
        var assigned = outbox.Where(o => o.Type == ContentEventTypes.WorkItemAssigned
            && o.Data.GetProperty("item").GetProperty("ref").GetProperty("type").GetString() == ContentWorkItems.AssetWithdrawn)
            .ShouldHaveSingleItem().Data;
        assigned.GetProperty("item").GetProperty("ref").GetProperty("id").GetString().ShouldBe(withdrawal.Id.ToString("D"));

        // The holds were released after the commit: only the other file is held.
        _fakes.Synced.ShouldHaveSingleItem().ShouldBe((id, Other.ToString("D") + "@1"));
    }

    [Fact]
    public async Task AReinstatedFileIsOfferedBackButNotPutBack()
    {
        var id = await PublishedPostAsync();
        await WithdrawAsync();
        _fakes.Holders = [];

        await ReinstateAsync();

        (await WithdrawalAsync()).State.ShouldBe(AssetWithdrawalStates.Reinstated);
        (await PostAsync(id)).Live.GetProperty("image").ValueKind.ShouldBe(JsonValueKind.Object);

        var withdrawal = await WithdrawalAsync();
        var (post, _) = await PostAsync(id);
        var document = JsonSerializer.Deserialize<PostDocument>(post.PublishedDocumentJson!, JsonSerializerOptions.Web)!;
        var (restored, any) = WithdrawnAssets.PutBack(document, Photo, withdrawal.Originals.Nodes);
        any.ShouldBeTrue();
        JsonElement.DeepEquals(restored.Content, Document().Content).ShouldBeTrue();
    }

    [Fact]
    public async Task PublishingAgainWithoutTheFileClosesTheWorkItem()
    {
        var id = await PublishedPostAsync();
        await WithdrawAsync();

        await using (var context = _database.For("acme"))
        {
            var post = await context.Posts.Include(p => p.ContentLinks).Include(p => p.Slugs).SingleAsync(p => p.Id == id, Ct);
            var replaced = Document() with { Content = JsonSerializer.SerializeToElement(new { headline = "Bridge opens" }) };
            post.Edit(PostEditor.Desk, "desk-1", Now.AddHours(3), TimeSpan.FromMinutes(10), new PostChange(Document: replaced));
            await context.SaveChangesAsync(Ct);
            post.Publish("desk-1", Now.AddHours(3), new PublishPlan(new Dictionary<Guid, int>(), replaced), urlPrefix: "news");
            await context.SaveChangesAsync(Ct);
        }

        (await WithdrawalAsync()).State.ShouldBe(AssetWithdrawalStates.Replaced);
    }

    [Fact]
    public async Task AnotherVersionsWithdrawalLeavesThePostAlone()
    {
        var id = await PublishedPostAsync();

        await WithdrawAsync(version: 1);

        (await PostAsync(id)).Live.GetProperty("image").GetString().ShouldBe(Photo.ToString());
        await using var context = _database.For("acme");
        (await context.AssetWithdrawals.CountAsync(Ct)).ShouldBe(0);
    }

    private sealed class Fakes : IWithdrawalPorts, IAssetPinningPorts
    {
        public IReadOnlyList<int> Holders { get; set; } = [];
        public List<(int Post, string Holds)> Synced { get; } = [];

        public Task<IReadOnlyList<int>> HoldingPostsAsync(Guid itemId, int? version, CancellationToken ct) => Task.FromResult(Holders);
        public Task<string?> WithdrawnByAsync(Guid itemId, int? version, CancellationToken ct) => Task.FromResult<string?>("legal-1");
        public Task<(int Width, int Height)?> SizeAsync(Guid itemId, CancellationToken ct) => Task.FromResult<(int, int)?>(null);
        public Task<bool> IsWithdrawnAsync(Guid itemId, int? version, CancellationToken ct) => Task.FromResult(false);
        public Task<AssetField?> FieldAsync(string key, int version, CancellationToken ct) => Task.FromResult<AssetField?>(null);

        public Task<IReadOnlyDictionary<string, AssetFile>> FilesAsync(IReadOnlyCollection<string> fileIds, CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<string, AssetFile>>(new Dictionary<string, AssetFile>());

        public Task<bool> SyncHoldsAsync(int postId, IReadOnlyList<(Guid FileId, int Version)> holds, CancellationToken ct)
        {
            Synced.Add((postId, string.Join(",", holds.Select(h => $"{h.FileId:D}@{h.Version}"))));
            return Task.FromResult(true);
        }
    }
}
