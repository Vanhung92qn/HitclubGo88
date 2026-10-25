using Platform.GameHost.Games.House;
using Platform.Protocol.BauCua.Classic;

namespace Platform.GameHost.Games.BauCua.Classic;

internal static class BauCuaClassicServiceCollectionExtensions
{
    /// <summary>
    /// The classic Bầu Cua's socket path, <c>/ws/bc</c> — the client's BCWSURL, given by get-bid's <c>cardGameServer2</c>
    /// (Platform.Api, BuildGetBid: the same endpoint and server id; both change together).
    /// </summary>
    public const string Endpoint = "bc";

    /// <summary>
    /// Bầu Cua Classic (gid 12) in the game host (docs/THIET-KE-BAU-CUA.md §12): its store and history, the round as this host
    /// reads it, the bet writer, the round driver (a drain participant: it hands the round over when the host stops, never
    /// refunds it for that), its crowd and virtual table — under gid 12 (<see cref="BauCuaHosting.AddBauCuaVersion"/>) —, the
    /// narrator, its room commands, its house game, and its own path of house rooms only — ws_bc serves gid 12 and nothing
    /// else, never a card table or the card tables' lobby (docs/HOP-DONG-PHONG-NHA.md §4). Requires the realtime services
    /// (AddRealtimeEndpoints): the database door, the balances, the jitter. The game's switch (game-switch 12) decides whether
    /// rounds open, and whether a join is served.
    /// </summary>
    public static IServiceCollection AddBauCuaClassic(this IServiceCollection services, IConfiguration configuration) =>
        services
            // Its own parts under gid 12, the hosted services ahead of the narrator's.
            .AddBauCuaVersion(configuration, BauCuaClassicOptions.Production, BauCuaClassicOptions.BotsSection, BauCuaClassicOptions.ChatVoice)
            .AddSingleton<BauCuaClassicNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<BauCuaClassicNarrator>())
            .AddSingleton<BauCuaClassicBetCommand>()
            .AddSingleton<BauCuaClassicChatCommand>()
            .AddSingleton<IHouseRoomGame, BauCuaClassicGame>()
            .AddSingleton(new HousePath(Endpoint, new HashSet<long> { BauCuaClassicWire.GameId }, BauCuaClassicWire.ServerId));
}
