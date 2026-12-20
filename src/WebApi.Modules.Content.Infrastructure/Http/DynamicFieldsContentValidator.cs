using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using soft.square.net.Content.Contracts;
using soft.square.net.DynamicFields.Contracts;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Validation;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Http;

/// <summary>
/// <see cref="IContentValidator"/> over DynamicFields' API, through the gateway (<c>Content:ApiBaseUrl</c>):
/// <c>POST /api/dynamicfields/content/validate-node</c> (<c>DynamicFields_ValidateNode</c>),
/// <c>POST /api/dynamicfields/content/validate</c> (<c>DynamicFields_ValidateContent</c>) and
/// <c>POST /api/dynamicfields/content/validate-partial</c> (<c>DynamicFields_ValidateContentPartial</c>), all
/// <c>dynamicfields.read</c>. The call carries the caller's access token, tenant and language (Accept-Language, so
/// DynamicFields writes its messages in it; each issue's code and args are kept). The answer depends on the values, so
/// nothing is cached here; the request and the reports are DynamicFields' own wire types
/// (soft.square.net.DynamicFields.Contracts).
/// <para>A whole-tree check (<see cref="CheckTreeAsync"/>, proposal #24) sends the subtrees DynamicFields already checked
/// (their <see cref="ContentHash"/> is in the post's <see cref="CheckedTree"/>) as stubs and only what changed in full.
/// With no baseline, or when the root's field version changed, it sends the whole tree to <c>validate-partial</c>, which
/// checks it in full and keeps it for the next check. When DynamicFields no longer has some stubs it sends the whole tree
/// again, and when it has no <c>validate-partial</c> (an older server) it uses <c>validate</c>. A tree check's problems
/// are ordered by place (<see cref="Ordered"/>): DynamicFields' partial answer may list the same issues in another order,
/// so either path shows the same list.</para>
/// <para>Each check also tells DynamicFields what Storage says of the files whose values have rules about them
/// (<see cref="ValidationFiles"/>, the request's <c>files</c>): DynamicFields cannot read Storage itself. An older
/// DynamicFields ignores it.</para>
/// </summary>
public sealed class DynamicFieldsContentValidator(HttpClient http, IHttpContextAccessor accessor, ITenantContext tenant,
    IOptions<ContentOptions> options, ValidationFiles? files = null) : IContentValidator
{
    public const string NodePath = "/api/dynamicfields/content/validate-node";
    public const string TreePath = "/api/dynamicfields/content/validate";
    public const string PartialPath = "/api/dynamicfields/content/validate-partial";

    /// <summary>How long an answer that DynamicFields has no <c>validate-partial</c> is believed before it is asked again.</summary>
    public static readonly TimeSpan NoPartialFor = TimeSpan.FromMinutes(10);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // Until when (UTC ticks) DynamicFields is taken to have no validate-partial: one 404 does not cost one per check.
    private static long _noPartialUntil;

    /// <summary>Forgets that DynamicFields had no <c>validate-partial</c> (tests).</summary>
    public static void ResetPartialSupport() => Interlocked.Exchange(ref _noPartialUntil, 0);

    public async Task<IReadOnlyList<ContentProblem>> ValidateNodeAsync(PostNode node, CancellationToken ct)
    {
        var body = new NodeValues(node.SchemaId, node.SchemaVersion, node.Content, node.Style);
        var notFound = new ContentProblem("/field", Texts.T("Field '{0}' version {1} is not published.", node.SchemaId, node.SchemaVersion), null,
            "field-not-published", new Dictionary<string, string>
            {
                ["field"] = node.SchemaId,
                ["version"] = node.SchemaVersion.ToString(CultureInfo.InvariantCulture)
            });
        var about = await FilesAsync(Wire(node) with { Children = null }, ct);
        return await SendAsync<ContentReport>(NodePath, WithFiles(body, about), notFound, ct) switch
        {
            Answer<ContentReport>.Problem(var problem) => [problem],
            Answer<ContentReport>.Report(var report) => Problems(report.Valid, report.Issues),
            _ => throw new ContentValidatorUnavailableException("DynamicFields answered 404 Not Found")
        };
    }

    public async Task<IReadOnlyList<ContentProblem>> ValidateTreeAsync(PostDocument document, CancellationToken ct) =>
        Ordered(await FullAsync(Tree(document), await FilesAsync(Tree(document), ct), ct));

    public async Task<TreeCheck> CheckTreeAsync(PostDocument document, CheckedTree? baseline, CancellationToken ct)
    {
        var root = Tree(document);
        // Of the whole tree: the files of an unchanged node may have changed.
        var about = await FilesAsync(root, ct);
        if (Volatile.Read(ref _noPartialUntil) > DateTime.UtcNow.Ticks) return new(Ordered(await FullAsync(root, about, ct)), null);

        var hashes = ContentHash.Subtrees(root);
        // A baseline of another root field version is no baseline: the whole tree goes, so nothing of the old one is relied on.
        var known = baseline is { } b && b.SchemaVersion == document.SchemaVersion ? b.Hashes : [];
        var tree = known.Count > 0 ? PartialTree.Against(root, known) : PartialTree.Full(root);
        var answer = await SendAsync<PartialContentReport>(PartialPath + "?publish=true", WithFiles(tree, about), notFound: null, ct);
        if (answer is Answer<PartialContentReport>.Report { Value.Missing.Count: > 0 } && known.Count > 0)
            // DynamicFields lost some of what it checked (a restart, another replica, its store's limit): all of it again.
            answer = await SendAsync<PartialContentReport>(PartialPath + "?publish=true", WithFiles(PartialTree.Full(root), about), notFound: null, ct);

        switch (answer)
        {
            case Answer<PartialContentReport>.Report { Value: var report } when (report.Missing ?? []).Count == 0:
                var keep = hashes.Count <= CheckedTree.MaxHashes
                    ? new CheckedTree(document.SchemaVersion, [.. hashes.Values.Distinct(StringComparer.Ordinal)])
                    : null;
                return new(Ordered(Problems(report.Valid, report.Issues)), keep);
            case Answer<PartialContentReport>.NotFound:
                // An older DynamicFields, without validate-partial: the whole tree, as before.
                Interlocked.Exchange(ref _noPartialUntil, DateTime.UtcNow.Add(NoPartialFor).Ticks);
                return new(Ordered(await FullAsync(root, about, ct)), null);
            default:
                // Stubs missing even from a whole tree (it has none): never happens; check the old way rather than guess.
                return new(Ordered(await FullAsync(root, about, ct)), null);
        }
    }

    /// <summary>The tree's wire form: the post is the root (no node id), its nodes below it.</summary>
    public static ContentNode Tree(PostDocument document) =>
        new(document.SchemaId, document.SchemaVersion, document.Content, document.Style, [.. (document.Children ?? []).Select(Wire)], null);

    private Task<IReadOnlyDictionary<string, ValidationFile>?> FilesAsync(ContentNode root, CancellationToken ct) =>
        files is null ? Task.FromResult<IReadOnlyDictionary<string, ValidationFile>?>(null) : files.ForAsync(root, ct);

    /// <summary>
    /// The request with <c>files</c> added. Written here, not through the pinned DynamicFields.Contracts types, so it
    /// needs no newer package.
    /// </summary>
    private static object WithFiles(object body, IReadOnlyDictionary<string, ValidationFile>? about)
    {
        if (about is not { Count: > 0 }) return body;
        var json = JsonSerializer.SerializeToNode(body, body.GetType(), Json)!.AsObject();
        json["files"] = JsonSerializer.SerializeToNode(about, Json);
        return json;
    }

    private async Task<IReadOnlyList<ContentProblem>> FullAsync(ContentNode root, IReadOnlyDictionary<string, ValidationFile>? about, CancellationToken ct) =>
        await SendAsync<ContentReport>(TreePath + "?publish=true", WithFiles(new ContentTree(root), about), notFound: null, ct) switch
        {
            Answer<ContentReport>.Report(var report) => Problems(report.Valid, report.Issues),
            _ => throw new ContentValidatorUnavailableException("DynamicFields answered 404 Not Found")
        };

    private static ContentNode Wire(PostNode node) =>
        new(node.SchemaId, node.SchemaVersion, node.Content, node.Style, [.. (node.Children ?? []).Select(Wire)], node.NodeId);

    private static IReadOnlyList<ContentProblem> Problems(bool valid, IReadOnlyList<ContentIssue>? reported)
    {
        // A report from an older server may leave the lists out.
        var issues = reported ?? [];
        if (!valid && issues.Count == 0) return [new ContentProblem("", Texts.T("DynamicFields found the content invalid."), null)];
        return [.. issues.Select(i => new ContentProblem(i.Path ?? "", i.Message ?? Texts.T("Invalid."), null, i.Code, i.Args))];
    }

    /// <summary>
    /// A tree check's problems in one order, whichever way they were checked: by place in the tree (a JSON Pointer's
    /// segments, numbers as numbers, so <c>/children/2</c> comes before <c>/children/10</c>), then code, then message.
    /// </summary>
    public static IReadOnlyList<ContentProblem> Ordered(IReadOnlyList<ContentProblem> problems) =>
        [.. problems.OrderBy(p => p.Path, PointerOrder.Instance).ThenBy(p => p.Code, StringComparer.Ordinal).ThenBy(p => p.Message, StringComparer.Ordinal)];

    private sealed class PointerOrder : IComparer<string?>
    {
        public static readonly PointerOrder Instance = new();

        public int Compare(string? x, string? y)
        {
            var a = (x ?? "").Split('/');
            var b = (y ?? "").Split('/');
            for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
            {
                var order = int.TryParse(a[i], NumberStyles.None, CultureInfo.InvariantCulture, out var m)
                            && int.TryParse(b[i], NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                    ? m.CompareTo(n)
                    : string.CompareOrdinal(a[i], b[i]);
                if (order != 0) return order;
            }
            return a.Length.CompareTo(b.Length);
        }
    }

    private abstract record Answer<T>
    {
        public sealed record Report(T Value) : Answer<T>;
        public sealed record Problem(ContentProblem Value) : Answer<T>;
        public sealed record NotFound : Answer<T>;
    }

    private async Task<Answer<T>> SendAsync<T>(string path, object body, ContentProblem? notFound, CancellationToken ct) where T : class
    {
        var o = options.Value;
        if (string.IsNullOrWhiteSpace(o.ApiBaseUrl)) throw new ContentValidatorUnavailableException("Content:ApiBaseUrl is not set");
        var incoming = accessor.HttpContext?.Request;
        var tenantId = incoming?.Headers[TenancyNames.Header].ToString() is { Length: > 0 } header ? header : tenant.TenantId;
        using var request = new HttpRequestMessage(HttpMethod.Post, o.ApiBaseUrl.TrimEnd('/') + path) { Content = JsonContent.Create(body, options: Json) };
        if (incoming?.Headers.Authorization.ToString() is { Length: > 0 } authorization)
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        if (tenantId is not null) request.Headers.TryAddWithoutValidation(TenancyNames.Header, tenantId);
        // DynamicFields writes its messages in the caller's language; without it, it would answer in its default (Arabic).
        request.Headers.AcceptLanguage.ParseAdd(CultureInfo.CurrentUICulture.Name is { Length: > 0 } culture ? culture : "en");

        try
        {
            using var response = await http.SendAsync(request, ct);
            // validate-node: 404 is DynamicFields' answer for a field version it does not publish, a problem of the content.
            // validate-partial: 404 or 405 is an older DynamicFields without it (the caller falls back to validate).
            if (response.StatusCode == HttpStatusCode.NotFound && notFound is not null) return new Answer<T>.Problem(notFound);
            if (path.StartsWith(PartialPath, StringComparison.Ordinal)
                && response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented)
                return new Answer<T>.NotFound();
            if (!response.IsSuccessStatusCode)
                throw new ContentValidatorUnavailableException($"DynamicFields answered {(int)response.StatusCode} {response.ReasonPhrase}");
            var report = await response.Content.ReadFromJsonAsync<T>(Json, ct)
                         ?? throw new ContentValidatorUnavailableException("DynamicFields sent no report");
            return new Answer<T>.Report(report);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException
                                      || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new ContentValidatorUnavailableException($"DynamicFields could not be reached: {e.Message}", e);
        }
    }
}
