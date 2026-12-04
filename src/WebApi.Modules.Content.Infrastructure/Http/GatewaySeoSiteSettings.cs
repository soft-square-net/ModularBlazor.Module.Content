using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Http;

/// <summary>
/// Module.Seo's site settings, <c>GET /api/seo/site/settings.json</c> (anonymous; the tenant from <c>X-Tenant</c>), through
/// <see cref="RenderGateway"/>: its <c>version</c> and <c>amp</c>. A 404 means Module.Seo is not installed or not active for
/// the tenant (the gateway has no such route); any other failure, or an answer without <c>amp</c>, is
/// <see cref="SeoSiteState.Failed"/>. Kept by <see cref="TenantAmp"/>, not here.
/// </summary>
public sealed class GatewaySeoSiteSettings(RenderGateway gateway, ILogger<GatewaySeoSiteSettings> log) : ISeoSiteSettingsSource
{
    public const string Path = "api/seo/site/settings.json";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<SeoSiteSettings> SettingsAsync(CancellationToken ct)
    {
        try
        {
            var http = await gateway.ClientAsync(ct);
            using var response = await http.GetAsync(Path, ct);
            if (response.StatusCode is HttpStatusCode.NotFound) return SeoSiteSettings.Absent;
            if (!response.IsSuccessStatusCode)
            {
                log.LogDebug("Module.Seo answered {Status} for the site settings", (int)response.StatusCode);
                return SeoSiteSettings.Failed;
            }
            return Read(await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct));
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException
                                      || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            log.LogDebug(e, "Module.Seo did not answer for the site settings");
            return SeoSiteSettings.Failed;
        }
    }

    /// <summary>The <c>version</c> and <c>amp</c> of a <c>SiteSettingsDto</c>; failed without a boolean <c>amp</c>.</summary>
    public static SeoSiteSettings Read(JsonElement settings)
    {
        if (settings.ValueKind != JsonValueKind.Object || !settings.TryGetProperty("amp", out var amp)
            || amp.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return SeoSiteSettings.Failed;
        var version = settings.TryGetProperty("version", out var v) && v.TryGetInt32(out var n) ? n : 0;
        return new SeoSiteSettings(SeoSiteState.Answered, version, amp.GetBoolean());
    }
}
