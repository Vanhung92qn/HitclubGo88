using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Games.Volta;

namespace Platform.GameHost.Games.Volta.Classic;

/// <summary>
/// Volta 313 on the game host (docs/THIET-KE-VOLTA.md §B.5.6): its routes (mapped by the core, <see cref="ILiveRoutes"/>), the board its pages
/// are told from, and the display store the board reads. Its rules are in LiveRulesCatalog; its one line is in LiveGameCatalog.
/// </summary>
internal static class VoltaClassicHosting
{
    public static IServiceCollection AddVoltaClassic(IServiceCollection services)
    {
        services.TryAddSingleton<VoltaMatchStore>();
        services.AddSingleton(new VoltaBoardGame(VoltaClassicRoutesGame));
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(VoltaBoard)))
        {
            // One board for every Volta version of the host (it reads each game registered), started and stopped by the host.
            services.AddSingleton<VoltaBoard>();
            services.AddHostedService(provider => provider.GetRequiredService<VoltaBoard>());
        }

        return services.AddSingleton<ILiveRoutes, VoltaClassicRoutes>();
    }

    private const short VoltaClassicRoutesGame = global::Games.Volta.Classic.VoltaClassicRules.Id;
}
