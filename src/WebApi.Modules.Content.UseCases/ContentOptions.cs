using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UseCases;

/// <summary>Module settings (section <c>Content</c>).</summary>
public sealed class ContentOptions
{
    /// <summary>How long the owner may keep editing after submitting (until accepted or assigned). Default 24 hours.</summary>
    public TimeSpan OwnerEditWindow { get; set; } = TimeSpan.FromHours(24);

    /// <summary>
    /// The newest feed events held back from readers (default 2 seconds), so a slower save cannot land behind an id a
    /// reader has already passed.
    /// </summary>
    public TimeSpan EventDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The gateway's internal address, where this module calls DynamicFields (<c>{ApiBaseUrl}/api/dynamicfields/...</c>) for
    /// the post kinds. Always over HTTP: modules load in isolated contexts and never call each other in process.
    /// </summary>
    public string ApiBaseUrl { get; set; } = "http://localhost:5080";

    /// <summary>How long the tenant's post kinds (DynamicFields' root post fields) stay cached, in seconds (0: not cached). Default 60.</summary>
    public int PostKindCacheSeconds { get; set; } = 60;

    /// <summary>
    /// How long an Organization unit (its path and categories, read from Organization's directory at
    /// <c>{ApiBaseUrl}/api/organization/local/units/...</c>) stays cached, in seconds (0: not cached). Default 60; an
    /// <c>org.unit-*</c> event drops it at once.
    /// </summary>
    public int UnitCacheSeconds { get; set; } = 60;

    /// <summary>
    /// The language posts are written in when nothing says (no <c>inLanguage</c>, no slug), for every tenant that
    /// <see cref="TenantLanguages"/> does not name: a tag such as <c>ar</c>. Empty (the default): English, as before.
    /// </summary>
    public string DefaultLanguage { get; set; } = "";

    /// <summary>
    /// The same per tenant, comma separated: <c>alfajr=ar, acme=en-GB</c>. One value rather than a key per tenant: an
    /// upgrade of the module keeps only the settings its manifest names.
    /// </summary>
    public string TenantLanguages { get; set; } = "";

    /// <summary>
    /// The languages each tenant wants its posts translated into: <c>alfajr=en|fr, *=en</c> (<c>*</c>: every tenant not named).
    /// A post's page lists the ones it has no translation of yet. Empty (the default): nothing is asked for.
    /// </summary>
    public string TranslateInto { get; set; } = "";

    /// <summary>The languages the tenant wants posts translated into (<see cref="TranslateInto"/>); empty when none is set.</summary>
    public IReadOnlyList<string> TranslateIntoOf(string? tenant)
    {
        string? own = null, all = null;
        foreach (var entry in TranslateInto.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            if (entry.Split('=', 2, StringSplitOptions.TrimEntries) is [var id, var list])
            {
                if (id == "*") all = list;
                else if (string.Equals(id, tenant, StringComparison.OrdinalIgnoreCase)) own = list;
            }
        return [.. (own ?? all ?? "").Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(PostTranslationRules.IsLanguage).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The tenant's default language, or null when none is set (or it is not a language tag).</summary>
    public string? LanguageOf(string? tenant)
    {
        foreach (var entry in TenantLanguages.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            if (entry.Split('=', 2, StringSplitOptions.TrimEntries) is [var id, var own]
                && string.Equals(id, tenant, StringComparison.OrdinalIgnoreCase) && PostTranslationRules.IsLanguage(own))
                return own;
        var language = DefaultLanguage.Trim();
        return PostTranslationRules.IsLanguage(language) ? language : null;
    }

    /// <summary>How often the module's clock does its timed work (due posts to publish, reviews to hand back). Default 15 seconds.</summary>
    public TimeSpan ClockInterval { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>The newsroom workflow's settings (section <c>Content:Newsroom</c>).</summary>
    public NewsroomOptions Newsroom { get; set; } = new();

    /// <summary>The workflow commands (section <c>Content:Workflow</c>).</summary>
    public WorkflowOptions Workflow { get; set; } = new();

    /// <summary>The content locks (section <c>Content:Locks</c>).</summary>
    public LockOptions Locks { get; set; } = new();

    /// <summary>The processing times (section <c>Content:Processing</c>).</summary>
    public ProcessingOptions Processing { get; set; } = new();

    /// <summary>Rendering posts through DynamicFields' displays (section <c>Content:Render</c>).</summary>
    public Posts.Render.RenderOptions Render { get; set; } = new();
}

/// <summary>Section <c>Content:Workflow</c>. Whether the commands are on is a setting of each tenant, not of the module.</summary>
public sealed class WorkflowOptions
{
    /// <summary>
    /// The user id of the workflow engine's service client (a client's id is its subject): the only caller of the workflow
    /// commands, which also needs <c>content.unit.assign</c>. Default <c>elsa-workflows</c>.
    /// </summary>
    public string ServiceSubject { get; set; } = "elsa-workflows";
}

/// <summary>Section <c>Content:Locks</c>.</summary>
public sealed class LockOptions
{
    /// <summary>How long a content's lock lasts without activity. Default 30 minutes.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(30);
}

/// <summary>Section <c>Content:Processing</c>.</summary>
public sealed class ProcessingOptions
{
    /// <summary>How long a task gets where neither its section nor its press says. Default 24 hours.</summary>
    public TimeSpan Default { get; set; } = TimeSpan.FromHours(24);
}

/// <summary>Section <c>Content:Newsroom</c>.</summary>
public sealed class NewsroomOptions
{
    /// <summary>
    /// Whether the newsroom workflow is the only one that assigns the work of its posts (those with a NewsRoom project that is
    /// not final). When true, accept, assign, transfer and return of such a post, and assigning its contents, need
    /// <c>content.unit.assign</c> instead of the manual rights; other posts are still assigned by hand. Default false.
    /// </summary>
    public bool WorkflowOwnsAssignment { get; set; }

    /// <summary>
    /// How long the assigned reviewer of a post in review may be without the review right (their shift ended, say) before
    /// the module hands the review back to the queue. The delay leaves a workflow, or a late check-in, time to act. Default
    /// 10 minutes.
    /// </summary>
    public TimeSpan ReviewHandoverGrace { get; set; } = TimeSpan.FromMinutes(10);
}
