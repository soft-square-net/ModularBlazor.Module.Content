namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

/// <summary>
/// Section <c>Content:Render</c>: how Content renders a post's page through DynamicFields' displays
/// (<c>GET /posts/{id}/render</c>, <c>GET /public/{publicId}/render</c>).
/// </summary>
public sealed class RenderOptions
{
    /// <summary>
    /// The readers' site, such as <c>https://news.example.com</c>: a post's page is this plus its live address
    /// (<c>/{prefix}/{slug}</c>), its AMP page this plus <c>/amp</c> and the address. Empty (the default): the page has no
    /// canonical, <c>hreflang</c> or <c>amphtml</c> links.
    /// </summary>
    public string SiteBaseUrl { get; set; } = "";

    /// <summary>The site's name: <c>og:site_name</c>, the publisher in JSON-LD and the <c>{site}</c> of the title.</summary>
    public string SiteName { get; set; } = "";

    /// <summary>
    /// The public address of the API (the gateway) that Storage's paths (<c>/api/storage/...</c>) are under, so images and
    /// files get absolute addresses. Empty (the default): the address the render request came in at.
    /// </summary>
    public string AssetOrigin { get; set; } = "";

    /// <summary>
    /// The tenants whose posts have AMP pages, comma separated; <c>*</c> for every tenant. Empty (the default): none, as
    /// for new tenants. A stop-gap: the tenant's AMP setting moves to Module.Seo's publication profile, and Content will read
    /// it from there.
    /// </summary>
    public string AmpTenants { get; set; } = "";

    /// <summary>The web page's stylesheets, comma separated (MudTail's core and its editorial pack).</summary>
    public string Stylesheets { get; set; } =
        "/_content/soft.square.net.UI.MudTail/css/mudtail.min.css,/_content/soft.square.net.UI.MudTail/css/packs/editorial.min.css";

    /// <summary>The AMP page's CSS, inlined in <c>&lt;style amp-custom&gt;</c> (AMP allows 75,000 bytes). Empty: none.</summary>
    public string AmpCss { get; set; } = "";

    /// <summary>
    /// The address of a keyword's page (a Keywords concept): <c>{slug}</c>, <c>{id}</c>, <c>{tenant}</c>; a path goes after
    /// <see cref="SiteBaseUrl"/>. Empty (the default): concepts have no page.
    /// </summary>
    public string KeywordUrlTemplate { get; set; } = "";

    /// <summary>The address of a term's page (a Taxonomies term), as <see cref="KeywordUrlTemplate"/>, with <c>{scheme}</c>.</summary>
    public string TermUrlTemplate { get; set; } = "";

    /// <summary>
    /// The address of an author's page, for bylines: <c>{slug}</c> is the author's name as a slug (letters and digits of
    /// any script, single hyphens), <c>{language}</c> the page's language, <c>{tenant}</c> the tenant; a path goes after
    /// <see cref="SiteBaseUrl"/>. Used for bylines written as text and for members named by User values. Empty (the
    /// default): bylines have no page.
    /// </summary>
    public string AuthorUrlTemplate { get; set; } = "";

    /// <summary>How long a rendered published page stays cached, in minutes (0: not cached). Default 10.</summary>
    public int CacheMinutes { get; set; } = 10;

    /// <summary>The most rendered pages kept, for all tenants together. Default 500.</summary>
    public int CacheEntries { get; set; } = 500;

    /// <summary>
    /// Optional service client (client credentials) for renders of an anonymous reader: DynamicFields, Keywords and
    /// Taxonomies answer signed-in callers only, so without it a public render has neither the fields nor the displays
    /// (it serves the cached page of that content version when there is one, else answers 503). Grant the client
    /// <c>dynamicfields.read</c> (and the Keywords and Taxonomies read permissions) in each tenant.
    /// </summary>
    public string ServiceAuthority { get; set; } = "";
    public string ServiceClientId { get; set; } = "";
    public string ServiceClientSecret { get; set; } = "";

    /// <summary>Whether <paramref name="tenant"/>'s posts have AMP pages (<see cref="AmpTenants"/>).</summary>
    // TODO(SEO): read the tenant's AMP setting from Module.Seo's publication profile once it holds it (decided on Content
    // #32); this module setting is the stop-gap until then and goes away with it.
    public bool AmpOn(string? tenant) =>
        AmpTenants.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(t => t == "*" || string.Equals(t, tenant, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<string> StylesheetList() =>
        Stylesheets.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
