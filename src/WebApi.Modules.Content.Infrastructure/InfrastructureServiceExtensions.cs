using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Clock;
using soft.square.net.WebApi.Modules.Content.UseCases.Newsroom;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds;
using soft.square.net.WebApi.Modules.Content.UseCases.Units;
using soft.square.net.WebApi.Modules.Content.UseCases.Validation;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure;

public static class InfrastructureServiceExtensions
{
    /// <summary>
    /// The module's data access, in the module's own container: the tenant DbContext, and through it
    /// <c>IRepository&lt;T&gt;</c> / <c>IReadRepository&lt;T&gt;</c> for every aggregate root (Post, Press, Category) and the
    /// domain event dispatcher. The connection comes from the tenant, so there is no connection string here. Also the
    /// post kinds (<see cref="IPostKindCatalog"/>), read from DynamicFields through the gateway, and the Organization units
    /// (<see cref="IUnitLookup"/>), read from Organization's local directory through the gateway, and what the post render
    /// needs from DynamicFields, Storage, Keywords and Taxonomies (<see cref="RenderGateway"/>). Integration events: the
    /// outbox (<c>content.*</c>) and the inbox with the handlers of <c>shifts.section-moved.v1</c> and <c>org.unit-*.v1</c>
    /// and Module.Seo's <c>seo.policy-changed.v1</c> (the same patterns are the manifest's Subscriptions).
    /// </summary>
    public static IServiceCollection AddInfrastructureServices(this IServiceCollection services)
    {
        // Before AddTenantDbContext: the squashed chain's history becomes the baseline's before the migrations run.
        services.AddSingleton<ITenantInitializer, SquashedMigrations>();
        services.AddTenantDbContext<ContentDbContext>();
        // After AddTenantDbContext: tenant initializers run in registration order, so the schema is migrated first.
        services.AddSingleton<ITenantInitializer, ContentBackfill>();
        services.AddScoped<IContentStore, ContentStore>();
        services.AddIntegrationEvents<ContentDbContext>(o => o.Source = "content");
        services.AddIntegrationHandler<SectionMovedHandler>(SectionMovedHandler.Type);
        services.AddIntegrationHandler<OrgUnitEventsHandler>(OrgUnitEventsHandler.Pattern);
        services.AddIntegrationHandler<soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render.DisplayPublishedHandler>(
            soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render.DisplayPublishedHandler.Type);
        services.AddIntegrationHandler<soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render.SeoPolicyChangedHandler>(
            soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render.SeoPolicyChangedHandler.Type);
        // MD3: a withdrawn file leaves the live posts; a reinstated one is offered back.
        services.AddIntegrationHandler<soft.square.net.WebApi.Modules.Content.UseCases.Withdrawals.FileWithdrawnHandler>(
            soft.square.net.WebApi.Modules.Content.UseCases.Withdrawals.FileWithdrawnHandler.Type);
        services.AddIntegrationHandler<soft.square.net.WebApi.Modules.Content.UseCases.Withdrawals.FileReinstatedHandler>(
            soft.square.net.WebApi.Modules.Content.UseCases.Withdrawals.FileReinstatedHandler.Type);
        foreach (var type in NewsRoomProjectEventsHandler.Types)
            services.AddIntegrationHandler<NewsRoomProjectEventsHandler>(type);
        foreach (var type in soft.square.net.WebApi.Modules.Content.UseCases.Shifts.ShiftLockReleaseHandler.Types)
            services.AddIntegrationHandler<soft.square.net.WebApi.Modules.Content.UseCases.Shifts.ShiftLockReleaseHandler>(type);

        // The module's clock (a hosted service of this container). Its tenants are registered last: migrated and backfilled.
        services.AddSingleton<ContentClockTenants>();
        services.AddSingleton<ITenantInitializer>(sp => sp.GetRequiredService<ContentClockTenants>());
        services.AddSingleton<IContentClockLock, TenantDatabaseClockLock>();
        services.AddSingleton<ContentClock>();
        services.AddHostedService(sp => sp.GetRequiredService<ContentClock>());

        // The post kinds, from DynamicFields over HTTP (cached per tenant and caller in the module's own cache).
        services.AddHttpContextAccessor();
        services.AddSingleton<IMemoryCache>(_ => new MemoryCache(new MemoryCacheOptions { SizeLimit = 1024 }));
        services.AddHttpClient<IPostKindCatalog, DynamicFieldsPostKinds>(client => client.Timeout = TimeSpan.FromSeconds(10));
        // DynamicFields' content checks (validate-node, validate) before review, acceptance and publication.
        services.AddHttpClient<IContentValidator, DynamicFieldsContentValidator>(client => client.Timeout = TimeSpan.FromSeconds(10));
        // The units, from Organization over HTTP (cached per tenant and caller too).
        services.AddHttpClient(OrganizationUnitLookup.ClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
        services.AddScoped<IUnitLookup, OrganizationUnitLookup>();
        // The post render's host: DynamicFields' fields and displays, Storage's images, Keywords' and Taxonomies' names,
        // through the gateway as the caller (or Content's service client for an anonymous reader).
        services.AddHttpClient(RenderGateway.ClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
        services.AddHttpClient(nameof(RenderServiceToken), client => client.Timeout = TimeSpan.FromSeconds(10));
        services.AddSingleton<RenderServiceToken>();
        services.AddScoped<RenderGateway>();
        services.AddScoped<ValidationFiles>();
        // MD2: a publication pins its files (versions, Media's texts) and holds them in Storage.
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Contents.IAssetPinningPorts, GatewayAssetPinning>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Contents.AssetPinning>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Withdrawals.IWithdrawalPorts, GatewayWithdrawals>();
        services.AddScoped<soft.square.net.DynamicFields.Rendering.Catalog.IRenderCatalogSource, GatewayRenderCatalogSource>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished.IPublishedFields, GatewayPublishedFields>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render.IRenderLookups, GatewayRenderLookups>();
        // The tenant's AMP setting: Module.Seo's publication profile (its site settings), kept for every request.
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render.ISeoSiteSettingsSource, GatewaySeoSiteSettings>();
        services.AddSingleton<soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render.TenantAmpCache>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render.TenantAmp>();
        // The public post's keyword-link data: Keywords' concepts and Module.Seo's linking settings, through the same gateway.
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished.IPostConceptSource, GatewayPostConcepts>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished.IKeywordLinkingSource, GatewayKeywordLinking>();
        // The public lists: their index in the tenant's database, and the terms and concepts they are about.
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Posts.Lists.IPostListings, Data.PostListingStore>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Posts.Lists.IListSubjects, GatewayListSubjects>();
        // The body migration (POST /body-migration), on the tenant's database.
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Posts.Body.IBodyMigration, Data.TenantBodyMigration>();
        // Field-version migrations (proposal #22): the specs from DynamicFields, the runs on the tenant's database.
        services.AddHttpClient<IFieldVersionSource, DynamicFieldsFieldVersions>(client => client.Timeout = TimeSpan.FromSeconds(30));
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Fields.IFieldMigrations, Data.TenantFieldMigrations>();
        return services;
    }
}
