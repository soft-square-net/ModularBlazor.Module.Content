using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.Content.Contracts;
using soft.square.net.WebApi.Contracts;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Live;
using soft.square.net.WebApi.Modules.Content.UseCases.Newsroom;
using soft.square.net.WebApi.Modules.Content.UseCases.Units;
using soft.square.net.WebApi.Modules.Content.UseCases.Withdrawals;
using soft.square.net.WebApi.Modules.Content.Web.Configurations;

namespace soft.square.net.WebApi.Modules.Content.Web;

/// <summary>
/// Contents module: presses, categories and Posts with the newsroom workflow of the auth design. Tenant data (schema
/// "content" in each tenant's database). Rights come from grants: standing ones (author, editor) from admins, shift
/// ones (accept, assign, transfer, return, review, publish) from the shifts module's rota, so they hold only while the
/// shift runs. Posts are filed in categories of their press and, by the workflow, in an Organization unit. Each content is
/// a work item (<c>content:content:{id}</c>, state = its stage). The module publishes the <c>content.*</c> events of
/// <c>Content.Contracts</c> (<c>ContentEventTypes</c>: every feed row, post-created, the post's categories and unit, the
/// work items, validation failures) and follows <c>shifts.section-moved.v1</c>, <c>org.unit-*.v1</c>, NewsRoom's project
/// events and Shifts' check-outs and shift ends (which end content locks). Its own clock publishes due posts, hands back
/// reviews whose reviewer lost the review right and ends expired locks. A post bound to a workflow run moves only through
/// the workflow commands while the tenant's workflow switch is on.
/// This is the composition root (the template's Program.cs): the runtime creates it, reads the manifest and calls
/// <see cref="ConfigureServices"/> on the module's own container; the endpoints are in <see cref="ContentRoutes"/>.
/// </summary>
public sealed class ContentModule : IRuntimeModule
{
    public ModuleManifest Manifest { get; } = new("content", "Content", "0.1.0", "content")
    {
        Description = "Newsroom posts (article, news, video, reportage, and other post kinds), taxonomy, review and publishing workflow.",
        DefaultSettings = new Dictionary<string, string?> { ["Content:OwnerEditWindow"] = "1.00:00:00", ["Content:EventDelay"] = "00:00:02",
            ["Content:ApiBaseUrl"] = "http://localhost:5080", ["Content:PostKindCacheSeconds"] = "60", ["Content:UnitCacheSeconds"] = "60",
            ["Content:DefaultLanguage"] = "", ["Content:TenantLanguages"] = "", ["Content:TranslateInto"] = "",
            ["Content:Newsroom:WorkflowOwnsAssignment"] = "false", ["Content:Newsroom:ReviewHandoverGrace"] = "00:10:00",
            ["Content:ClockInterval"] = "00:00:15", ["Content:Workflow:ServiceSubject"] = "elsa-workflows",
            ["Content:Locks:Timeout"] = "00:30:00", ["Content:Processing:Default"] = "1.00:00:00",
            ["Content:Render:SiteBaseUrl"] = "", ["Content:Render:SiteName"] = "", ["Content:Render:AssetOrigin"] = "",
            ["Content:Render:CacheMinutes"] = "10", ["Content:Render:CacheEntries"] = "500",
            ["Content:Render:KeywordUrlTemplate"] = "", ["Content:Render:TermUrlTemplate"] = "/{language}/{slug}", ["Content:Render:AuthorUrlTemplate"] = "/{language}/authors/{slug}",
            ["Content:Render:ServiceAuthority"] = "", ["Content:Render:ServiceClientId"] = "", ["Content:Render:ServiceClientSecret"] = "" },
        Permissions = ContentPermissions.All,
        // Content's own service client (public renders for anonymous readers, Content:Render:ServiceClientId) reads
        // DynamicFields' fields and displays, Keywords' concepts (the keyword links and the post's concepts) and Taxonomies'
        // terms: the host grants it in every active tenant while Content is active (any module's permission, granted
        // even while that module is not installed).
        ServiceClient = new ServiceClientRights("Content:Render:ServiceClientId", ["dynamicfields.read", "keywords.read", "taxonomies.read"]),
        // For lists such as the platform's "My work": a content's page in the client, its names, and when it needs no more
        // work. The states are the built-in pipeline's keys; a tenant's own pipeline with other keys has none of these here.
        WorkItemTypes =
        [
            soft.square.net.WebApi.Modules.Content.UseCases.Events.LibraryContentWorkItems.Definition,
            WithdrawalWorkItems.Definition,
            // A post's review, assigned to its reviewer (counts toward their workload in NewsRoom).
            soft.square.net.WebApi.Modules.Content.UseCases.Events.PostReviewWorkItems.Definition,
            // A correction asked for on a published post, as a decision of whoever may publish it.
            soft.square.net.WebApi.Modules.Content.UseCases.Events.CorrectionWorkItems.Definition
        ],
        // content:post:{id}: a nudge for every new row of the post's feed (see PostLive).
        LiveTopics = [PostLive.Topic],
        // Integration events it follows: a Shifts section that moved to Organization, Organization's unit changes, and
        // NewsRoom's projects (which posts the newsroom workflow is working on).
        // DynamicFields' published displays drop the rendered pages of their field; a new Module.Seo policy version has the
        // tenant's AMP setting read again.
        Subscriptions = [SectionMovedHandler.Type, OrgUnitEventsHandler.Pattern, .. NewsRoomProjectEventsHandler.Types,
            FileWithdrawnHandler.Type, FileReinstatedHandler.Type, // MD3: Storage's takedowns
            soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render.DisplayPublishedHandler.Type,
            soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render.SeoPolicyChangedHandler.Type,
            .. soft.square.net.WebApi.Modules.Content.UseCases.Shifts.ShiftLockReleaseHandler.Types]
    };

    public void ConfigureServices(IServiceCollection services, IConfiguration settings) => services.AddServiceConfigs(settings);
}
