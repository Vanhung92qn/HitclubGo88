using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Protocol.Live;
using static Platform.Protocol.Live.LiveGenerationBFrame;

namespace Platform.Protocol.XocDia.LiveSevenGates;

/// <summary>
/// Xóc Đĩa Live's gen-B version (gid 2306; the client's <c>vgmn_109</c>, its V1 page) on the generation-B Live socket
/// (docs/cong/go88/HOP-DONG-LIVE.md §3): its plugin, command numbers and gates. XDLM = T774/XDLiveMessage.ts, XDLWS =
/// T774/XDLiveWSRequestHandler.ts, the same in the Go88 sources and Hitclub's (T775).
/// </summary>
public static class XocDiaLiveSevenGatesWire
{
    /// <summary>XDLWS:18-20.</summary>
    public const string Plugin = "xocdia_live_gateway_plugin";

    /// <summary>SUBSCRIBLE (XDLM:2): the table's snapshot, asked when the game opens, when a maintenance ends and on focus (XDLWS:34-42).</summary>
    public const long Subscribe = 14000;

    /// <summary>UNSUBSCRIBLE (XDLM:3): the game closed (XDLWS:43-48). No answer.</summary>
    public const long Unsubscribe = 14001;

    /// <summary>ADD_BETTING (XDLM:4): <c>{b, sid, aid: 1, eid}</c> (XDLWS:24-33); answered with the same cmd.</summary>
    public const long Bet = 14002;

    /// <summary>START_BETTING (XDLM:7): a round opens.</summary>
    public const long StartBetting = 14005;

    /// <summary>END_GAME (XDLM:8): the round's coins.</summary>
    public const long EndGame = 14006;

    /// <summary>UPDATE_BETTING (XDLM:9): the gates' totals and the room's count, the same to every zone.</summary>
    public const long UpdateBetting = 14007;

    /// <summary>CHAT (XDLM:10): <c>{mgs}</c> up (XDLWS:52-58), the room's lines down.</summary>
    public const long Chat = 14008;

    /// <summary>
    /// REBET (XDLM:12): <c>{b: [{eid, v}], sid}</c> (XDLWS:59-66), the last round's bets again or twice them (T774/XDLiveController.ts:1135-1161).
    /// The page has no answer of its own for it: it reads the bet's (14002, :741-756).
    /// </summary>
    public const long Rebet = 14010;

    /// <summary>FETCH_JACKPOT_HISTORY (XDLM:13): the jackpot's pops (XDLWS:67-72).</summary>
    public const long JackpotHistory = 14011;

    /// <summary>JOIN_ROOM (XDLM:14): <c>{iM: false}</c> (XDLWS:73-79), sent with the snapshot (T774/XDLiveController.ts:383-384).</summary>
    public const long JoinRoom = 14012;

    /// <summary>LEAVE_ROOM (XDLM:15): <c>{iM: false}</c> (XDLWS:80-86). No answer.</summary>
    public const long LeaveRoom = 14013;

    /// <summary>GET_LIST_PLAYERS (XDLM:18): the room's players (XDLWS:95-100).</summary>
    public const long PlayerList = 14016;

    /// <summary>
    /// TIP_DEALER (XDLM:19): <c>{eIds: [{eId, q: 1}], sid, aid: 1, dN, dI}</c>, one gift of the tab (XDLWS:101-114; T774/XDLiveController.ts:392-394).
    /// The page reads no answer to it (:776-777): a tip shows as the room's tip line (14008, <c>c</c> 999).
    /// </summary>
    public const long Tip = 14017;

    /// <summary>UPDATE_BATCH_PLAYER_IN_ROOM (XDLM:22): the room's count alone (<c>tTU</c>; T774/XDLiveController.ts:768-771).</summary>
    public const long RoomCount = 606;

    /// <summary>
    /// UPDATE_BETTING_XD_LIVE: the game's maintenance, told to the lobby on the MINIGAME socket (G T642/MessageCardGameHandler.ts:288, H
    /// T643/…:286; read at G T589/MiniGameNode.ts:900-901, H :895-896).
    /// </summary>
    public const long LobbyIcon = 10004;

    /// <summary>The <c>gid</c> the lobby checks (GAME.XOCDIA_LIVESTREAM, MessageCardGameHandler.ts:111 in both sources).</summary>
    public const long LobbyGame = 10109;

    /// <summary>The gate 4 Đỏ, <c>eid</c> 0 (T774/TableCellLSHXocDiaLive.ts:95-111; lit for <c>d1</c> 0: T774/XDLiveController.ts:1043-1048).</summary>
    public const long FourRed = 0;

    /// <summary>The gate 3 Đỏ - 1 Trắng, <c>eid</c> 1.</summary>
    public const long ThreeRed = 1;

    /// <summary>The gate 2 Đỏ - 2 Trắng, <c>eid</c> 2.</summary>
    public const long DoublePair = 2;

    /// <summary>The gate 1 Đỏ - 3 Trắng, <c>eid</c> 3.</summary>
    public const long ThreeWhite = 3;

    /// <summary>The gate 4 Trắng, <c>eid</c> 4.</summary>
    public const long FourWhite = 4;

    /// <summary>The gate Chẵn, <c>eid</c> 5 (lit for an even <c>d1</c>: T774/XDLiveController.ts:1036-1042).</summary>
    public const long Even = 5;

    /// <summary>The gate Lẻ, <c>eid</c> 6.</summary>
    public const long Odd = 6;
}

/// <summary>
/// Its frames, each spelled as the V1 page reads it. X = T774/XDLiveController.ts of the Go88 sources. Every frame the page checks for a
/// maintenance (14000, 14005, 14006, 14007: X:718, 732, 739, 763) says <c>errC</c> (the lead's question 6; X:1850-1871). The coins are told
/// as the page reads them: <c>d1</c> the number of WHITE coins (measurement 1, docs/cong/THIET-KE-LIVE-DOI-B.md §7): the page lights the
/// gate <c>eid</c> <c>d1</c> and Chẵn or Lẻ by its parity, and keeps <c>4 − d1</c> on its road (X:1011-1049, 1420-1430).
/// </summary>
public sealed class XocDiaLiveSevenGatesFrames : ILiveGenerationBWire
{
    public static readonly XocDiaLiveSevenGatesFrames Instance = new();

    private XocDiaLiveSevenGatesFrames()
    {
    }

    public string Plugin => XocDiaLiveSevenGatesWire.Plugin;

    public long LobbyGame => XocDiaLiveSevenGatesWire.LobbyGame;

    public long SubscribeCommand => XocDiaLiveSevenGatesWire.Subscribe;

    public long UnsubscribeCommand => XocDiaLiveSevenGatesWire.Unsubscribe;

    public long BetCommand => XocDiaLiveSevenGatesWire.Bet;

    public long? RebetCommand => XocDiaLiveSevenGatesWire.Rebet;

    public long ChatCommand => XocDiaLiveSevenGatesWire.Chat;

    public long JackpotHistoryCommand => XocDiaLiveSevenGatesWire.JackpotHistory;

    public long JoinRoomCommand => XocDiaLiveSevenGatesWire.JoinRoom;

    public long LeaveRoomCommand => XocDiaLiveSevenGatesWire.LeaveRoom;

    public long? PlayerListCommand => XocDiaLiveSevenGatesWire.PlayerList;

    public long TipCommand => XocDiaLiveSevenGatesWire.Tip;

    /// <summary>
    /// 14000 of the game under maintenance: <c>errC</c> 10005 on a snapshot of nothing, in its whole shape — the page reads <c>htr</c> and
    /// <c>cH</c> before <c>errC</c> (X:677-718). <c>gS</c> 1: no round, nothing drawn behind the popup, whose OK leaves the game (X:1850-1860).
    /// </summary>
    public JsonArray Maintenance() =>
        Of(XocDiaLiveSevenGatesWire.Subscribe, new JsonObject
        {
            ["sid"] = Whole(0),
            ["gS"] = Whole(1),
            ["rmT"] = Whole(0),
            ["tFB"] = Whole(0),
            ["htr"] = new JsonArray(),
            ["bs"] = new JsonArray(),
            ["cH"] = new JsonArray(),
            ["dlN"] = "",
            ["tTU"] = Whole(0),
            ["errC"] = Whole(LiveGenerationBWire.Maintenance),
        });

    /// <summary>
    /// 14000, the table (X:677-721): <c>gS</c> 2 with <c>rmT</c> &gt; 0 counts down the bets, 2 with <c>rmT</c> 0 waits for the result (the page
    /// has no waiting phase of its own: X:678-688), 3 shows <c>d1</c> (X:690-706: no <c>wm</c> read there); <c>bs</c> <c>{eid, v, b}</c>, the
    /// player's own <c>b</c> (X:1872-1889); <c>htr</c> <c>{d1, sid}</c>; <c>cH</c> lines with <c>iB</c> 0, the ones shown (T774/
    /// ChatXDLiveController.ts:205-237; a tip's, <see cref="LiveGenerationBFrame.HistoryLine"/>); <c>tDC</c> the tip tab's gifts (X:714: the
    /// tab is on with it, off without — the maintenance snapshot has none); <c>tTU</c> the room's count, shown less one (X:1847-1849);
    /// <c>mLC</c>; <c>tJpV</c> the jackpot's pool, 0 while it is off (X:717 skips a 0).
    /// </summary>
    public JsonArray Table(LiveGenerationBTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var body = new JsonObject
        {
            ["sid"] = Whole(table.SessionId),
            ["gS"] = Whole(table.Phase == LiveGenerationBPhase.Result ? 3 : 2),
            ["rmT"] = Whole(table.RemainingMilliseconds),
            ["tFB"] = Whole(table.BettingMilliseconds),
            ["bs"] = new JsonArray([.. table.Gates.Select(gate => (JsonNode)new JsonObject
            {
                ["eid"] = Whole(gate.Eid),
                ["v"] = Whole(gate.Total),
                ["b"] = Whole(gate.Own),
            })]),
        };
        if (table.Result is { } result)
        {
            body["d1"] = Whole(result.Faces[0]);
        }

        body["htr"] = new JsonArray([.. table.History.Select(Road)]);
        body["dlN"] = table.DealerName;
        body["cH"] = new JsonArray([.. table.Chat.Select(line => (JsonNode)HistoryLineOf(line))]);
        body["tDC"] = LiveGenerationBGifts.Desk();
        body["tTU"] = Whole(table.Users);
        body["mLC"] = Whole(LiveGenerationBWire.MostChatLength);
        body["tJpV"] = Whole(table.Jackpot);
        body["errC"] = Whole(0);
        return Of(XocDiaLiveSevenGatesWire.Subscribe, body);
    }

    /// <summary>14005, a round opens (X:722-733): its window and what is left of it, in milliseconds.</summary>
    public JsonArray Start(long sessionId, long bettingMilliseconds, long remainingMilliseconds, string dealerName, bool closed) =>
        Of(XocDiaLiveSevenGatesWire.StartBetting, new JsonObject
        {
            ["sid"] = Whole(sessionId),
            ["tFB"] = Whole(bettingMilliseconds),
            ["rmTSed"] = Whole(remainingMilliseconds),
            ["dlN"] = dealerName,
            ["errC"] = Whole(ErrorCodeOf(closed)),
        });

    /// <summary>14007, the gates' totals to every zone (X:757-764, 1872-1889): <c>v</c> alone, never a player's own; the room's count.</summary>
    public JsonArray Totals(IReadOnlyList<LiveGenerationBGate> gates, long users, string dealerName, bool closed)
    {
        ArgumentNullException.ThrowIfNull(gates);
        return Of(XocDiaLiveSevenGatesWire.UpdateBetting, new JsonObject
        {
            ["bs"] = new JsonArray([.. gates.Select(gate => (JsonNode)new JsonObject { ["eid"] = Whole(gate.Eid), ["v"] = Whole(gate.Total) })]),
            ["tTU"] = Whole(users),
            ["dlN"] = dealerName,
            ["errC"] = Whole(ErrorCodeOf(closed)),
        });
    }

    /// <summary>14002, the player's own gates after its bet or rebet (X:741-756): <c>b</c> its total on the gate (the page adds what is new), <c>v</c> the gate's.</summary>
    public JsonArray Bet(IReadOnlyList<LiveGenerationBGate> held)
    {
        ArgumentNullException.ThrowIfNull(held);
        return Of(XocDiaLiveSevenGatesWire.Bet, new JsonObject
        {
            ["bs"] = new JsonArray([.. held.Select(gate => (JsonNode)new JsonObject { ["eid"] = Whole(gate.Eid), ["b"] = Whole(gate.Own), ["v"] = Whole(gate.Total) })]),
        });
    }

    /// <summary>
    /// 14006, the coins (X:734-740, 1011-1090): <c>d1</c> the white ones, <c>sid</c> the round on the page's road, <c>wm</c> what the zone's own
    /// player got back (0 for everyone else: the page pays nothing on it). The jackpot, read only with a <c>tJpV</c> above 0 (X:1065-1069):
    /// <c>iJp</c> with <c>jPEI</c>, the <c>eid</c> of the gate that popped — the page runs a light over the seven gates and stops it there
    /// (X:1983-1999: without it, or out of 0..6, it throws) —, then plays the pop up to <c>jpV</c>, the player's own share, and its meter to
    /// <c>tJpV</c>, the pool the pop left; without a pop, <c>tJpV</c> is where the meter runs to and no <c>jPEI</c> is sent.
    /// </summary>
    public JsonArray Finish(LiveGenerationBResult result, long won, LiveGenerationBJackpot jackpot, string dealerName, bool closed)
    {
        ArgumentNullException.ThrowIfNull(result);
        var body = new JsonObject
        {
            ["d1"] = Whole(result.Faces[0]),
            ["sid"] = Whole(result.SessionId),
            ["wm"] = Whole(won),
            ["jpV"] = Whole(jackpot.Share),
            ["tJpV"] = Whole(jackpot.Pool),
            ["iJp"] = jackpot.PoppedEid is not null,
        };
        if (jackpot.PoppedEid is { } popped)
        {
            body["jPEI"] = Whole(popped is >= XocDiaLiveSevenGatesWire.FourRed and <= XocDiaLiveSevenGatesWire.Odd
                ? popped
                : throw new ArgumentOutOfRangeException(nameof(jackpot), popped, "Not an eid of Xóc Đĩa Live."));
        }

        body["dlN"] = dealerName;
        body["errC"] = Whole(ErrorCodeOf(closed));
        return Of(XocDiaLiveSevenGatesWire.EndGame, body);
    }

    /// <summary>14008, a line of the room (X:629-676): as Tài Xỉu Live's — the page drops a line whose <c>tst</c> is the last one's.</summary>
    public JsonArray Chat(LiveGenerationBChatLine line) => ChatLine(XocDiaLiveSevenGatesWire.Chat, line);

    /// <summary>
    /// 14011, the jackpot's history; empty, the page says "Chưa có lịch sử nổ hũ" (X:765-767). Each pop: <c>sid</c>, <c>eid</c> 0..6,
    /// <c>tJpV</c> what popped, <c>us {u, jpV}</c>, <c>T</c> when, a text (T774/TableCellLSHXocDiaLive.ts:32-68). With them
    /// <c>jpPOIs[0]</c>, each gate's share of the pops listed in whole percents by its <c>eid</c>, adding up to 100: the popup reads it unasked
    /// (T774/PopupXDLiveLSHu.ts:13-22), so a list with pops never goes without it.
    /// </summary>
    public JsonArray JackpotHistory(IReadOnlyList<LiveGenerationBPop> pops)
    {
        ArgumentNullException.ThrowIfNull(pops);
        var body = new JsonObject
        {
            ["jpl"] = new JsonArray([.. pops.Select(pop => (JsonNode)new JsonObject
            {
                ["sid"] = Whole(pop.SessionId),
                ["eid"] = Whole(pop.Eid),
                ["tJpV"] = Whole(pop.Amount),
                ["us"] = new JsonArray([.. pop.Shares.Select(share => (JsonNode)new JsonObject { ["u"] = share.Name, ["jpV"] = Whole(share.Won) })]),
                ["T"] = pop.LocalTime.ToString(PopTimeFormat, CultureInfo.InvariantCulture),
            })]),
        };
        if (pops.Count > 0)
        {
            var percents = new JsonObject();
            foreach (var (eid, percent) in PopPercents(pops))
            {
                percents[eid.ToString(CultureInfo.InvariantCulture)] = Whole(percent);
            }

            body["jpPOIs"] = new JsonArray(percents);
        }

        return Of(XocDiaLiveSevenGatesWire.JackpotHistory, body);
    }

    /// <summary>Each gate's share of <paramref name="pops"/>, 0..6 in order, in whole percents adding up to 100: the largest remainders take the points the floors leave, ties the lower <c>eid</c>.</summary>
    private static IEnumerable<(long Eid, long Percent)> PopPercents(IReadOnlyList<LiveGenerationBPop> pops)
    {
        var shares = Enumerable.Range((int)XocDiaLiveSevenGatesWire.FourRed, 7)
            .Select(eid => (Eid: (long)eid, Hundredfold: 100L * pops.Count(pop => pop.Eid == eid)))
            .ToList();
        var left = 100 - shares.Sum(share => share.Hundredfold / pops.Count);
        var raised = shares.OrderByDescending(share => share.Hundredfold % pops.Count).ThenBy(share => share.Eid).Take((int)left).Select(share => share.Eid).ToHashSet();
        return shares.Select(share => (share.Eid, (share.Hundredfold / pops.Count) + (raised.Contains(share.Eid) ? 1 : 0)));
    }

    /// <summary>cmd 1, a refusal (T589/MiniGameNode.ts:943-968): <paramref name="code"/> and its words. Never 3006 or 3007: the page leaves the game on them (X:620-626).</summary>
    public JsonArray Refusal(long code, string words) => Of(LiveGenerationBWire.Error, new JsonObject { ["c"] = Whole(code), ["mgs"] = words });

    /// <summary>606, the room's count alone (X:768-771).</summary>
    public JsonArray? RoomCount(long users) => Of(XocDiaLiveSevenGatesWire.RoomCount, new JsonObject { ["tTU"] = Whole(users) });

    /// <summary>
    /// 14016, the room's players (X:772-775): <c>uid</c> the id as TEXT — the list compares it with <c>localeCompare</c> (T009/
    /// PopupUserBauCuaMoreNew.ts:66, 137) —, <c>a</c> "" (the page picks an avatar), <c>dn</c> the name, <c>m</c> 0: the list shows it as each
    /// one's money, and no player's balance or stake is told to another (the lead of the portals, 2026-12-14).
    /// </summary>
    public JsonArray? Players(IReadOnlyList<LiveGenerationBPlayer> players)
    {
        ArgumentNullException.ThrowIfNull(players);
        return Of(XocDiaLiveSevenGatesWire.PlayerList, new JsonObject
        {
            ["ps"] = new JsonArray([.. players.Select(player => (JsonNode)new JsonObject
            {
                ["uid"] = player.PlayerId.ToString(CultureInfo.InvariantCulture),
                ["m"] = Whole(0),
                ["a"] = "",
                ["dn"] = player.Name,
            })]),
        });
    }

    /// <summary>
    /// 10004 to the lobby, <c>{gid, errC}</c>: all it reads — <c>errC</c> 10005 marks the game under maintenance, anything else ends it
    /// (T589/MiniGameNode.ts, G:900-901, H:895-896; T606/GameConfigManager.ts checkMaintenance). The time and the result are not read.
    /// </summary>
    public JsonArray Lobby(LiveGenerationBLobby lobby)
    {
        ArgumentNullException.ThrowIfNull(lobby);
        return Of(XocDiaLiveSevenGatesWire.LobbyIcon, new JsonObject
        {
            ["gid"] = Whole(XocDiaLiveSevenGatesWire.LobbyGame),
            ["errC"] = Whole(ErrorCodeOf(lobby.Closed)),
        });
    }

    /// <summary>A line of <c>cH</c> with <c>iB</c> 0: the history shows only those (T774/ChatXDLiveController.ts:206-207).</summary>
    private static JsonObject HistoryLineOf(LiveGenerationBChatLine line)
    {
        var item = HistoryLine(line);
        item["iB"] = Whole(0);
        return item;
    }

    private static JsonNode Road(LiveGenerationBResult coins) => new JsonObject { ["d1"] = Whole(coins.Faces[0]), ["sid"] = Whole(coins.SessionId) };
}
