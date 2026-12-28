using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Infrastructure.Games;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The rooms of the lobby's "Livestream" tile (<c>lcvv_10011</c>, docs/cong/THIET-KE-SANH-DOI-B.md §6): what the scene LiveStream GETs
/// from the profile's <c>server_vg.live_casino.list</c> as it opens (T585/LiveStreamRoom.ts fetchLobbyData :94-113, the same file in both
/// clients). The real sites list other studios' tables there; this portal's are its own ten Live tables, which the scene opens by itself.
/// <list type="bullet">
/// <item><c>{"status":"OK","data":[…]}</c>, or the scene shows <c>message</c> with a button that asks again (:101-105): what a failure of the
/// host's sends here, as everywhere on this wire.</item>
/// <item>Every room is listed, open or not (as every tile of the lobby is, rule C7b): one whose switch is closed is under maintenance, and a
/// tap says so (T585/RoomItem.ts:186).</item>
/// <item>No session is asked for: the client sends its own when it has one (X-TOKEN), and the answer is the same for everybody.</item>
/// </list>
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>The profile's <c>server_vg.live_casino.list</c>.</summary>
    public const string LiveCasinoListPath = "/api/live-casino/list";

    private static void AddLiveCasino(IServiceCollection services) => services.TryAddSingleton<GameSwitchStore>();

    private static async Task<object> LiveCasinoAsync(HttpContext http, CancellationToken ct)
    {
        var open = await http.RequestServices.GetRequiredService<GameSwitchStore>().OpenAmongAsync(SimmsJsonLiveCasino.GameIds, ct);
        return new LiveCasinoReply(Ok, OkCode, "", SimmsJsonLiveCasino.RoomsOf(open));
    }
}

/// <summary>The ten Live tables of a portal as the scene LiveStream draws and opens them.</summary>
internal static class SimmsJsonLiveCasino
{
    /// <summary>
    /// The two makers whose rooms the scene opens itself (PROVIDER.INHOUSE and TECHPLAY, RoomItem.ts:18-35, :187-202): it looks the room's id up
    /// in the lobby's own tiles and loads that tile's scene. A room of any other asks <c>live_casino.launch</c> for a page of its studio's.
    /// The scene has a button for Techplay's rooms and none for the house's: those are under "all".
    /// </summary>
    private const string House = "inhouse";
    private const string Techplay = "Techplay";

    // The scene's tabs, by the word each button hands it (LiveStream.fire, onClickTabCategory); "hot" is is_hot's.
    private const string Baccarat = "baccarat";
    private const string Roulette = "roulette";
    private const string Sicbo = "sicbo";
    private const string Other = "other";

    // GAME_STATUS of RoomItem.ts:36-40: 1 opens, 2 says "Game đang bảo trì, vui lòng thử lại sau!".
    private const int Active = 1;
    private const int Maintenance = 2;

    /// <summary>
    /// The rooms in the scene's order: the two of the house, whose jackpot and dealer HITCLUB's tables give, then Techplay's in the order the
    /// lobby adds them (SimmsJsonLobby.Tables). Hot: the three the real sites' <c>gameHot</c> tab holds. Three dice are the "sicbo" tab's.
    /// Icons: frames of the scene's own two atlases (<c>subgames/livestream/_atlas/liveCasino.plist</c>, <c>prag_ezg.plist</c>, the same in
    /// both clients), but two tables' the atlases have none for — a path, which the scene loads and fits to the room (:92-125): Xóc Đĩa
    /// BigWin's is the lobby atlas's own square card, Tài Xỉu Jackpot's one made of the game's pictures.
    /// </summary>
    private static readonly (short GameId, string TileId, string Provider, string Group, string Name, string Icon, bool Hot)[] Rooms =
    [
        (2305, "qs_txgo-101", House, Sicbo, "Tài Xỉu Live", "inhouse_tx_live", true),
        (2306, "qs_xocdia-102", House, Other, "Xóc Đĩa Live", "inhouse_xd_live", true),
        (321, SimmsJsonLobby.PageIdOf(321), Techplay, Other, "Xóc Đĩa BigWin", SimmsJsonBanner.PathOf("room_xocdia_bigwin.png"), false),
        (327, SimmsJsonLobby.PageIdOf(327), Techplay, Sicbo, "Tài Xỉu Jackpot", SimmsJsonBanner.PathOf("room_taixiu_jackpot.png"), false),
        (323, SimmsJsonLobby.PageIdOf(323), Techplay, Other, "Bầu Cua Live", "tp_bc_live", false),
        (320, SimmsJsonLobby.PageIdOf(320), Techplay, Other, "Rồng Hổ Live", "tp_rh_live", false),
        (324, SimmsJsonLobby.PageIdOf(324), Techplay, Baccarat, "Baccarat BigWin", "tp_bcrBW_live", false),
        (328, SimmsJsonLobby.PageIdOf(328), Techplay, Baccarat, "Baccarat Long Bảo", "tp_bcrLB_live", true),
        (322, SimmsJsonLobby.PageIdOf(322), Techplay, Sicbo, "Sicbo BigWin", "tp_sicboBW_live", false),
        (435, SimmsJsonLobby.PageIdOf(435), Techplay, Roulette, "Roulette", "tp_roulette_live", false),
    ];

    /// <summary>The rooms' games: what their switches are read by.</summary>
    public static IReadOnlyList<short> GameIds { get; } = [.. Rooms.Select(room => room.GameId)];

    /// <param name="open">The games whose switch is open now.</param>
    public static IReadOnlyList<LiveCasinoRoom> RoomsOf(IReadOnlySet<short> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        return
        [
            .. Rooms.Select((room, at) => new LiveCasinoRoom(
                room.TileId, room.Provider, room.Group, room.Name, room.Icon, room.Hot, at + 1, open.Contains(room.GameId) ? Active : Maintenance)),
        ];
    }
}
