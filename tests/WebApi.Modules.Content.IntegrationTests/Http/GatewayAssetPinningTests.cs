using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using soft.square.net.Content.Contracts;
using soft.square.net.DynamicFields.Contracts;
using soft.square.net.DynamicFields.Rendering.Logic;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

namespace soft.square.net.WebApi.Modules.Content.IntegrationTests.Http;

/// <summary>
/// MD2 over HTTP: a publication's fields, file versions and Media texts, and Storage's holds, through the gateway with
/// Content's service client; and a live page asking Storage for the pinned versions.
/// </summary>
public sealed class GatewayAssetPinningTests
{
    private const string Cover = "0193a000-0000-7000-8000-000000000002";
    private const string File = "0193a000-0000-7000-8000-000000000001";
    private readonly Gateway _gateway = new();
    private readonly ContentOptions _options = new() { ApiBaseUrl = "http://gateway:5080" };
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public GatewayAssetPinningTests()
    {
        _options.Render.ServiceAuthority = "http://identity:5090";
        _options.Render.ServiceClientId = "content-render";
        _options.Render.ServiceClientSecret = "secret";
    }

    private RenderGateway RenderGateway(string? token = "Bearer desk-editor")
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[TenancyNames.Header] = "acme";
        if (token is not null) context.Request.Headers.Authorization = token;
        var tenant = Substitute.For<ITenantContext>();
        tenant.TenantId.Returns("acme");
        var clients = Substitute.For<IHttpClientFactory>();
        clients.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(_gateway, disposeHandler: false));
        var options = Options.Create(_options);
        return new RenderGateway(clients, new HttpContextAccessor { HttpContext = context }, tenant, new RenderServiceToken(clients, options), options);
    }

    private GatewayAssetPinning Ports() => new(RenderGateway(), NullLogger<GatewayAssetPinning>.Instance);

    [Fact]
    public async Task AFieldIsReadWithItsAssetAndTextValues()
    {
        var field = await Ports().FieldAsync("block.image", 2, Ct);

        field.ShouldNotBeNull();
        field.SchemaType.ShouldBe("ImageObject");
        field.Values.Single(v => v.Key == "image").IsAsset.ShouldBeTrue();
        field.Values.Single(v => v.Key == "alt").ShouldBe(new UseCases.Contents.AssetFieldValue("alt", false, true, false, true, "description", "Alternative text"));
    }

    [Fact]
    public async Task AFieldsValueRulesAreReadToo()
    {
        var field = await Ports().FieldAsync("post.photo", 1, Ct);

        var rules = field!.Rules.ShouldNotBeNull();
        field.Values.Single(v => v.Key == "imageAlt").Required.ShouldBeFalse();
        ValueLogic.Evaluate(rules, JsonDocument.Parse($$"""{ "image": "{{File}}" }""").RootElement).IsRequired("imageAlt").ShouldBeTrue();
        ValueLogic.Evaluate(rules, JsonDocument.Parse("{}").RootElement).IsRequired("imageAlt").ShouldBeFalse();
        (await Ports().FieldAsync("block.image", 2, Ct))!.Rules.ShouldBeNull();
    }

    [Fact]
    public async Task FilesHaveStoragesVersionAndMediasTextsAskedAsTheServiceClient()
    {
        var files = await Ports().FilesAsync([File], Ct);

        files[File].Version.ShouldBe(3);
        files[File].Texts!["en"]["alt"].ShouldBe("A crowded platform");
        files[File].Texts!["en"].ContainsKey("caption").ShouldBeFalse();
        _gateway.Requests.Where(r => r.Path != "/connect/token").ShouldAllBe(r => r.Authorization == "Bearer service-token" && r.Tenant == "acme");
        _gateway.Requests.ShouldContain(r => r.Path == "/api/media/files" && r.Body!.Contains(File));
    }

    [Fact]
    public async Task HoldsAreSyncedForThePost()
    {
        (await Ports().SyncHoldsAsync(7, [(Guid.Parse(File), 3)], Ct)).ShouldBeTrue();

        var sync = _gateway.Requests.Single(r => r.Path == "/api/storage/holds/sync");
        sync.Method.ShouldBe("PUT");
        var body = JsonDocument.Parse(sync.Body!).RootElement;
        body.GetProperty("owner").GetString().ShouldBe("content");
        body.GetProperty("reference").GetString().ShouldBe("post:7");
        body.GetProperty("holds")[0].GetProperty("fileVersion").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task ARefusedSyncIsReportedNotThrown()
    {
        _gateway.RefuseHolds = true;
        (await Ports().SyncHoldsAsync(7, [], Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task ALivePageAsksStorageForThePinnedVersion()
    {
        var lookups = new GatewayRenderLookups(RenderGateway(token: null), Substitute.For<IServiceProvider>(), Options.Create(_options),
            NullLogger<GatewayRenderLookups>.Instance);
        var needs = new RenderLookupNeeds(new HashSet<string> { File }, new HashSet<string>(), new HashSet<string>(), new HashSet<string>())
            { Versions = new Dictionary<string, int> { [File] = 3 } };

        await lookups.SourcesAsync(needs, "en", anonymous: true, Ct);

        _gateway.Requests.ShouldContain(r => r.Path == $"/api/storage/images/acme/{File}?fileVersion=3");
    }

    [Fact]
    public async Task ACheckTellsDynamicFieldsOfTheFilesWhoseValuesHaveRules()
    {
        var files = new ValidationFiles(RenderGateway(), Ports(), NullLogger<ValidationFiles>.Instance);
        var root = new ContentNode("block.image", 2, JsonDocument.Parse($$"""{ "image": "{{File}}" }""").RootElement, default,
        [
            new ContentNode("block.cover", 1, JsonDocument.Parse($$"""{ "image": "{{Cover}}" }""").RootElement, default)
        ]);
        var checks = new Checks();
        var context = new DefaultHttpContext();
        var validator = new DynamicFieldsContentValidator(new HttpClient(checks), new HttpContextAccessor { HttpContext = context },
            Substitute.For<ITenantContext>(), Options.Create(_options), files);

        await validator.ValidateNodeAsync(new PostNode("n1", PostKinds.Article, "block.cover", 1, root.Children![0].Content,
            JsonDocument.Parse("{}").RootElement, []), Ct);

        var sent = JsonDocument.Parse(checks.Body!).RootElement.GetProperty("files").GetProperty(Cover);
        sent.GetProperty("name").GetString().ShouldBe("cover.jpg");
        sent.GetProperty("size").GetInt64().ShouldBe(2048);
        sent.GetProperty("width").GetInt32().ShouldBe(800);
        // Only the values with rules about their file are looked up.
        (await files.ForAsync(root, Ct))!.Keys.ShouldBe([Cover]);
        (await files.ForAsync(root with { Children = null }, Ct)).ShouldBeNull();
    }

    [Theory]
    [InlineData("Bearer service-token")]
    [InlineData("Bearer desk-editor")]
    public async Task AFileIsDescribedWhenOnlyOneOfTheCallerAndTheServiceClientMaySeeIt(string refused)
    {
        _gateway.NoStorageFor = refused;
        var files = new ValidationFiles(RenderGateway(), Ports(), NullLogger<ValidationFiles>.Instance);
        var root = new ContentNode("block.cover", 1, JsonDocument.Parse($$"""{ "image": "{{Cover}}" }""").RootElement, default);

        var found = await files.ForAsync(root, Ct);

        found![Cover].Width.ShouldBe(800);
    }

    private sealed class Checks : HttpMessageHandler
    {
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Body = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{ "valid": true, "issues": [] }""", Encoding.UTF8, "application/json") };
        }
    }

    private sealed class Gateway : HttpMessageHandler
    {
        public sealed record Seen(string Method, string Path, string? Authorization, string? Tenant, string? Body);

        public List<Seen> Requests { get; } = [];
        public bool RefuseHolds { get; set; }

        /// <summary>The token Storage refuses to describe files to; null: none.</summary>
        public string? NoStorageFor { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.PathAndQuery;
            Requests.Add(new Seen(request.Method.Method, path, request.Headers.Authorization?.ToString(),
                request.Headers.TryGetValues(TenancyNames.Header, out var t) ? t.Single() : null,
                request.Content is null ? null : await request.Content.ReadAsStringAsync(ct)));
            if (NoStorageFor is { } refused && path.StartsWith("/api/storage/items/", StringComparison.Ordinal)
                && request.Headers.Authorization?.ToString() == refused)
                return new HttpResponseMessage(HttpStatusCode.Forbidden);
            if (path == "/api/storage/holds/sync" && RefuseHolds) return new HttpResponseMessage(HttpStatusCode.Forbidden);
            var json = path switch
            {
                "/connect/token" => """{ "access_token": "service-token", "expires_in": 3600 }""",
                "/api/dynamicfields/fields/block.image/versions/2" => """
                    { "field": { "key": "block.image", "version": 2, "title": "Image", "schemaType": "ImageObject", "properties": [
                      { "key": "image", "label": "Image", "kind": "Asset", "required": true, "schemaProperty": "contentUrl" },
                      { "key": "alt", "label": "Alternative text", "kind": "Text", "required": true, "schemaProperty": "description" },
                      { "key": "caption", "label": "Caption", "kind": "Text", "schemaProperty": "caption" } ] } }
                    """,
                "/api/dynamicfields/fields/post.photo/versions/1" => """
                    { "field": { "key": "post.photo", "version": 1, "title": "Photo report", "schemaType": "NewsArticle", "properties": [
                      { "key": "image", "label": "Image", "kind": "Asset" },
                      { "key": "imageAlt", "label": "Alternative text", "kind": "Text",
                        "rules": { "requiredWhen": { "tests": [ { "key": "image", "op": "isSet" } ] } } } ] } }
                    """,
                "/api/dynamicfields/fields/block.cover/versions/1" => """
                    { "field": { "key": "block.cover", "version": 1, "title": "Cover", "schemaType": "ImageObject", "properties": [
                      { "key": "image", "label": "Image", "kind": "Asset", "rules": { "minWidth": 1200 } } ] } }
                    """,
                $"/api/storage/items/{Cover}" => """{ "item": { "name": "cover.jpg", "size": 2048, "contentType": "image/jpeg", "currentVersion": 1 } }""",
                $"/api/storage/items/{Cover}/image" => """{ "width": 800, "height": 600 }""",
                $"/api/storage/items/{File}" => """{ "item": { "name": "platform.jpg", "currentVersion": 3 }, "path": [], "versions": [] }""",
                "/api/media/files" => $$"""[{ "fileId": "{{File}}", "texts": [{ "language": "en", "altText": "A crowded platform", "caption": "" }] }]""",
                "/api/storage/holds/sync" => """{ "placed": 1, "released": 0, "problems": [] }""",
                _ when path.StartsWith("/api/storage/images/", StringComparison.Ordinal) =>
                    """{ "width": 1920, "height": 1080, "version": "3", "path": "/api/storage/public/acme/x/v3", "crops": [] }""",
                _ => null
            };
            return json is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }
}
