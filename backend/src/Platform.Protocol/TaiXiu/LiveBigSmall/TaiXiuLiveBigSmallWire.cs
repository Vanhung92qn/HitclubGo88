using System.Text.Json.Nodes;
using Platform.Protocol.Live;

namespace Platform.Protocol.TaiXiu.LiveBigSmall;

/// <summary>
/// Tài Xỉu Live's gen-B version (gid 2305; the client's <c>vgmn_110</c>) on the generation-B Live socket (docs/cong/go88/HOP-DONG-LIVE.md
/// §2): its plugin, command numbers, gates and refusal codes. The client sends <c>["6", zone, Plugin, {cmd, …}]</c> and reads
/// <c>[5, {cmd, …}]</c> (<see cref="LiveGenerationBWire"/>). TXLM = T099/TXLiveMessage.ts, TXLR = T099/TXLiveRequestHandle.ts, the same
/// in the Go88 and Hitclub sources; MGN = T589/MiniGameNode.ts, GLB = T084/GameLiveBaseData.ts.
/// </summary>
public static class TaiXiuLiveBigSmallWire
{
    /// <summary>TXLR:23-25.</summary>
    public const string Plugin = "taixiu_live_gateway_plugin";

    /// <summary>
    /// SUBSCRIBLE (TXLM:2): the table's snapshot, asked when the game opens, when a maintenance ends and when the page regains its focus
    /// (TXLR:29-37), answered with the same cmd.
    /// </summary>
    public const long Subscribe = 15000;

    /// <summary>UNSUBSCRIBLE (TXLM:3): the game closed (TXLR:38-43). No answer.</summary>
    public const long Unsubscribe = 15001;

    /// <summary>ADD_BETTING (TXLM:4): <c>{b, sid, aid: 1, eid}</c>, one chip's sum on one gate (TXLR:44-53); answered with the same cmd.</summary>
    public const long Bet = 15002;

    /// <summary>START_BETTING (TXLM:7): a round opens.</summary>
    public const long StartBetting = 15005;

    /// <summary>END_GAME (TXLM:8): the round's dice.</summary>
    public const long EndGame = 15006;

    /// <summary>UPDATE_BETTING (TXLM:9): the gates' totals, the same to every zone (the lead's question 3: no <c>b</c>).</summary>
    public const long UpdateBetting = 15007;

    /// <summary>CHAT (TXLM:10): <c>{mgs}</c> up (TXLR:57-63), the room's lines down.</summary>
    public const long Chat = 15008;

    /// <summary>FETCH_JACKPOT_HISTORY (TXLM:13): the jackpot's pops (TXLR:72-77); none before step L5.</summary>
    public const long JackpotHistory = 15011;

    /// <summary>JOIN_ROOM (TXLM:14): <c>{iM: true}</c>, sent before the first snapshot (TXLR:78-84; G T099/TXLiveController.ts:328-330).</summary>
    public const long JoinRoom = 15012;

    /// <summary>LEAVE_ROOM (TXLM:15): <c>{iM: true}</c> (TXLR:85-91). No answer.</summary>
    public const long LeaveRoom = 15013;

    /// <summary>
    /// ERROR_MESSAGE, cmd 1 <c>{c, mgs}</c> on the Live socket (MGN:931-968): a non-empty <c>mgs</c> goes up in a popup, but for the codes
    /// the page keeps silent (<see cref="BettingClosed"/>, 3010); "Lỗi khi thực hiện số dư" reads "Bạn không đủ số dư".
    /// </summary>
    public const long Error = 1;

    /// <summary>STOPPING_BET_TIME (GLB:12): silent — the page's own countdown says it (MGN:951-953).</summary>
    public const long BettingClosed = 3001;

    /// <summary>NOT_ENOUGH_MONEY (GLB:13).</summary>
    public const long NotEnoughMoney = 3006;

    /// <summary>
    /// Ours, for every other refusal told in words: the page names no code for them, and any code it does not keep silent shows the words
    /// (MGN:955-962). Not one the pages branch on (1005, 3001, 3010, Tài Xỉu MD5's).
    /// </summary>
    public const long Refused = 3000;

    /// <summary>The gate Tài, <c>eid</c> 1 (Go88 T606/MiniGameData.ts:73-79): the rules' <c>Side.Tai</c>.</summary>
    public const long Tai = 1;

    /// <summary>The gate Xỉu, <c>eid</c> 2: the rules' <c>Side.Xiu</c>.</summary>
    public const long Xiu = 2;

    /// <summary>The chat box's longest line, the page's own default (T097/ChatController.ts:67) told again in 15000's <c>mLC</c>.</summary>
    public const int MostChatLength = 40;

    /// <summary>A chat line's <c>c</c>: a player's (G T099/TXLiveController.ts:1009).</summary>
    public const long PlayerLine = 0;

    /// <summary>A chat line's <c>c</c> that is neither a player's (0) nor a tip's (999): the page writes it red, without a name (G:1031-1034).</summary>
    public const long SystemLine = 1;
}

/// <summary>One gate as a frame tells it: its <c>eid</c>, the player's own on it (<c>b</c>), its bettors (<c>bc</c>) and its total (<c>v</c>).</summary>
public sealed record TaiXiuLiveBigSmallGate(long Eid, long Own, long Bettors, long Total);

/// <summary>A round's three dice and its <c>sid</c>, as the history road (<c>htr</c>) and END_GAME carry them.</summary>
public sealed record TaiXiuLiveBigSmallDice(int First, int Second, int Third, long SessionId);

/// <summary>A chat line as the page reads it: its writer (none for a red line), its words, its stamp (<c>tst</c>, none for a red line) and kind (<c>c</c>).</summary>
public sealed record TaiXiuLiveBigSmallChatLine(string? Name, string Text, long? Stamp, long Kind);

/// <summary>
/// The table as a 15000 shows it (G T099/TXLiveController.ts:842-900; T095/TXController.ts:821-860): <paramref name="Phase"/> 1 waiting for a
/// result, 2 taking bets, 3 the result out; times in milliseconds; the road oldest first, the round of a phase 3 its last; both gates.
/// </summary>
/// <param name="Result">The dice of a phase 3, null otherwise.</param>
/// <param name="Won">What the zone's own player got back on a phase 3's round (<c>wm</c>): only ever told to that player.</param>
public sealed record TaiXiuLiveBigSmallTable(
    long SessionId,
    long Phase,
    long RemainingMilliseconds,
    long BettingMilliseconds,
    IReadOnlyList<TaiXiuLiveBigSmallDice> History,
    IReadOnlyList<TaiXiuLiveBigSmallGate> Gates,
    TaiXiuLiveBigSmallDice? Result,
    long Won,
    string DealerName,
    IReadOnlyList<TaiXiuLiveBigSmallChatLine> Chat);

/// <summary>
/// Its frames, each spelled as the client reads it. G = T099/TXLiveController.ts of the Go88 sources (Hitclub's a few lines up). Every
/// frame the page checks for a maintenance (15000, 15005, 15006, 15007: G:1388-1411) says <c>errC</c>: 10005 while the game's switch is
/// closed (the lead's question 6), 0 otherwise — any other value ends a maintenance the page shows, and it asks again (15012, 15000).
/// </summary>
public static class TaiXiuLiveBigSmallFrames
{
    private const long ExtensionResponse = 5;

    /// <summary>
    /// 15000 of the game under maintenance: <c>errC</c> 10005 on a snapshot of nothing. Its whole shape, never <c>{cmd, errC}</c>
    /// alone: the client reads <c>bs.length</c>, the history road and the chat history BEFORE it looks at <c>errC</c> (G:842-900,
    /// Hitclub's from :840; T095/TXController.ts:821-860), so a bare frame throws and the maintenance popup never shows. <c>gS</c> 1,
    /// waiting for a result, with no round: nothing counts down behind the popup, whose OK closes the game (G:1388-1400, Hitclub's
    /// from :1381).
    /// </summary>
    public static JsonArray Maintenance() =>
        Frame(TaiXiuLiveBigSmallWire.Subscribe, new JsonObject
        {
            ["sid"] = Int(0),
            ["gS"] = Int(1),
            ["rmT"] = Int(0),
            ["tFB"] = Int(0),
            ["tFP"] = Int(0),
            ["htr"] = new JsonArray(),
            ["bs"] = new JsonArray(),
            ["cH"] = new JsonArray(),
            ["dlN"] = "",
            ["errC"] = Int(LiveGenerationBWire.Maintenance),
        });

    /// <summary>
    /// 15000, the table (G:842-900): <c>tFP</c> 0 — a live table's paying phase lasts until the Dealer's next round, which nobody knows, and the
    /// page's live view reads it nowhere (its END_GAME draws no paying countdown: G:668-704) —; <c>d1..d3</c> and <c>wm</c> only on a phase 3
    /// (T095/TXController.ts:824-856: with <c>d1</c> the road's last is the round shown); <c>mLC</c> the chat's longest line; <c>tJpV</c> 0
    /// before the jackpot (step L5: the page skips a 0, G:897); no <c>tDC</c>, so the tip tab is off (the lead's question 4).
    /// </summary>
    public static JsonArray Table(TaiXiuLiveBigSmallTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var body = new JsonObject
        {
            ["sid"] = Int(table.SessionId),
            ["gS"] = Int(table.Phase),
            ["rmT"] = Int(table.RemainingMilliseconds),
            ["tFB"] = Int(table.BettingMilliseconds),
            ["tFP"] = Int(0),
            ["htr"] = new JsonArray([.. table.History.Select(Road)]),
            ["bs"] = new JsonArray([.. table.Gates.Select(gate => (JsonNode)new JsonObject
            {
                ["eid"] = Int(gate.Eid),
                ["b"] = Int(gate.Own),
                ["bc"] = Int(gate.Bettors),
                ["v"] = Int(gate.Total),
            })]),
        };
        if (table.Result is { } result)
        {
            body["d1"] = Int(result.First);
            body["d2"] = Int(result.Second);
            body["d3"] = Int(result.Third);
            body["wm"] = Int(table.Won);
        }

        body["dlN"] = table.DealerName;
        body["cH"] = new JsonArray([.. table.Chat.Select(line => (JsonNode)new JsonObject { ["fu"] = line.Name ?? "", ["mgs"] = line.Text })]);
        body["mLC"] = Int(TaiXiuLiveBigSmallWire.MostChatLength);
        body["tJpV"] = Int(0);
        body["errC"] = Int(0);
        return Frame(TaiXiuLiveBigSmallWire.Subscribe, body);
    }

    /// <summary>15005, a round opens (G:972-981): its window and what is left of it, in milliseconds.</summary>
    public static JsonArray Start(long sessionId, long bettingMilliseconds, long remainingMilliseconds, string dealerName, bool closed) =>
        Frame(TaiXiuLiveBigSmallWire.StartBetting, new JsonObject
        {
            ["sid"] = Int(sessionId),
            ["tFB"] = Int(bettingMilliseconds),
            ["rmTSed"] = Int(remainingMilliseconds),
            ["dlN"] = dealerName,
            ["errC"] = Int(ErrorCodeOf(closed)),
        });

    /// <summary>15007, the gates' totals to every zone (G:906-971): <c>bc</c> and <c>v</c>, never a player's own.</summary>
    public static JsonArray Totals(IReadOnlyList<TaiXiuLiveBigSmallGate> gates, string dealerName, bool closed)
    {
        ArgumentNullException.ThrowIfNull(gates);
        return Frame(TaiXiuLiveBigSmallWire.UpdateBetting, new JsonObject
        {
            ["bs"] = new JsonArray([.. gates.Select(gate => (JsonNode)new JsonObject { ["eid"] = Int(gate.Eid), ["bc"] = Int(gate.Bettors), ["v"] = Int(gate.Total) })]),
            ["dlN"] = dealerName,
            ["errC"] = Int(ErrorCodeOf(closed)),
        });
    }

    /// <summary>15002, the player's own gates after its bet (G:982-992): <c>b</c> its total on the gate, <c>v</c> and <c>bc</c> the gate's.</summary>
    public static JsonArray Bet(IReadOnlyList<TaiXiuLiveBigSmallGate> held)
    {
        ArgumentNullException.ThrowIfNull(held);
        return Frame(TaiXiuLiveBigSmallWire.Bet, new JsonObject
        {
            ["bs"] = new JsonArray([.. held.Select(gate => (JsonNode)new JsonObject
            {
                ["eid"] = Int(gate.Eid),
                ["b"] = Int(gate.Own),
                ["v"] = Int(gate.Total),
                ["bc"] = Int(gate.Bettors),
            })]),
        });
    }

    /// <summary>
    /// 15006, the dice (G:1036-1066): <c>wm</c> what the zone's own player got back on the round, 0 for everyone else; <c>jpV</c>, <c>iJp</c>
    /// and <c>tJpV</c> no jackpot before step L5 (the page animates its meter to <c>tJpV</c>, G:1058-1060).
    /// </summary>
    public static JsonArray Finish(TaiXiuLiveBigSmallDice dice, long won, string dealerName, bool closed)
    {
        ArgumentNullException.ThrowIfNull(dice);
        return Frame(TaiXiuLiveBigSmallWire.EndGame, new JsonObject
        {
            ["d1"] = Int(dice.First),
            ["d2"] = Int(dice.Second),
            ["d3"] = Int(dice.Third),
            ["wm"] = Int(won),
            ["jpV"] = Int(0),
            ["iJp"] = false,
            ["tJpV"] = Int(0),
            ["dlN"] = dealerName,
            ["errC"] = Int(ErrorCodeOf(closed)),
        });
    }

    /// <summary>
    /// 15008, a line of the room (G:993-1035): a player's with its name and a stamp the page has not seen just before (it drops a line whose
    /// <c>tst</c> is the last one's); a red line without either.
    /// </summary>
    public static JsonArray Chat(TaiXiuLiveBigSmallChatLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var body = new JsonObject();
        if (line.Name is { } name)
        {
            body["fu"] = name;
        }

        body["mgs"] = line.Text;
        if (line.Stamp is { } stamp)
        {
            body["tst"] = Int(stamp);
        }

        body["c"] = Int(line.Kind);
        return Frame(TaiXiuLiveBigSmallWire.Chat, body);
    }

    /// <summary>15011, the jackpot's history: empty before step L5 — the page says "Chưa có lịch sử nổ hũ" (G:1085-1086).</summary>
    public static JsonArray JackpotHistory() => Frame(TaiXiuLiveBigSmallWire.JackpotHistory, new JsonObject { ["jpl"] = new JsonArray() });

    /// <summary>cmd 1, a refusal (MGN:943-968): <paramref name="code"/> and its words.</summary>
    public static JsonArray Error(long code, string words) =>
        Frame(TaiXiuLiveBigSmallWire.Error, new JsonObject { ["c"] = Int(code), ["mgs"] = words });

    private static long ErrorCodeOf(bool closed) => closed ? LiveGenerationBWire.Maintenance : 0;

    private static JsonNode Road(TaiXiuLiveBigSmallDice dice) =>
        new JsonObject { ["d1"] = Int(dice.First), ["d2"] = Int(dice.Second), ["d3"] = Int(dice.Third), ["sid"] = Int(dice.SessionId) };

    /// <summary><c>[5, {cmd, …body}]</c>: <c>cmd</c> first, then the body's fields in their order.</summary>
    private static JsonArray Frame(long cmd, JsonObject body)
    {
        var payload = new JsonObject { ["cmd"] = Int(cmd) };
        foreach (var (key, value) in body.ToList())
        {
            body.Remove(key);
            payload[key] = value;
        }

        return new JsonArray(Int(ExtensionResponse), payload);
    }

    private static JsonValue Int(long value) => JsonValue.Create(value);
}
