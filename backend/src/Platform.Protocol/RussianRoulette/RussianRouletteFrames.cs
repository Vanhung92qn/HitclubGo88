using System.Globalization;
using System.Text.Json.Nodes;

namespace Platform.Protocol.RussianRoulette;

/// <summary>
/// Russian Roulette's frames, <c>[5,{cmd,…}]</c>, each spelled as the generation-B client reads it
/// (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §6; CTL = T666/RRCtrl.ts, UI = T669/RRUI.ts, BIT = T658/RRBetItem.ts, JP = T662/RRJackpot.ts,
/// JPH = T662/RRJackpotHistoryItem.ts, JPR = T662/RRJackpotRanking.ts, PLS = T665/RRPopupPlayerList.ts, PLI = T665/RRPlayerListItem.ts,
/// CD = T063/ChatDialog.ts — Go88's the same lines, one folder down). Every gate is the client's own <c>eid</c>, 10 green, 11 red, 1..6 the
/// chambers (<see cref="RussianRouletteWire.Eids"/>); <c>sid</c>, <c>eid</c> and every amount are numbers, <c>uid</c> a string
/// (CD:516-518). Every name is written out — no naming policy: <c>gS</c>, <c>rmT</c>, <c>tFB</c>, <c>tFD</c>, <c>tFP</c>, <c>tTU</c>,
/// <c>tJpV</c>, <c>tfjpA</c>, <c>iJp</c>, <c>ljprs</c>, <c>jpr</c>, <c>cH</c>, <c>htr</c>, <c>tC</c>, <c>jpl</c> are case-exact — and
/// 🔴 <c>ljprs</c> (8000) and <c>jpr</c> (8006) name the SAME three reels.
/// <para>
/// 🔴 A frame of a round still in play carries its hash (<c>md5</c>) and nothing of its outcome: <see cref="RussianRouletteResult"/> — the
/// triple, the round's string, the reels — goes out only in 8006 and the snapshot of a round in its payout phase (contract §7).
/// </para>
/// </summary>
public static class RussianRouletteFrames
{
    /// <summary>The avatars the client's atlas holds: Avatar0..Avatar59 (atlas <c>resources/c6-resources/avarta.plist</c>; contract §6.7).</summary>
    public const int AtlasAvatars = 60;

    /// <summary>
    /// 8000, the table as it stands for one zone (§6.1; CTL:36-88; UI:81-107). Always: <c>sid</c>, <c>gS</c>, <c>rmT</c>, <c>tFB</c>,
    /// <c>tFD</c>, <c>tTU</c>, <c>bs</c> (all eight gates), <c>p</c>, <c>tJpV</c>, <c>cH</c>, <c>md5</c>, <c>iJp</c> and 🔴 <c>htr</c>, empty
    /// too — CTL:79 reads it unchecked. In the payout phase (<see cref="RussianRoulettePhase.Payout"/>) also <c>rs</c>, <c>ljprs</c>,
    /// <c>tFP</c>, <c>tfjpA</c>, and what the zone's player got (<c>p.wm</c>, <c>p.jpV</c>); there <c>htr</c> ends with the round being shown,
    /// which CTL:79 drops (<c>htr.slice(0, -1)</c>).
    /// </summary>
    public static JsonArray Snapshot(RussianRouletteSnapshot table)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(table.Own);
        ArgumentOutOfRangeException.ThrowIfNegative(table.RemainingMilliseconds);
        ArgumentException.ThrowIfNullOrEmpty(table.Md5);
        var gates = Gates(table.Gates);

        var p = new JsonObject
        {
            ["uid"] = table.Own.PlayerId.ToString(CultureInfo.InvariantCulture),
            ["dn"] = table.Own.DisplayName,
            ["a"] = Avatar(table.Own.AvatarId),
            ["m"] = Int(table.Own.Gold),
            ["b"] = OwnGates(table.Gates),
            ["wm"] = Int(0),
            ["jpV"] = Int(0),
        };

        var body = new JsonObject
        {
            ["cmd"] = Int(RussianRouletteWire.Subscribe),
            ["sid"] = Int(table.Sid),
            ["gS"] = Int((long)table.Phase),
            ["rmT"] = Int(table.RemainingMilliseconds),
            ["tFB"] = Int(RussianRouletteWire.BettingMilliseconds),
            ["tFD"] = Int(RussianRouletteWire.DenyMilliseconds),
            ["tTU"] = Int(table.Watching),
            ["bs"] = gates,
            ["p"] = p,
            ["tJpV"] = Int(table.Pool),
            ["md5"] = table.Md5,
            ["iJp"] = table.Result?.Jackpot ?? false,
        };

        if (table.Phase == RussianRoulettePhase.Payout)
        {
            var result = table.Result ?? throw new ArgumentException("A table in its payout phase shows the outcome.", nameof(table));
            p["wm"] = Int(result.Returned);
            p["jpV"] = Int(result.JackpotShare);
            body["rs"] = new JsonObject { ["d"] = Triple(result), ["t"] = result.Text };
            body["ljprs"] = Reels(result.Reels);
            body["tFP"] = Int(result.ShowMilliseconds);
            body["tfjpA"] = Int(result.Jackpot ? RussianRouletteWire.JackpotShowMilliseconds : 0);
        }

        body["htr"] = History(table.History);
        body["cH"] = ChatLines(table.Chat);
        return Frame(body);
    }

    /// <summary>
    /// 8002, to the bettor alone — the answer of an 8002 and of an 8010 (§6.2; CTL:147-151): every gate's <c>b</c>, the player's own total on
    /// it this round, and <c>v</c>, the table's. The client REBUILDS its bets of the round from the whole array (<c>setLastBet</c>), so a gate
    /// left out loses what is on it.
    /// </summary>
    public static JsonArray OwnBets(IReadOnlyList<RussianRouletteGateStake> gates)
    {
        var bs = new JsonArray();
        var byGate = Checked(gates);
        for (var i = 0; i < RussianRouletteWire.Eids.Count; i++)
        {
            bs.Add(new JsonObject
            {
                ["eid"] = Int(RussianRouletteWire.Eids[i]),
                ["b"] = Int(byGate[i].Own),
                ["v"] = Int(byGate[i].Table),
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(RussianRouletteWire.Bet), ["bs"] = bs });
    }

    /// <summary>8005: betting opens now, committed to <paramref name="md5"/>; the client counts <c>tFB</c> from it (§6.4; CTL:89-103).</summary>
    public static JsonArray Start(long sid, string md5)
    {
        ArgumentException.ThrowIfNullOrEmpty(md5);
        return Frame(new JsonObject { ["cmd"] = Int(RussianRouletteWire.Start), ["sid"] = Int(sid), ["md5"] = md5 });
    }

    /// <summary>
    /// 8007, to every zone listening while bets come in (§6.3; CTL:139-146): the table's stake and bettors on each gate, how many watch and
    /// the pool. No <c>b</c>: a zone's own stakes travel in 8002 alone.
    /// </summary>
    public static JsonArray UpdateBetting(long sid, int watching, long pool, IReadOnlyList<RussianRouletteGateStake> gates)
    {
        var bs = new JsonArray();
        var byGate = Checked(gates);
        for (var i = 0; i < RussianRouletteWire.Eids.Count; i++)
        {
            bs.Add(new JsonObject
            {
                ["eid"] = Int(RussianRouletteWire.Eids[i]),
                ["v"] = Int(byGate[i].Table),
                ["bc"] = Int(byGate[i].Bettors),
            });
        }

        return Frame(new JsonObject
        {
            ["cmd"] = Int(RussianRouletteWire.UpdateBetting),
            ["sid"] = Int(sid),
            ["tTU"] = Int(watching),
            ["tJpV"] = Int(pool),
            ["bs"] = bs,
        });
    }

    /// <summary>
    /// 8006, to one zone once the round is paid (§6.6; CTL:107-130): the triple the show plays out — who fired first, who was left standing,
    /// which chamber was live —, the round's string, the three reels, the pool after the round, and what the zone's player got: <c>wm</c>
    /// back into the wallet, 🔴 the jackpot's share INCLUDED, with that share again in <c>jpV</c> (contract §8.4; 0 and 0 without a bet).
    /// </summary>
    public static JsonArray End(RussianRouletteEnd end)
    {
        ArgumentNullException.ThrowIfNull(end);
        var result = end.Result;
        return Frame(new JsonObject
        {
            ["cmd"] = Int(RussianRouletteWire.End),
            ["sid"] = Int(end.Sid),
            ["rs"] = new JsonObject { ["d"] = Triple(result), ["t"] = result.Text },
            ["jpr"] = Reels(result.Reels),
            ["iJp"] = result.Jackpot,
            ["tJpV"] = Int(end.Pool),
            ["p"] = new JsonObject { ["wm"] = Int(result.Returned), ["jpV"] = Int(result.JackpotShare) },
        });
    }

    /// <summary>8016, a page of the players at the table, the asker among them (§6.7; PLS:35-43, 68-74; PLI:113-121): <c>tC</c> counts them all.</summary>
    public static JsonArray Players(int count, IReadOnlyList<RussianRoulettePlayer> page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var ps = new JsonArray();
        foreach (var player in page)
        {
            ps.Add(new JsonObject
            {
                ["uid"] = player.PlayerId.ToString(CultureInfo.InvariantCulture),
                ["dn"] = player.DisplayName,
                ["m"] = Int(player.Gold),
                ["a"] = Avatar(player.AvatarId),
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(RussianRouletteWire.Players), ["tC"] = Int(count), ["ps"] = ps });
    }

    /// <summary>
    /// 8011, the jackpots popped, newest first (§6.8; JPH:29-47; JPR:20-27): the round's number, when (<c>T</c>, epoch milliseconds), how
    /// much, 🔴 the outcome as a BARE array <c>rs</c> — JPH:33 reads <c>rs[1]</c> and <c>rs[2]</c> to draw three like symbols, not a
    /// <c>{d}</c> — and every player shared: its name, its stake on the chamber and its share. <c>jpl</c> always, empty too.
    /// </summary>
    public static JsonArray JackpotHistory(IReadOnlyList<RussianRouletteJackpotShown> jackpots)
    {
        ArgumentNullException.ThrowIfNull(jackpots);
        var jpl = new JsonArray();
        foreach (var jackpot in jackpots)
        {
            ArgumentNullException.ThrowIfNull(jackpot.Winners);
            var us = new JsonArray();
            foreach (var winner in jackpot.Winners)
            {
                us.Add(new JsonObject { ["u"] = winner.DisplayName, ["b"] = Int(winner.Stake), ["jpV"] = Int(winner.Won) });
            }

            jpl.Add(new JsonObject
            {
                ["sid"] = Int(jackpot.Sid),
                ["T"] = Int(jackpot.AtMilliseconds),
                ["tJpV"] = Int(jackpot.Amount),
                ["rs"] = Triple(jackpot.Starter, jackpot.Winner, jackpot.Chamber),
                ["us"] = us,
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(RussianRouletteWire.JackpotHistory), ["jpl"] = jpl });
    }

    /// <summary>8008, a line of the table's chat, told to every zone at the table — its writer's too (§6.9; CD:266-282).</summary>
    public static JsonArray Chat(RussianRouletteChatShown line) => Frame(ChatLine(line));

    /// <summary>The error frame, <c>[5,{cmd:1, mgs}]</c>, with no <c>c</c>: one would silence the client (§6.10).</summary>
    public static JsonArray Error(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return Frame(new JsonObject { ["cmd"] = Int(RussianRouletteWire.Error), ["mgs"] = message });
    }

    /// <summary>"Avatar{n−1}" of avatar id n (1..<see cref="AtlasAvatars"/>), the frame name of the client's atlas; else "Avatar0".</summary>
    public static string Avatar(int avatarId) =>
        "Avatar" + (avatarId is >= 1 and <= AtlasAvatars ? avatarId - 1 : 0).ToString(CultureInfo.InvariantCulture);

    /// <summary><c>rs.d</c>: who fired first, who was left standing, which chamber was live (CTL:67-70, 112-115).</summary>
    private static JsonArray Triple(RussianRouletteResult result) => Triple(result.Starter, result.Winner, result.Chamber);

    private static JsonArray Triple(int starter, int winner, int chamber)
    {
        if (starter is not (RussianRouletteWire.Green or RussianRouletteWire.Red)
            || winner is not (RussianRouletteWire.Green or RussianRouletteWire.Red)
            || chamber is < 1 or > RussianRouletteWire.Chambers)
        {
            throw new ArgumentOutOfRangeException(nameof(chamber), chamber, "A triple is two gunmen (10 or 11) and a chamber 1 to 6.");
        }

        // 🔴 The invariant of the cylinder: firing alternates, so the starter survives an even chamber and only the starter does
        // (contract §1). A frame that broke it would play a show the client cannot animate.
        var left = chamber % 2 == 0 ? starter : 21 - starter;
        if (winner != left)
        {
            throw new ArgumentOutOfRangeException(nameof(winner), winner, "The starter is left standing on an even chamber, the other on an odd one.");
        }

        return [Int(starter), Int(winner), Int(chamber)];
    }

    /// <summary><c>p.b</c> of a table: the zone's own stake on each gate, as SIM:68-78 shapes it (nothing reads it; sent for the log).</summary>
    private static JsonArray OwnGates(IReadOnlyList<RussianRouletteGateStake> gates)
    {
        var b = new JsonArray();
        var byGate = Checked(gates);
        for (var i = 0; i < RussianRouletteWire.Eids.Count; i++)
        {
            b.Add(new JsonObject { ["eid"] = Int(RussianRouletteWire.Eids[i]), ["v"] = Int(byGate[i].Own) });
        }

        return b;
    }

    /// <summary><c>bs</c> of a snapshot: every gate's bettors, the zone's own stake and the table's (CTL:49, 55; BIT:41-47).</summary>
    private static JsonArray Gates(IReadOnlyList<RussianRouletteGateStake> gates)
    {
        var bs = new JsonArray();
        var byGate = Checked(gates);
        for (var i = 0; i < RussianRouletteWire.Eids.Count; i++)
        {
            bs.Add(new JsonObject
            {
                ["eid"] = Int(RussianRouletteWire.Eids[i]),
                ["bc"] = Int(byGate[i].Bettors),
                ["b"] = Int(byGate[i].Own),
                ["v"] = Int(byGate[i].Table),
            });
        }

        return bs;
    }

    private static IReadOnlyList<RussianRouletteGateStake> Checked(IReadOnlyList<RussianRouletteGateStake> gates)
    {
        ArgumentNullException.ThrowIfNull(gates);
        return gates.Count == RussianRouletteWire.Eids.Count
            ? gates
            : throw new ArgumentException("One stake for each of the eight gates, green first then red then the chambers.", nameof(gates));
    }

    /// <summary>The jackpot's three reels, each a picture 1..12 (JP:63-65).</summary>
    private static JsonArray Reels(IReadOnlyList<int> reels)
    {
        ArgumentNullException.ThrowIfNull(reels);
        if (reels.Count != 3 || reels.Any(symbol => symbol < 1 || symbol > RussianRouletteWire.JackpotSymbols))
        {
            throw new ArgumentException("Three reels, each 1 to 12.", nameof(reels));
        }

        var list = new JsonArray();
        foreach (var symbol in reels)
        {
            list.Add(Int(symbol));
        }

        return list;
    }

    /// <summary><c>htr</c>: the paid rounds the strip and the popup show, oldest first (CTL:79-82; STA, PST:134).</summary>
    private static JsonArray History(IReadOnlyList<RussianRoulettePast> history)
    {
        ArgumentNullException.ThrowIfNull(history);
        var list = new JsonArray();
        foreach (var past in history)
        {
            list.Add(new JsonObject { ["sid"] = Int(past.Sid), ["d"] = Triple(past.Starter, past.Winner, past.Chamber) });
        }

        return list;
    }

    private static JsonArray ChatLines(IReadOnlyList<RussianRouletteChatShown> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var list = new JsonArray();
        foreach (var line in lines)
        {
            list.Add(ChatLine(line));
        }

        return list;
    }

    /// <summary>A chat line as CD:266-282 reads it: <c>uid</c> a string — a player's line —, <c>fu</c> its name, <c>mgs</c> its words, <c>tst</c> when.</summary>
    private static JsonObject ChatLine(RussianRouletteChatShown line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return new JsonObject
        {
            ["cmd"] = Int(RussianRouletteWire.Chat),
            ["uid"] = line.PlayerId.ToString(CultureInfo.InvariantCulture),
            ["fu"] = line.DisplayName,
            ["mgs"] = line.Text,
            ["tst"] = Int(line.AtMilliseconds),
        };
    }

    private static JsonArray Frame(JsonObject body) => [Int(5), body];

    private static JsonValue Int(long value) => JsonValue.Create(value);
}

/// <summary>
/// <c>gS</c> (MOD:4-8): waiting, betting, or the payout show. The table always has a round, so <see cref="Waiting"/> only ever goes out in the
/// instant between a round's end and the next's open (contract §6.1).
/// </summary>
public enum RussianRoulettePhase
{
    Waiting = 1,
    Betting = 2,
    Payout = 3,
}

/// <summary>One gate of the table: how many bet it, the zone's own stake on it and the table's whole stake on it.</summary>
public readonly record struct RussianRouletteGateStake(int Bettors, long Own, long Table);

/// <summary>A paid round of the table's road (<c>htr</c>): its number and its triple.</summary>
public sealed record RussianRoulettePast(long Sid, int Starter, int Winner, int Chamber);

/// <summary>A chat line as the table shows it: its writer, its words and when it was written.</summary>
public sealed record RussianRouletteChatShown(long PlayerId, string DisplayName, string Text, long AtMilliseconds);

/// <summary>A player at the table as 8016 lists it: its gold and its avatar id.</summary>
public sealed record RussianRoulettePlayer(long PlayerId, string DisplayName, long Gold, int AvatarId);

/// <summary>A player shared in a jackpot: its stake on the chamber and its share.</summary>
public sealed record RussianRouletteJackpotWinner(string DisplayName, long Stake, long Won);

/// <summary>A jackpot popped, as 8011 lists it.</summary>
public sealed record RussianRouletteJackpotShown(
    long Sid, long AtMilliseconds, long Amount, int Starter, int Winner, int Chamber, IReadOnlyList<RussianRouletteJackpotWinner> Winners);

/// <summary>
/// A settled round as one zone sees it — 8006 and the snapshot of its payout phase. 🔴 Only ever built from a SETTLED round (contract §7).
/// </summary>
/// <param name="Starter">The gunman who fired first, 10 or 11 (<c>rs.d[0]</c>).</param>
/// <param name="Winner">The gunman left standing, 10 or 11 (<c>rs.d[1]</c>).</param>
/// <param name="Chamber">The live chamber, 1..6 (<c>rs.d[2]</c>).</param>
/// <param name="Text">The round's string, <c>#sid:___[RED|GREEN - Viên đạn n]___[key]</c> (<c>rs.t</c>).</param>
/// <param name="Reels">The jackpot's three reels, each 1..12 (<c>jpr</c> in 8006, <c>ljprs</c> in 8000).</param>
/// <param name="Jackpot">Whether this round popped the jackpot (<c>iJp</c>).</param>
/// <param name="ShowMilliseconds">How long the payout phase runs, the live chamber's (<c>tFP</c>; contract §4).</param>
/// <param name="Returned">What the zone's player got back, stake and jackpot share included (<c>p.wm</c>); 0 without a bet.</param>
/// <param name="JackpotShare">The zone's player's share of the round's pop (<c>p.jpV</c>); 0 without one.</param>
public sealed record RussianRouletteResult(
    int Starter,
    int Winner,
    int Chamber,
    string Text,
    IReadOnlyList<int> Reels,
    bool Jackpot,
    long ShowMilliseconds,
    long Returned,
    long JackpotShare);

/// <param name="Sid">The round's number.</param>
/// <param name="Pool">The pool after the round, as the table shows it (<c>tJpV</c>).</param>
/// <param name="Result">The round as the zone sees it.</param>
public sealed record RussianRouletteEnd(long Sid, long Pool, RussianRouletteResult Result);

/// <param name="Sid">The round's number.</param>
/// <param name="Phase">What the client shows (<c>gS</c>).</param>
/// <param name="RemainingMilliseconds">Until bets close while betting; until the payout phase ends otherwise (<c>rmT</c>).</param>
/// <param name="Md5">The round's hash (<c>md5</c>), always: the client shows it from the betting phase on.</param>
/// <param name="Own">The zone's player, as <c>p</c> carries it.</param>
/// <param name="Gates">The eight gates, green first then red then the chambers.</param>
/// <param name="Pool">The pool as the table shows it (<c>tJpV</c>).</param>
/// <param name="Watching">How many are listening, guests included (<c>tTU</c>).</param>
/// <param name="History">The paid rounds shown, oldest first; in the payout phase the round being shown is last.</param>
/// <param name="Result">The settled round as the zone sees it, in its payout phase only.</param>
/// <param name="Chat">The table's last lines.</param>
public sealed record RussianRouletteSnapshot(
    long Sid,
    RussianRoulettePhase Phase,
    long RemainingMilliseconds,
    string Md5,
    RussianRoulettePlayer Own,
    IReadOnlyList<RussianRouletteGateStake> Gates,
    long Pool,
    int Watching,
    IReadOnlyList<RussianRoulettePast> History,
    RussianRouletteResult? Result,
    IReadOnlyList<RussianRouletteChatShown> Chat);
