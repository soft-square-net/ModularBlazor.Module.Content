using System.Text.Json;
using System.Text.RegularExpressions;
using soft.square.net.Module.Content;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Client;

/// <summary>
/// The Arabic UI: the history's actions and the publish gate's messages, which the API sends in English, have Arabic
/// names in <c>i18n/ar.json</c>; every action Content records is one the pages translate.
/// </summary>
public partial class ContentArabicTests
{
    private static string Arabic(string text) => "ar:" + text;

    private static readonly Lazy<Dictionary<string, string>> Strings = new(() =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Root(), "src", "Module.Content", "i18n", "ar.json")))!);

    [GeneratedRegex(@"\p{IsArabic}")]
    private static partial Regex ArabicLetter();

    /// <summary>The literal actions <c>Post</c> and <c>ContentItem</c> pass to their history (Change, ChangeMetadata, BackToQueue, Record, <c>action = ...</c>).</summary>
    [GeneratedRegex(@"(?:Change(?:Metadata)?|BackToQueue|Record)\(\s*\w+,\s*""([^""]+)""")]
    private static partial Regex ActionCall();

    [GeneratedRegex(@"\baction\s*=\s*([^;]+);", RegexOptions.Singleline)]
    private static partial Regex ActionAssignment();

    [GeneratedRegex(@"""([^""]+)""")]
    private static partial Regex Literal();

    private static IEnumerable<string> RecordedActions()
    {
        foreach (var file in new[] { "PostAggregate/Post.cs", "ContentAggregate/ContentItem.cs" })
        {
            var code = File.ReadAllText(Path.Combine(Root(), "src", "WebApi.Modules.Content.Core", file));
            foreach (Match m in ActionCall().Matches(code)) yield return m.Groups[1].Value;
            foreach (Match m in ActionAssignment().Matches(code))
                foreach (Match literal in Literal().Matches(m.Groups[1].Value)) yield return literal.Groups[1].Value;
        }
        yield return Post.ChecksOverriddenAction;
        yield return Post.FieldsMigratedAction;
        yield return Post.BeforeMigrationAction;
    }

    [Fact]
    public void EveryActionTheHistoryRecordsIsNamedInArabic()
    {
        var recorded = RecordedActions().Distinct().ToList();

        recorded.Count.ShouldBeGreaterThan(25);
        foreach (var action in recorded)
        {
            ContentNames.HistoryActions.ShouldContain(action);
            Strings.Value.ShouldContainKey(action);
            ArabicLetter().IsMatch(Strings.Value[action]).ShouldBeTrue(action);
        }
        foreach (var action in ContentNames.HistoryActions) Strings.Value.ShouldContainKey(action);
        ContentNames.ChecksOverridden.ShouldBe(Post.ChecksOverriddenAction);
    }

    [Fact]
    public void AHistoryActionIsTranslatedAndAPipelineActionOfTheTenantsOwnShowsAsRecorded()
    {
        ContentNames.HistoryAction("publish checks overridden", Arabic).ShouldBe("ar:publish checks overridden");
        ContentNames.HistoryAction("edited after publication; live version retained", Arabic).ShouldBe("ar:edited after publication; live version retained");
        ContentNames.HistoryAction("submit", Arabic).ShouldBe("ar:Submit for review"); // a built-in pipeline action: its button
        ContentNames.HistoryAction("escalate", Arabic).ShouldBe("escalate");
        ContentNames.HistoryAction(null, Arabic).ShouldBe("");
    }

    [Fact]
    public void AnOverridesDetailHasItsLabelsTranslatedAndTheReasonAsWritten()
    {
        static string Format(string template, string value) => "ar:" + template.Replace("{0}", value, StringComparison.Ordinal);

        ContentNames.HistoryDetail(Post.ChecksOverriddenAction,
                "Breaking news | language: ar | blocks: seo:image-alt, seo:title-length | did not answer: legal", Format)
            .ShouldBe("Breaking news | ar:Language: ar | ar:Blocked by: seo:image-alt, seo:title-length | ar:Did not answer: legal");
        // A reason that looks like a label is still the reason.
        ContentNames.HistoryDetail(Post.ChecksOverriddenAction, "blocks: none of them", Format).ShouldBe("blocks: none of them");
        ContentNames.HistoryDetail("scheduled", "blocks: x", Format).ShouldBe("blocks: x");
        ContentNames.HistoryDetail("published", null, Format).ShouldBe("");
        foreach (var label in new[] { "Language: {0}", "Blocked by: {0}", "Did not answer: {0}", "by" })
            Strings.Value.ShouldContainKey(label);
    }

    /// <summary>
    /// The publish gate's messages as the API sends them (the UI translates them by their English text), each checked
    /// against the source that sends it, so a reworded message shows up here.
    /// </summary>
    [Theory]
    [InlineData("The publish checks stopped it.", "src/WebApi.Modules.Content.Web/Extensions/ResultExtensions.cs", null)]
    [InlineData("The check did not answer.", "src/WebApi.Modules.Content.UseCases/Publishing/PublishGate.cs", null)]
    [InlineData("The reason is at most {0} characters.", "src/WebApi.Modules.Content.UseCases/Publishing/PublishGate.cs", "300")]
    [InlineData("Publishing despite the publish checks needs {0} on this post.", "src/WebApi.Modules.Content.UseCases/Publishing/PublishGate.cs", "content.publish-override")]
    public void ThePublishGatesMessagesHaveArabicNames(string source, string file, string? arg)
    {
        File.ReadAllText(Path.Combine(Root(), file)).ShouldContain(source);
        var sent = arg is null ? source : source.Replace("{0}", arg, StringComparison.Ordinal);

        Strings.Value.ShouldContainKey(sent);
        ArabicLetter().IsMatch(Strings.Value[sent]).ShouldBeTrue(sent);
    }

    [Fact]
    public void TheDraftRendersRefusalHasAnArabicName() =>
        Strings.Value.ShouldContainKey(RenderPostHandler.DraftsForEditors);

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "global.json"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
