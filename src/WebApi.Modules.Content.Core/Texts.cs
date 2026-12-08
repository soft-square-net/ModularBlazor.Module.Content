using System.Globalization;
using System.Text.Json;

namespace soft.square.net.WebApi.Modules.Content.Core;

/// <summary>
/// The server's texts a user reads (refusals and their reasons), in the request's language: the platform sets the UI
/// culture from Accept-Language (Arabic by default). As everywhere on the platform, the English text is the key and the
/// Arabic is in <c>i18n/ar.json</c>, embedded in this assembly, which every server layer references. A text with no
/// translation shows in English; a unit test checks that every text the code names has its Arabic.
/// </summary>
public static class Texts
{
    private static readonly Lazy<IReadOnlyDictionary<string, string>> Catalog = new(Load);

    /// <summary>The Arabic catalog (English text → Arabic text).</summary>
    public static IReadOnlyDictionary<string, string> Arabic => Catalog.Value;

    public static string T(string text) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" && Catalog.Value.TryGetValue(text, out var translated)
            ? translated
            : text;

    public static string T(string text, params object?[] args) => string.Format(CultureInfo.CurrentCulture, T(text), args);

    private static IReadOnlyDictionary<string, string> Load()
    {
        using var stream = typeof(Texts).Assembly.GetManifestResourceStream("i18n/ar.json")
            ?? throw new InvalidOperationException("i18n/ar.json is not embedded in the Core assembly.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }
}
