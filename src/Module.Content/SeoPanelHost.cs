using System.Globalization;
using System.Text.Json;

namespace soft.square.net.Module.Content;

/// <summary>Where a "go to" from the SEO panel lands on the post page.</summary>
public enum SeoPlace
{
    /// <summary>The title field (the post's headline while the headline is its title).</summary>
    Title,

    /// <summary>The plain body field.</summary>
    Body,

    /// <summary>The kind's values (edited in DynamicFields' dialog): the headline when it is not the title, the image's alt text, ...</summary>
    Values,

    /// <summary>The post's addresses (permalink, public path): the page has no slug field of its own.</summary>
    Address,

    /// <summary>A content item (a block), by its node id: its values are edited on its own page.</summary>
    Content
}

/// <summary>A "go to" the SEO panel asked for: a value of the post (<see cref="Property"/>) or of one of its contents.</summary>
public sealed record SeoGoTo(string? Content, string? Property, int N)
{
    /// <summary>
    /// The place on the post page: a content's row; the title or the body field while they hold the value; the address
    /// facts for the slug; otherwise the kind's values.
    /// </summary>
    /// <param name="headlineIsTitle">The root's headline is the post's title (or it has none), so the title field edits it.</param>
    /// <param name="plainBody">The body is the post's plain body, not a value of its document.</param>
    public SeoPlace Place(bool headlineIsTitle, bool plainBody) =>
        !string.IsNullOrEmpty(Content) ? SeoPlace.Content
        : Property switch
        {
            "headline" when headlineIsTitle => SeoPlace.Title,
            "body" when plainBody => SeoPlace.Body,
            "slug" => SeoPlace.Address,
            _ => SeoPlace.Values
        };
}

/// <summary>
/// Content's post page as the host of Module.Seo's panel, through the shell's page context (Module.Seo
/// <c>docs/panel.md</c>, "Hosting without a reference"): the page tells the panel the post, the version open, the
/// language shown and whether it has unsaved changes; the panel asks the page to "go to" a value (<c>seo.goto</c>) and
/// says when it saved (<c>seo.saved</c>). Without Module.Seo nobody reads the keys and nobody sets the panel's, so the
/// page works as before.
/// <para>
/// Plain functions over the page context's get, set and clear (no Blazor), so the unit tests compile this file.
/// </para>
/// </summary>
public sealed class SeoPanelHost(Func<string, string?> get, Action<string, string> set, Action<string> clear)
{
    /// <summary>Page → panel: the post id.</summary>
    public const string Post = "content.post";

    /// <summary>Page → panel: the version open; a new value has the panel read the post again and check it.</summary>
    public const string Version = "content.post.version";

    /// <summary>Page → panel: the language shown; none: the original language.</summary>
    public const string Culture = "content.post.culture";

    /// <summary>Page → panel: <c>true</c> while the page has unsaved changes (the panel does not save meanwhile).</summary>
    public const string Dirty = "content.post.dirty";

    /// <summary>Panel → page: JSON <c>{"postId":12,"content":"…","property":"headline","n":3}</c>; the page clears it.</summary>
    public const string GoToKey = "seo.goto";

    /// <summary>Panel → page: the post's new version after the panel saved (set and cleared at once).</summary>
    public const string SavedKey = "seo.saved";

    private readonly Dictionary<string, string> _shown = new(StringComparer.Ordinal);
    private string? _savedSeen;

    /// <summary>Tells the panel what the page shows; sets only the keys that changed.</summary>
    public void Show(int postId, int version, string? culture, bool dirty)
    {
        Put(Post, postId.ToString(CultureInfo.InvariantCulture));
        Put(Version, version.ToString(CultureInfo.InvariantCulture));
        Put(Culture, string.IsNullOrWhiteSpace(culture) ? null : culture.Trim());
        Put(Dirty, dirty ? "true" : null);
    }

    /// <summary>
    /// A "go to" for this post, if the panel asked for one (the key is then cleared: it was handled). Call it from the
    /// page context's change event.
    /// </summary>
    public SeoGoTo? TakeGoTo(int postId)
    {
        if (ReadGoTo(get(GoToKey), postId) is not { } request) return null;
        clear(GoToKey);
        return request;
    }

    /// <summary>
    /// Whether the panel just saved (the page then reads the post again). The panel sets the key and clears it at once,
    /// so call it synchronously from the page context's change event.
    /// </summary>
    public bool TakeSaved()
    {
        var saved = get(SavedKey);
        var isNew = saved is not null && saved != _savedSeen;
        _savedSeen = saved;
        return isNew;
    }

    /// <summary>The page is gone: the keys it set go too, so the next page starts with none.</summary>
    public void Leave()
    {
        foreach (var key in _shown.Keys.ToList()) clear(key);
        _shown.Clear();
    }

    /// <summary>Reads a <c>seo.goto</c> value; null when it is not for <paramref name="postId"/> or not readable.</summary>
    public static SeoGoTo? ReadGoTo(string? json, int postId)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("postId", out var id)) return null;
            var forPost = id.ValueKind switch
            {
                JsonValueKind.Number => id.TryGetInt32(out var n) && n == postId,
                JsonValueKind.String => id.GetString() == postId.ToString(CultureInfo.InvariantCulture),
                _ => false
            };
            if (!forPost) return null;
            string? Text(string name) =>
                root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;
            var number = root.TryGetProperty("n", out var nValue) && nValue.ValueKind == JsonValueKind.Number && nValue.TryGetInt32(out var count) ? count : 0;
            var content = Text("content");
            var property = Text("property");
            return content is null && property is null ? null : new SeoGoTo(content, property, number);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void Put(string key, string? value)
    {
        if (value is null)
        {
            if (_shown.Remove(key)) clear(key);
            return;
        }
        if (_shown.TryGetValue(key, out var old) && old == value) return;
        _shown[key] = value;
        set(key, value);
    }
}
