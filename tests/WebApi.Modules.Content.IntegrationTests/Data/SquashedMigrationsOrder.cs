using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Content.Infrastructure;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Data;

namespace soft.square.net.WebApi.Modules.Content.IntegrationTests.Data;

/// <summary>
/// The tenant initializers run in registration order: the squashed history is rewritten (<see cref="SquashedMigrations"/>)
/// before the platform's migration initializer looks for pending migrations, which would otherwise run the baseline over a
/// pre-squash tenant's tables. (The rewrite itself is checked on the four engines by the migration tests.)
/// </summary>
public sealed class SquashedMigrationsOrder
{
    [Fact]
    public void RewritesTheHistoryBeforeTheMigrationsRun()
    {
        var services = new ServiceCollection();
        services.AddInfrastructureServices();

        var initializers = services.Where(d => d.ServiceType == typeof(ITenantInitializer))
            .Select(d => d.ImplementationType?.Name ?? "(factory)").ToList();
        initializers[0].ShouldBe(nameof(SquashedMigrations));
        initializers[1].ShouldStartWith("TenantMigrationInitializer");
    }
}
