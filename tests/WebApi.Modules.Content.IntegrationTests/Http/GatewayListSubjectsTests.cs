using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Lists;

namespace soft.square.net.WebApi.Modules.Content.IntegrationTests.Http;

/// <summary>What the public lists make of Taxonomies' and Keywords' answers about a section term or a concept.</summary>
public sealed class GatewayListSubjectsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A module that is not there: the platform answers a plain 404 to the service client's token.</summary>
    [Theory]
    [InlineData("recipes")]
    [InlineData("7")]
    public async Task AModuleThatIsNotThereHasNoSuchTermOrConcept(string idOrSlug)
    {
        var subjects = Subjects(HttpStatusCode.NotFound);

        (await subjects.TermAsync(idOrSlug, "en", [3], Ct)).ShouldBeNull();
        (await subjects.ConceptAsync(idOrSlug, "en", Ct)).ShouldBeNull();
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task AModuleThatFailsIsUnavailable(HttpStatusCode status)
    {
        var subjects = Subjects(status);

        await Should.ThrowAsync<ListSubjectUnavailableException>(() => subjects.TermAsync("recipes", "en", [], Ct));
        await Should.ThrowAsync<ListSubjectUnavailableException>(() => subjects.ConceptAsync("recipes", "en", Ct));
    }

    private static GatewayListSubjects Subjects(HttpStatusCode status)
    {
        var options = Options.Create(new ContentOptions { ApiBaseUrl = "http://gateway" });
        var clients = new Clients(new Answers(status));
        var context = new DefaultHttpContext();
        context.Request.Headers[TenancyNames.Header] = "acme";
        var gateway = new RenderGateway(clients, new HttpContextAccessor { HttpContext = context }, null!,
            new RenderServiceToken(clients, options), options);
        return new GatewayListSubjects(gateway, new MemoryCache(new MemoryCacheOptions()));
    }

    private sealed class Clients(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class Answers(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent("", Encoding.UTF8) });
    }
}
