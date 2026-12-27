using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using soft.square.net.Module.Content.Pages;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.Lookups;
using soft.square.net.ModularBlazor.Abstractions.MudTail;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.ModularBlazor.Abstractions.Users;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>
/// What a Contents Management page gets from the host, faked: the "WebApi" HttpClient answers from <see cref="Api"/>,
/// DynamicFields' dialogs are <see cref="Dialogs"/>, the texts are the module's own i18n/{culture}.json in the culture
/// <see cref="UseCulture"/> sets (English by default), and the shell's own components are stubs.
/// </summary>
public abstract class ContentPageHost : BunitContext
{
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture, _uiCulture = CultureInfo.CurrentUICulture;

    protected FakeContentApi Api { get; } = new();

    protected IModuleDialogs Dialogs { get; } = Substitute.For<IModuleDialogs>();

    /// <summary>The host's module catalog and loader: by default no module loads on request.</summary>
    protected IModuleNavigation Modules { get; } = Substitute.For<IModuleNavigation>();

    /// <summary>The host's texts; <see cref="ModuleTextsFactory.Others"/> holds other modules' texts once "loaded".</summary>
    protected ModuleTextsFactory Texts { get; } = new();

    /// <summary>What the signed-in user holds. Everything, unless a test takes something away.</summary>
    protected IUserPermissions Permissions { get; } = AllPermissions();

    private static IUserPermissions AllPermissions()
    {
        var permissions = Substitute.For<IUserPermissions>();
        permissions.IsLoaded.Returns(true);
        permissions.Has(Arg.Any<string>()).Returns(true);
        return permissions;
    }

    protected ContentPageHost()
    {
        UseCulture("en");
        var clients = Substitute.For<IHttpClientFactory>();
        clients.CreateClient(HttpClientNames.WebApi).Returns(_ => new HttpClient(Api, disposeHandler: false) { BaseAddress = new Uri("http://gateway/") });
        Services.AddSingleton(clients);
        Services.AddSingleton<IStringLocalizerFactory>(Texts);
        Services.AddSingleton(Dialogs);
        Modules.EnsureModuleLoadedAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(false);
        Services.AddSingleton(Modules);
        var names = Substitute.For<IUserNameService>();
        names.ResolveAsync(Arg.Any<IEnumerable<string?>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string> { ["u-owner"] = "Mona Owner" });
        Services.AddSingleton(names);
        Services.AddSingleton(Permissions);
        Services.AddScoped<MudTailRuntime>(); // no UI.MudTail in the page: toasts go to the console
        JSInterop.Mode = JSRuntimeMode.Loose;

        ComponentFactories.AddStub<PageHeader>();
        ComponentFactories.AddStub<UserField>();
        ComponentFactories.AddStub<LookupAutocomplete>();
        ComponentFactories.AddStub<RevisionHistory>();
    }

    /// <summary>The UI language (and formatting culture) the page is rendered in.</summary>
    protected static void UseCulture(string name)
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
    }

    protected override ValueTask DisposeAsyncCore()
    {
        CultureInfo.CurrentCulture = _culture;
        CultureInfo.CurrentUICulture = _uiCulture;
        return base.DisposeAsyncCore();
    }

    // ------------------------------------------------------------ a post as the API returns it

    protected const int PostId = 7;

    protected static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    /// <summary>A draft news article its owner may edit, at version 3 of the post and version 2 of its kind.</summary>
    protected static PostDetail Post(Action<PostDetail>? change = null)
    {
        var post = new PostDetail
        {
            Id = PostId,
            PostKind = "news.article",
            PressId = "press-1",
            CategoryId = "cat-1",
            Categories = ["cat-1"],
            Title = "Rain in Cairo",
            Body = "First rain of the season.",
            OwnerId = "u-owner",
            State = PostState.Draft,
            Version = 3,
            OwnerMayEdit = true,
            PublicId = "p7",
            Permalink = "",
            SchemaId = "news.article",
            SchemaVersion = 2,
            Document = new PostDocument
            {
                SchemaId = "news.article",
                SchemaVersion = 2,
                Content = Json(new { headline = "Rain in Cairo", summary = "Wet streets downtown." }),
                Style = Json(new { }),
                Children = [],
            },
            Actions = new PostActions { EditValues = true, SaveCategories = true },
            HeldTranslations = [],
        };
        change?.Invoke(post);
        return post;
    }

    /// <summary>The calls every post page makes on load: kinds, categories, presses and the post.</summary>
    protected void ServePost(PostDetail post)
    {
        Api.Answer(HttpMethod.Get, "api/content/kinds", _ => FakeContentApi.Ok(new[]
        {
            new PostKindInfo { Key = "news.article", Title = "News article", UrlPrefix = "news" },
        }));
        Api.Answer(HttpMethod.Get, "api/content/categories", _ => FakeContentApi.Ok(new[]
        {
            new CategoryDto { Id = "cat-1", PressId = "press-1", Name = "weather", NameEn = "Weather", NameAr = "الطقس" },
        }));
        Api.Answer(HttpMethod.Get, "api/content/presses", _ => FakeContentApi.Ok(new[] { new PressDto { Id = "press-1", Name = "Daily Press" } }));
        Api.Answer(HttpMethod.Get, $"api/content/posts/{PostId}", _ => FakeContentApi.Ok(post));
    }
}

/// <summary>
/// The gateway, faked: answers by method and path (without the query), records every request with its body. Paths with no
/// answer get 404.
/// </summary>
public sealed class FakeContentApi : HttpMessageHandler
{
    private readonly Dictionary<(HttpMethod, string), Func<HttpRequestMessage, HttpResponseMessage>> _answers = [];

    public List<(HttpMethod Method, string Path, string? Body)> Calls { get; } = [];

    public void Answer(HttpMethod method, string path, Func<HttpRequestMessage, HttpResponseMessage> answer) =>
        _answers[(method, path)] = answer;

    public IEnumerable<string?> BodiesOf(HttpMethod method, string path) =>
        Calls.Where(c => c.Method == method && c.Path == path).Select(c => c.Body);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath.TrimStart('/');
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Calls.Add((request.Method, path, body));
        return _answers.TryGetValue((request.Method, path), out var answer) ? answer(request) : new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    public static HttpResponseMessage Ok(object value) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(value, value.GetType()), Encoding.UTF8, "application/json"),
    };

    /// <summary>An RFC 7807 problem response, as the API's ProblemHttpResult writes it.</summary>
    public static HttpResponseMessage Problem(HttpStatusCode status, object problem) => new(status)
    {
        Content = new StringContent(JsonSerializer.Serialize(problem), Encoding.UTF8, "application/problem+json"),
    };
}

/// <summary>
/// The module's texts as the host serves them: the embedded <c>i18n/{culture}.json</c> of the component's assembly, keyed by
/// the English text (which is also what shows when a text has no translation).
/// </summary>
public sealed class ModuleTextsFactory : IStringLocalizerFactory
{
    /// <summary>
    /// Other modules' texts by assembly name, as <c>Create(baseName, assemblyName)</c> finds them. An assembly not listed
    /// is not loaded: the host's factory then fails to load it (<see cref="FileNotFoundException"/>).
    /// </summary>
    public Dictionary<string, IReadOnlyDictionary<string, string>> Others { get; } = [];

    public IStringLocalizer Create(Type resourceSource) => new ModuleTexts(resourceSource.Assembly);

    public IStringLocalizer Create(string baseName, string location) =>
        Others.TryGetValue(location, out var texts) ? new FixedTexts(texts) : throw new FileNotFoundException($"{location} is not loaded.");

    private sealed class FixedTexts(IReadOnlyDictionary<string, string> texts) : IStringLocalizer
    {
        public LocalizedString this[string name] =>
            texts.TryGetValue(name, out var text) ? new(name, text) : new(name, name, resourceNotFound: true);

        public LocalizedString this[string name, params object[] arguments] => this[name];

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) =>
            texts.Select(t => new LocalizedString(t.Key, t.Value));
    }

    private sealed class ModuleTexts(System.Reflection.Assembly assembly) : IStringLocalizer
    {
        private static readonly Dictionary<(string, string), IReadOnlyDictionary<string, string>> Loaded = [];

        private IReadOnlyDictionary<string, string> Texts
        {
            get
            {
                var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                lock (Loaded)
                {
                    if (Loaded.TryGetValue((assembly.FullName!, language), out var texts)) return texts;
                    using var stream = assembly.GetManifestResourceStream($"i18n/{language}.json");
                    texts = stream is null ? new Dictionary<string, string>()
                        : JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
                    return Loaded[(assembly.FullName!, language)] = texts;
                }
            }
        }

        public LocalizedString this[string name] =>
            Texts.TryGetValue(name, out var text) ? new(name, text) : new(name, name, resourceNotFound: true);

        public LocalizedString this[string name, params object[] arguments]
        {
            get
            {
                var text = this[name];
                return new(name, string.Format(CultureInfo.CurrentCulture, text.Value, arguments), text.ResourceNotFound);
            }
        }

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) =>
            Texts.Select(t => new LocalizedString(t.Key, t.Value));
    }
}
