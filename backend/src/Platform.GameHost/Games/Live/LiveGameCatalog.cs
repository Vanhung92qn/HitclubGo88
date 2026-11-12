using Platform.GameHost.Games.Dual;
using Platform.GameHost.Games.Live.C5;

namespace Platform.GameHost.Games.Live;

/// <summary>
/// The nine live games' own parts on the game host (docs/HUONG-DAN-VIET-GAME-LIVE.md §2), each added by its game lane — ONE line per
/// game, in gid order, the game itself living in its family's version folder. Its rules go in LiveRulesCatalog beside it: a C5 game without
/// them stops the host at startup (C5LiveHosting.Games), and a game of either kind without them opens no round.
/// </summary>
internal static class LiveGameCatalog
{
    /// <summary>The two Sunwin pages' games (305, 306): plugins of zone <c>Livestream</c>, served as Dual games are.</summary>
    private static readonly Func<IServiceProvider, IDualGame>[] SunwinGames =
    [
        // The game lanes add their game here, e.g. provider => ActivatorUtilities.CreateInstance<TaiXiu.Live.TaiXiuLiveGame>(provider),
    ];

    /// <summary>The seven C5 tables' games (320, 321, 322, 323, 324, 327, 329): served on the core's /ws/c5-live.</summary>
    private static readonly Func<IServiceProvider, IC5LiveGame>[] C5Games =
    [
        // The game lanes add their game here, in gid order, e.g. provider => ActivatorUtilities.CreateInstance<RongHo.Live.RongHoC5Game>(provider),
    ];

    /// <summary>Registers every game listed: called by <see cref="LiveHosting.AddLiveMoney"/>, so a lane never touches Program.cs.</summary>
    public static IServiceCollection AddLiveGames(this IServiceCollection services)
    {
        foreach (var game in SunwinGames)
        {
            services.AddSingleton(game);
        }

        foreach (var game in C5Games)
        {
            services.AddSingleton(game);
        }

        return services;
    }
}
