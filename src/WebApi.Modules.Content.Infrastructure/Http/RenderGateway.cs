using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Content.UseCases;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Http;

/// <summary>
/// Calls other modules for a render through the gateway (<c>Content:ApiBaseUrl</c>), never in process: with the caller's
/// tenant and access token, and for an anonymous reader (a public render) with Content's service client when one is set
/// (<c>Content:Render:Service*</c>). Scoped: one per request.
/// </summary>
public sealed class RenderGateway(IHttpClientFactory clients, IHttpContextAccessor accessor, ITenantContext tenant, RenderServiceToken service,
    IOptions<ContentOptions> options)
{
    public const string ClientName = "content-render";

    /// <summary>The tenant the calls are for: the request's <c>X-Tenant</c>, else the resolved tenant.</summary>
    public string? TenantId =>
        accessor.HttpContext?.Request.Headers[TenancyNames.Header].ToString() is { Length: > 0 } header ? header : tenant.TenantId;

    /// <summary>The address the request came in at (the gateway's public origin), such as <c>https://api.example.com</c>.</summary>
    public string? RequestOrigin =>
        accessor.HttpContext?.Request is { Host.HasValue: true } request ? $"{request.Scheme}://{request.Host.Value}" : null;

    /// <summary>
    /// A client for the gateway: its base address (ending in '/', for relative paths such as <c>api/dynamicfields/...</c>),
    /// the tenant and the caller's token (or the service client's for an anonymous reader; none when there is neither).
    /// </summary>
    public async Task<HttpClient> ClientAsync(CancellationToken ct)
    {
        var http = clients.CreateClient(ClientName);
        http.BaseAddress = new Uri(options.Value.ApiBaseUrl.TrimEnd('/') + "/");
        if (accessor.HttpContext?.Request.Headers.Authorization.ToString() is { Length: > 0 } authorization)
            http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", authorization);
        else if (await service.GetAsync(ct) is { } token)
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (TenantId is { } tenantId) http.DefaultRequestHeaders.TryAddWithoutValidation(TenancyNames.Header, tenantId);
        return http;
    }

    /// <summary>
    /// A client with Content's service client token when one is set (Content's own calls, such as Storage's holds of a
    /// published post: the caller may lack the rights, and the clock has no caller); else as <see cref="ClientAsync"/>.
    /// </summary>
    public async Task<HttpClient> ServiceClientAsync(CancellationToken ct)
    {
        if (await service.GetAsync(ct) is not { } token) return await ClientAsync(ct);
        var http = clients.CreateClient(ClientName);
        http.BaseAddress = new Uri(options.Value.ApiBaseUrl.TrimEnd('/') + "/");
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (TenantId is { } tenantId) http.DefaultRequestHeaders.TryAddWithoutValidation(TenancyNames.Header, tenantId);
        return http;
    }
}

/// <summary>
/// Content's own access token (client credentials, <c>Content:Render:ServiceAuthority</c>, <c>ServiceClientId</c> and
/// <c>ServiceClientSecret</c>), for calls made for an anonymous reader. Null when the settings are empty or the identity
/// service does not answer. Cached until a minute before it expires (a singleton).
/// </summary>
public sealed class RenderServiceToken(IHttpClientFactory clients, IOptions<ContentOptions> options)
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _token;
    private DateTimeOffset _expires;

    public async Task<string?> GetAsync(CancellationToken ct)
    {
        var o = options.Value.Render;
        if (string.IsNullOrWhiteSpace(o.ServiceAuthority) || string.IsNullOrWhiteSpace(o.ServiceClientId) || string.IsNullOrWhiteSpace(o.ServiceClientSecret))
            return null;
        if (_token is not null && _expires > DateTimeOffset.UtcNow.AddMinutes(1)) return _token;
        await _lock.WaitAsync(ct);
        try
        {
            if (_token is not null && _expires > DateTimeOffset.UtcNow.AddMinutes(1)) return _token;
            using var http = clients.CreateClient(nameof(RenderServiceToken));
            using var response = await http.PostAsync($"{o.ServiceAuthority.TrimEnd('/')}/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = o.ServiceClientId,
                ["client_secret"] = o.ServiceClientSecret,
                ["scope"] = "api"
            }), ct);
            if (!response.IsSuccessStatusCode) return null;
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (json.RootElement.TryGetProperty("access_token", out var t) && t.GetString() is { Length: > 0 } token)
            {
                _token = token;
                _expires = DateTimeOffset.UtcNow.AddSeconds(json.RootElement.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 300);
            }
            return _token;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return null;
        }
        finally { _lock.Release(); }
    }
}
