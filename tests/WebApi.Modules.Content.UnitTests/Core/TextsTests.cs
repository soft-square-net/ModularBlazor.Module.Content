using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ardalis.Result;
using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.Content.Contracts;
using soft.square.net.WebApi.Modules.Content.UseCases.Validation;
using soft.square.net.WebApi.Modules.Content.Web.Extensions;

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

    [Fact]
    public void ProblemTitlesAreInTheRequestsLanguage()
    {
        In("ar", () => ProblemErrors.Invalid([new ContentProblem("/content/text", "Text is required.", "p1")]).ToProblem().ProblemDetails.Title)
            .ShouldBe("المحتوى غير صالح.");
        In("en", () => ProblemErrors.Invalid([new ContentProblem("/content/text", "Text is required.", "p1")]).ToProblem().ProblemDetails.Title)
            .ShouldBe("The content is not valid.");
        In("ar", () => Result.NotFound("Post 7 was not found.").ToProblem().ProblemDetails.Title).ShouldBe("لم يُعثر عليه.");
        In("ar", () => Result.Forbidden().ToProblem().ProblemDetails.Title).ShouldBe("لا يحق لك فعل هذا.");
        In("ar", () => Result.Conflict().ToProblem().ProblemDetails.Title).ShouldBe("تغيّر في أثناء ذلك.");
        In("ar", () => Result.Invalid(new ValidationError("x", "y")).ToProblem().ProblemDetails.Title).ShouldBe("الطلب غير صالح.");
        In("ar", () => Result.Unavailable().ToProblem().ProblemDetails.Title).ShouldBe("خدمة يحتاجها غير متاحة.");
        In("ar", () => Result.Unauthorized().ToProblem().ProblemDetails.Title).ShouldBe("سجّل الدخول أولاً.");
        In("ar", () => Result.Error().ToProblem().ProblemDetails.Title).ShouldBe("حدث خطأ في الخادم.");
        In("en", () => Result.NotFound().ToProblem().ProblemDetails.Title).ShouldBe("It was not found.");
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
