using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases;

/// <summary>DynamicFields' published root post fields, in memory: article and news by default; <see cref="Down"/> fails every call.</summary>
public sealed class FakePostKindCatalog : IPostKindCatalog
{
    public List<PostKindInfo> Kinds { get; } =
    [
        new(PostKinds.Article, "Article", "articles", "Article"),
        new(PostKinds.News, "News", "news", "NewsArticle")
    ];

    public bool Down { get; set; }
    public int Calls { get; private set; }

    /// <summary>The values each kind defines; a kind not listed has a headline and a summary.</summary>
    public Dictionary<string, string[]> Values { get; } = [];

    public Task<IReadOnlyList<string>> ValueKeysAsync(string key, int version, CancellationToken ct) =>
        Down
            ? throw new PostKindCatalogUnavailableException("DynamicFields answered 503 Service Unavailable")
            : Task.FromResult<IReadOnlyList<string>>(Values.TryGetValue(key, out var keys) ? keys : ["headline", "description"]);

    /// <summary>The values Content fills in that each kind has; a kind not listed has none.</summary>
    public Dictionary<string, PostDefaultKeys> Defaults { get; } = [];

    public Task<PostDefaultKeys> DefaultsAsync(string key, int version, CancellationToken ct) =>
        Down
            ? throw new PostKindCatalogUnavailableException("DynamicFields answered 503 Service Unavailable")
            : Task.FromResult(Defaults.GetValueOrDefault(key, PostDefaultKeys.None));

    /// <summary>The block.body version each kind takes; a kind not listed takes none.</summary>
    public Dictionary<string, int> Bodies { get; } = [];

    public Task<int?> BodyVersionAsync(string key, int version, CancellationToken ct) =>
        Down
            ? throw new PostKindCatalogUnavailableException("DynamicFields answered 503 Service Unavailable")
            : Task.FromResult<int?>(Bodies.TryGetValue(key, out var body) ? body : null);

    /// <summary>The rich text values of each field key; a key not listed has none (<see cref="UnknownFields"/>: no such field).</summary>
    public Dictionary<string, string[]> RichText { get; } = [];
    public HashSet<string> UnknownFields { get; } = [];

    public Task<IReadOnlySet<string>?> RichTextKeysAsync(string key, int version, CancellationToken ct) =>
        Down
            ? throw new PostKindCatalogUnavailableException("DynamicFields answered 503 Service Unavailable")
            : Task.FromResult<IReadOnlySet<string>?>(UnknownFields.Contains(key) ? null
                : new HashSet<string>(RichText.TryGetValue(key, out var keys) ? keys : [], StringComparer.Ordinal));

    public Task<IReadOnlyList<PostKindInfo>> ListAsync(CancellationToken ct)
    {
        Calls++;
        return Down
            ? throw new PostKindCatalogUnavailableException("DynamicFields answered 503 Service Unavailable")
            : Task.FromResult<IReadOnlyList<PostKindInfo>>([.. Kinds]);
    }
}
