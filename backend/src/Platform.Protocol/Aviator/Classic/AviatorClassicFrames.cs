using System.Globalization;
using System.Text.Json.Nodes;

namespace Platform.Protocol.Aviator.Classic;

/// <summary>A bet as the others see it (100008 <c>ps</c>, 100000 <c>op</c>): 🔴 no <c>odd</c> while it is open, nor its automatic rate (§5.4).</summary>
/// <param name="Uid">The player id as text: the client compares it with <c>localeCompare</c> and <c>===</c> (LUB:49, 81, 113).</param>
public sealed record AviatorClassicBetLine(string Uid, int Eid, string Dn, long B);

/// <summary>A cash-out (100003, 100009 <c>ps</c>, 100000 <c>op</c>): the rate it took and what came back, the stake in (§5.3).</summary>
public sealed record AviatorClassicCashLine(string Uid, int Eid, string Dn, long B, int Rate, long Wm);

/// <summary>A bet of the reader's own in the round shown (100000 <c>pP</c>, AC:231-247 → BB:245-268): <c>wm &gt; 0</c> cashed out, <c>aOdd &gt; 0</c> its automatic rate.</summary>
public sealed record AviatorClassicOwnBet(long B, int Eid, long Wm, int? AutoRate);

/// <summary>A chat line (100010, 100000 <c>cH</c>).</summary>
public sealed record AviatorClassicChatLine(string Fu, string Mgs);

/// <summary>A share of a pop as its history shows it (100014 <c>ps</c>, TLH:31-52).</summary>
public sealed record AviatorClassicJackpotShareShown(string Dn, long Jpa);

/// <summary>A pop as its history shows it (100014 <c>jpl</c>, TLH:26-59): <c>tfeg</c> printed as is (TLH:30).</summary>
public sealed record AviatorClassicJackpotPopShown(long Sid, long Jpa, string Tfeg, IReadOnlyList<AviatorClassicJackpotShareShown> Ps);

/// <summary>What 100000 tells one zone (§5.1).</summary>
/// <param name="Sid">The round: its number (gn).</param>
/// <param name="RemainingMs">Betting time left; read only in <see cref="AviatorClassicPhase.Betting"/> (AC:225-226).</param>
/// <param name="BettingMs">Every next round's betting time (AC:227-229, 262).</param>
/// <param name="Bets">Every bet of the round, the reader's too; a cashed one with its rate.</param>
/// <param name="Results">The strip, oldest first, in whole hundredths; in <see cref="AviatorClassicPhase.Crashed"/> its last is this round.</param>
/// <param name="Own">The reader's own bets; not sent once the round crashed (AC:231-247).</param>
/// <param name="FlownMs">Milliseconds flown, in <see cref="AviatorClassicPhase.Flying"/> only (<c>cCUCO</c>, AC:249 → 408-411).</param>
/// <param name="Jackpot">The jackpot's number as told, null while the jackpot is off: then no <c>eI</c> (§8).</param>
public sealed record AviatorClassicSnapshot(
    long Sid,
    AviatorClassicPhase Phase,
    long RemainingMs,
    long BettingMs,
    IReadOnlyList<AviatorClassicBetLine> Bets,
    IReadOnlyList<AviatorClassicCashLine> CashedOut,
    long Staked,
    long Won,
    IReadOnlyList<int> Results,
    IReadOnlyList<AviatorClassicChatLine> Chat,
    IReadOnlyList<AviatorClassicOwnBet> Own,
    long? FlownMs,
    bool JackpotLit,
    long? Jackpot);

/// <summary>
/// Aviator's generation-B frames, each spelled exactly as its client reads it (docs/cong/go88/HOP-DONG-AVIATOR.md §5); every name written
/// out, no naming policy: <c>gS</c>, <c>rmT</c>, <c>tFB</c>, <c>cH</c>, <c>pP</c>, <c>aOdd</c>, <c>cCUCO</c>, <c>tWA</c>, <c>iJp</c>, <c>eI</c>,
/// <c>mOdd</c>, <c>tB</c>, <c>etW</c>, <c>bM</c>, <c>jpl</c>, <c>jpa</c>, <c>tfeg</c> are case-exact. A rate is a number of two decimals.
/// Abbreviations as the contract's: AC = AviatorController.ts, LUB = ListUserBetv2.ts, IUB = ItemUserBetv2.ts, TLH = TableCellLSHAviator.ts.
/// </summary>
public static class AviatorClassicFrames
{
    private const long ExtensionResponse = 5;

    /// <summary>
    /// 100000, the snapshot (§5.1; AC:219-254). <c>op</c>, <c>htr</c>, <c>cH</c> always arrays — the client reads them unguarded. <c>pP</c>
    /// unless crashed, <c>cCUCO</c> only flying, <c>eI</c> only with the jackpot on, and then always with its <c>mOdd</c>: without it the
    /// light's threshold is <c>undefined</c> and never lights. No <c>iUC</c> (§6).
    /// </summary>
    public static JsonArray Snapshot(AviatorClassicSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var body = new JsonObject
        {
            ["cmd"] = Int(AviatorClassicWire.Subscribe),
            ["sid"] = Int(snapshot.Sid),
            ["gS"] = Int((long)snapshot.Phase),
            ["rmT"] = Int(snapshot.RemainingMs),
            ["tFB"] = Int(snapshot.BettingMs),
            ["op"] = Lines(snapshot.Bets, snapshot.CashedOut),
            ["b"] = Int(snapshot.Staked),
            ["htr"] = Results(snapshot.Results),
            ["cH"] = ChatLines(snapshot.Chat),
            ["tWA"] = Int(snapshot.Won),
            ["iJp"] = JsonValue.Create(snapshot.JackpotLit),
        };
        if (snapshot.Phase != AviatorClassicPhase.Crashed)
        {
            var own = new JsonArray();
            foreach (var bet in snapshot.Own)
            {
                own.Add(new JsonObject
                {
                    ["b"] = Int(bet.B),
                    ["eid"] = Int(bet.Eid),
                    ["wm"] = Int(bet.Wm),
                    ["aOdd"] = bet.AutoRate is { } auto ? Rate(auto) : Int(0),
                });
            }

            body["pP"] = own;
        }

        if (snapshot.FlownMs is { } flown)
        {
            body["cCUCO"] = Int(flown);
        }

        if (snapshot.Jackpot is { } jackpot)
        {
            body["eI"] = new JsonObject { ["jp"] = Int(jackpot), ["mOdd"] = Int(AviatorClassicWire.JackpotLightRate) };
        }

        return Extension(body);
    }

    /// <summary>100005, a round opens for bets (AC:255-264).</summary>
    public static JsonArray StartBetting(long sid) => Extension(new JsonObject { ["cmd"] = Int(AviatorClassicWire.StartBetting), ["sid"] = Int(sid) });

    /// <summary>100006, the take-off: the client's rate starts from 0 ms as it arrives (AC:274-282). <c>eI.jp</c> the jackpot after the round's share, while it runs.</summary>
    public static JsonArray StartCashOut(long? jackpot)
    {
        var body = new JsonObject { ["cmd"] = Int(AviatorClassicWire.StartCashOut) };
        if (jackpot is { } amount)
        {
            body["eI"] = new JsonObject { ["jp"] = Int(amount) };
        }

        return Extension(body);
    }

    /// <summary>
    /// 100009, one moment of the flight (§6; AC:286-291, 436-470): the rate reached, the round's wins so far and the cash-outs since the last
    /// one. 🔴 <c>ps</c> always, empty or not: AC:444 reads its length unguarded.
    /// </summary>
    public static JsonArray UpdateCashOut(int rate, long won, IReadOnlyList<AviatorClassicCashLine> cashedOut) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(AviatorClassicWire.UpdateCashOut),
            ["odd"] = Rate(rate),
            ["tWA"] = Int(won),
            ["ps"] = CashLines(cashedOut),
        });

    /// <summary>100008, the bets placed since the last one, and the round's stake (§5.4; AC:271-273 → LUB:74-110).</summary>
    public static JsonArray UpdateBetting(IReadOnlyList<AviatorClassicBetLine> placed, long staked)
    {
        ArgumentNullException.ThrowIfNull(placed);
        var lines = new JsonArray();
        foreach (var line in placed)
        {
            lines.Add(BetLine(line));
        }

        return Extension(new JsonObject { ["cmd"] = Int(AviatorClassicWire.UpdateBetting), ["ps"] = lines, ["tB"] = Int(staked) });
    }

    /// <summary>100007, the crash (AC:292-295, 493-500): 🔴 <c>odd</c> always — <c>endGame</c> prints it unguarded (AC:494, 674-676). Never <c>iJp</c> here (§5.2).</summary>
    public static JsonArray EndGame(int crashRate, long won) =>
        Extension(new JsonObject { ["cmd"] = Int(AviatorClassicWire.EndGame), ["odd"] = Rate(crashRate), ["tWA"] = Int(won) });

    /// <summary>
    /// 100016, the round's end (AC:296-299, 493-500; §8): <c>odd</c> always. A round that popped: <c>iJp</c> and the new number in <c>eI</c> to
    /// everyone, <c>etW.bM</c> to its share's holder alone.
    /// </summary>
    public static JsonArray EndGameReal(int crashRate, long won, bool popped = false, long? jackpot = null, long? share = null)
    {
        var body = new JsonObject { ["cmd"] = Int(AviatorClassicWire.EndGameReal), ["odd"] = Rate(crashRate), ["tWA"] = Int(won) };
        if (popped)
        {
            body["iJp"] = JsonValue.Create(true);
        }

        if (share is { } own)
        {
            body["etW"] = new JsonObject { ["bM"] = Int(own) };
        }

        if (jackpot is { } amount)
        {
            body["eI"] = new JsonObject { ["jp"] = Int(amount) };
        }

        return Extension(body);
    }

    /// <summary>100002, the bet taken, after its COMMIT (AC:265-270, 341-357): the client takes <c>b</c> off the balance it shows (§9).</summary>
    public static JsonArray BetTaken(int eid, long stake) =>
        Extension(new JsonObject { ["cmd"] = Int(AviatorClassicWire.Bet), ["eid"] = Int(eid), ["b"] = Int(stake) });

    /// <summary>100003, a cash-out, after its COMMIT, to its own player (AC:283-285, 424-435).</summary>
    public static JsonArray CashedOut(AviatorClassicCashLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return Extension(new JsonObject
        {
            ["cmd"] = Int(AviatorClassicWire.CashOut),
            ["eid"] = Int(line.Eid),
            ["uid"] = line.Uid,
            ["dn"] = line.Dn,
            ["b"] = Int(line.B),
            ["odd"] = Rate(line.Rate),
            ["wm"] = Int(line.Wm),
        });
    }

    /// <summary>100010, a player's line (AC:300-321): <c>c</c> 0, <c>fu</c> a string.</summary>
    public static JsonArray Chat(AviatorClassicChatLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return Extension(new JsonObject { ["cmd"] = Int(AviatorClassicWire.Chat), ["c"] = Int(0), ["fu"] = line.Fu, ["mgs"] = line.Mgs });
    }

    /// <summary>100014, the jackpot's history (§5.6; AC:322-324): 🔴 <c>jpl</c> always an array — <c>showPopupLichSuHu</c> reads it unguarded.</summary>
    public static JsonArray JackpotHistory(IReadOnlyList<AviatorClassicJackpotPopShown> pops)
    {
        ArgumentNullException.ThrowIfNull(pops);
        var list = new JsonArray();
        foreach (var pop in pops)
        {
            var shares = new JsonArray();
            foreach (var share in pop.Ps)
            {
                shares.Add(new JsonObject { ["dn"] = share.Dn, ["jpa"] = Int(share.Jpa) });
            }

            list.Add(new JsonObject { ["sid"] = Int(pop.Sid), ["jpa"] = Int(pop.Jpa), ["tfeg"] = pop.Tfeg, ["ps"] = shares });
        }

        return Extension(new JsonObject { ["cmd"] = Int(AviatorClassicWire.JackpotHistory), ["jpl"] = list });
    }

    /// <summary>The error frame, <c>[5,{cmd:1, mgs}]</c> (§5.7): never a <c>c</c> (HOP-DONG-TREN-DUOI.md §3.6).</summary>
    public static JsonArray Error(string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return Extension(new JsonObject { ["cmd"] = Int(AviatorClassicWire.Error), ["mgs"] = message });
    }

    /// <summary>A rate on the wire, two decimals: 119727 is 1197.27 — through decimal, so 105 is 1.05 and not 1.0500000000000000444.</summary>
    public static double RateOf(int hundredths) => (double)((decimal)hundredths / 100);

    /// <summary>A player id as the client reads <c>uid</c>: text.</summary>
    public static string Uid(long playerId) => playerId.ToString(CultureInfo.InvariantCulture);

    private static JsonArray Lines(IReadOnlyList<AviatorClassicBetLine> open, IReadOnlyList<AviatorClassicCashLine> cashedOut)
    {
        ArgumentNullException.ThrowIfNull(open);
        var lines = new JsonArray();
        foreach (var line in open)
        {
            lines.Add(BetLine(line));
        }

        foreach (var line in cashedOut)
        {
            lines.Add(CashLine(line));
        }

        return lines;
    }

    private static JsonArray CashLines(IReadOnlyList<AviatorClassicCashLine> cashedOut)
    {
        ArgumentNullException.ThrowIfNull(cashedOut);
        var lines = new JsonArray();
        foreach (var line in cashedOut)
        {
            lines.Add(CashLine(line));
        }

        return lines;
    }

    private static JsonObject BetLine(AviatorClassicBetLine line) =>
        new() { ["uid"] = line.Uid, ["eid"] = Int(line.Eid), ["dn"] = line.Dn, ["b"] = Int(line.B) };

    private static JsonObject CashLine(AviatorClassicCashLine line) =>
        new() { ["eid"] = Int(line.Eid), ["uid"] = line.Uid, ["dn"] = line.Dn, ["b"] = Int(line.B), ["odd"] = Rate(line.Rate), ["wm"] = Int(line.Wm) };

    private static JsonArray Results(IReadOnlyList<int> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        var strip = new JsonArray();
        foreach (var rate in results)
        {
            strip.Add(new JsonObject { ["odd"] = Rate(rate) });
        }

        return strip;
    }

    private static JsonArray ChatLines(IReadOnlyList<AviatorClassicChatLine> chat)
    {
        ArgumentNullException.ThrowIfNull(chat);
        var lines = new JsonArray();
        foreach (var line in chat)
        {
            lines.Add(new JsonObject { ["fu"] = line.Fu, ["mgs"] = line.Mgs });
        }

        return lines;
    }

    private static JsonArray Extension(JsonObject payload) => [Int(ExtensionResponse), payload];

    private static JsonValue Int(long value) => JsonValue.Create(value);

    private static JsonValue Rate(int hundredths) => JsonValue.Create(RateOf(hundredths));
}
