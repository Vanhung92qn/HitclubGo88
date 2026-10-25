using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Cluster;

namespace Platform.Infrastructure.Cluster;

public static class ClusterServiceCollectionExtensions
{
    /// <summary>
    /// <see cref="IClusterBus"/> on PostgreSQL, one per process, sending and (once something subscribes) listening.
    /// Requires <c>AddPlatformDatabase</c>. Costs nothing in a process that neither publishes nor subscribes.
    /// </summary>
    public static IServiceCollection AddPlatformClusterBus(this IServiceCollection services)
    {
        // The bus's meter (PostgresClusterBus.MeterName) comes from the host's IMeterFactory.
        services.AddMetrics();
        services.AddSingleton<PostgresClusterBus>();
        services.AddSingleton<IClusterBus>(provider => provider.GetRequiredService<PostgresClusterBus>());
        services.AddHostedService(provider => provider.GetRequiredService<PostgresClusterBus>());
        return services;
    }
}
