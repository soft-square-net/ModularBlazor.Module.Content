using System.Text.Json;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.Pages;

/// <summary>
/// One line of what the publish checks said when they stopped a publish or a schedule (the <c>checks</c> of the API's 422):
/// a finding (<c>blocks</c>, <c>warning</c>) or a check that did not answer (<c>missing</c>).
/// </summary>
/// <param name="Source">The check and its rule, for the desk: <c>seo: image-alt</c>.</param>
internal sealed record CheckLine(string Level, string Message, string? Fix, string Source)
{
    /// <summary>The lines of a problem response; empty when it carries no <c>checks</c>.</summary>
    public static IReadOnlyList<CheckLine> Of(ProblemDetails? problem)
    {
        if (problem is null || !problem.AdditionalProperties.TryGetValue("checks", out var found)
            || found is not JsonElement { ValueKind: JsonValueKind.Array } list) return [];
        return [.. list.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.Object).Select(c =>
        {
            var module = Text(c, "module") ?? "";
            var check = Text(c, "check") ?? "";
            var source = module == check || module.Length == 0 ? check : $"{module}/{check}";
            if (Text(c, "rule") is { Length: > 0 } rule) source += $": {rule}";
            return new CheckLine(Text(c, "level") ?? "blocks", Text(c, "message") ?? "", Text(c, "fix"), source);
        })];
    }

    private static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
