using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Lists;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data;

/// <summary>The public lists' index over the tenant's database (<see cref="IPostListings"/>).</summary>
public sealed class PostListingStore(ContentDbContext db) : IPostListings
{
    public async Task SyncAsync(int postId, IReadOnlyCollection<string> languages, DateTimeOffset sortAt, bool newValues, CancellationToken ct)
    {
        // Rows added earlier in the same save (two changes of what readers get in one save) are not in the database yet.
        var listing = db.PostListings.Local.FirstOrDefault(l => l.PostId == postId)
                      ?? await db.PostListings.FirstOrDefaultAsync(l => l.PostId == postId, ct);
        // The first language is the one the post was written in (PostListingWriter.Languages).
        var original = languages.FirstOrDefault();
        if (listing is null)
        {
            listing = new PostListing(postId, sortAt, original);
            db.PostListings.Add(listing);
        }
        else listing.Relist(sortAt, newValues, original);

        var rows = (await db.PostListingLanguages.Where(l => l.PostId == postId).ToListAsync(ct))
            .Union(db.PostListingLanguages.Local.Where(l => l.PostId == postId && db.Entry(l).State == EntityState.Added)).ToList();
        foreach (var row in rows)
            if (!languages.Contains(row.Language)) db.PostListingLanguages.Remove(row);
            else row.Resort(sortAt);
        foreach (var language in languages.Where(l => rows.All(r => r.Language != l)))
            db.PostListingLanguages.Add(new PostListingLanguage(postId, language, sortAt));
    }

    public async Task RemoveAsync(int postId, CancellationToken ct)
    {
        db.PostListings.RemoveRange(await db.PostListings.Where(l => l.PostId == postId).ToListAsync(ct));
        db.PostListingLanguages.RemoveRange(await db.PostListingLanguages.Where(l => l.PostId == postId).ToListAsync(ct));
        db.PostListingConcepts.RemoveRange(await db.PostListingConcepts.Where(l => l.PostId == postId).ToListAsync(ct));
        db.PostListingAuthors.RemoveRange(await db.PostListingAuthors.Where(l => l.PostId == postId).ToListAsync(ct));
    }

    public async Task<IReadOnlyList<int>> UnindexedAsync(int take, CancellationToken ct) =>
        await db.PostListings.AsNoTracking().Where(l => !l.ConceptsIndexed).OrderBy(l => l.Id).Select(l => l.PostId).Take(take).ToListAsync(ct);

    public async Task<bool> IndexConceptsAsync(int postId, IReadOnlyCollection<string> conceptIds, CancellationToken ct)
    {
        var listing = await db.PostListings.FirstOrDefaultAsync(l => l.PostId == postId && !l.ConceptsIndexed, ct);
        if (listing is null) return false; // indexed by someone else meanwhile, or not listed any more
        var rows = await db.PostListingConcepts.Where(c => c.PostId == postId).ToListAsync(ct);
        db.PostListingConcepts.RemoveRange(rows.Where(r => !conceptIds.Contains(r.ConceptId)));
        foreach (var id in conceptIds.Distinct(StringComparer.Ordinal).Where(id => rows.All(r => r.ConceptId != id)))
            db.PostListingConcepts.Add(new PostListingConcept(postId, id));
        listing.MarkConceptsIndexed();
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException)
        {
            // Two readers indexed the same post at once: the other's rows stand.
            db.ChangeTracker.Clear();
            return false;
        }
    }

    public async Task<IReadOnlyList<int>> UnindexedAuthorsAsync(int take, CancellationToken ct) =>
        await db.PostListings.AsNoTracking().Where(l => !l.AuthorsIndexed).OrderBy(l => l.Id).Select(l => l.PostId).Take(take).ToListAsync(ct);

    public async Task<bool> IndexAuthorsAsync(int postId, IReadOnlyCollection<string> authorKeys, CancellationToken ct)
    {
        var listing = await db.PostListings.FirstOrDefaultAsync(l => l.PostId == postId && !l.AuthorsIndexed, ct);
        if (listing is null) return false;
        var rows = await db.PostListingAuthors.Where(a => a.PostId == postId).ToListAsync(ct);
        db.PostListingAuthors.RemoveRange(rows.Where(r => !authorKeys.Contains(r.AuthorKey)));
        foreach (var key in authorKeys.Distinct(StringComparer.Ordinal).Where(k => rows.All(r => r.AuthorKey != k)))
            db.PostListingAuthors.Add(new PostListingAuthor(postId, key));
        listing.MarkAuthorsIndexed();
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }

    public async Task<ListingPage> PageAsync(ListingFilter filter, int skip, int take, CancellationToken ct)
    {
        var rows = db.PostListingLanguages.AsNoTracking().Where(l => l.Language == filter.Language);
        if (filter.TermId is { } term)
            rows = rows.Where(l => db.PostCategories.Any(c => c.PostId == l.PostId && c.TermId == term));
        if (filter.ConceptId is { } concept)
            rows = rows.Where(l => db.PostListingConcepts.Any(c => c.PostId == l.PostId && c.ConceptId == concept));
        if (filter.AuthorKeys is { } keys)
            rows = rows.Where(l => db.PostListingAuthors.Any(a => a.PostId == l.PostId && keys.Contains(a.AuthorKey)));
        if (filter.PostKind is { } kind)
            rows = rows.Where(l => db.Posts.Any(p => p.Id == l.PostId && p.PostKind == kind));
        var total = await rows.CountAsync(ct);
        var ids = skip >= total ? [] : await rows.OrderByDescending(l => l.SortAt).ThenByDescending(l => l.PostId)
            .Skip(skip).Take(take).Select(l => l.PostId).ToListAsync(ct);
        return new ListingPage(total, ids);
    }
}
