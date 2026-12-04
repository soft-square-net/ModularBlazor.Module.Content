using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

namespace soft.square.net.WebApi.Modules.Content.IntegrationTests.Http;

/// <summary>
/// Module.Seo's site settings over HTTP (<c>GET /api/seo/site/settings.json</c>): AMP on and off, Module.Seo not installed
/// (404) and Module.Seo down (an error, no answer, a bad answer).
/// </summary>
public sealed class GatewaySeoSiteSettingsTests
{
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GatewaySeoSiteSettings Source(Func<HttpRequestMessage, HttpResponseMessage> answer, List<HttpRequestMessage>? seen = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[TenancyNames.Header] = "acme";
        var tenant = Substitute.For<ITenantContext>();
        tenant.TenantId.Returns("acme");
        var clients = Substitute.For<IHttpClientFactory>();
        clients.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(new Handler(answer, seen), disposeHandler: true));
        var options = Options.Create(new ContentOptions { ApiBaseUrl = "http://gateway:5080" });
        var gateway = new RenderGateway(clients, new HttpContextAccessor { HttpContext = context }, tenant, new RenderServiceToken(clients, options), options);
        return new GatewaySeoSiteSettings(gateway, NullLogger<GatewaySeoSiteSettings>.Instance);
    }

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private const string Settings =
        """{ "version": 7, "indexable": true, "amp": {0}, "primaryHost": "news.example.com", "hosts": {}, "languages": ["en"], "tagPrefix": "/tags", "thinTagThreshold": 3, "llmsTxt": false }""";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ModuleSeoAnswersTheTenantsAmpSettingAndPolicyVersion(bool amp)
    {
        var seen = new List<HttpRequestMessage>();

        var settings = await Source(_ => Json(Settings.Replace("{0}", amp ? "true" : "false")), seen).SettingsAsync(Ct);

        settings.ShouldBe(new SeoSiteSettings(SeoSiteState.Answered, 7, amp));
        seen.ShouldHaveSingleItem().RequestUri!.PathAndQuery.ShouldBe("/api/seo/site/settings.json");
        seen[0].Headers.GetValues(TenancyNames.Header).ShouldBe(["acme"]);
    }

    [Fact]
    public async Task WithoutModuleSeoTheGatewayHasNoRouteAndItIsAbsent()
    {
        var settings = await Source(_ => new HttpResponseMessage(HttpStatusCode.NotFound)).SettingsAsync(Ct);

        settings.State.ShouldBe(SeoSiteState.Absent);
    }

    [Fact]
    public async Task ModuleSeoDownIsFailed()
    {
        (await Source(_ => new HttpResponseMessage(HttpStatusCode.BadGateway)).SettingsAsync(Ct)).State.ShouldBe(SeoSiteState.Failed);
        (await Source(_ => throw new HttpRequestException("refused")).SettingsAsync(Ct)).State.ShouldBe(SeoSiteState.Failed);
        (await Source(_ => Json("""{ "version": 7 }""")).SettingsAsync(Ct)).State.ShouldBe(SeoSiteState.Failed);
        (await Source(_ => Json("not json")).SettingsAsync(Ct)).State.ShouldBe(SeoSiteState.Failed);
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer, List<HttpRequestMessage>? seen) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            seen?.Add(request);
            return Task.FromResult(answer(request));
        }
    }
}
