using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.GameHost.Games.Bots;

namespace Platform.GameHost.Games.Volta;

/// <summary>The Volta family's parts on the game host that every version shares, added once whichever versions register them.</summary>
internal static class VoltaHosting
{
    /// <summary>
    /// The bot parts (docs/THIET-KE-VOLTA.md §B.5.9): the crowd, the virtual table and top, the roster of names and the guests' chat — each a version
    /// serves by its own <see cref="VoltaBotOptions"/>, registered beside it.
    /// </summary>
    public static void AddBots(IServiceCollection services)
    {
        services.AddCrowdTimeline();
        services.TryAddSingleton<VoltaCrowd>();
        services.TryAddSingleton<VoltaVirtualTable>();
        services.TryAddSingleton<VoltaVirtualTop>();
        services.AddHostedService<VoltaCrowdRoster>();
        services.AddHostedService<VoltaBotChatter>();
    }
}
