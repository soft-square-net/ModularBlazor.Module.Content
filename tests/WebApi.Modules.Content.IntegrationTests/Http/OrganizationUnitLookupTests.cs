using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using soft.square.net.Organization.Contracts;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Units;

namespace soft.square.net.WebApi.Modules.Content.IntegrationTests.Http;

/// <summary>The Organization units read over HTTP with the caller's token and tenant, cached per tenant and caller.</summary>
public sealed class OrganizationUnitLookupTests
{
    private static readonly Guid Desk = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly Organization _organization = new();
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 1024 });
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public OrganizationUnitLookupTests() => _organization.Allow("acme", "Bearer editor", "Bearer writer");

    /// <summary>The lookup of one request; <paramref name="token"/> null: a request without a token.</summary>
    private OrganizationUnitLookup Lookup(string tenant = "acme", string? token = "Bearer editor", string? header = null, int cacheSeconds = 60)
    {
        var context = new DefaultHttpContext();
        if (token is not null) context.Request.Headers.Authorization = token;
        context.Request.Headers[TenancyNames.Header] = header ?? tenant;
        return Lookup(tenant, new HttpContextAccessor { HttpContext = context }, cacheSeconds);
    }

    private OrganizationUnitLookup Lookup(string tenant, IHttpContextAccessor accessor, int cacheSeconds = 60)
    {
        var current = Substitute.For<ITenantContext>();
        current.TenantId.Returns(tenant);
        var clients = Substitute.For<IHttpClientFactory>();
        clients.CreateClient(OrganizationUnitLookup.ClientName).Returns(_ => new HttpClient(_organization, disposeHandler: false));
        return new OrganizationUnitLookup(clients, accessor, current, _cache,
            Options.Create(new ContentOptions { ApiBaseUrl = "http://gateway:5080/", UnitCacheSeconds = cacheSeconds }));
    }

    /// <summary>
    /// No HTTP context, as outside a request. (A new <see cref="HttpContextAccessor"/> would see the last one set: it is static.)
    /// </summary>
    private static IHttpContextAccessor NoRequest()
    {
        var accessor = Substitute.For<IHttpContextAccessor>();
        accessor.HttpContext.Returns((HttpContext?)null);
        return accessor;
    }

    [Fact]
    public async Task ACallerOrganizationRefusesNeverGetsAnotherCallersCachedUnit()
    {
        await Should.ThrowAsync<UnitLookupUnavailableException>(() => Lookup(token: "Bearer stranger").FindAsync(Desk, Ct));

        (await Lookup().FindAsync(Desk, Ct)).ShouldNotBeNull().NameEn.ShouldBe("Politics desk");

        await Should.ThrowAsync<UnitLookupUnavailableException>(() => Lookup(token: "Bearer stranger").FindAsync(Desk, Ct));
        await Should.ThrowAsync<UnitLookupUnavailableException>(() => Lookup(token: null).FindAsync(Desk, Ct));
        // Another tenant: its caller does not get acme's unit, and acme's caller has no way into it.
        _organization.Allow("globex", "Bearer globex");
        (await Lookup("globex", "Bearer globex").FindAsync(Desk, Ct)).ShouldBeNull();
        await Should.ThrowAsync<UnitLookupUnavailableException>(() => Lookup("globex", "Bearer editor").FindAsync(Desk, Ct));
        await Should.ThrowAsync<UnitLookupUnavailableException>(() => Lookup("acme", "Bearer globex").FindAsync(Desk, Ct));
    }

    [Fact]
    public async Task ACallerWithoutAnHttpContextDoesNotGetACallersCachedUnit()
    {
        await Lookup().FindAsync(Desk, Ct);

        await Should.ThrowAsync<UnitLookupUnavailableException>(() => Lookup("acme", NoRequest()).FindAsync(Desk, Ct));

        var request = _organization.Requests[^1];
        request.Authorization.ShouldBeNull();
        request.Tenant.ShouldBe("acme");
    }

    [Fact]
    public async Task CachesAUnitPerCaller()
    {
        await Lookup().FindAsync(Desk, Ct);
        await Lookup().FindAsync(Desk, Ct);
        await Lookup(token: "Bearer writer").FindAsync(Desk, Ct);
        await Lookup(token: "Bearer writer").FindAsync(Desk, Ct);
        await Lookup().FindAsync(Desk, Ct);

        // One read of the unit and one of its categories for each caller.
        _organization.Requests.Select(r => r.Authorization)
            .ShouldBe(["Bearer editor", "Bearer editor", "Bearer writer", "Bearer writer"]);
    }

    [Theory]
    [InlineData("acme")]
    [InlineData("ACME")] // The header as the caller wrote it: the tenant is still the same one.
    public async Task ForgettingAUnitDropsWhatEveryCallerCached(string header)
    {
        await Lookup(header: header).FindAsync(Desk, Ct);
        await Lookup(token: "Bearer writer", header: header).FindAsync(Desk, Ct);
        _organization.Name = "Politics and economy desk";

        // As an org.unit-* event does: from the inbox, with no HTTP context.
        Lookup("acme", NoRequest()).Forget(Desk);

        (await Lookup(header: header).FindAsync(Desk, Ct))!.NameEn.ShouldBe("Politics and economy desk");
        (await Lookup(token: "Bearer writer", header: header).FindAsync(Desk, Ct))!.NameEn.ShouldBe("Politics and economy desk");
    }

    [Fact]
    public async Task NothingIsCachedWhenTheCacheIsOff()
    {
        await Lookup(cacheSeconds: 0).FindAsync(Desk, Ct);
        await Lookup(cacheSeconds: 0).FindAsync(Desk, Ct);

        _organization.Requests.Count.ShouldBe(4);
    }

    /// <summary>
    /// Organization's local units API: 401 without a token, 403 for a token that is not the tenant's. Only acme has the unit.
    /// </summary>
    private sealed class Organization : HttpMessageHandler
    {
        private readonly HashSet<(string Tenant, string Token)> _allowed = [];

        public string Name { get; set; } = "Politics desk";
        public List<(string? Authorization, string? Tenant)> Requests { get; } = [];

        public void Allow(string tenant, params string[] tokens)
        {
            foreach (var token in tokens) _allowed.Add((tenant, token));
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var authorization = request.Headers.Authorization?.ToString();
            var tenant = request.Headers.TryGetValues(TenancyNames.Header, out var values) ? values.Single() : null;
            Requests.Add((authorization, tenant));
            if (authorization is null) return Answer(HttpStatusCode.Unauthorized, "{}");
            if (!_allowed.Contains((tenant?.ToLowerInvariant() ?? "", authorization))) return Answer(HttpStatusCode.Forbidden, "{}");
            if (!string.Equals(tenant, "acme", StringComparison.OrdinalIgnoreCase)) return Answer(HttpStatusCode.NotFound, "{}");
            if (request.RequestUri!.AbsolutePath.EndsWith("/categories", StringComparison.Ordinal))
                return Answer(HttpStatusCode.OK, """[ "politics" ]""");
            var unit = new DirectoryUnitDto(Desk, Guid.NewGuid(), null, "section", $"/{Desk:N}", Name, "ديسك السياسة", [], null, ["politics"],
                default, null, 1, InTenant: true);
            return Answer(HttpStatusCode.OK, JsonSerializer.Serialize(unit, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        }

        private static Task<HttpResponseMessage> Answer(HttpStatusCode status, string body) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }
}
