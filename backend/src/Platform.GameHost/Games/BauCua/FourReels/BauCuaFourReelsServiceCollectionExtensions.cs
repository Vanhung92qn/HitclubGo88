using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.House;

namespace Platform.GameHost.Games.BauCua.FourReels;

internal static class BauCuaFourReelsServiceCollectionExtensions
{
    /// <summary>
    /// The generation-B Bầu Cua (2012; docs/cong/go88/HOP-DONG-BAU-CUA.md) in the game host: its store and history — four reels —,
    /// the round as this host reads it, the bet writer, the round driver (a drain participant), the jackpot — under gid 2012
    /// (<see cref="BauCuaHosting.AddBauCuaVersion"/>) —, the narrator, its room commands and its house game. No path of its own:
    /// the client reaches its room on the card socket. Requires the realtime services (AddRealtimeEndpoints): the database door,
    /// the balances, the jitter. The game's switch (game-switch 2012, closed by V640) decides whether rounds open, and whether a
    /// join is served.
    /// </summary>
    public static IServiceCollection AddBauCuaFourReels(this IServiceCollection services, IConfiguration configuration) =>
        services
            // Its own parts under gid 2012, the hosted services ahead of the narrator's.
            .AddBauCuaVersion(configuration, BauCuaFourReelsOptions.Production, BauCuaFourReelsOptions.BotsSection, BauCuaFourReelsOptions.ChatVoice)
            .AddVirtualTablesShown()
            .AddSingleton(provider =>
            {
                var narrator = ActivatorUtilities.CreateInstance<BauCuaFourReelsNarrator>(provider);
                // One room: its key is ''. What its guests hold, for the admin page.
                provider.GetRequiredService<VirtualTablesShown>().Track(BauCuaFourReelsOptions.GameId, string.Empty, narrator.VirtualShown);
                return narrator;
            })
            .AddHostedService(provider => provider.GetRequiredService<BauCuaFourReelsNarrator>())
            .AddSingleton<BauCuaFourReelsBetCommand>()
            .AddSingleton<BauCuaFourReelsRebetCommand>()
            .AddSingleton<BauCuaFourReelsChatCommand>()
            .AddSingleton<BauCuaFourReelsJackpotHistoryCommand>()
            .AddSingleton<IHouseRoomGame, BauCuaFourReelsGame>();
}
