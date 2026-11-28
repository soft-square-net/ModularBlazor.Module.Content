using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.Content.Contracts;
using soft.square.net.WebApi.Contracts;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Live;
using soft.square.net.WebApi.Modules.Content.UseCases.Newsroom;
using soft.square.net.WebApi.Modules.Content.UseCases.Units;
using soft.square.net.WebApi.Modules.Content.Web.Configurations;

namespace soft.square.net.WebApi.Modules.Content.Web;

/// <summary>
/// Contents module: presses, categories and Posts with the newsroom workflow of the auth design. Tenant data (schema
/// "content" in each tenant's database). Rights come from grants: standing ones (author, editor) from admins, shift
/// ones (accept, assign, transfer, return, review, publish) from the shifts module's rota, so they hold only while the
/// shift runs. Posts are filed in categories of their press and, by the workflow, in an Organization unit. Each content is
/// a work item (<c>content:content:{id}</c>, state = its stage). The module publishes the <c>content.*</c> events of
/// <c>Content.Contracts</c> (<c>ContentEventTypes</c>: every feed row, post-created, the post's categories and unit, the
/// work items, validation failures) and follows <c>shifts.section-moved.v1</c>, <c>org.unit-*.v1</c> and NewsRoom's project
/// events. Its own clock publishes due posts and hands back reviews whose reviewer lost the review right.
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
            ["Content:Newsroom:WorkflowOwnsAssignment"] = "false", ["Content:Newsroom:ReviewHandoverGrace"] = "00:10:00",
            ["Content:ClockInterval"] = "00:00:15" },
        Permissions = ContentPermissions.All,
        // For lists such as the platform's "My work": a content's page in the client, and when it needs no more work. The
        // states are the built-in pipeline's keys; a tenant's own pipeline with other keys has no closed state here.
        WorkItemTypes =
        [
            new(ContentWorkItems.Content) { PagePattern = "contents/items/{id}", ClosedStates = [ContentWorkItems.States.Accepted] }
        ],
        // content:post:{id}: a nudge for every new row of the post's feed (see PostLive).
        LiveTopics = [PostLive.Topic],
        // Integration events it follows: a Shifts section that moved to Organization, Organization's unit changes, and
        // NewsRoom's projects (which posts the newsroom workflow is working on).
        Subscriptions = [SectionMovedHandler.Type, OrgUnitEventsHandler.Pattern, .. NewsRoomProjectEventsHandler.Types]
    };

    public void ConfigureServices(IServiceCollection services, IConfiguration settings) => services.AddServiceConfigs(settings);
}
