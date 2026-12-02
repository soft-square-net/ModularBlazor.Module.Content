using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Model;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

/// <summary>Which displays a render uses: the published ones (what readers get) or the display drafts (the studio's check).</summary>
public static class RenderDisplays
{
    public const string Published = "published";
    public const string Draft = "draft";

    /// <summary>Whether <paramref name="displays"/> asks for the drafts; null when it is neither value.</summary>
    public static bool? Drafts(string? displays) => displays?.Trim().ToLowerInvariant() switch
    {
        null or "" or Published => false,
        Draft => true,
        _ => null
    };
}

/// <summary>
/// DynamicFields' fields and the display <b>drafts</b> for one render (a studio check before a design change is
/// published): every display is asked for as a draft (<c>POST /displays/resolve</c> with <c>draft: true</c>; DynamicFields
/// answers drafts only to callers who may edit displays, and never caches them, nor does the library). A request
/// DynamicFields did not answer (it refused the drafts, or failed) is asked again for the published display, and
/// <see cref="FellBack"/> says so: the page is then rendered, at least partly, with what readers get. One instance per
/// render.
/// </summary>
public sealed class DraftDisplays(IRenderCatalogSource source) : IRenderCatalogSource
{
    /// <summary>Some display was not answered as a draft and was resolved published instead.</summary>
    public bool FellBack { get; private set; }

    public Task<RenderField?> FieldAsync(string key, int version, CancellationToken ct = default) => source.FieldAsync(key, version, ct);

    public async Task<IReadOnlyList<DisplayResolution>> ResolveAsync(IReadOnlyList<DisplayRequest> requests, CancellationToken ct = default)
    {
        // A draft is asked for by its display key; a request without one (every display of a field) stays published.
        var answers = (await source.ResolveAsync([.. requests.Select(r => r with { Draft = r.Display is not null })], ct)).ToList();
        var unanswered = requests.Where(r => !answers.Any(a => Answers(a, r))).ToList();
        if (unanswered.Count == 0) return answers;
        FellBack = true;
        answers.AddRange(await source.ResolveAsync([.. unanswered.Select(r => r with { Draft = false })], ct));
        return answers;
    }

    private static bool Answers(DisplayResolution answer, DisplayRequest request) =>
        answer.Field == request.Field && answer.Display == request.Display && (answer.Version == request.Version || request.Version == 0);
}
