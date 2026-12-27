using System.Globalization;
using System.Text.Json.Nodes;

namespace Platform.Protocol.Live;

/// <summary>One gate as a frame tells it: its <c>eid</c>, the player's own on it (<c>b</c>), its bettors (<c>bc</c>) and its total (<c>v</c>).</summary>
public sealed record LiveGenerationBGate(long Eid, long Own, long Bettors, long Total);

/// <summary>
/// A round's result as the wire spells it, with its <c>sid</c>: Tài Xỉu Live's three dice (<c>d1</c>, <c>d2</c>, <c>d3</c>), Xóc Đĩa Live's
/// one face count (<c>d1</c>, the WHITE coins).
/// </summary>
public sealed record LiveGenerationBResult(IReadOnlyList<int> Faces, long SessionId);

/// <summary>
/// A chat line as the pages read it: its writer (none for a red line), its words, its stamp (<c>tst</c>, none for a red line) and kind
/// (<c>c</c>); a tip's line (<see cref="LiveGenerationBWire.TipLine"/>) its <see cref="Tip"/>, its writer the tipper.
/// </summary>
public sealed record LiveGenerationBChatLine(string? Name, string Text, long? Stamp, long Kind, LiveGenerationBTip? Tip = null);

/// <summary>What a tip's line shows: the gift (<c>iId</c>) and the dealer it went to (<c>dlN</c>), the name already fit for the page's rich text.</summary>
public sealed record LiveGenerationBTip(long GiftId, string DealerName);

/// <summary>A player of the room as the player list shows it (<c>ps</c>): the id the page compares as text, and the name shown.</summary>
public sealed record LiveGenerationBPlayer(long PlayerId, string Name);

/// <summary>
/// The game's jackpot as END_GAME tells it (<c>tJpV</c>, <c>iJp</c>, <c>jpV</c>; docs/THIET-KE-HU.md §13.10): the pool once the round is in it
/// — its seed again after a pop, the page counting there once it has shown the pop —, the gate the round popped it on, and the zone's own
/// player's share.
/// </summary>
/// <param name="Pool">The pool the page's meter shows from now on; 0 while the jackpot is off or was never read.</param>
/// <param name="PoppedEid">The <c>eid</c> of the gate that popped; null for a round that popped nothing.</param>
/// <param name="Share">What the zone's own player took of the pop, 0 for everyone else: only ever told to that player.</param>
public readonly record struct LiveGenerationBJackpot(long Pool, long? PoppedEid = null, long Share = 0);

/// <summary>One name a pop was shared to, as the history lists it (<c>us</c>): its name, its share and its stake on the gate.</summary>
public sealed record LiveGenerationBPopShare(string Name, long Won, long Staked);

/// <summary>A pop of the game's jackpot as its history lists it (<c>jpl</c>): the Dealer's round, the gate's <c>eid</c>, the pool that popped, when, and its largest shares.</summary>
/// <param name="Time">When it popped, a text the pages print as it is: <see cref="LiveGenerationBFrame.PopTimeOf"/>, or the source's own.</param>
public sealed record LiveGenerationBPop(long SessionId, long Eid, long Amount, string Time, IReadOnlyList<LiveGenerationBPopShare> Shares);

/// <summary>Where the table stands, as each game's wire spells it in <c>gS</c>.</summary>
public enum LiveGenerationBPhase
{
    /// <summary>No round takes bets and no result is out: ours closed, waiting for the Dealer's result, or no round at all.</summary>
    Waiting,

    /// <summary>Ours takes bets, before its close.</summary>
    Betting,

    /// <summary>The newest round's result is out.</summary>
    Result,
}

/// <summary>
/// The table as a snapshot (15000 / 14000) shows it: times in milliseconds; the road oldest first, the round of a result its last; every
/// gate in the wire's order.
/// </summary>
/// <param name="Result">The result of a <see cref="LiveGenerationBPhase.Result"/> table, null otherwise.</param>
/// <param name="Won">What the zone's own player got back on that round (<c>wm</c>): only ever told to that player.</param>
/// <param name="Users">The players watching the table on this host (<c>tTU</c>), for a wire that tells it.</param>
/// <param name="Jackpot">The jackpot's pool as last told (<c>tJpV</c>); 0 while it is off: the pages skip a 0.</param>
public sealed record LiveGenerationBTable(
    long SessionId,
    LiveGenerationBPhase Phase,
    long RemainingMilliseconds,
    long BettingMilliseconds,
    IReadOnlyList<LiveGenerationBResult> History,
    IReadOnlyList<LiveGenerationBGate> Gates,
    LiveGenerationBResult? Result,
    long Won,
    string DealerName,
    IReadOnlyList<LiveGenerationBChatLine> Chat,
    long Users,
    long Jackpot = 0);

/// <summary>
/// What a game's icon in the lobby is told on the MINIGAME socket (10003 / 10004, docs/cong/go88/HOP-DONG-LIVE.md §4), read when it is sent:
/// what is left of the betting window while ours takes bets, the newest round's result once it is told, and whether the game is under
/// maintenance.
/// </summary>
/// <param name="RemainingMilliseconds">Above 0 while ours takes bets; null otherwise — never 0 or below: the icon counts any number it gets down.</param>
/// <param name="Result">The newest round's result once told; null otherwise.</param>
public sealed record LiveGenerationBLobby(long? RemainingMilliseconds, LiveGenerationBResult? Result, bool Closed);

/// <summary>
/// One game's frames on the generation-B Live socket (docs/cong/go88/HOP-DONG-LIVE.md §2, §3), each spelled as that game's page reads it, and
/// the commands it answers. Every frame the pages check for a maintenance says <c>errC</c>: 10005 while the game's switch is closed, 0
/// otherwise — any other value ends a maintenance the page shows, and it asks again.
/// </summary>
public interface ILiveGenerationBWire
{
    /// <summary>The plugin the page names in its requests.</summary>
    string Plugin { get; }

    /// <summary>The gid the lobby knows the game by: its icon's frames, and its line of the jackpot table (configJackpotsNode's <c>gameIdJackpot</c>).</summary>
    long LobbyGame { get; }

    /// <summary>SUBSCRIBLE: the table's snapshot, answered with the same cmd.</summary>
    long SubscribeCommand { get; }

    /// <summary>UNSUBSCRIBLE: the game closed. No answer.</summary>
    long UnsubscribeCommand { get; }

    /// <summary>ADD_BETTING <c>{b, sid, aid: 1, eid}</c>: one chip's sum on one gate, answered with the same cmd.</summary>
    long BetCommand { get; }

    /// <summary>REBET <c>{b: [{eid, v}], sid}</c>: the last round's bets again, or twice them, answered as a bet; null where the page sends none.</summary>
    long? RebetCommand { get; }

    /// <summary>CHAT <c>{mgs}</c> up, the room's lines down.</summary>
    long ChatCommand { get; }

    /// <summary>FETCH_JACKPOT_HISTORY: the jackpot's pops.</summary>
    long JackpotHistoryCommand { get; }

    /// <summary>JOIN_ROOM <c>{iM}</c>: the zone watches the game. No answer.</summary>
    long JoinRoomCommand { get; }

    /// <summary>LEAVE_ROOM <c>{iM}</c>: the zone stops watching. No answer.</summary>
    long LeaveRoomCommand { get; }

    /// <summary>GET_LIST_PLAYERS: the room's players; null where the page asks none.</summary>
    long? PlayerListCommand { get; }

    /// <summary>TIP_DEALER <c>{eIds: [{eId, q: 1}], sid, aid, dN, dI}</c>: one gift of the tip tab to the table's dealer. No answer of its own.</summary>
    long TipCommand { get; }

    /// <summary>The snapshot of the game under maintenance: <c>errC</c> 10005 on a table of nothing, in its whole shape.</summary>
    JsonArray Maintenance();

    /// <summary>The snapshot: the table as the zone's own player sees it.</summary>
    JsonArray Table(LiveGenerationBTable table);

    /// <summary>START_BETTING: a round opens, its window and what is left of it.</summary>
    JsonArray Start(long sessionId, long bettingMilliseconds, long remainingMilliseconds, string dealerName, bool closed);

    /// <summary>UPDATE_BETTING: the gates' totals, the same to every zone, never a player's own.</summary>
    JsonArray Totals(IReadOnlyList<LiveGenerationBGate> gates, long users, string dealerName, bool closed);

    /// <summary>The answer to a bet: the player's own gates, its total on each.</summary>
    JsonArray Bet(IReadOnlyList<LiveGenerationBGate> held);

    /// <summary>
    /// END_GAME: the result, <paramref name="won"/> what the zone's own player got back, 0 for everyone else — its share of a pop apart, in
    /// <paramref name="jackpot"/>.
    /// </summary>
    JsonArray Finish(LiveGenerationBResult result, long won, LiveGenerationBJackpot jackpot, string dealerName, bool closed);

    /// <summary>A line of the room's chat, or a red line.</summary>
    JsonArray Chat(LiveGenerationBChatLine line);

    /// <summary>The jackpot's history, the newest pop first; empty, the page says it has none.</summary>
    JsonArray JackpotHistory(IReadOnlyList<LiveGenerationBPop> pops);

    /// <summary>cmd 1, a refusal: <paramref name="code"/> and its words.</summary>
    JsonArray Refusal(long code, string words);

    /// <summary>The room's player count, alone; null where the page reads none.</summary>
    JsonArray? RoomCount(long users);

    /// <summary>The room's players; null where the page asks none.</summary>
    JsonArray? Players(IReadOnlyList<LiveGenerationBPlayer> players);

    /// <summary>The game's icon in the lobby, on the MINIGAME socket (zone <c>MiniGame</c>), not this one: as its icon reads it.</summary>
    JsonArray Lobby(LiveGenerationBLobby lobby);
}

/// <summary>The frames' common spelling: <c>[5, {cmd, …body}]</c>, <c>cmd</c> first, then the body's fields in their order.</summary>
public static class LiveGenerationBFrame
{
    /// <summary>A pop's time in a history, from the business clock's: a text the pages print as it is (T099 PopupTXLiveLSHu, T774 TableCellLSHXocDiaLive: <c>T</c>).</summary>
    public static string PopTimeOf(DateTime localTime) => localTime.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture);

    private const long ExtensionResponse = 5;

    public static JsonArray Of(long cmd, JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var payload = new JsonObject { ["cmd"] = Whole(cmd) };
        foreach (var (key, value) in body.ToList())
        {
            body.Remove(key);
            payload[key] = value;
        }

        return new JsonArray(Whole(ExtensionResponse), payload);
    }

    /// <summary>
    /// A chat frame of <paramref name="cmd"/>: the writer and stamp only on a player's line, as both games' pages read it; a tip's line as
    /// <see cref="TipLineOf"/> spells it, with its stamp.
    /// </summary>
    public static JsonArray ChatLine(long cmd, LiveGenerationBChatLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.Tip is { } tip)
        {
            var tipBody = TipLineOf(line.Name ?? "", tip);
            if (line.Stamp is { } tipStamp)
            {
                tipBody["tst"] = Whole(tipStamp);
            }

            return Of(cmd, tipBody);
        }

        var body = new JsonObject();
        if (line.Name is { } name)
        {
            body["fu"] = name;
        }

        body["mgs"] = line.Text;
        if (line.Stamp is { } stamp)
        {
            body["tst"] = Whole(stamp);
        }

        body["c"] = Whole(line.Kind);
        return Of(cmd, body);
    }

    /// <summary>
    /// A line of a snapshot's <c>cH</c>: <c>{fu, mgs}</c> — the histories skip a line without <c>fu</c> and read <c>mgs</c> as text (G
    /// T101/TXLiveChatController.ts:227, 286; T774/ChatXDLiveController.ts:205) —, a tip's as <see cref="TipLineOf"/> spells it.
    /// </summary>
    public static JsonObject HistoryLine(LiveGenerationBChatLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Tip is { } tip
            ? TipLineOf(line.Name ?? "", tip)
            : new JsonObject { ["fu"] = line.Name ?? "", ["mgs"] = line.Text };
    }

    /// <summary>
    /// A tip's line, <c>c</c> 999, as every page that reads one does (G T099/TXLiveController.ts:1021-1030, T774/XDLiveController.ts:662-671
    /// live; T101/TXLiveChatController.ts:261-272, T774/ChatXDLiveController.ts:210-222, 241-253 in a history): <c>tU</c> the tipper,
    /// <c>iId</c> the gift, the dealer both as <c>dlN</c> and as <c>dN</c> — Xóc Đĩa Live's history reads the latter on a line with
    /// <c>iB</c> (:222) —, drawn "tU đã tip [gift] cho dlN" (T099/ItemChatLive.ts:51-67), no amount. <c>fu</c> the tipper and an empty
    /// <c>mgs</c> too: the page keeps the frame (<c>rawChatData</c>) and draws its lines again as a history (T097/ChatController.ts:210-224),
    /// which skips a line without <c>fu</c>.
    /// </summary>
    private static JsonObject TipLineOf(string tipper, LiveGenerationBTip tip) => new()
    {
        ["fu"] = tipper,
        ["mgs"] = "",
        ["c"] = Whole(LiveGenerationBWire.TipLine),
        ["tU"] = tipper,
        ["dlN"] = tip.DealerName,
        ["dN"] = tip.DealerName,
        ["iId"] = Whole(tip.GiftId),
    };

    /// <summary><c>errC</c>: 10005 while the game's switch is closed, 0 otherwise.</summary>
    public static long ErrorCodeOf(bool closed) => closed ? LiveGenerationBWire.Maintenance : 0;

    public static JsonValue Whole(long value) => JsonValue.Create(value);
}
