using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using soft.square.net.WebApi.Modules.Content.Core;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Core;

/// <summary>
/// The server's refusal texts: every <c>Texts.T("…")</c> in the code has its Arabic in Core's i18n/ar.json, with the same
/// placeholders, and is shown in the request's language.
/// </summary>
public sealed partial class TextsTests
{
    [Fact]
    public void EveryServerTextHasItsArabic()
    {
        var root = Root();
        var keys = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(f => Call().Matches(File.ReadAllText(f)).Select(m => JsonSerializer.Deserialize<string>($"\"{m.Groups[1].Value}\"")!))
            .Distinct()
            .ToList();

        keys.Count.ShouldBeGreaterThan(200);
        var missing = keys.Where(k => !Texts.Arabic.ContainsKey(k)).ToList();
        missing.ShouldBeEmpty("no Arabic in WebApi.Modules.Content.Core/i18n/ar.json for: " + string.Join(" | ", missing));
        foreach (var key in keys)
            Placeholders(Texts.Arabic[key]).ShouldBe(Placeholders(key), ignoreOrder: true, key);
    }

    [Fact]
    public void TheTextFollowsTheUiCulture()
    {
        In("ar", () => Texts.T("Post {0} was not found.", 7)).ShouldBe("لم يُعثر على المنشور 7.");
        In("en", () => Texts.T("Post {0} was not found.", 7)).ShouldBe("Post 7 was not found.");
        In("fr", () => Texts.T("Sign in first.")).ShouldBe("Sign in first.");
    }

    private static T In<T>(string culture, Func<T> run)
    {
        var (ui, current) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = new CultureInfo(culture);
        try { return run(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, current); }
    }

    private static IEnumerable<string> Placeholders(string text) => Placeholder().Matches(text).Select(m => m.Value).Distinct();

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "global.json"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }

    [GeneratedRegex("""Texts\.T\("((?:[^"\\]|\\.)*)"[,)]""")]
    private static partial Regex Call();

    [GeneratedRegex(@"\{\{|\}\}|\{[A-Za-z0-9]+(:[^}]*)?\}")]
    private static partial Regex Placeholder();
}
