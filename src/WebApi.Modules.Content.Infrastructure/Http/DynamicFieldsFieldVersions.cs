using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using soft.square.net.DynamicFields.Contracts;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Http;

/// <summary>What a field-version migration reads of DynamicFields (proposal #22): a field's versions, their specs, a dry run.</summary>
public interface IFieldVersionSource
{
    /// <summary>The field's newest published version; null when DynamicFields has no such field (or never published it).</summary>
    Task<int?> LatestVersionAsync(string field, CancellationToken ct);

    /// <summary>Every published version up to <paramref name="latest"/> that carries a migration spec, oldest first.</summary>
    Task<IReadOnlyList<FieldMigrationStep>> StepsAsync(string field, int latest, CancellationToken ct);

    /// <summary>DynamicFields' dry run of one step (<c>POST /fields/{key}/migration/dry-run?to=</c>) on the given samples.</summary>
    Task<MigrationDryRunReport> DryRunAsync(string field, int toVersion, MigrationDryRun request, CancellationToken ct);
}

/// <summary>
/// <see cref="IFieldVersionSource"/> over DynamicFields' API, through the gateway (<c>Content:ApiBaseUrl</c>), with the
/// caller's access token, tenant and language: <c>GET /api/dynamicfields/fields/{key}</c> (its <c>latestVersion</c>),
/// <c>GET /api/dynamicfields/fields/{key}/versions/{n}</c> (its <c>field.migration</c>) and
/// <c>POST /api/dynamicfields/fields/{key}/migration/dry-run?to=n</c>, all <c>dynamicfields.read</c>. Nothing is cached: a
/// migration is rare, and its specs must be the published ones of now. Failures are a
/// <see cref="PostKindCatalogUnavailableException"/>, as for the post kinds.
/// </summary>
public sealed class DynamicFieldsFieldVersions(HttpClient http, IHttpContextAccessor accessor, ITenantContext tenant,
    IOptions<ContentOptions> options) : IFieldVersionSource
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record FieldDetailWire(int LatestVersion);
    private sealed record FieldVersionWire(FieldSnapshotWire? Field);
    private sealed record FieldSnapshotWire(FieldMigrationSpec? Migration);

    public static string FieldPath(string field) => $"/api/dynamicfields/fields/{Uri.EscapeDataString(field)}";

    public async Task<int?> LatestVersionAsync(string field, CancellationToken ct)
    {
        try
        {
            var detail = await SendAsync<FieldDetailWire>(HttpMethod.Get, FieldPath(field), null, ct);
            return detail is { LatestVersion: > 0 } d ? d.LatestVersion : null;
        }
        catch (PostKindCatalogUnavailableException e) when (e.Status == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<FieldMigrationStep>> StepsAsync(string field, int latest, CancellationToken ct)
    {
        List<FieldMigrationStep> steps = [];
        // Version 1 never carries one (DynamicFields refuses a spec on a first version).
        for (var version = 2; version <= latest; version++)
        {
            var wire = await SendAsync<FieldVersionWire>(HttpMethod.Get,
                $"{FieldPath(field)}/versions/{version.ToString(CultureInfo.InvariantCulture)}", null, ct);
            if (wire?.Field?.Migration is { } spec) steps.Add(new FieldMigrationStep(version, spec));
        }
        return steps;
    }

    public async Task<MigrationDryRunReport> DryRunAsync(string field, int toVersion, MigrationDryRun request, CancellationToken ct) =>
        await SendAsync<MigrationDryRunReport>(HttpMethod.Post,
            $"{FieldPath(field)}/migration/dry-run?to={toVersion.ToString(CultureInfo.InvariantCulture)}", request, ct)
        ?? throw new PostKindCatalogUnavailableException("DynamicFields sent no dry-run report");

    private async Task<T?> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        var o = options.Value;
        if (string.IsNullOrWhiteSpace(o.ApiBaseUrl)) throw new PostKindCatalogUnavailableException("Content:ApiBaseUrl is not set");
        var incoming = accessor.HttpContext?.Request;
        using var request = new HttpRequestMessage(method, o.ApiBaseUrl.TrimEnd('/') + path);
        if (body is not null) request.Content = JsonContent.Create(body, options: Json);
        if (incoming?.Headers.Authorization.ToString() is { Length: > 0 } authorization)
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        var tenantId = incoming?.Headers[TenancyNames.Header].ToString() is { Length: > 0 } header ? header : tenant.TenantId;
        if (tenantId is not null) request.Headers.TryAddWithoutValidation(TenancyNames.Header, tenantId);
        // DynamicFields writes its check's messages in the caller's language.
        request.Headers.AcceptLanguage.ParseAdd(CultureInfo.CurrentUICulture.Name is { Length: > 0 } culture ? culture : "en");

        try
        {
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                throw new PostKindCatalogUnavailableException($"DynamicFields answered {(int)response.StatusCode} {response.ReasonPhrase}")
                    { Status = response.StatusCode };
            return await response.Content.ReadFromJsonAsync<T>(Json, ct);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException
                                      || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new PostKindCatalogUnavailableException($"DynamicFields could not be reached: {e.Message}", e);
        }
    }
}
