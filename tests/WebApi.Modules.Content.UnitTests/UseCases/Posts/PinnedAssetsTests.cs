using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.DynamicFields.Rendering;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Host;
using soft.square.net.DynamicFields.Rendering.Logic;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

/// <summary>
/// MD2 end to end over fakes of DynamicFields, Storage and Media: a publication pins its files' versions and Media's texts,
/// holds those versions in Storage, and the public page keeps showing them after the file gets a new version, until the
/// post is published again; an unpublish releases the holds; a required alt needs either side.
/// </summary>
public class PinnedAssetsTests
{
    private const string Tenant = "acme";
    private const string Kind = PostKinds.News;
    private static readonly Guid File = Guid.Parse("0193a000-0000-7000-8000-000000000001");
    private static string FileId => File.ToString();

    private readonly PostFixture _fixture = new(PostBuilder.Owner);
    private readonly FakeStorage _storage = new();
    private readonly FakeCatalog _catalog = new();
    private readonly ITenantContext _tenant = Substitute.For<ITenantContext>();
    private readonly AssetPinning _pinning;
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public PinnedAssetsTests()
    {
        _tenant.TenantId.Returns(Tenant);
        _fixture.Options.Value.Render.SiteBaseUrl = "https://news.example.com";
        _pinning = new AssetPinning(_storage, NullLogger<AssetPinning>.Instance);
        _storage.Versions[FileId] = 3;
        _storage.Texts[FileId] = new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            ["en"] = new Dictionary<string, string> { ["alt"] = "Media's alt", ["caption"] = "Media's caption" },
            ["ar"] = new Dictionary<string, string> { ["alt"] = "النص البديل من الوسائط" }
        };
    }

    private DeskPublishing Desk => new(new PostContents(_fixture.Store, _pinning), _fixture.Pipelines, _fixture.ContentAccess);

    private PostRendering Rendering => new(
        new DisplayPageRenderer(new ServiceCollection().BuildServiceProvider(), NullLoggerFactory.Instance),
        _catalog, _storage, new PostRenderCache(_fixture.Options, _fixture.Clock), new ChildPages(_fixture.ContentReader, _fixture.Reader),
        new TenantAmp(new NoAmp(), new TenantAmpCache(), _fixture.Clock, NullLogger<TenantAmp>.Instance), _tenant, _fixture.Options, _fixture.Clock,
        Substitute.For<IServiceProvider>(), NullLogger<PostRendering>.Instance);

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private Post Draft(object? root = null)
    {
        var content = Json(root ?? new { headline = "Cairo opens its museum", inLanguage = "en", image = FileId });
        var post = WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "Cairo opens its museum", "", _fixture.Clock.Now, Kind,
            new PostDocument(Kind, 1, content, Json(new { }), [])), 7);
        _fixture.Stored(post);
        var now = _fixture.Clock.Now;
        post.Submit(PostBuilder.Owner, now);
        post.Accept(PostBuilder.Manager, PostBuilder.Shift, now);
        post.Assign(PostBuilder.Manager, PostBuilder.Reviewer, now);
        post.Approve(PostBuilder.Reviewer, now);
        return post;
    }

    /// <summary>Desk's publish as the handler does it, then the live-change handlers (the holds) as the save runs them.</summary>
    private async Task PublishAsync(Post post)
    {
        post.Publish(PostBuilder.Desk, _fixture.Clock.Now, await Desk.PlanAsync(post, Ct), urlPrefix: "news");
        await Holds.HandleAsync(new PostLiveChanged(post, PostLiveChange.Published, post.Version, PostBuilder.Desk, _fixture.Clock.Now), Ct);
    }

    private PostAssetHolds Holds => new(_pinning, NullLogger<PostAssetHolds>.Instance);

    private async Task<string> PublicPageAsync(Post post, string? culture = null)
    {
        var result = await new RenderPublishedPostHandler(_fixture.Reader, _fixture.Access, Rendering)
            .Handle(new RenderPublishedPostQuery(post.StablePublicId, null, null, culture), Ct);
        Assert.True(result.IsSuccess, string.Join("; ", result.Errors.Concat(result.ValidationErrors.Select(e => e.ErrorMessage))));
        return WebUtility.HtmlDecode(result.Value.Html);
    }

    [Fact]
    public async Task A_published_post_keeps_showing_the_pinned_version_after_a_new_one()
    {
        var post = Draft();
        await PublishAsync(post);

        // Pinned in the live document, held in Storage, the working copy untouched.
        var live = JsonDocument.Parse(post.PublishedDocumentJson!).RootElement;
        Assert.Equal(3, live.GetProperty("content").GetProperty("$assets").GetProperty(FileId).GetProperty("fileVersion").GetInt32());
        Assert.DoesNotContain("$assets", post.DocumentJson, StringComparison.Ordinal);
        Assert.Equal([(File, 3)], _storage.Holds[GatewayReference(post)]);

        _storage.Versions[FileId] = 4; // someone uploads a new version of the file

        var html = await PublicPageAsync(post);
        Assert.Contains($"/api/storage/public/acme/{FileId}/v3", html, StringComparison.Ordinal);
        Assert.DoesNotContain("/v4", html, StringComparison.Ordinal);
        Assert.Equal(3, _storage.LastNeeds!.Versions[FileId]);
        Assert.Contains("Media's alt", html, StringComparison.Ordinal); // the empty imageAlt shows Media's, pinned

        // Media's text changes too: the live post does not.
        _storage.Texts[FileId] = new Dictionary<string, IReadOnlyDictionary<string, string>>
            { ["en"] = new Dictionary<string, string> { ["alt"] = "A newer alt" } };
        Assert.DoesNotContain("A newer alt", await PublicPageAsync(post), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Publishing_again_resolves_again_and_an_unpublish_releases_the_holds()
    {
        var post = Draft();
        await PublishAsync(post);
        _storage.Versions[FileId] = 4;

        post.Unpublish(PostBuilder.Desk, PostRemovalReasons.Unpublished, null, _fixture.Clock.Now);
        await Holds.HandleAsync(new PostLiveChanged(post, PostLiveChange.Removed, post.Version, PostBuilder.Desk, _fixture.Clock.Now), Ct);
        Assert.Empty(_storage.Holds[GatewayReference(post)]);

        await PublishAsync(post);
        Assert.Equal([(File, 4)], _storage.Holds[GatewayReference(post)]);
        Assert.Contains($"/{FileId}/v4", await PublicPageAsync(post), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_posts_own_alt_overrides_medias()
    {
        var post = Draft(new { headline = "Cairo opens its museum", inLanguage = "en", image = FileId, imageAlt = "The post's own alt" });
        await PublishAsync(post);

        var html = await PublicPageAsync(post);
        Assert.Contains("The post's own alt", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Media's alt", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_required_alt_needs_either_side()
    {
        _storage.Texts[FileId] = new Dictionary<string, IReadOnlyDictionary<string, string>>(); // described in no language
        var post = Draft();

        var refused = await Assert.ThrowsAsync<DomainException>(() => Desk.PlanAsync(post, Ct));
        Assert.Contains("Alternative text is required", refused.Message, StringComparison.Ordinal);

        _storage.Texts.Remove(FileId); // Media not reachable: not blocked (nothing is known)
        await PublishAsync(post);
        Assert.NotNull(post.PublishedAt);
    }

    [Fact]
    public async Task An_alt_required_by_a_rule_needs_either_side_too()
    {
        // DynamicFields' image field: the alternative text is required while the image is set, by a rule, not always.
        _storage.AltRequiredByRule = true;
        _storage.Texts[FileId] = new Dictionary<string, IReadOnlyDictionary<string, string>>(); // described in no language

        var refused = await Assert.ThrowsAsync<DomainException>(() => Desk.PlanAsync(Draft(), Ct));
        Assert.Contains("Alternative text is required", refused.Message, StringComparison.Ordinal);

        // No image: nothing to describe.
        await Desk.PlanAsync(Draft(new { headline = "Cairo opens its museum", inLanguage = "en" }), Ct);
    }

    [Fact]
    public async Task The_clock_does_not_stop_for_a_missing_alt()
    {
        _storage.Texts[FileId] = new Dictionary<string, IReadOnlyDictionary<string, string>>(); // removed in Media since it was scheduled

        var due = await new PostContents(_fixture.Store, _pinning).DueDocumentAsync(Draft(), Ct);

        Assert.NotNull(due);
        Assert.True(PostAssetPins.Any(due));
    }

    [Fact]
    public async Task Translations_still_go_live_with_a_post_published_with_pins()
    {
        var post = Draft();
        await PublishAsync(post);
        Assert.True(post.TranslationsGoLive);
    }

    [Fact]
    public async Task Without_storage_the_post_goes_live_unpinned()
    {
        _storage.Versions.Clear();
        _storage.Texts.Clear();
        var post = Draft();
        await PublishAsync(post);

        Assert.DoesNotContain("$assets", post.PublishedDocumentJson, StringComparison.Ordinal);
        Assert.Contains($"/api/storage/public/acme/{FileId}/", await PublicPageAsync(post), StringComparison.Ordinal);
    }

    private static string GatewayReference(Post post) => "post:" + post.Id;

    /// <summary>Storage and Media: current versions, texts, holds by reference, and image information at a version.</summary>
    private sealed class FakeStorage : IAssetPinningPorts, IRenderLookups
    {
        public Dictionary<string, int> Versions { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> Texts { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, IReadOnlyList<(Guid, int)>> Holds { get; } = [];
        public RenderLookupNeeds? LastNeeds { get; private set; }
        /// <summary>The alternative text is required by "when the image is set" instead of always.</summary>
        public bool AltRequiredByRule { get; set; }

        public Task<AssetField?> FieldAsync(string key, int version, CancellationToken ct) =>
            Task.FromResult<AssetField?>(key == Kind
                ? new AssetField("NewsArticle",
                [
                    new("headline", false, true, false, true, "headline", "Headline"),
                    new("inLanguage", false, true, false, false, "inLanguage", "Language"),
                    new("image", true, false, false, false, "image", "Image"),
                    new("imageAlt", false, true, false, !AltRequiredByRule, null, "Alternative text")
                ])
                {
                    Rules = AltRequiredByRule
                        ?
                        [
                            new LogicValue("image", "Image", "Asset"),
                            new LogicValue("imageAlt", "Alternative text", "Text",
                                Rules: new ValueRules(RequiredWhen: new ValueCondition([new ValueTest("image", TestOperator.IsSet)])))
                        ]
                        : null
                }
                : null);

        public Task<IReadOnlyDictionary<string, AssetFile>> FilesAsync(IReadOnlyCollection<string> fileIds, CancellationToken ct)
        {
            var files = new Dictionary<string, AssetFile>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in fileIds)
                if (Versions.ContainsKey(id) || Texts.ContainsKey(id))
                    files[id] = new AssetFile(Versions.TryGetValue(id, out var v) ? v : null, Texts.GetValueOrDefault(id));
            return Task.FromResult<IReadOnlyDictionary<string, AssetFile>>(files);
        }

        public Task<bool> SyncHoldsAsync(int postId, IReadOnlyList<(Guid FileId, int Version)> holds, CancellationToken ct)
        {
            Holds["post:" + postId] = [.. holds.Select(h => (h.FileId, h.Version))];
            return Task.FromResult(true);
        }

        /// <summary>Storage's image information: at a pinned version while a hold keeps it (path under /v{n}), else the current one.</summary>
        public Task<RenderSources> SourcesAsync(RenderLookupNeeds needs, string culture, bool anonymous, CancellationToken ct)
        {
            LastNeeds = needs;
            var images = new Dictionary<string, RenderImage>();
            foreach (var id in needs.Assets)
            {
                if (!Versions.TryGetValue(id, out var current)) { images[id] = Image(id, "", 1); continue; }
                var held = needs.Versions.TryGetValue(id, out var pinned) && Holds.Values.Any(h => h.Contains((Guid.Parse(id), pinned)));
                images[id] = held ? Image(id, $"/v{pinned}", pinned) : Image(id, "", current);
            }
            return Task.FromResult(new RenderSources { AssetOrigin = "https://api.example.com", Images = images });
        }

        private static RenderImage Image(string id, string pin, int version) =>
            new(id, 1920, 1080, Path: $"/api/storage/public/acme/{id}{pin}", Slug: "museum", Version: $"h{version}",
                Formats: ["webp", "jpg"], Crops: [new ImageCrop("original", 16d / 9, [new ImageSize(1280, 720), new ImageSize(1920, 1080)])]);
    }

    private sealed class FakeCatalog : IRenderCatalogSource
    {
        private readonly RenderField _news = new(Kind, 1, "News", "NewsArticle",
        [
            new RenderProperty("headline", "Headline", PropertyKind.Text, SchemaProperty: "headline"),
            new RenderProperty("inLanguage", "Language", PropertyKind.Text, SchemaProperty: "inLanguage"),
            new RenderProperty("image", "Image", PropertyKind.Asset, SchemaProperty: "image"),
            new RenderProperty("imageAlt", "Alternative text", PropertyKind.Text)
        ], CanBeRoot: true, UrlPrefix: "news");

        public Task<RenderField?> FieldAsync(string key, int version, CancellationToken ct = default) =>
            Task.FromResult(key == Kind && version == 1 ? _news : null);

        public Task<IReadOnlyList<DisplayResolution>> ResolveAsync(IReadOnlyList<DisplayRequest> requests, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<DisplayResolution>>([.. requests.Select(r => new DisplayResolution(r.Field, r.Version, r.Display, r.Field == Kind, []))]);
    }

    private sealed class NoAmp : ISeoSiteSettingsSource
    {
        public Task<SeoSiteSettings> SettingsAsync(CancellationToken ct) => Task.FromResult(new SeoSiteSettings(SeoSiteState.Answered, 1, Amp: false));
    }
}
