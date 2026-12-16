namespace Platform.GameHost.Games.Live;

/// <summary>
/// The live games' own parts on the game host (docs/HUONG-DAN-VIET-GAME-LIVE.md §2), each added by its game lane — ONE line per game,
/// in gid order, the game itself living in its family's version folder. A line registers what the lane runs on the host: its game (a C5
/// table's <c>IC5LiveGame</c>, Volta's routes) and what it needs beside it. Its rules go in LiveRulesCatalog beside it: a C5 game without
/// them stops the host at startup (C5LiveHosting.Games), and a game of either kind without them opens no round.
/// </summary>
internal static class LiveGameCatalog
{
    /// <summary>The games' registrations, in gid order.</summary>
    private static readonly Action<IServiceCollection>[] Games =
    [
        // The game lanes add their game here, e.g.
        // services => services.AddSingleton<IC5LiveGame, RongHo.Live.RongHoC5Game>(),
        services => RongHo.Live.RongHoLiveHosting.AddRongHoLive(services),
        services => BauCua.Live.BauCuaLiveHosting.AddBauCuaLive(services),
        services => XocDia.C5Live.XocDiaC5LiveHosting.AddXocDiaC5Live(services),
        services => Sicbo.Live.SicboLiveHosting.AddSicboLive(services),
        services => Baccarat.Live.BaccaratLiveHosting.AddBaccaratLive(services),
        services => TaiXiu.C5Jackpot.TaiXiuC5JackpotHosting.AddTaiXiuC5Jackpot(services),
        services => Baccarat.LongBao.BaccaratLongBaoHosting.AddBaccaratLongBao(services),
        services => Volta.Classic.VoltaClassicHosting.AddVoltaClassic(services),
        services => Roulette.Live.RouletteLiveHosting.AddRouletteLive(services),
    ];

    /// <summary>Registers every game listed: called by <see cref="LiveHosting.AddLiveMoney"/>, so a lane never touches Program.cs.</summary>
    public static IServiceCollection AddLiveGames(this IServiceCollection services)
    {
        foreach (var register in Games)
        {
            register(services);
        }

        return services;
    }
}
