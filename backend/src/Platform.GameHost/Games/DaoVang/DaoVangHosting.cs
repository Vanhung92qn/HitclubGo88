using Games.DaoVang;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Infrastructure.Games.DaoVang;

namespace Platform.GameHost.Games.DaoVang;

/// <summary>
/// Đào Vàng on a game host: its store, the commands the zone table declares, the zones watching it, and the sweep that takes the
/// money of a session whose clock ran out (docs/cong/go88/HOP-DONG-DAO-VANG.md §4). No driver and no lease: nothing moves
/// between a player's own clicks, so every host serves every session.
/// </summary>
internal static class DaoVangHosting
{
    public static IServiceCollection AddDaoVang(this IServiceCollection services)
    {
        services.TryAddSingleton(new DaoVangOptions());
        services.TryAddSingleton(new DaoVangTimings());
        services.TryAddSingleton<IRandomSource, CryptoRandomSource>();
        services.TryAddSingleton<DaoVangSessionStore>();
        return services
            .AddSingleton<DaoVangNarrator>()
            .AddHostedService<DaoVangSweeper>()
            .AddSingleton<DaoVangCommands>();
    }
}
