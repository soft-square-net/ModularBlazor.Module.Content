using soft.square.net.WebApi.Modules.Content.Core;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Contracts.Providers;
using soft.square.net.WebApi.Contracts.Publishing;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Publishing;

/// <summary>
/// The publish gate. Before a version goes live (publish now, or schedule: the clock then publishes exactly that version
/// without asking again), Content asks every publish check a module provides (the platform's <see cref="IPublishChecks"/>;
/// Module.Seo's, later readability or a legal review). Content knows none of them.
/// <list type="bullet">
/// <item>No check provided (or no host service, as in tests): nothing is checked, publishing goes on as before.</item>
/// <item>Every check answered and none blocks: it goes on; warnings stop nothing.</item>
/// <item>A finding at <c>blocks</c>, or a check that did not answer: refused with 422 and the findings
/// (<see cref="PublishCheckErrors"/>); nothing changes. A check that did not answer makes publishing wait.</item>
/// <item>With a reason, a holder of <see cref="ContentPermissions.PublishOverride"/> on the post publishes anyway: the
/// override is recorded in the post's history, with who, when, the reason and the findings overridden.</item>
/// </list>
/// </summary>
public sealed class PublishGate(IServiceProvider services, PostAccess access, ILoggerFactory loggers)
{
    /// <summary>The longest reason for an override.</summary>
    public const int MaxReason = 300;

    /// <summary>Whether the host asks publish checks at all (it has <see cref="IPublishChecks"/>).</summary>
    public bool Active => services.GetService<IPublishChecks>() is not null;

    private readonly ILogger _log = loggers.CreateLogger("soft.square.net.WebApi.Modules.Content.UseCases.Publishing");

    /// <summary>
    /// Asks the checks about the post's current version before <paramref name="decider"/> publishes or schedules it;
    /// success when it may go on. On an override it notes it in the post's history (the caller's change saves it).
    /// </summary>
    /// <param name="overrideReason">Publish anyway, for this reason, if the checks stop it.</param>
    /// <param name="cultures">The languages going live; none: every language of the version (a publish).</param>
    public async Task<Result> CheckAsync(Post post, string decider, string? overrideReason, CancellationToken ct,
        IReadOnlyList<string>? cultures = null)
    {
        var reason = overrideReason?.Trim();
        if (reason is { Length: > MaxReason })
            return Result.Invalid(new ValidationError("overrideReason", Texts.T("The reason is at most {0} characters.", MaxReason)));

        if (services.GetService<IPublishChecks>() is not { } checks) return Result.Success();
        var outcome = await checks.CheckAsync(
            new PublishCheckRequest(post.Id.ToString(CultureInfo.InvariantCulture), Math.Max(post.Version, 1), cultures ?? []), ct);
        if (outcome.CanPublish) return Result.Success();

        if (string.IsNullOrEmpty(reason)) return PublishCheckErrors.Stopped(outcome);
        var mayOverride = string.Equals(decider, access.Me, StringComparison.Ordinal)
            ? await access.HasAsync(ContentPermissions.PublishOverride, post.Scopes, ct) // the caller, as every manual step checks them
            : await access.UserHasAsync(decider, ContentPermissions.PublishOverride, post.Scopes, ct); // a workflow's decider: grants
        if (!mayOverride)
            return Result.Forbidden(Texts.T("Publishing despite the publish checks needs {0} on this post.", ContentPermissions.PublishOverride));

        var detail = OverrideDetail(reason, outcome, cultures);
        _log.LogInformation("Post {PostId} v{Version}: {Decider} overrode the publish checks ({Detail})", post.Id, post.Version, decider, detail);
        post.NoteChecksOverridden(decider, access.Now, detail);
        return Result.Success();
    }

    /// <summary>
    /// The clock asks the checks again, just before it publishes a post scheduled earlier: what was fine when it was
    /// scheduled may not be now (an image went private). Null when it may go on; else what blocks it, for the history.
    /// Only a finding that blocks holds a post. A check that cannot answer for the clock (it has no user to ask as) does not:
    /// the post goes out as it did before, and the log says so.
    /// </summary>
    public async Task<string?> BlockedAtDueTimeAsync(Post post, CancellationToken ct)
    {
        if (services.GetService<IPublishChecks>() is not { } checks) return null;
        var outcome = await checks.CheckAsync(
            new PublishCheckRequest(post.Id.ToString(CultureInfo.InvariantCulture), Math.Max(post.Version, 1), []), ct);
        if (outcome.CanPublish) return null;
        var blocks = outcome.Answers.SelectMany(a => (a.Result?.Findings ?? []).Where(f => f.Level == PublishCheckLevel.Blocks)
            .Select(f => $"{Name(a)}:{f.Rule}: {f.Message}")).Distinct().ToList();
        if (blocks.Count == 0)
        {
            _log.LogWarning("Post {PostId}: {Missing} publish check(s) did not answer at due time; publishing as scheduled",
                post.Id, outcome.Missing.Count);
            return null;
        }
        _log.LogWarning("Post {PostId} v{Version} is held at due time: {Blocks}", post.Id, post.Version, string.Join("; ", blocks));
        return "scheduled time passed; " + string.Join(" | ", blocks);
    }

    /// <summary>
    /// The history's record of an override, within <see cref="Post.MaxHistoryDetail"/>: the reason, then the blocking
    /// findings (<c>module/check:rule</c>) and the checks that did not answer. The whole answer is in the log.
    /// </summary>
    public static string OverrideDetail(string reason, PublishCheckOutcome outcome, IReadOnlyList<string>? cultures = null)
    {
        var blocks = outcome.Answers.SelectMany(a => (a.Result?.Findings ?? []).Where(f => f.Level == PublishCheckLevel.Blocks)
            .Select(f => $"{Name(a)}:{f.Rule}")).Distinct().ToList();
        var missing = outcome.Missing.Select(Name).ToList();
        var parts = new List<string> { reason };
        if (cultures is { Count: > 0 }) parts.Add("language: " + string.Join(", ", cultures));
        if (blocks.Count > 0) parts.Add("blocks: " + string.Join(", ", blocks));
        if (missing.Count > 0) parts.Add("did not answer: " + string.Join(", ", missing));
        var text = string.Join(" | ", parts);
        return text.Length <= Post.MaxHistoryDetail ? text : text[..(Post.MaxHistoryDetail - 1)] + "…";
    }

    private static string Name<T>(ProviderAnswer<T> answer) where T : class =>
        string.Equals(answer.Module, answer.Key, StringComparison.Ordinal) ? answer.Key : $"{answer.Module}/{answer.Key}";
}

/// <summary>
/// One thing the publish checks said, as the API answers it (<c>checks</c> of a 422): a finding of a check that answered
/// (<see cref="Level"/> <c>blocks</c> or <c>warning</c>), or a check that did not answer (<c>missing</c>).
/// </summary>
/// <param name="Module">The module that provides the check.</param>
/// <param name="Check">The check's key (<c>seo</c>).</param>
/// <param name="Level"><c>blocks</c>, <c>warning</c> or <c>missing</c>.</param>
/// <param name="Rule">The check's rule (<c>image-alt</c>); null for a missing check.</param>
/// <param name="Message">What is wrong, for the editor; for a missing check, why it did not answer.</param>
public sealed record PublishCheckProblem(string Module, string Check, string Level, string? Rule, string Message)
{
    public const string Blocks = "blocks";
    public const string Warning = "warning";
    public const string Missing = "missing";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Fix { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PublishFindingWhere? Where { get; init; }
}

/// <summary>
/// The publish checks' refusal as an Ardalis <c>Invalid</c> result, which the endpoints answer with 422 and a
/// <c>checks</c> list of <see cref="PublishCheckProblem"/> (as <see cref="Validation.ProblemErrors"/> does for
/// DynamicFields). Each is a <see cref="ValidationError"/> whose <c>ErrorCode</c> is <see cref="Code"/>, whose message is
/// the problem's message, and whose identifier carries the problem itself (JSON).
/// </summary>
public static class PublishCheckErrors
{
    public const string Code = "content.publish-checks";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The checks stopped the step: every finding (blocking first) and every check that did not answer.</summary>
    public static Result Stopped(PublishCheckOutcome outcome) => Result.Invalid([.. Problems(outcome).Select(p =>
        new ValidationError(JsonSerializer.Serialize(p, Json), p.Message, Code,
            p.Level == PublishCheckProblem.Warning ? ValidationSeverity.Warning : ValidationSeverity.Error))]);

    public static IReadOnlyList<PublishCheckProblem> Problems(PublishCheckOutcome outcome)
    {
        var found = outcome.Answers.SelectMany(a => a.Result?.Findings.Select(f => new PublishCheckProblem(a.Module, a.Key,
                f.Level == PublishCheckLevel.Blocks ? PublishCheckProblem.Blocks : PublishCheckProblem.Warning, f.Rule, f.Message)
            { Fix = f.Fix, Where = f.Where }) ?? [])
            .OrderBy(p => p.Level == PublishCheckProblem.Blocks ? 0 : 1);
        var missing = outcome.Missing.Select(a => new PublishCheckProblem(a.Module, a.Key, PublishCheckProblem.Missing, null,
            Texts.T("The {0} check could not run, so this version was not checked: {1}", a.Key, Reason(a.Problem)))
        {
            Fix = Texts.T("Try again in a moment. If it keeps failing, publish anyway with a reason (the override), or ask an administrator to look at the server log.")
        });
        return [.. found, .. missing];
    }

    /// <summary>
    /// Why a check did not answer, in the request's language. The platform's provider runner words it
    /// (<c>ModuleProviders</c>); its fixed texts are translated here, any other (one with a module's own detail, an HTTP
    /// status, a time limit) is shown as it came.
    /// </summary>
    public static string Reason(string? problem) => problem switch
    {
        null or "" => Texts.T("it did not answer."),
        "It failed." => Texts.T("it failed with an error; the server log has the details."),
        "It refused the caller." => Texts.T("it refused the caller."),
        "No pool serves it." => Texts.T("no server runs it."),
        "It gave an answer that cannot be read." => Texts.T("it gave an answer that cannot be read."),
        "There is no tenant to ask for." => Texts.T("there is no tenant to ask for."),
        _ => problem
    };

    /// <summary>The problems of a result made by <see cref="Stopped"/>; empty for any other result.</summary>
    public static IReadOnlyList<PublishCheckProblem> Of(Ardalis.Result.IResult result) =>
        [.. result.ValidationErrors.Where(e => e.ErrorCode == Code && e.Identifier is { Length: > 0 })
            .Select(e => JsonSerializer.Deserialize<PublishCheckProblem>(e.Identifier!, Json)!)];
}
