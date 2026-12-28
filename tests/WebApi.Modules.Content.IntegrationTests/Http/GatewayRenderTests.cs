using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Content.Core.AuthorAggregate;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.SharedKernel;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

namespace soft.square.net.WebApi.Modules.Content.IntegrationTests.Http;

/// <summary>
/// The post render's host over HTTP: DynamicFields' fields, Storage's images, Keywords' and Taxonomies' names through the
/// gateway with the caller's token and tenant, and with Content's service client for an anonymous reader.
/// </summary>
public sealed class GatewayRenderTests
{
    private readonly FakeGateway _gateway = new();
    private readonly ContentOptions _options = new() { ApiBaseUrl = "http://gateway:5080" };
    private readonly IUserNames _names = Substitute.For<IUserNames>();
    private readonly List<AuthorProfile> _authors = [];
    private readonly List<Category> _categories = [];
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public GatewayRenderTests()
    {
        _options.Render.SiteBaseUrl = "https://news.example.com";
        _options.Render.KeywordUrlTemplate = "/en/tags/{slug}";
        _names.ResolveAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([new UserDisplayName("u-1", "Mona Editor")]);
    }

    private RenderGateway Gateway(string? token)
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("api.example.com");
        context.Request.Headers[TenancyNames.Header] = "acme";
        if (token is not null) context.Request.Headers.Authorization = token;
        var tenant = Substitute.For<ITenantContext>();
        tenant.TenantId.Returns("acme");
        var clients = Substitute.For<IHttpClientFactory>();
        clients.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(_gateway, disposeHandler: false));
        var options = Options.Create(_options);
        return new RenderGateway(clients, new HttpContextAccessor { HttpContext = context }, tenant, new RenderServiceToken(clients, options), options);
    }

    private GatewayRenderLookups Lookups(RenderGateway gateway)
    {
        var services = Substitute.For<IServiceProvider>();
        services.GetService(typeof(IUserNames)).Returns(_names);
        var authors = Substitute.For<IReadRepository<AuthorProfile>>();
        authors.ListAsync(Arg.Any<CancellationToken>()).Returns(_authors);
        services.GetService(typeof(IReadRepository<AuthorProfile>)).Returns(authors);
        var categories = Substitute.For<IReadRepository<Category>>();
        categories.ListAsync(Arg.Any<CancellationToken>()).Returns(_categories);
        services.GetService(typeof(IReadRepository<Category>)).Returns(categories);
        return new GatewayRenderLookups(gateway, services, Options.Create(_options), NullLogger<GatewayRenderLookups>.Instance);
    }

    private static RenderLookupNeeds Needs() => new(
        new HashSet<string> { "file-1" }, new HashSet<string> { "5" }, new HashSet<string> { "5", "9" }, new HashSet<string> { "u-1" });

    [Fact]
    public async Task ASignedInCallerIsLookedUpForWithTheirOwnTokenAndTenant()
    {
        var sources = await Lookups(Gateway("Bearer editor")).SourcesAsync(Needs(), "ar", anonymous: false, Ct);

        _gateway.Requests.ShouldAllBe(r => r.Authorization == "Bearer editor" && r.Tenant == "acme");
        _gateway.Requests.ShouldContain(r => r.Path == "/api/storage/items/file-1/image");
        _gateway.Requests.ShouldContain(r => r.Path == "/api/keywords/concepts/lookup?ids=5&language=ar");
        sources.Images!["file-1"].Width.ShouldBe(1920);
        sources.Image("file-1")!.Path.ShouldBe("https://api.example.com/api/storage/public/acme/file-1");
        // The keyword's page comes from the template.
        sources.Concepts!["5"].ShouldBe(new DynamicFields.Rendering.Host.RenderConcept("Cairo", Url: "https://news.example.com/en/tags/cairo"));
        sources.Terms!["9"].Name.ShouldBe("Culture");
        sources.Users!["u-1"].Name.ShouldBe("Mona Editor");
    }

    [Fact]
    public async Task ATermLinksToItsPageInThePagesLanguage_BySiteTemplateOrByDefault()
    {
        // The default template is the Site module's page of a term: /{language}/{slug}, after the site's address.
        var byDefault = await Lookups(Gateway("Bearer editor")).SourcesAsync(Needs(), "ar-EG", anonymous: false, Ct);
        byDefault.Terms!["9"].Url.ShouldBe("https://news.example.com/ar/culture");

        _options.Render.TermUrlTemplate = "/{language}/{scheme}/{slug}";
        var custom = await Lookups(Gateway("Bearer editor")).SourcesAsync(Needs(), "en", anonymous: false, Ct);
        custom.Terms!["9"].Url.ShouldBe("https://news.example.com/en/sections/culture");

        _options.Render.TermUrlTemplate = "";
        var none = await Lookups(Gateway("Bearer editor")).SourcesAsync(Needs(), "en", anonymous: false, Ct);
        none.Terms!["9"].Url.ShouldBeNull();
    }

    [Fact]
    public async Task AKeywordAndATermOfTheSameNumberEachKeepTheirOwnName()
    {
        // Keywords and Taxonomies both number from 1: here keyword 5 is Cairo and term 5 is Politics.
        var sources = await Lookups(Gateway("Bearer editor")).SourcesAsync(Needs(), "en", anonymous: false, Ct);

        sources.Concept("5")!.Name.ShouldBe("Cairo");
        sources.Term("5")!.Name.ShouldBe("Politics");
    }

    [Fact]
    public async Task APageInAnotherLanguageNamesASectionAsItsCategoryIsNamedInThatLanguage()
    {
        _gateway.Terms = """
            [{ "id": 11, "schemeKey": "sections", "name": "Sport", "slug": "sport", "conceptId": 21, "language": "en" },
             { "id": 12, "schemeKey": "sections", "name": "Economy", "slug": "economy", "conceptId": 22, "language": "en" },
             { "id": 13, "schemeKey": "sections", "name": "Football", "slug": "football", "language": "en" }]
            """;
        _gateway.Concepts = """[{ "id": 22, "slug": "economy", "name": "اقتصاد", "languages": ["en", "ar"] }]""";
        // Nobody named the economy's category in Arabic: the concept does. Football is no category.
        _categories.AddRange([Category.Create("b-sport", "daily", "Sports desk", "رياضة أخرى", 11), Category.Create("a-sport", "daily", "Sports", "رياضة", 11),
            Category.Create("economy", "daily", "Business", null, 12), Category.Create("misc", "daily", "Misc", "منوعات")]);
        var needs = new RenderLookupNeeds(new HashSet<string>(), new HashSet<string>(), new HashSet<string> { "11", "12", "13" }, new HashSet<string>());

        var arabic = (await Lookups(Gateway("Bearer editor")).SourcesAsync(needs, "ar", anonymous: true, Ct)).Terms!;
        arabic["11"].Name.ShouldBe("رياضة");
        arabic["12"].Name.ShouldBe("اقتصاد");
        arabic["13"].Name.ShouldBe("Football");

        // In the scheme's language the term's own name stays.
        (await Lookups(Gateway("Bearer editor")).SourcesAsync(needs, "en", anonymous: true, Ct)).Terms!["11"].Name.ShouldBe("Sport");
    }

    [Fact]
    public async Task APageInAnotherLanguageNamesATermByItsConceptsNameInThatLanguage()
    {
        _gateway.Terms = """
            [{ "id": 11, "schemeKey": "sections", "name": "Sport", "slug": "sport", "conceptId": 21, "language": "en" },
             { "id": 12, "schemeKey": "sections", "name": "Economy", "slug": "economy", "conceptId": 22, "language": "en" },
             { "id": 13, "schemeKey": "sections", "name": "Weather", "slug": "weather", "language": "en" },
             { "id": 14, "schemeKey": "sections", "name": "Old", "slug": "old", "conceptId": 23 }]
            """;
        // 21 has an Arabic name, 22 only an English one (its name in the asked language falls back to it).
        _gateway.Concepts = """
            [{ "id": 21, "slug": "sport", "name": "رياضة", "languages": ["en", "ar"] },
             { "id": 22, "slug": "economics", "name": "Economics", "languages": ["en"] }]
            """;
        var needs = new RenderLookupNeeds(new HashSet<string>(), new HashSet<string>(), new HashSet<string> { "11", "12", "13", "14" }, new HashSet<string>());

        var sources = await Lookups(Gateway("Bearer editor")).SourcesAsync(needs, "ar-EG", anonymous: false, Ct);

        sources.Terms!["11"].Name.ShouldBe("رياضة");
        sources.Terms["12"].Name.ShouldBe("Economy");
        sources.Terms["13"].Name.ShouldBe("Weather");
        sources.Terms["14"].Name.ShouldBe("Old"); // no language known: the term's own name
        var asked = _gateway.Requests.Where(r => r.Path.StartsWith("/api/keywords/", StringComparison.Ordinal)).ShouldHaveSingleItem();
        asked.Path.ShouldBe("/api/keywords/concepts/lookup?ids=21&ids=22&language=ar-EG");

        _gateway.Requests.Clear();
        sources = await Lookups(Gateway("Bearer editor")).SourcesAsync(needs, "en", anonymous: false, Ct);

        sources.Terms!["11"].Name.ShouldBe("Sport");
        _gateway.Requests.ShouldNotContain(r => r.Path.StartsWith("/api/keywords/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnImageCarriesStoragesWidthAndHeight()
    {
        var sources = await Lookups(Gateway("Bearer editor")).SourcesAsync(Needs(), "en", anonymous: false, Ct);

        var image = sources.Images!["file-1"];
        (image.Width, image.Height).ShouldBe((1920, 1080));
    }

    [Theory]
    [InlineData("boom-5xx")]
    [InlineData("boom-throw")]
    public async Task AFileWhoseImageInformationFailsIsStillPassedWithoutSizes(string failing)
    {
        var needs = new RenderLookupNeeds(new HashSet<string> { failing, "file-1" }, new HashSet<string>(), new HashSet<string>(), new HashSet<string>());

        var sources = await Lookups(Gateway("Bearer editor")).SourcesAsync(needs, "en", anonymous: false, Ct);

        var file = sources.Files![failing];
        file.Url.ShouldBe($"/api/storage/public/acme/{failing}/file");
        file.Width.ShouldBeNull();
        file.Height.ShouldBeNull();
        sources.Images!.ShouldContainKey("file-1"); // the failure does not stop the files after it
    }

    [Fact]
    public async Task AnAnonymousReaderGetsPublicFilesNoMemberNamesAndTheServiceClientsToken()
    {
        _options.Render.ServiceAuthority = "http://identity:5090";
        _options.Render.ServiceClientId = "content-render";
        _options.Render.ServiceClientSecret = "secret";

        var sources = await Lookups(Gateway(token: null)).SourcesAsync(Needs(), "en", anonymous: true, Ct);

        _gateway.Requests.ShouldContain(r => r.Path == "/connect/token");
        _gateway.Requests.Where(r => r.Path != "/connect/token").ShouldAllBe(r => r.Authorization == "Bearer service-token");
        _gateway.Requests.ShouldContain(r => r.Path == "/api/storage/images/acme/file-1");
        sources.Users.ShouldBeNull();
        await _names.DidNotReceiveWithAnyArgs().ResolveAsync(default!, Ct);
    }

    [Fact]
    public async Task APublicPageIsLookedUpWithTheServiceClientWhoeverAsks()
    {
        // ContentDesigner asks for a published page with its own token, which may not read keywords, terms or files.
        _options.Render.ServiceAuthority = "http://identity:5090";
        _options.Render.ServiceClientId = "content-render";
        _options.Render.ServiceClientSecret = "secret";

        var sources = await Lookups(Gateway("Bearer contentdesigner-service")).SourcesAsync(Needs(), "en", anonymous: true, Ct);

        _gateway.Requests.Where(r => r.Path != "/connect/token").ShouldAllBe(r => r.Authorization == "Bearer service-token" && r.Tenant == "acme");
        _gateway.Requests.ShouldContain(r => r.Path == "/api/storage/images/acme/file-1");
        sources.Images!.ShouldContainKey("file-1");
        sources.Concepts!.ShouldContainKey("5");
        sources.Terms!.ShouldContainKey("9");
    }

    [Fact]
    public async Task WithoutAServiceClientAnAnonymousReadersCallsCarryNoToken()
    {
        await Lookups(Gateway(token: null)).SourcesAsync(Needs(), "en", anonymous: true, Ct);

        _gateway.Requests.ShouldNotBeEmpty();
        _gateway.Requests.ShouldAllBe(r => r.Authorization == null);
    }

    [Fact]
    public async Task TheCatalogReadsFieldsAndDisplaysFromDynamicFields()
    {
        var catalog = new GatewayRenderCatalogSource(Gateway("Bearer editor"));

        var field = await catalog.FieldAsync("post.render-test", 3, Ct);
        var displays = await catalog.ResolveAsync([new DynamicFields.Rendering.Catalog.DisplayRequest("post.render-test", 3, "full")], Ct);

        field.ShouldNotBeNull().SchemaType.ShouldBe("NewsArticle");
        displays.ShouldHaveSingleItem().FieldFound.ShouldBeTrue();
        _gateway.Requests.ShouldContain(r => r.Path == "/api/dynamicfields/fields/post.render-test/versions/3");
        _gateway.Requests.ShouldContain(r => r.Path == "/api/dynamicfields/displays/resolve");
    }

    [Fact]
    public async Task ThePublicPostsValueRulesAreReadWithTheServiceClientWhoeverAsks()
    {
        _options.Render.ServiceAuthority = "http://identity:5090";
        _options.Render.ServiceClientId = "content-render";
        _options.Render.ServiceClientSecret = "secret";

        var field = await new GatewayPublishedFields(Gateway("Bearer reader")).FieldAsync("post.rules-test", 2, Ct);

        field.ShouldNotBeNull().Key.ShouldBe("post.rules-test");
        var asked = _gateway.Requests.Single(r => r.Path == "/api/dynamicfields/fields/post.rules-test/versions/2");
        asked.Authorization.ShouldBe("Bearer service-token");
        asked.Tenant.ShouldBe("acme");
    }

    [Fact]
    public async Task EmbedsGetTheirOembedTextAndTheTenantsProvidersFromDynamicFields()
    {
        const string youtube = "https://youtu.be/dQw4w9WgXcQ", tweet = "https://x.com/a/status/1234567890";
        var needs = new RenderLookupNeeds(new HashSet<string>(), new HashSet<string>(), new HashSet<string>(), new HashSet<string>())
            { Embeds = new HashSet<string> { youtube, tweet } };

        var sources = await Lookups(Gateway("Bearer editor")).SourcesAsync(needs, "en", anonymous: false, Ct);

        _gateway.Requests.ShouldContain(r => r.Path == "/api/dynamicfields/embeds/settings");
        _gateway.Requests.ShouldContain(r => r.Path == "/api/dynamicfields/embeds/preview?url=" + Uri.EscapeDataString(youtube));
        sources.EmbedProviders.ShouldBe(["youtube"]);
        sources.Embed(youtube).ShouldBe(new DynamicFields.Rendering.Host.RenderEmbed("Budget explained", "Newsroom TV", null));
        sources.Embed(tweet).ShouldBeNull(); // DynamicFields gave no text: the placeholder names the provider
    }

    [Fact]
    public async Task NothingToLookUpCallsNobody()
    {
        var sources = await Lookups(Gateway("Bearer editor")).SourcesAsync(
            new RenderLookupNeeds(new HashSet<string>(), new HashSet<string>(), new HashSet<string>(), new HashSet<string>()), "en", false, Ct);

        _gateway.Requests.ShouldBeEmpty();
        sources.AssetOrigin.ShouldBe("https://api.example.com");
    }

    [Fact]
    public async Task AFileThatIsNotAnImageGetsItsPublicAddressAndAnUncleanOneIsLeftOut()
    {
        var needs = new RenderLookupNeeds(new HashSet<string> { "doc-1", "bad-1" }, new HashSet<string>(), new HashSet<string>(), new HashSet<string>());

        var sources = await Lookups(Gateway("Bearer editor")).SourcesAsync(needs, "en", anonymous: false, Ct);

        sources.Images.ShouldBeEmpty();
        var file = sources.File("doc-1").ShouldNotBeNull();
        file.Url.ShouldBe("https://api.example.com/api/storage/public/acme/doc-1/Budget%202027.pdf");
        file.Name.ShouldBe("Budget 2027.pdf");
        file.ContentType.ShouldBe("application/pdf");
        sources.File("bad-1").ShouldBeNull();
    }

    [Fact]
    public async Task BylinesAndMembersLinkToTheirAuthorPagesWhenTheSiteHasThem()
    {
        var record = AuthorProfile.Create();
        record.Change("mona", "u-1", null, published: true, [new AuthorText("en", "Mona Ali", null)], []);
        _authors.Add(record);
        var needs = new RenderLookupNeeds(new HashSet<string>(), new HashSet<string>(), new HashSet<string>(), new HashSet<string> { "u-1" })
        {
            Authors = new HashSet<string> { "Ahmed  El-Sayed", "سارة علي" }
        };

        var sources = await Lookups(Gateway("Bearer editor")).SourcesAsync(needs, "ar", anonymous: false, Ct);

        sources.Authors!["Ahmed  El-Sayed"].Url.ShouldBe("https://news.example.com/ar/authors/ahmed-el-sayed");
        sources.Authors["سارة علي"].Url.ShouldBe("https://news.example.com/ar/authors/" + Uri.EscapeDataString("سارة-علي"));
        sources.Users!["u-1"].ShouldBe(new DynamicFields.Rendering.Host.RenderPerson("Mona Editor", "https://news.example.com/ar/authors/mona"));

        // A member without a published record has no page: a link would lead nowhere.
        record.Change("mona", "u-1", null, published: false, record.Texts, []);
        (await Lookups(Gateway("Bearer editor")).SourcesAsync(needs, "ar", anonymous: false, Ct)).Users!["u-1"].Url.ShouldBeNull();
    }

    [Fact]
    public async Task WithoutAnAuthorTemplateBylinesHaveNoPage()
    {
        _options.Render.AuthorUrlTemplate = "";
        var needs = new RenderLookupNeeds(new HashSet<string>(), new HashSet<string>(), new HashSet<string>(), new HashSet<string> { "u-1" })
        {
            Authors = new HashSet<string> { "Ahmed El-Sayed" }
        };

        var sources = await Lookups(Gateway("Bearer editor")).SourcesAsync(needs, "en", anonymous: false, Ct);

        sources.Authors.ShouldBeNull();
        sources.Users!["u-1"].Url.ShouldBeNull();
    }

    [Theory]
    [InlineData("Mona  El-Sayed", "mona-el-sayed")]
    [InlineData("  --Dr. Hany!  ", "dr-hany")]
    [InlineData("سارة علي", "سارة-علي")]
    [InlineData("!!!", "")]
    public void SlugsKeepLettersOfAnyScriptAndSingleHyphens(string name, string slug) =>
        GatewayRenderLookups.Slug(name).ShouldBe(slug);

    /// <summary>The gateway and the identity service: canned answers, and every request it got.</summary>
    private sealed class FakeGateway : HttpMessageHandler
    {
        public sealed record Seen(string Path, string? Authorization, string? Tenant);

        public List<Seen> Requests { get; } = [];

        public string Concepts { get; set; } = """[{ "id": 5, "slug": "cairo", "name": "Cairo" }]""";
        public string Terms { get; set; } =
            """[{ "id": 5, "schemeKey": "sections", "name": "Politics", "slug": "politics" }, { "id": 9, "schemeKey": "sections", "name": "Culture", "slug": "culture" }]""";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.PathAndQuery;
            Requests.Add(new Seen(path, request.Headers.Authorization?.ToString(),
                request.Headers.TryGetValues(TenancyNames.Header, out var t) ? t.Single() : null));
            if (path.StartsWith("/api/storage/items/boom-", StringComparison.Ordinal) && path.EndsWith("/image", StringComparison.Ordinal))
            {
                if (path.Contains("boom-throw", StringComparison.Ordinal)) throw new HttpRequestException("connection refused");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            }
            var json = path switch
            {
                "/connect/token" => """{ "access_token": "service-token", "expires_in": 3600 }""",
                "/api/storage/items/doc-1/image" or "/api/storage/items/bad-1/image" => null, // not images
                "/api/storage/items/doc-1" => """{ "item": { "name": "Budget 2027.pdf", "contentType": "application/pdf", "scan": "Clean" }, "path": [], "versions": [] }""",
                "/api/storage/items/bad-1" => """{ "item": { "name": "evil.exe", "contentType": "application/octet-stream", "scan": "Infected" }, "path": [], "versions": [] }""",
                _ when path.StartsWith("/api/storage/", StringComparison.Ordinal) =>
                    """{ "fileId": "file-1", "width": 1920, "height": 1080, "version": "3", "slug": "museum", "formats": ["webp","jpg"], "path": "/api/storage/public/acme/file-1", "crops": [] }""",
                _ when path.StartsWith("/api/keywords/concepts/lookup", StringComparison.Ordinal) => Concepts,
                _ when path.StartsWith("/api/taxonomies/terms/lookup", StringComparison.Ordinal) => Terms,
                "/api/dynamicfields/fields/post.render-test/versions/3" =>
                    """{ "field": { "key": "post.render-test", "version": 3, "title": "News", "schemaType": "NewsArticle", "properties": [] } }""",
                "/api/dynamicfields/fields/post.rules-test/versions/2" =>
                    """{ "field": { "key": "post.rules-test", "version": 2, "title": "News", "schemaType": "NewsArticle", "properties": [] } }""",
                "/api/dynamicfields/embeds/settings" =>
                    """{ "providers": [{ "key": "x", "name": "X", "allowed": false }, { "key": "youtube", "name": "YouTube", "allowed": true }], "iframeHosts": [] }""",
                _ when path.StartsWith("/api/dynamicfields/embeds/preview?url=https%3A%2F%2Fyoutu.be", StringComparison.Ordinal) =>
                    """{ "url": "https://youtu.be/dQw4w9WgXcQ", "allowed": true, "provider": "youtube", "title": "Budget explained", "authorName": "Newsroom TV", "html": "<script>x</script>" }""",
                _ when path.StartsWith("/api/dynamicfields/embeds/preview", StringComparison.Ordinal) =>
                    """{ "url": "https://x.com/a/status/1234567890", "allowed": false, "provider": "x" }""",
                "/api/dynamicfields/displays/resolve" =>
                    """[{ "field": "post.render-test", "version": 3, "display": "full", "fieldFound": true, "displays": [] }]""",
                _ => null
            };
            return Task.FromResult(json is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }
}
