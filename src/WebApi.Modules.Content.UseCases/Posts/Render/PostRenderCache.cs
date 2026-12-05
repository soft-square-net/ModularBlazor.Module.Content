using System.Collections.Concurrent;
using Microsoft.Extensions.Options;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

/// <summary>
/// One rendered page's place in the cache: the tenant, the root field and its version, the display and the revision that
/// served it, the device, the culture, the post and its content version, and whether AMP was on.
/// </summary>
public sealed record PostRenderKey(string Tenant, string Field, int FieldVersion, string Display, int Revision, string Device,
    string Culture, int PostId, string ContentVersion, bool Amp);

/// <summary>
/// Rendered published pages (a singleton of the module's container), by <see cref="PostRenderKey"/>, for
/// <see cref="RenderOptions.CacheMinutes"/>, at most <see cref="RenderOptions.CacheEntries"/>. Each entry remembers every
/// field its page used (the root's and its children's), so <c>dynamicfields.display-published.v1</c> for a field drops
/// every page that field is part of (<see cref="Forget"/>). A changed post never hits an old entry: its content version
/// is part of the key.
/// </summary>
public sealed class PostRenderCache(IOptions<ContentOptions> options, TimeProvider clock)
{
    private sealed record Entry(RenderedPost Page, IReadOnlySet<string> Fields, DateTimeOffset Stored, DateTimeOffset Expires);

    private readonly ConcurrentDictionary<PostRenderKey, Entry> _pages = new();

    public int Count => _pages.Count;

    public RenderedPost? Get(PostRenderKey key)
    {
        if (!_pages.TryGetValue(key, out var entry)) return null;
        if (entry.Expires > clock.GetUtcNow()) return entry.Page;
        _pages.TryRemove(key, out _);
        return null;
    }

    public void Set(PostRenderKey key, RenderedPost page, IReadOnlySet<string> fields)
    {
        var o = options.Value.Render;
        if (o.CacheMinutes <= 0 || o.CacheEntries <= 0) return;
        var now = clock.GetUtcNow();
        if (_pages.Count >= o.CacheEntries) Trim(now, o.CacheEntries);
        _pages[key] = new Entry(page, fields, now, now.AddMinutes(o.CacheMinutes));
    }

    /// <summary>
    /// The newest unexpired page for <paramref name="key"/> whatever display revision served it: what a public render
    /// falls back to when DynamicFields cannot say which revision serves now (an anonymous reader without Content's
    /// service client, or DynamicFields not answering). Null when there is none.
    /// </summary>
    public RenderedPost? AnyRevision(PostRenderKey key)
    {
        var now = clock.GetUtcNow();
        return _pages.Where(p => p.Value.Expires > now && p.Key with { Revision = key.Revision } == key)
            .OrderByDescending(p => p.Value.Stored).Select(p => p.Value.Page).FirstOrDefault();
    }

    /// <summary>Drops every page of <paramref name="tenant"/> that <paramref name="field"/> is part of.</summary>
    public int Forget(string tenant, string field)
    {
        var dropped = 0;
        foreach (var (key, entry) in _pages)
            if (string.Equals(key.Tenant, tenant, StringComparison.OrdinalIgnoreCase) && entry.Fields.Contains(field) && _pages.TryRemove(key, out _))
                dropped++;
        return dropped;
    }

    /// <summary>Drops every page of one post of <paramref name="tenant"/> (its live version was corrected).</summary>
    public int ForgetPost(string tenant, int postId)
    {
        var dropped = 0;
        foreach (var key in _pages.Keys)
            if (key.PostId == postId && string.Equals(key.Tenant, tenant, StringComparison.OrdinalIgnoreCase) && _pages.TryRemove(key, out _))
                dropped++;
        return dropped;
    }

    /// <summary>The expired entries, then the soonest to expire, until there is room for one more.</summary>
    private void Trim(DateTimeOffset now, int max)
    {
        foreach (var (key, entry) in _pages)
            if (entry.Expires <= now) _pages.TryRemove(key, out _);
        var over = _pages.Count - max + 1;
        if (over <= 0) return;
        foreach (var key in _pages.OrderBy(p => p.Value.Expires).Take(over).Select(p => p.Key).ToList())
            _pages.TryRemove(key, out _);
    }
}
