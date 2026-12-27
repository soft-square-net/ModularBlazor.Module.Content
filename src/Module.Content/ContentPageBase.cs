using System.Globalization;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Microsoft.Extensions.Localization;
using soft.square.net.Module.Content.Pages;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.MudTail;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.ModularBlazor.Abstractions.Users;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content;

/// <summary>What a field version can drop while Content still holds it: one of its values, or one of its styles.</summary>
public enum DroppedKind { Value, Style }

/// <summary>A value or a style Content holds for a content item or a post that its field version no longer has.</summary>
public sealed record DroppedValue(string Key, JsonElement Value);

/// <summary>A removal of such a value or style that the user confirmed: its key, and the version of the content or post they were asked about.</summary>
public sealed record DroppedValueRemoval(string Key, int Version);

/// <summary>
/// What every Contents Management page shares: the Content API client on the host's "WebApi" HttpClient (the gateway,
/// with the access token), one-call-at-a-time state and readable error messages.
/// </summary>
public abstract class ContentPageBase : ComponentBase
{
    [Inject] protected IHttpClientFactory HttpClients { get; set; } = default!;
    [Inject] protected MudTailRuntime MudTail { get; set; } = default!;
    [Inject] protected NavigationManager Nav { get; set; } = default!;
    [Inject] protected IStringLocalizerFactory Texts { get; set; } = default!;
    [Inject] protected IModuleDialogs ModuleDialogs { get; set; } = default!;
    [Inject] private IUserNameService UserNames { get; set; } = default!;
    [Inject] protected IUserPermissions Permissions { get; set; } = default!;

    /// <summary>Whether the user sets the module up (content.manage): writers do not see its setup pages.</summary>
    protected bool CanSetUp => Permissions.Has("content.manage");
    [CascadingParameter] private Task<AuthenticationState>? Authentication { get; set; }

    private IStringLocalizer? _l;

    /// <summary>This module's texts (its embedded i18n/{culture}.json); the keys are the English texts.</summary>
    protected IStringLocalizer L => _l ??= Texts.Create(GetType());

    /// <summary>Content routes (/api/content/...) reach the pool that runs the module through the gateway.</summary>
    protected ContentClient Content => new(HttpClients.CreateClient(HttpClientNames.WebApi));

    /// <summary>A category's name in the UI language: its Arabic name in Arabic, else its English one.</summary>
    protected static string CategoryName(CategoryDto category) =>
        System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" && !string.IsNullOrWhiteSpace(category.NameAr)
            ? category.NameAr
            : string.IsNullOrWhiteSpace(category.NameEn) ? category.Name : category.NameEn;

    protected bool Busy { get; private set; }
    protected string? Error { get; set; }

    /// <summary>Runs one API call: busy flag, error message and toast, and <paramref name="then"/> when it succeeded.</summary>
    protected async Task<bool> RunAsync(Func<Task> call, Func<Task>? then = null, bool toast = true)
    {
        Busy = true;
        Error = null;
        StateHasChanged();
        try
        {
            await call();
        }
        catch (AccessTokenNotAvailableException ex)
        {
            ex.Redirect(); // the session ended: sign in again and come back
            return false;
        }
        catch (Exception ex)
        {
            Error = Describe(ex);
            if (toast) await MudTail.ToastAsync(Error, "error");
            return false;
        }
        finally
        {
            Busy = false;
            StateHasChanged();
        }

        if (then is not null) await then();
        StateHasChanged();
        return true;
    }

    protected string Describe(Exception ex) => ex switch
    {
        // 422 and 503 come typed: the generated client keeps the problem in Result, not in Response.
        ContentApiException<ProblemDetails> { Result: { } problem } api => $"{api.StatusCode}: {Describe(problem, Translate)}",
        ContentApiException { StatusCode: 400 } api when Mentions(api, "tenant") =>
            L["400: no tenant. Contents belong to a tenant: sign in to one (your organisation) to manage its contents."],
        ContentApiException { StatusCode: 401 } => L["401: the gateway did not accept the access token. Sign in again."],
        ContentApiException { StatusCode: 403 } api =>
            $"403: {Translate(ProblemDetail(api)) ?? L["your account lacks the content permission for this (content.* in this tenant)."]}",
        ContentApiException { StatusCode: 404 } api => $"404: {Translate(ProblemDetail(api)) ?? L["not found, or not visible to you."]}",
        ContentApiException { StatusCode: 409 } api => $"409: {Translate(ProblemDetail(api)) ?? L["someone changed it meanwhile. Reload and try again."]}",
        ContentApiException api => $"{api.StatusCode}: {Translate(ProblemDetail(api)) ?? FirstLine(api.Response) ?? FirstLine(api.Message)}",
        HttpRequestException http => L["The gateway is not reachable ({0}).", http.Message],
        _ => ex.Message,
    };

    /// <summary>
    /// A message the API sent, in the UI language when it is one of Content's own with a translation (the publish gate's,
    /// for one); any other message shows as sent.
    /// </summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(text))]
    protected string? Translate(string? text) => string.IsNullOrEmpty(text) ? text : L[text].Value;

    /// <summary>The problem's detail or title, with the first of the values DynamicFields refused (<c>problems</c>).</summary>
    private static string Describe(ProblemDetails problem, Func<string?, string?> translate)
    {
        var text = translate(problem.Detail ?? problem.Title) ?? "";
        if (!problem.AdditionalProperties.TryGetValue("problems", out var found)
            || found is not JsonElement { ValueKind: JsonValueKind.Array } list) return text;
        var lines = list.EnumerateArray().Take(5)
            .Select(p => $"{Text(p, "path")} {Text(p, "message")}".Trim()).Where(line => line.Length > 0);
        return string.Join(" · ", lines.Prepend(text).Where(line => line.Length > 0));

        static string Text(JsonElement item, string name) =>
            item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()! : "";
    }

    /// <summary>The "detail" (else "title") of a problem-details response body, if it is one.</summary>
    private static string? ProblemDetail(ContentApiException api)
    {
        if (string.IsNullOrWhiteSpace(api.Response) || !api.Response.TrimStart().StartsWith('{')) return null;
        try
        {
            using var json = System.Text.Json.JsonDocument.Parse(api.Response);
            foreach (var name in new[] { "detail", "title" })
                if (json.RootElement.TryGetProperty(name, out var value) && value.GetString() is { Length: > 0 } text)
                    return text;
        }
        catch (System.Text.Json.JsonException) { }
        return null;
    }

    private static bool Mentions(ContentApiException api, string word) =>
        (api.Response ?? "").Contains(word, StringComparison.OrdinalIgnoreCase);

    private static string? FirstLine(string? text)
        => string.IsNullOrWhiteSpace(text) ? null : text.Split('\n', 2)[0].Trim();

    /// <summary>The signed-in user's id, as the API knows it (the token's subject); null while unknown.</summary>
    protected async Task<string?> UserIdAsync()
    {
        if (Authentication is null) return null;
        var user = (await Authentication).User;
        return user.FindFirst("sub")?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
    }

    // ------------------------------------------------------------ people

    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);
    private readonly HashSet<string> _askedNames = new(StringComparer.Ordinal);

    /// <summary>
    /// A person's name for a user id the page shows (owner, assignee, history actor...); the id itself while it has no
    /// name the user may see (not a member any more, names not readable just now, or not a person: "system").
    /// </summary>
    protected string Person(string? id) => id is null ? "" : _names.GetValueOrDefault(id) ?? id;

    private static readonly System.Text.RegularExpressions.Regex IdPattern =
        new(@"\b[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\b");

    /// <summary>The ids (GUIDs) a history entry's detail text mentions, such as "to {user id}" or "{section}/{user id}".</summary>
    protected static IEnumerable<string> IdsIn(string? text) =>
        string.IsNullOrEmpty(text) ? [] : IdPattern.Matches(text).Select(m => m.Value);

    /// <summary>A history entry's detail with the people it names by id shown by name; other ids (units...) stay.</summary>
    protected string PeopleIn(string? text) =>
        string.IsNullOrEmpty(text) ? "" : IdPattern.Replace(text, m => _names.GetValueOrDefault(m.Value) ?? m.Value);

    /// <summary>Reads the names of a page's user ids in one call (the host's <see cref="IUserNameService"/>, which never throws).</summary>
    protected async Task LoadNamesAsync(IEnumerable<string?> ids)
    {
        // Each id is asked once per page: one without a name ("system", a former member) is not asked again.
        var missing = ids.OfType<string>().Where(id => id.Length > 0 && _askedNames.Add(id)).ToList();
        if (missing.Count == 0) return;
        var names = await UserNames.ResolveAsync(missing);
        foreach (var (id, name) in names) _names[id] = name;
        if (names.Count > 0) StateHasChanged();
    }

    // ------------------------------------------------------------ units

    /// <summary>Organization's names of a unit (its local directory).</summary>
    private sealed record UnitNames(string? NameEn, string? NameAr);

    private (Guid Id, UnitNames Names)? _unit;

    protected string UnitName(Guid id)
    {
        var names = _unit is { } known && known.Id == id ? known.Names : null;
        return ContentNames.Unit(id, names?.NameEn, names?.NameAr, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
    }

    /// <summary>
    /// Reads a unit's names. Organization is optional: when it is not installed, cannot be reached or refuses the caller,
    /// <see cref="UnitName"/> shows the start of the unit's id.
    /// </summary>
    protected async Task LoadUnitNameAsync(Guid? unitId)
    {
        if (unitId is not { } id || _unit?.Id == id) return;
        try
        {
            var http = HttpClients.CreateClient(HttpClientNames.WebApi);
            if (await http.GetFromJsonAsync<UnitNames>($"api/organization/local/units/{id:D}") is { } names) _unit = (id, names);
        }
        catch (AccessTokenNotAvailableException ex) { ex.Redirect(); }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException or TaskCanceledException) { }
        StateHasChanged();
    }

    // ------------------------------------------------------------ the blocks a post takes

    /// <summary>
    /// A published DynamicFields field version, read with the caller's token (<c>dynamicfields.read</c>, as the edit
    /// dialog needs). Throws <see cref="HttpRequestException"/> when DynamicFields refuses or cannot be reached.
    /// </summary>
    protected async Task<BlockKinds.Field> ReadFieldAsync(string key, int version)
    {
        var http = HttpClients.CreateClient(HttpClientNames.WebApi);
        using var response = await http.GetAsync(
            $"api/dynamicfields/fields/{Uri.EscapeDataString(key)}/versions/{version.ToString(CultureInfo.InvariantCulture)}");
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(L["Dynamic Fields answered {0}.", (int)response.StatusCode].Value, null, response.StatusCode);
        return BlockKinds.Read(await response.Content.ReadAsStringAsync()) ?? throw new JsonException($"{key} version {version}");
    }

    protected string BlockName(string key, string? title) => ContentNames.Block(key, title, text => L[text]);

    /// <summary>
    /// A factbox's count of facts, a correction's kind and date, in the UI language (<see cref="ContentNames.Summary"/>);
    /// null for other blocks.
    /// </summary>
    protected string? BlockSummaryText(BlockSummary? summary) => summary is null ? null
        : ContentNames.Summary(summary.Block, summary.Kind, summary.Date, summary.Count, text => L[text], (template, value) => L[template, value],
            CultureInfo.CurrentUICulture);

    // ------------------------------------------------------------ DynamicFields' edit-content dialog

    private const string ValuesDialog = "Module.DynamicFields/edit-content";

    protected bool HasValuesDialog => ModuleDialogs.IsAvailable(ValuesDialog);

    /// <summary>
    /// What the edit-content dialog is opened with. <paramref name="PostId"/> and <paramref name="Culture"/> name the post
    /// the values belong to and the language edited, so the Keyword and Term pickers show that post's suggested concepts.
    /// <paramref name="RichTextLevel"/> is what the rich text editor offers ("basic" or "full", the caller's right as the API
    /// reports it); <paramref name="RichTextReadOnly"/> shows the rich text values without letting them change (no right).
    /// </summary>
    protected sealed record ValuesParameters(string Field, int Version, object Content, object Style, string? NodeId = null,
        int? PostId = null, string? Culture = null, string? RichTextLevel = null, bool? RichTextReadOnly = null)
    {
        /// <summary>The parameters with the caller's rich text right ("none", "basic" or "full"; anything else is none).</summary>
        public ValuesParameters WithRichText(string? right) =>
            (right ?? "").Trim().ToLowerInvariant() switch
            {
                "full" => this with { RichTextLevel = "full", RichTextReadOnly = null },
                "basic" => this with { RichTextLevel = "basic", RichTextReadOnly = null },
                _ => this with { RichTextLevel = null, RichTextReadOnly = true },
            };
    }

    /// <summary>What the edit-content dialog returns (the parts Content keeps).</summary>
    protected sealed record EditedValues(int Version, JsonElement Content, JsonElement Style);

    /// <summary>
    /// Opens the dialog and saves what it returns. The dialog closes before Content is asked to save, so a refused save
    /// opens it again with what was typed and the error in its title; only the user's cancel drops the values.
    /// </summary>
    /// <param name="save">Saves the values; a refusal is left in <see cref="Error"/>.</param>
    /// <param name="changedMeanwhile">Reads the subject again after a refusal, so the next try sends the version it has
    /// now; true when its values are no longer the ones the user started from.</param>
    protected async Task EditInDialogAsync(ValuesParameters parameters, Func<EditedValues, Task> save, Func<Task<bool>> changedMeanwhile)
    {
        DialogOptions? options = null;
        while (true)
        {
            var result = await ModuleDialogs.ShowAsync(ValuesDialog, parameters, options);
            if (result.Canceled || result.As<EditedValues>() is not { } values) return;
            await save(values);
            if (Error is not { } refusal) return;
            parameters = parameters with { Version = values.Version, Content = values.Content, Style = values.Style };
            var changed = await changedMeanwhile();
            options = new DialogOptions
            {
                Title = changed
                    ? L["Not saved: {0} Someone else changed these values meanwhile: saving again replaces theirs.", refusal]
                    : L["Not saved: {0}", refusal],
                CloseOnOverlayClick = false, // a stray click must not drop the typed values
            };
        }
    }

    /// <summary>
    /// The values and the style to save for what the dialog returned. The dialog builds its answer from the values and
    /// styles its field version has, so one that Content holds and the version no longer has (dropped by an earlier version,
    /// or by the newer one the dialog answered) is in none of its answers, and saving the answer alone would delete it: it
    /// is added as Content holds it. One the version has and the answer leaves out was emptied or cleared, and stays out.
    /// DynamicFields is asked only when the answer leaves something out, and nothing is saved while it cannot say.
    /// <para>This belongs to the pages: Content's API takes the values and the style as a whole, so a caller that means to
    /// remove such a value or style does it by leaving it out.</para>
    /// </summary>
    /// <param name="field">The field the dialog edited.</param>
    /// <param name="values">What the dialog returned.</param>
    /// <param name="heldField">The field of what Content holds. Values and styles of another field (a post's old root, made
    /// from a title and a body) are not carried over.</param>
    /// <param name="heldContent">The values Content holds, at the version the save names.</param>
    /// <param name="heldStyle">The style Content holds, at the version the save names.</param>
    protected async Task<EditedValues> ValuesToSaveAsync(string field, EditedValues values, string heldField,
        JsonElement heldContent, JsonElement heldStyle)
    {
        if (heldField != field) return values;
        var leftValues = LeftOut(heldContent, values.Content);
        var leftStyles = LeftOut(heldStyle, values.Style);
        if (leftValues.Count == 0 && leftStyles.Count == 0) return values;

        string NoStyles(string why) =>
            L["Dynamic Fields could not say which styles this field has, and saving without that could delete some. Try again. ({0})", why];

        BlockKinds.Field version;
        try
        {
            version = await ReadFieldAsync(field, values.Version);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException or TaskCanceledException)
        {
            throw new InvalidOperationException(leftValues.Count > 0
                ? L["Dynamic Fields could not say which values this field has, and saving without that could delete some. Try again. ({0})", ex.Message]
                : NoStyles(ex.Message), ex);
        }

        // No list of styles is not a field without styles: read as one, it would bring back a style that was just cleared.
        var styles = version.StyleKeys ?? [];
        if (leftStyles.Count > 0 && version.StyleKeys is null)
            throw new InvalidOperationException(NoStyles(L["Dynamic Fields answered without the field's styles."]));

        return values with
        {
            Content = With(values.Content, leftValues.Where(v => version.Properties.All(p => p.Key != v.Name))),
            Style = With(values.Style, leftStyles.Where(s => !styles.Contains(s.Name))),
        };
    }

    /// <summary>What <paramref name="held"/> has and <paramref name="answered"/> does not; nothing unless both are objects.</summary>
    private static List<JsonProperty> LeftOut(JsonElement held, JsonElement answered) =>
        held.ValueKind == JsonValueKind.Object && answered.ValueKind == JsonValueKind.Object
            ? [.. held.EnumerateObject().Where(p => !answered.TryGetProperty(p.Name, out _))]
            : [];

    private static JsonElement With(JsonElement answered, IEnumerable<JsonProperty> kept)
    {
        var add = kept.ToList();
        if (add.Count == 0) return answered;
        var saved = JsonObject.Create(answered)!;
        foreach (var property in add) saved[property.Name] = JsonSerializer.SerializeToNode(property.Value);
        return JsonSerializer.SerializeToElement(saved);
    }

    // ------------------------------------------------------------ values and styles their field no longer has

    /// <summary>DynamicFields' own key beside the values (what a publication pins of the files): no field has it, and it is no value to remove.</summary>
    private const string AssetPins = "$assets";

    /// <summary>
    /// The values of <paramref name="held"/> that <paramref name="field"/> does not have, which are the ones DynamicFields
    /// reports as <c>unknown-value</c>. None while the field's values are not known.
    /// </summary>
    protected static IReadOnlyList<DroppedValue> DroppedValuesIn(JsonElement held, BlockKinds.Field? field) =>
        field is not { ListsValues: true } ? []
        : NotIn(held, key => key == AssetPins || field.Properties.Any(p => p.Key == key));

    /// <summary>
    /// The styles of <paramref name="held"/> that <paramref name="field"/> does not have, which are the ones DynamicFields
    /// reports as <c>unknown-style</c>. None while the field's styles are not known.
    /// </summary>
    protected static IReadOnlyList<DroppedValue> DroppedStylesIn(JsonElement held, BlockKinds.Field? field) =>
        field?.StyleKeys is not { } styles ? [] : NotIn(held, key => styles.Contains(key));

    private static IReadOnlyList<DroppedValue> NotIn(JsonElement held, Func<string, bool> has) =>
        held.ValueKind != JsonValueKind.Object ? []
        : [.. held.EnumerateObject().Where(p => !has(p.Name)).Select(p => new DroppedValue(p.Name, p.Value))];

    /// <summary>
    /// The field version of what Content holds (<see cref="ReadFieldAsync"/>), which says what of it the field no longer
    /// has; null when DynamicFields refuses or cannot be reached.
    /// </summary>
    protected async Task<BlockKinds.Field?> ReadHeldFieldAsync(string key, int version)
    {
        try
        {
            return await ReadFieldAsync(key, version);
        }
        catch (AccessTokenNotAvailableException ex) { ex.Redirect(); }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException or TaskCanceledException) { }
        return null;
    }

    /// <summary>
    /// Takes a value or a style its field no longer has out of what Content holds, once the user has confirmed it. Content's
    /// saves take the values and the style as a whole, so <paramref name="save"/> is given the values (or the style) without
    /// this one. It does not go through <see cref="ValuesToSaveAsync"/>, which would put it back.
    /// </summary>
    /// <param name="kind">Whether it is a value or a style: there can be one of each with the same key.</param>
    /// <param name="asked">Its key, and the version of the content or post the user was asked about. Nothing is sent once
    /// the page shows another version, and a 409 is not tried again: what changed meanwhile is not what the user agreed to remove.</param>
    /// <param name="shown">What the page shows now: the version, its values or its style, and what of that the field no longer has.</param>
    /// <param name="save">Saves these values or this style at the version asked about, and shows what Content answers.</param>
    /// <param name="read">Reads the content or post again and shows it.</param>
    /// <param name="changedMeanwhile">What to say when somebody changed the content or post meanwhile.</param>
    protected Task<bool> RemoveHeldAsync(DroppedKind kind, DroppedValueRemoval asked,
        Func<(int Version, JsonElement Held, IReadOnlyList<DroppedValue> Dropped)> shown,
        Func<JsonElement, Task> save, Func<Task> read, string changedMeanwhile) => RunAsync(async () =>
    {
        var style = kind == DroppedKind.Style;
        var now = shown();
        if (now.Version != asked.Version) throw new InvalidOperationException(changedMeanwhile);
        if (now.Dropped.All(dropped => dropped.Key != asked.Key))
            throw new InvalidOperationException(style ? L["This style is not there any more."] : L["This value is not there any more."]);
        var left = JsonObject.Create(now.Held)!;
        left.Remove(asked.Key);
        try
        {
            await save(JsonSerializer.SerializeToElement(left));
        }
        catch (ContentApiException refused) when (refused.StatusCode == 409)
        {
            // At another version now, somebody changed it. At the same one, the reason is Content's own (a lock) and shows as sent.
            if (await CouldReadAsync(read) && shown().Version != asked.Version) throw new InvalidOperationException(changedMeanwhile, refused);
            throw;
        }
        await MudTail.ToastAsync(style ? L["The style is removed."] : L["The value is removed."], "success");
    });

    private static async Task<bool> CouldReadAsync(Func<Task> read)
    {
        try
        {
            await read();
            return true;
        }
        catch (Exception ex) when (ex is ContentApiException or HttpRequestException or JsonException or TaskCanceledException)
        {
            return false; // the refusal that led here is what the page says
        }
    }

    /// <summary>
    /// Runs <paramref name="read"/> after a refused save and keeps showing the refusal. True when it could be read.
    /// </summary>
    protected async Task<bool> ReadAfterRefusalAsync(Func<Task> read)
    {
        var refusal = Error;
        var done = await RunAsync(read, toast: false);
        Error = refusal;
        StateHasChanged();
        return done;
    }

    protected string StageName(string? stage) => ContentNames.Stage(stage, text => L[text]);

    protected string ActionName(string? action) => ContentNames.Action(action, text => L[text]);

    /// <summary>A history entry's action in the UI language (<see cref="ContentNames.HistoryAction"/>).</summary>
    protected string HistoryActionName(string? action) => ContentNames.HistoryAction(action, text => L[text]);

    /// <summary>A history entry's detail: Content's own labels translated, the people it names by name, a deadline as a time here.</summary>
    protected string HistoryDetail(string? action, string? detail) =>
        action == "deadline set" && DateTimeOffset.TryParse(detail, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var due) ? When(due) :
        PeopleIn(ContentNames.HistoryDetail(action, detail, (template, value) => L[template, value]));

    protected static string When(DateTimeOffset? at) => at?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "";

    /// <summary>The tenant's published post kinds (GET /api/content/kinds); null while they are not read, or could not be.</summary>
    protected IReadOnlyList<PostKindInfo>? Kinds { get; private set; }

    /// <summary>Why the kinds could not be read, or null.</summary>
    protected string? KindsError { get; private set; }

    /// <summary>
    /// Reads the tenant's kinds. A failure (DynamicFields unreachable, or refusing the caller) leaves the page working:
    /// kinds are then named from the starter library, and the new post form offers those.
    /// </summary>
    protected async Task LoadKindsAsync()
    {
        try
        {
            Kinds = [.. await Content.ListPostKindsAsync()];
            KindsError = null;
        }
        catch (AccessTokenNotAvailableException ex)
        {
            ex.Redirect();
        }
        catch (Exception ex)
        {
            Kinds = null;
            KindsError = Describe(ex);
        }
        try
        {
            KindSettings = [.. await Content.ListPostKindSettingsAsync()];
        }
        catch (Exception ex) when (ex is ContentApiException or HttpRequestException or TaskCanceledException or AccessTokenNotAvailableException)
        {
            KindSettings = []; // the kinds go by their own titles, and every press offers each: Content still checks
        }
    }

    /// <summary>
    /// A post as readers will see it, in a dialog over this page: its working copy, as last saved. Focus then returns to
    /// <paramref name="button"/>, the one that opened it.
    /// </summary>
    protected async Task PreviewPostAsync(int postId, ElementReference button)
    {
        try
        {
            await ModuleDialogs.ShowAsync(PreviewPostDialog.DialogId, new PreviewPostDialog.PreviewPostParameters(postId),
                new DialogOptions { Title = L["Post preview"] });
            try { await button.FocusAsync(); }
            catch (Exception e) when (e is InvalidOperationException or Microsoft.JSInterop.JSException) { /* the page is gone */ }
        }
        catch (ModuleDialogException ex)
        {
            await MudTail.ToastAsync(ex.Message, "error");
        }
    }

    /// <summary>The kinds' content type settings (names by language, presses), as <see cref="LoadKindsAsync"/> read them.</summary>
    protected IReadOnlyList<PostKindSettingsDto> KindSettings { get; private set; } = [];

    /// <summary>The name the tenant gave a kind on the content types page, in the UI language.</summary>
    private string? TenantKindName(string? kind)
    {
        if (KindSettings.FirstOrDefault(s => s.Kind == kind)?.Names is not { Count: > 0 } names) return null;
        var culture = CultureInfo.CurrentUICulture;
        return names.TryGetValue(culture.Name.ToLowerInvariant(), out var exact) ? exact
            : names.TryGetValue(culture.TwoLetterISOLanguageName, out var name) ? name : null;
    }

    /// <summary>
    /// A post kind (a root field key) by name: the tenant's own for the UI language, else the kind's title, translated where
    /// the module knows it (see <see cref="ContentNames.Kind"/>).
    /// </summary>
    protected string KindName(string? kind) => TenantKindName(kind) ??
        ContentNames.Kind(kind, Kinds?.FirstOrDefault(k => k.Key == kind)?.Title, text => L[text]);

    /// <summary>"InReview" → "In review", in the user's language (the key is the English words).</summary>
    protected string Words(Enum value) => L[EnglishWords(value)];

    private static string EnglishWords(Enum value)
    {
        var text = value.ToString();
        var result = new System.Text.StringBuilder(text.Length + 4);
        for (var i = 0; i < text.Length; i++)
        {
            if (i > 0 && char.IsUpper(text[i])) result.Append(' ').Append(char.ToLowerInvariant(text[i]));
            else result.Append(text[i]);
        }
        return result.ToString();
    }
}
