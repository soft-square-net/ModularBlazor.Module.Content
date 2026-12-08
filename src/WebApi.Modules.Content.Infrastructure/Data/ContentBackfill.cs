using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PipelineAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Lists;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data;

/// <summary>
/// The data steps of three migrations. That of <c>KindUrlPatterns</c>: posts published before the first publish date was
/// kept get it (<see cref="Post.RecordFirstPublished"/>: the earliest publication in their history), so that a dated
/// address made when they are next published carries the day they first went live.
/// <para>That of <c>PostAddresses</c>: posts published before addresses were kept get the ones
/// their live version has (<see cref="Post.RecordLiveAddresses"/>), so they resolve by address. Their earlier slugs and
/// prefixes were never kept, so those get no redirect.</para>
/// <para>That of the <c>SharedContents</c> migration, per tenant, after the schema migrations (registered after them, so
/// it runs after them): the posts not split yet get their contents (<see cref="PostSplit"/>), a batch per save. Idempotent:
/// it only reads rows still flagged unsplit, and one replica at a time does it (the tenant database's advisory lock).
/// Done in C#, not SQL, since splitting JSON documents in four SQL dialects would be fragile.
/// </summary>
public sealed class ContentBackfill(IServiceProvider services, TenantDatabases databases, TimeProvider clock, ILogger<ContentBackfill> log)
    : ITenantInitializer
{
    private const int Batch = 100;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task InitializeAsync(TenantInfo tenant, CancellationToken ct)
    {
        await using var scope = services.CreateTenantScope(tenant);
        var db = scope.ServiceProvider.GetRequiredService<ContentDbContext>();
        if (await Undated(db).AnyAsync(ct))
        {
            await using (await databases.LockAsync(tenant, "content:first-published", ct))
            {
                var dated = await RecordFirstPublishedAsync(db, ct);
                if (dated > 0) log.LogInformation("Recorded the first publish date of {Count} posts for tenant {Tenant}", dated, tenant.Id);
            }
        }
        if (await Unaddressed(db).AnyAsync(ct))
        {
            await using (await databases.LockAsync(tenant, "content:post-addresses", ct))
            {
                var recorded = await RecordAddressesAsync(db, ct);
                if (recorded > 0) log.LogInformation("Recorded the addresses of {Count} published posts for tenant {Tenant}", recorded, tenant.Id);
            }
        }
        if (await Unlisted(db).AnyAsync(ct))
        {
            await using (await databases.LockAsync(tenant, "content:post-listings", ct))
            {
                var listed = await RecordListingsAsync(db, ct);
                if (listed > 0) log.LogInformation("Listed {Count} published posts for the public lists of tenant {Tenant}", listed, tenant.Id);
            }
        }
        if (!await db.Posts.AnyAsync(p => !p.ContentsSplit, ct)) return;

        await using (await databases.LockAsync(tenant, "content:split-posts", ct))
        {
            var count = await SplitAsync(db, clock.GetUtcNow(), ct);
            if (count > 0) log.LogInformation("Split {Count} posts into shared contents for tenant {Tenant}", count, tenant.Id);
        }
    }

    private static IQueryable<Post> Undated(ContentDbContext db) =>
        db.Posts.Where(p => p.FirstPublishedAt == null
                            && (p.PublishedAt != null || p.History.Any(e => e.Action == "published" || e.Action == "published (scheduled)")));

    /// <summary>Records the first publish date of the context's tenant's posts published before it was kept; returns how many.</summary>
    public static async Task<int> RecordFirstPublishedAsync(ContentDbContext db, CancellationToken ct)
    {
        var total = 0;
        var after = 0;
        while (true)
        {
            var posts = await Undated(db).Where(p => p.Id > after).OrderBy(p => p.Id).Include(p => p.History).Take(Batch).ToListAsync(ct);
            if (posts.Count == 0) return total;
            after = posts[^1].Id;
            total += posts.Count(p => p.RecordFirstPublished());
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }
    }

    private static IQueryable<Post> Unaddressed(ContentDbContext db) =>
        db.Posts.Where(p => p.PublishedAt != null && p.PublishedUrlPrefix != null && !p.Addresses.Any());

    /// <summary>Records the live addresses of the context's tenant's published posts that have none; returns how many.</summary>
    public static async Task<int> RecordAddressesAsync(ContentDbContext db, CancellationToken ct)
    {
        var total = 0;
        var after = 0;
        while (true)
        {
            var posts = await Unaddressed(db).Where(p => p.Id > after).OrderBy(p => p.Id).Take(Batch).ToListAsync(ct);
            if (posts.Count == 0) return total;
            after = posts[^1].Id;
            total += posts.Count(p => p.RecordLiveAddresses());
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }
    }

    private static IQueryable<Post> Unlisted(ContentDbContext db) =>
        // Also those listed before the listing kept the post's language (the content.posts lookup filters on it).
        db.Posts.Where(p => p.PublishedAt != null && p.PublishedUrlPrefix != null && !db.PostListings.Any(l => l.PostId == p.Id && l.Language != null));

    /// <summary>
    /// That of <c>PostListings</c>: the live posts not in the public lists yet (published before they existed) are listed in
    /// their languages; their concepts are read when a concept's list is first asked for. Returns how many.
    /// </summary>
    public static async Task<int> RecordListingsAsync(ContentDbContext db, CancellationToken ct)
    {
        var total = 0;
        var after = 0;
        var listings = new PostListingStore(db);
        while (true)
        {
            var posts = await Unlisted(db).Where(p => p.Id > after).OrderBy(p => p.Id).Take(Batch).ToListAsync(ct);
            if (posts.Count == 0) return total;
            after = posts[^1].Id;
            foreach (var post in posts)
                await listings.SyncAsync(post.Id, PostListingWriter.Languages(post), post.FirstPublishedAt ?? post.PublishedAt!.Value, newValues: true, ct);
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
            total += posts.Count;
        }
    }

    /// <summary>Splits every unsplit post of the context's tenant; returns how many.</summary>
    public static async Task<int> SplitAsync(ContentDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var pipeline = (await db.Pipelines.OrderBy(p => p.Id).FirstOrDefaultAsync(ct))?.Definition ?? PipelineDefinition.Default;
        var total = 0;
        while (true)
        {
            var posts = await db.Posts.Where(p => !p.ContentsSplit).Include(p => p.ContentLinks).OrderBy(p => p.Id).Take(Batch).ToListAsync(ct);
            if (posts.Count == 0) return total;
            foreach (var post in posts)
            {
                var document = string.IsNullOrWhiteSpace(post.DocumentJson) || post.DocumentJson == "{}"
                    ? PostDocument.FromLegacy(post.Title, post.Body)
                    : JsonSerializer.Deserialize<PostDocument>(post.DocumentJson, Json) ?? PostDocument.FromLegacy(post.Title, post.Body);
                db.Contents.AddRange(PostSplit.Migrate(post, document, pipeline, now));
            }
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
            total += posts.Count;
        }
    }
}
