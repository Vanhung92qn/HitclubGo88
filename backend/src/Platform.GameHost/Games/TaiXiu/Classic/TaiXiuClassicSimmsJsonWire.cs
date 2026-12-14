using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Core.Time;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Protocol.TaiXiu;
using Platform.Protocol.TaiXiu.Classic;

namespace Platform.GameHost.Games.TaiXiu.Classic;

/// <summary>
/// Tài Xỉu on the generation-B clients' wire (Hitclub, Go88; docs/cong/go88/HOP-DONG-TAI-XIU.md section 3, the comparison in its
/// section 7): Sunwin's frames, field for field, with what this client reads besides. Abbreviations are the contract's (TXC =
/// <c>T095/TXController.ts</c>, MGN = <c>T589/MiniGameNode.ts</c>, TRH = <c>T096/TaiXiuRequestHandler.ts</c>).
/// <list type="bullet">
/// <item>The jackpot (<c>tJpV</c>) in every 1005 and every 1003: the client sets its label from a 1003 unconditionally (TXC:729) and
/// runs it to that number when it reveals the dice (TXC:1193-1196) — a 1003 without it runs the label to NaN.</item>
/// <item>A 1003 says whether the round popped the jackpot (<c>iJp</c>, TXC:730: the dragon once the dice show, TXC:1197-1199, 1214-1227)
/// and what it popped (<c>jpV</c>, TXC:731: kept, never shown) — both in every 1003, false and 0 for a round that popped nothing.</item>
/// <item>A 1005 in the result phase carries the dice at its root (without them the client redraws neither the history nor the totals,
/// TXC:672-707) and, in the player's own bet, <c>GX</c>: what the round returned to them, as the 1004's <c>GX</c> (the lead's default,
/// 2026-12-14).</item>
/// <item>A chat line told live says <c>c:0</c>: anything else is a red system line showing its text alone (TXC:772-799).</item>
/// <item>The error frame says where it is shown (<c>c</c>, MGN:943-968): 1001 for a bet refused — the window unlocks its bet button
/// (TXC:213-214) —, 1005 for the window's toast.</item>
/// <item>A 1007 "not ended" names a session: the client takes <c>sid</c> at or past the one it shows for "Phiên chưa kết thúc"
/// (TXC:800-814), and reads <c>bs</c> whatever it is told.</item>
/// <item>The 1007 request writes its <c>sid</c> and <c>aid</c> as strings (TRH:54-61).</item>
/// <item>1013, the jackpot's history (<see cref="JackpotHistory"/>), this wire's alone.</item>
/// </list>
/// </summary>
internal sealed class TaiXiuClassicSimmsJsonWire : ITaiXiuWire
{
    /// <summary><c>c</c> of a bet's refusal: the window's error handler unlocks its bet button (TXC:213-214), then the popup shows.</summary>
    public const long BetErrorCode = 1001;

    /// <summary><c>c</c> of anything else: a toast inside the Tài Xỉu window (MGN:943-968).</summary>
    public const long WindowErrorCode = 1005;

    public static TaiXiuClassicSimmsJsonWire Instance { get; } = new();

    private TaiXiuClassicSimmsJsonWire()
    {
    }

    public bool ShowsJackpot => true;

    public bool TryReadNumber(JsonNode? node, out long value) => FrameValues.TryIntegerOrDigits(node, out value);

    public JsonArray Snapshot(TaiXiuSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var frame = TaiXiuClassicFrames.Snapshot(snapshot);
        var body = BodyOf(frame);
        body["tJpV"] = Int(Shown(snapshot.JackpotShown));
        if (snapshot.Phase == TaiXiuPhase.Result)
        {
            // The last of htr IS this round in the result phase (TaiXiuSnapshot.History).
            if (snapshot.History is [.., var last] && last.Sid == snapshot.Sid)
            {
                body["d1"] = Int(last.Die1);
                body["d2"] = Int(last.Die2);
                body["d3"] = Int(last.Die3);
            }

            if (snapshot.Own is { Returned: { } returned } && body["gi"] is JsonArray { Count: 1 } info && info[0]?["b"] is JsonObject own)
            {
                own["GX"] = Int(returned);
            }
        }

        return frame;
    }

    public JsonArray NewRound(long sid) => TaiXiuClassicFrames.NewRound(sid);

    public JsonArray Result(int die1, int die2, int die3, long? jackpotShown, long? popped)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(popped ?? 1, nameof(popped));
        var frame = TaiXiuClassicFrames.Result(die1, die2, die3);
        var body = BodyOf(frame);
        body["tJpV"] = Int(Shown(jackpotShown));
        body["iJp"] = JsonValue.Create(popped is not null);
        body["jpV"] = Int(popped ?? 0);
        return frame;
    }

    public JsonArray SettlementForBettor(long returned, long refund, long stake, long matched) =>
        TaiXiuClassicFrames.SettlementForBettor(returned, refund, stake, matched);

    public JsonArray SettlementForWatcher(long matched) => TaiXiuClassicFrames.SettlementForWatcher(matched);

    public JsonArray Totals(TaiXiuSideTotals tai, TaiXiuSideTotals xiu) => TaiXiuClassicFrames.Totals(tai, xiu);

    public JsonArray BetAccepted(int side, long playerSideStake, long sideStake, long sidePlayers) =>
        TaiXiuClassicFrames.BetAccepted(side, playerSideStake, sideStake, sidePlayers);

    public JsonArray BetRefused(string message) => WithCode(TaiXiuClassicFrames.Error(message), BetErrorCode);

    public JsonArray Error(string message) => WithCode(TaiXiuClassicFrames.Error(message), WindowErrorCode);

    public JsonArray SessionDetail(long sid, int die1, int die2, int die3, long openedAtUnixMilliseconds, IReadOnlyList<TaiXiuSessionBet> bets) =>
        TaiXiuClassicFrames.SessionDetail(sid, die1, die2, die3, openedAtUnixMilliseconds, bets);

    public JsonArray SessionNotEnded(long sid)
    {
        var frame = TaiXiuClassicFrames.SessionNotEnded();
        var body = BodyOf(frame);
        body["sid"] = Int(sid);
        body["bs"] = new JsonArray();
        return frame;
    }

    public JsonArray BetHistory(IReadOnlyList<TaiXiuHistoryItem> items) => TaiXiuClassicFrames.BetHistory(items);

    public JsonArray Chat(string from, string message)
    {
        var frame = TaiXiuClassicFrames.Chat(from, message);
        BodyOf(frame)["c"] = Int(0);
        return frame;
    }

    /// <summary>
    /// 1013 as the popup reads it (TXC:815-817; LSH:40-46; ILSH:18-89; docs/cong/go88/HOP-DONG-TAI-XIU.md §3.8). <c>jpL</c> empty ⇒ the
    /// client toasts "Chưa có lịch sử nổ hũ" and opens nothing; so an answer with no pop carries nothing else. Otherwise:
    /// <list type="bullet">
    /// <item><c>pBig</c>, <c>pSl</c>: how many pops each side has had — the popup prints Tài's share as <c>100·pBig/(pBig+pSl)</c> beside
    /// "Nổ Tài:" and the rest beside "Nổ Xỉu:" (LSH:41-44; the prefab's labels).</item>
    /// <item>Each pop: <c>sid</c> its session; <c>eid</c> the side as a word — the item compares it, lower-cased, with "tài" (ILSH:25-36);
    /// <c>tB</c> what every name matched on that side (shown when not 0, ILSH:37-42); <c>tJpV</c> what popped (ILSH:43); <c>us</c> its
    /// shares, <c>{u, jpV, tB}</c>: the name, its share, what it matched (ILSH:44-61; the item sorts them by <c>jpV</c> and shows 20, its
    /// "Xem thêm" the rest); <c>T</c> when, a text printed as it is (ILSH:84): the business clock's
    /// <c>dd/MM/yyyy HH:mm:ss</c> — the prefab's placeholder is "dd/mm/yyyy".</item>
    /// </list>
    /// </summary>
    public JsonArray JackpotHistory(TaiXiuJackpotPage? page, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        var body = new JsonObject { ["cmd"] = Int(TaiXiuClassicWire.JackpotHistory) };
        if (page is not { Pops.Count: > 0 })
        {
            body["jpL"] = new JsonArray();
            return Frame(body);
        }

        body["jpL"] = new JsonArray([.. page.Pops.Select(pop => (JsonNode)new JsonObject
        {
            ["sid"] = Int(pop.Sid),
            ["eid"] = pop.Gate switch
            {
                TaiXiuClassicWire.Tai => "Tài",
                TaiXiuClassicWire.Xiu => "Xỉu",
                _ => throw new InvalidOperationException($"Tài Xỉu's pop of session {pop.Sid} names side {pop.Gate}."),
            },
            ["tB"] = Int(pop.Matched),
            ["tJpV"] = Int(pop.Amount),
            ["us"] = new JsonArray([.. pop.Winners.Select(winner => (JsonNode)new JsonObject
            {
                ["u"] = winner.DisplayName,
                ["jpV"] = Int(winner.Won),
                ["tB"] = Int(winner.Stake),
            })]),
            ["T"] = calendar.LocalTimeOf(pop.At).ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture),
        })]);
        body["pBig"] = Int(page.TaiPops);
        body["pSl"] = Int(page.XiuPops);
        return Frame(body);
    }

    /// <summary>The jackpot a frame shows: the narrator reads it for this wire (<see cref="ShowsJackpot"/>), so none is a fault.</summary>
    private static long Shown(long? jackpotShown) =>
        jackpotShown ?? throw new InvalidOperationException("A generation-B Tài Xỉu frame shows the jackpot, and none was read.");

    private static JsonArray WithCode(JsonArray frame, long code)
    {
        BodyOf(frame)["c"] = Int(code);
        return frame;
    }

    private static JsonObject BodyOf(JsonArray frame) => (JsonObject)frame[1]!;

    /// <summary>A server frame of the minigame socket, <c>[5,{cmd,…}]</c> (docs/cong/go88/HOP-DONG-TAI-XIU.md §3).</summary>
    private static JsonArray Frame(JsonObject body) => [Int(5), body];

    private static JsonValue Int(long value) => JsonValue.Create(value);
}
