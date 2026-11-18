namespace Platform.GameHost.Games.Live;

/// <summary>
/// The nine live games' own parts on the game host (docs/HUONG-DAN-VIET-GAME-LIVE.md §2), each added by its game lane — ONE line per
/// game, in gid order, the game itself living in its family's version folder. A line registers what the lane runs on the host: its game
/// (a Sunwin page's <c>IDualGame</c>, a C5 table's <c>IC5LiveGame</c>) and what it needs beside it — its narrator as a hosted service, so
/// the host starts and stops it (it is stopped before the services it uses are let go). Its rules go in LiveRulesCatalog beside it: a C5
/// game without them stops the host at startup (C5LiveHosting.Games), and a game of either kind without them opens no round.
/// </summary>
internal static class LiveGameCatalog
{
    /// <summary>The games' registrations, in gid order.</summary>
    private static readonly Action<IServiceCollection>[] Games =
    [
        // The game lanes add their game here, e.g.
        // services => services.AddSingleton<IDualGame, TaiXiu.Live.TaiXiuLiveGame>().AddHostedService<TaiXiu.Live.TaiXiuLiveNarrator>(),
        // services => services.AddSingleton<IC5LiveGame, RongHo.Live.RongHoC5Game>(),
        services => RongHo.Live.RongHoLiveHosting.AddRongHoLive(services),
        services => BauCua.Live.BauCuaLiveHosting.AddBauCuaLive(services),
        services => XocDia.Live.XocDiaLiveHosting.AddXocDiaLive(services),
        services => TaiXiu.Live.TaiXiuLiveHosting.AddTaiXiuLive(services),
        services => XocDia.C5Live.XocDiaC5LiveHosting.AddXocDiaC5Live(services),
        services => Sicbo.Live.SicboLiveHosting.AddSicboLive(services),
        services => Baccarat.Live.BaccaratLiveHosting.AddBaccaratLive(services),
        services => TaiXiu.C5Jackpot.TaiXiuC5JackpotHosting.AddTaiXiuC5Jackpot(services),
        services => Baccarat.LongBao.BaccaratLongBaoHosting.AddBaccaratLongBao(services),
        services => XocDia.C5Jackpot.XocDiaC5JackpotHosting.AddXocDiaC5Jackpot(services),
        services => Volta.Classic.VoltaClassicHosting.AddVoltaClassic(services),
        services => Volta.Balance.VoltaBalanceHosting.AddVoltaBalance(services),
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
