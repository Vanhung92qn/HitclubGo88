using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Core.Time;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Protocol.TaiXiu;
using Platform.Protocol.TaiXiu.Classic;
using Platform.Protocol.TaiXiu.Md5;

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
/// <item>1015 and 1016, the lobby icon's (<see cref="ShowsLobby"/>; TXN = <c>T095/TXMinigameNode.ts</c>), this wire's alone.</item>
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

    public string Plugin => TaiXiuClassicWire.Plugin;

    public bool ShowsJackpot => true;

    /// <summary>Tài Xỉu 100 commits to nothing before its bets: MD5's frames are <see cref="Md5.TaiXiuMd5SimmsJsonWire"/>'s.</summary>
    public bool ShowsCommitment => false;

    public JsonArray Committed(long sid, string md5) => throw NoCommitment();

    public JsonArray Revealed(TaiXiuMd5Result result, long returned) => throw NoCommitment();

    public JsonArray RoundVoided() => throw NoCommitment();

    public bool TryReadNumber(JsonNode? node, out long value) => FrameValues.TryIntegerOrDigits(node, out value);

    public bool ShowsLobby => true;

    /// <summary>The real Hitclub's line, word for word (the owner's screenshot, 17/12; <see cref="TaiXiuBigWins"/>).</summary>
    public string? BigWinLine => "Tài Xỉu %c thắng %y";

    /// <summary>
    /// 1016 as the lobby icon reads it (TXN:221-229 = T095/TXMinigameNode.ts): <c>rmT</c> it counts down, <c>tFP</c> the paying phase's
    /// length, <c>gS</c>, and in the result phase alone the round's dice at the root — the icon then shows Tài or Xỉu. Never a die before
    /// the result phase (CLAUDE.md rule 17): the history holds a round once it closed. No money: the icon reads none from 1016.
    /// </summary>
    public JsonArray LobbySnapshot(TaiXiuSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var body = new JsonObject
        {
            ["cmd"] = Int(TaiXiuClassicWire.LobbySnapshot),
            ["gS"] = Int((long)snapshot.Phase),
            ["rmT"] = Int(snapshot.RemainingMilliseconds),
            ["tFP"] = Int(snapshot.PayingMilliseconds),
        };

        if (snapshot.Phase == TaiXiuPhase.Result && snapshot.History is [.., var last] && last.Sid == snapshot.Sid)
        {
            body["d1"] = Int(last.Die1);
            body["d2"] = Int(last.Die2);
            body["d3"] = Int(last.Die3);
        }

        return Frame(body);
    }

    /// <summary>1015 <c>{d:{cmd:1002}}</c>: the icon counts the betting time from now and zeroes its totals (TXN:251-252, 269-282).</summary>
    public JsonArray LobbyNewRound() => LobbyUpdate(new JsonObject { ["cmd"] = Int(TaiXiuClassicWire.NewRound) });

    /// <summary>1015 <c>{d:{cmd:1008, bTB, sTB}}</c>: Tài's and Xỉu's money (TXN:242-249).</summary>
    public JsonArray LobbyTotals(long taiStake, long xiuStake) =>
        LobbyUpdate(new JsonObject { ["cmd"] = Int(TaiXiuClassicWire.Totals), ["bTB"] = Int(taiStake), ["sTB"] = Int(xiuStake) });

    /// <summary>1015 <c>{d:{cmd:1004, d1, d2, d3, gBB}}</c>: the icon shows the result 5 s later and both sides' matched total (TXN:254-260, 283-298).</summary>
    public JsonArray LobbyClose(int die1, int die2, int die3, long matched) =>
        LobbyUpdate(new JsonObject
        {
            ["cmd"] = Int(TaiXiuClassicWire.Settlement),
            ["d1"] = Int(die1),
            ["d2"] = Int(die2),
            ["d3"] = Int(die3),
            ["gBB"] = Int(matched),
        });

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
    /// <item><c>pBig</c>, <c>pSl</c>: each side's share of the pops in whole percents that add up to 100 (<see cref="PopPercents"/>). The
    /// popup prints Tài's as <c>100·pBig/(pBig+pSl)</c> with <c>toString()</c>, unrounded, beside "Nổ Tài:" and 100 less it beside "Nổ Xỉu:"
    /// (LSH:41-44; the prefab's labels): sent as the counts, one Tài and two Xỉu printed "33.333333333333336%" over "Nổ Xỉu:" (the owner,
    /// 2026-12-18). Two whole numbers adding up to 100 print as they are.</item>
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
        var (tai, xiu) = PopPercents(page.TaiPops, page.XiuPops);
        body["pBig"] = Int(tai);
        body["pSl"] = Int(xiu);
        return Frame(body);
    }

    /// <summary>
    /// Each side's share of <paramref name="taiPops"/> + <paramref name="xiuPops"/> pops in whole percents adding up to 100, by the largest
    /// remainder: each side its whole part, and the point the two leave (one at most: their remainders add up to 0 or to the pops) to the
    /// side whose remainder is larger — on a tie (each exactly half a point over) the side with fewer pops, so that both sides are treated
    /// alike. One Tài, two Xỉu: 33 and 67; Tài alone: 100 and 0; one Tài, seven Xỉu: 13 and 87. A history that lists pops has some.
    /// </summary>
    internal static (long Tai, long Xiu) PopPercents(long taiPops, long xiuPops)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(taiPops);
        ArgumentOutOfRangeException.ThrowIfNegative(xiuPops);
        var pops = checked(taiPops + xiuPops);
        if (pops == 0)
        {
            throw new InvalidOperationException("Tài Xỉu's jackpot history lists pops and counts none on either side.");
        }

        var tai = checked(100 * taiPops);
        var xiu = checked(100 * xiuPops);
        var (taiWhole, taiRest) = (tai / pops, tai % pops);
        var (xiuWhole, xiuRest) = (xiu / pops, xiu % pops);
        if (taiWhole + xiuWhole < 100)
        {
            if (taiRest > xiuRest || (taiRest == xiuRest && taiPops < xiuPops))
            {
                taiWhole++;
            }
            else
            {
                xiuWhole++;
            }
        }

        return (taiWhole, xiuWhole);
    }

    private static NotSupportedException NoCommitment() =>
        new("Tài Xỉu 100 shows no commitment: its narrator never builds an MD5 frame.");

    /// <summary>The jackpot a frame shows: the narrator reads it for this wire (<see cref="ShowsJackpot"/>), so none is a fault.</summary>
    private static long Shown(long? jackpotShown) =>
        jackpotShown ?? throw new InvalidOperationException("A generation-B Tài Xỉu frame shows the jackpot, and none was read.");

    private static JsonArray WithCode(JsonArray frame, long code)
    {
        BodyOf(frame)["c"] = Int(code);
        return frame;
    }

    private static JsonObject BodyOf(JsonArray frame) => (JsonObject)frame[1]!;

    /// <summary>1015 around what changed: the icon reads <c>d.cmd</c> and its fields (TXN:242-263).</summary>
    private static JsonArray LobbyUpdate(JsonObject change) => Frame(new JsonObject { ["cmd"] = Int(TaiXiuClassicWire.LobbyUpdate), ["d"] = change });

    /// <summary>A server frame of the minigame socket, <c>[5,{cmd,…}]</c> (docs/cong/go88/HOP-DONG-TAI-XIU.md §3).</summary>
    private static JsonArray Frame(JsonObject body) => [Int(5), body];

    private static JsonValue Int(long value) => JsonValue.Create(value);
}
