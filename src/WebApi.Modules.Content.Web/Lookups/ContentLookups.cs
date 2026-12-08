using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Contracts.Lookups;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PressAggregate;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Data;

namespace soft.square.net.WebApi.Modules.Content.Web.Lookups;

/// <summary>
/// The module's lookups, served by the host under <c>/api/content/lookups/{name}</c> from the tenant's database.
/// <list type="bullet">
/// <item><c>content.presses</c>: the tenant's presses, key = the press id (a slug), text = its name (a press has one name,
/// no Arabic one), searched on the name and the id, ordered by the name. A signed-in user and no permission: presses are
/// the tenant's public taxonomy, like categories.</item>
/// <item><c>content.categories</c>: the tenant's categories, key = the category id (unique in the tenant), text = its English
/// name (its Arabic one in <c>ar</c>), searched on both names and the id, ordered by the English name. <c>?parent={pressId}</c> lists one press's categories; the item's
/// <c>parentKey</c> and the <c>PressId</c> column give the press, picked from <c>content.presses</c>. Like <c>GET /categories</c>, it needs a signed-in user
/// and no permission (categories are the tenant's taxonomy, not content).</item>
/// <item><c>content.posts</c>: the live (published) posts, newest first: see <see cref="Posts"/>.</item>
/// </list>
/// </summary>
public sealed class ContentLookups : ILookupModule
{
    public const string Presses = "presses";
    public const string Categories = "categories";

    /// <summary>
    /// The live posts, for post references (a post-reference field, a posts block's manual picks, related links, Seo's
    /// cornerstones): key = the post id, text = its live headline, searched on the headline and the public id, newest first.
    /// Filters: kind (from <c>dynamicfields.post-kinds</c>), primary category (from <c>content.categories</c>), the
    /// language it was written in, and the day it first went live. Columns: the public id, that day, and whether it is live.
    /// <para>Search and queries list live posts only. Resolving keys also answers a post that is not live any more, with
    /// its last headline marked as gone and <c>Live</c> false, so a stored reference never breaks; a post never published
    /// is never answered. A signed-in user and no permission: live posts are public, and a gone post shows only what
    /// readers once got.</para>
    /// </summary>
    public const string Posts = "posts";

    /// <summary>The mark added to a post that is not live any more, per culture.</summary>
    public const string GoneEn = " (unpublished)", GoneAr = " (غير منشور)";

    public void Register(ILookupBuilder lookups)
    {
        lookups.For<Press>(Presses)
            .Label("Presses", "The tenant's presses (newspapers and magazines).")
            .Key(p => p.Id)
            .Text(p => p.Name)
            .SearchOn(nameof(Press.Name), nameof(Press.Id))
            .OrderBy(p => p.Name);

        lookups.For<Category>(Categories)
            .Label("Categories", "The tenant's content categories, with their press.")
            .Key(c => c.Id)
            .Text(c => c.NameEn)
            .Text("ar", c => c.NameAr)
            .SearchOn(nameof(Category.NameEn), nameof(Category.NameAr), nameof(Category.Id))
            .OrderBy(c => c.NameEn)
            .ParentField(nameof(Category.PressId))
            .FilterOn(nameof(Category.PressId), "Press", "content." + Presses)
            .Columns(nameof(Category.PressId), nameof(Category.NameEn), nameof(Category.NameAr));

        lookups.For<PostLookupRow>(Posts)
            .Label("Posts", "The tenant's published posts, newest first.")
            .Key(p => p.Id)
            .Text(p => p.Live ? p.Title : p.Title + GoneEn)
            .Text("ar", p => p.Live ? p.Title : p.Title + GoneAr)
            .SearchOn(nameof(PostLookupRow.Title), nameof(PostLookupRow.PublicId))
            .OrderBy(p => p.PublishedAt, descending: true)
            .FilterOn(nameof(PostLookupRow.Kind), "Kind", "dynamicfields.post-kinds")
            .FilterOn(nameof(PostLookupRow.CategoryId), "Category", "content." + Categories)
            .FilterOn(nameof(PostLookupRow.Language), "Language")
            .FilterOn(nameof(PostLookupRow.PublishedAt), "Published")
            .Columns(nameof(PostLookupRow.PublicId), nameof(PostLookupRow.PublishedAt), nameof(PostLookupRow.Live))
            .FieldLabel(nameof(PostLookupRow.Kind), "ar", "النوع")
            .FieldLabel(nameof(PostLookupRow.CategoryId), "ar", "الفئة")
            .FieldLabel(nameof(PostLookupRow.Language), "ar", "اللغة")
            .FieldLabel(nameof(PostLookupRow.PublishedAt), "ar", "تاريخ النشر")
            .FieldLabel(nameof(PostLookupRow.PublicId), "en", "Public id")
            .FieldLabel(nameof(PostLookupRow.PublicId), "ar", "المعرّف العام")
            .FieldLabel(nameof(PostLookupRow.Live), "en", "Live")
            .FieldLabel(nameof(PostLookupRow.Live), "ar", "منشور الآن")
            .ColumnDisplay(nameof(PostLookupRow.PublicId), LookupColumnDisplay.Id)
            .Source(services =>
            {
                var db = services.GetRequiredService<ContentDbContext>();
                return ListsOnlyLive(services.GetService<IHttpContextAccessor>()?.HttpContext?.Request.Path.Value)
                    ? PostLookupRows.Live(db)
                    : PostLookupRows.EverPublished(db);
            });
    }

    /// <summary>
    /// Whether the request searches or queries <c>content.posts</c> (<c>GET .../lookups/posts</c>, <c>POST .../posts/query</c>):
    /// those list live posts only. Anything else, <c>.../posts/keys</c> and another module's in-process resolve, reads
    /// every post that was ever published, so a stored reference to a gone post still resolves. The platform applies a
    /// lookup's fixed filter (<c>Where</c>) to resolving keys too, so the difference is made here, in the source.
    /// </summary>
    public static bool ListsOnlyLive(string? path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        var trimmed = path.TrimEnd('/');
        return trimmed.EndsWith("/lookups/" + Posts, StringComparison.OrdinalIgnoreCase)
               || trimmed.EndsWith("/lookups/" + Posts + "/query", StringComparison.OrdinalIgnoreCase);
    }
}
