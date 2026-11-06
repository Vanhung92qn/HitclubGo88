using System.Text.Json.Nodes;

namespace Platform.Protocol.BanCa;

/// <summary>A player as the lobby's 1001 shows them (docs/HOP-DONG-BAN-CA.md §3.2).</summary>
/// <param name="Avatar">"avatar_NN", NN 01..20: the frame of that name (CC/r001/utils2.ts:245-275), the lobby's own avatar.</param>
/// <param name="Wallet">The main balance, in coins: the lobby's label shows it as is.</param>
public sealed record BanCaLobbyPlayer(long PlayerId, string Name, string Avatar, long Wallet);

/// <summary>
/// Bắn Cá's frames, each spelled as the client reads it (docs/HOP-DONG-BAN-CA.md). A frame is <c>{requestId, content}</c>:
/// <c>requestId</c> an integer (the client compares 3999, 3000, 2019 with <c>===</c>, gfNetworkSocket.ts:130-138), <c>content</c>
/// a map — 1007's an array. Down, the client renames every key through gfNetworkKeyMap (<c>map[k] || k</c>,
/// gfNetworkParser.ts:84-97): these builders send the short keys. Never a nil money field, never an ext type, never
/// <c>cpm</c>/<c>pek</c> (they switch the client to XOR, gfNetworkSocket.ts:109-145). Numbers are integers within ±(2^53 − 1).
/// </summary>
public static class BanCaFrames
{
    /// <summary>What the info popup's "Hũ Rồng" page shows, six labels (F/r002/ValuePageInfo1993.ts:26-31): 0 until the dragon room.</summary>
    public static readonly IReadOnlyList<long> NoDragonJackpots = [0, 0, 0, 0, 0, 0];

    /// <summary>
    /// The lobby's jackpot labels before the jackpots exist (docs §3.3): one entry per room, 3 and 4 above all — a 2033 in room
    /// 4 reads its own entry unguarded (F/r002/DataStore1993.ts:51-56).
    /// </summary>
    public static readonly IReadOnlyList<(int Kind, long Amount)> NoJackpots = [(1, 0), (3, 0), (4, 0)];

    /// <summary>3999: the pong — any frame with that id (CC/r056/gfNetworkParser.ts:26-33).</summary>
    public static JsonObject Pong() => Frame(BanCaWire.Ping, new JsonObject());

    /// <summary>3000 <c>{code}</c>: the client closes and never comes back (gfNetworkSocket.ts:191-210); the raw key <c>code</c>.</summary>
    public static JsonObject Kick(int code) => Frame(BanCaWire.Kick, new JsonObject { ["code"] = Int(code) });

    /// <summary>2019: sent away for doing nothing — popup 207, back to the lobby (gfNetworkSocket.ts:138,224-227).</summary>
    public static JsonObject SentAwayIdle() => Frame(BanCaWire.GameIdle, new JsonObject());

    /// <summary>1002 <c>{code}</c>: a refusal the lobby shows as a popup with its own words (docs §14).</summary>
    public static JsonObject SystemMessage(int code) => Frame(BanCaWire.SystemMessage, new JsonObject { ["code"] = Int(code) });

    /// <summary>
    /// 1001, the answer to every 1031 (docs §3.1–§3.2; CC/r044/gfMainController.ts:259-267): every key is copied into the client's
    /// <c>selfInfo</c>. <c>nn</c> a string (<c>.slice</c>, CC/r057/gfUtilities.ts:170-175), <c>wl</c> a number (F/r005/LobbyLayer1993.ts:
    /// 168-170), <c>toc</c> "VND" (else popup 107 without words, gfMainController.ts:588-601), <c>iuig</c> false (true waits for a
    /// 1006 the server never pushes).
    /// </summary>
    public static JsonObject LobbyLogin(BanCaLobbyPlayer player, long serverTime, IReadOnlyList<long> betConfig, IReadOnlyList<long> dragonJackpots)
    {
        ArgumentNullException.ThrowIfNull(player);
        return Frame(BanCaWire.LobbyLogin, new JsonObject
        {
            ["st"] = Int(serverTime),
            ["nn"] = player.Name,
            ["wl"] = Int(player.Wallet),
            ["av"] = player.Avatar,
            ["uid"] = Int(player.PlayerId),
            ["toc"] = "VND",
            ["cr"] = Int(1),
            ["jpif"] = Ints(dragonJackpots),
            ["iuig"] = false,
            ["bc"] = Ints(betConfig),
        });
    }

    /// <summary>
    /// 1005, the answer to the app shown again in the lobby (CC/r054/gfLobbyLayer.ts:95-97): <c>wl</c> required, with <c>toc</c>,
    /// <c>cr</c> and <c>jpif</c> as in 1001.
    /// </summary>
    public static JsonObject LobbyResume(long wallet, IReadOnlyList<long> dragonJackpots) =>
        Frame(BanCaWire.LobbyResume, new JsonObject
        {
            ["wl"] = Int(wallet),
            ["toc"] = "VND",
            ["cr"] = Int(1),
            ["jpif"] = Ints(dragonJackpots),
        });

    /// <summary>1007: an ARRAY of <c>{kind, am}</c> (F/r002/MainController1993.ts:88-93; F/r005/LobbyLayer1993.ts:135-146).</summary>
    public static JsonObject LobbyJackpots(IReadOnlyList<(int Kind, long Amount)> jackpots)
    {
        ArgumentNullException.ThrowIfNull(jackpots);
        var list = new JsonArray();
        foreach (var (kind, amount) in jackpots)
        {
            list.Add(new JsonObject { ["kind"] = Int(kind), ["am"] = Int(amount) });
        }

        return new JsonObject { ["requestId"] = Int(BanCaWire.LobbyJackpot), ["content"] = list };
    }

    /// <summary>
    /// 1006 <c>{url, tok, kind}</c> (CC/r055/gfBaseConfig.ts:330-333; CC/r044/gfMainController.ts:269-281): the client loads the room,
    /// closes the lobby socket and opens <c>url</c> with <c>tok</c> as its subprotocol, as is.
    /// </summary>
    public static JsonObject RoomInfo(string url, string ticket, int kind) =>
        Frame(BanCaWire.LobbyRoomInfo, new JsonObject { ["url"] = url, ["tok"] = ticket, ["kind"] = Int(kind) });

    private static JsonObject Frame(int requestId, JsonObject content) => new() { ["requestId"] = Int(requestId), ["content"] = content };

    private static JsonArray Ints(IReadOnlyList<long> values)
    {
        var list = new JsonArray();
        foreach (var value in values)
        {
            list.Add(Int(value));
        }

        return list;
    }

    private static JsonValue Int(long value) => JsonValue.Create(value);
}
