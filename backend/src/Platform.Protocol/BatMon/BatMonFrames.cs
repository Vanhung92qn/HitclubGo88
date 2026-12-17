using System.Globalization;
using System.Text.Json.Nodes;

namespace Platform.Protocol.BatMon;

/// <summary>
/// Bát Môn's frames, <c>[5,{cmd,…}]</c>, each spelled as the generation-B client reads it (docs/cong/go88/HOP-DONG-BAT-MON.md §6; EGC =
/// T058/EightGateController.ts, PLU = T058/PopupListUser8Gate.ts, PJH = T058/PopupJackpotHistory8Gate.ts, GIC = T108/GbItemChatController.ts).
/// Every gate given here is the family's (0..7) and leaves as the client's <c>eid</c> through <see cref="BatMonWire.EidOf"/> — the one place
/// the two meet; every cell is the family's id 0..31 (wheel × 8 + gate), which the client draws as it is. <c>uid</c> is a string (GIC:186),
/// <c>bs</c> always all eight gates (EGC:509-524), every amount a whole number. Every name is written out — no naming policy: <c>gS</c>,
/// <c>rmT</c>, <c>tFB</c>, <c>tTU</c>, <c>tJpV</c>, <c>cH</c>, <c>iJp</c>, <c>tfjpA</c> are case-exact.
/// </summary>
public static class BatMonFrames
{
    /// <summary>The avatars the client's atlas holds: Avatar0..Avatar59 (as 3012's).</summary>
    public const int AtlasAvatars = 60;

    /// <summary>
    /// 6000, the table as it stands for one zone (§6.1). <c>bse</c> only once the round's close has drawn its cells — never before (§7);
    /// <c>rs</c> only once the round is paid (<see cref="BatMonPhase.Result"/>); <c>htr</c> only when a round was paid — the client draws
    /// its last on the wheels (EGC:432-435, BM1); <c>tJpV</c> only while the jackpot runs.
    /// </summary>
    public static JsonArray Snapshot(BatMonSnapshot table)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentOutOfRangeException.ThrowIfNegative(table.RemainingMilliseconds);
        var body = new JsonObject
        {
            ["cmd"] = Int(BatMonWire.Subscribe),
            ["sid"] = Int(table.Sid),
            ["gS"] = Int((long)table.Phase),
            ["rmT"] = Int(table.RemainingMilliseconds),
            ["tFB"] = Int(BatMonWire.BettingMilliseconds),
            ["tFD"] = Int(BatMonWire.DenyMilliseconds),
            ["tTU"] = Int(table.AtTable),
            ["bs"] = Gates(table.Own, table.Totals),
            ["p"] = new JsonObject { ["b"] = OwnGates(table.Own), ["m"] = Int(table.Balance) },
        };
        if (table.History.Count > 0)
        {
            var history = new JsonArray();
            foreach (var past in table.History)
            {
                history.Add(new JsonObject { ["sid"] = Int(past.Sid), ["d"] = Cells(past.Cells) });
            }

            body["htr"] = history;
        }

        if (table.Phase == BatMonPhase.Result)
        {
            body["rs"] = new JsonObject { ["d"] = Cells(table.Result ?? throw new ArgumentException("A table in its result phase shows the result.", nameof(table))) };
        }

        if (table.Bonus is { } bonus)
        {
            body["bse"] = Cells(bonus);
        }

        if (table.Jackpot is { } jackpot)
        {
            body["tJpV"] = Int(jackpot);
        }

        body["cH"] = ChatLines(table.Chat);
        return Frame(body);
    }

    /// <summary>
    /// 6002, to the bettor alone — the answer of a 6002 and of a 6010 (§6.2): every gate's <c>b</c>, its own total on that gate this round,
    /// and <c>v</c>, the table's. The client keeps its "đặt lại" from <c>b &gt; 0</c> (EGC:541-555).
    /// </summary>
    public static JsonArray OwnBets(IReadOnlyList<long> own, IReadOnlyList<long> totals) =>
        Frame(new JsonObject { ["cmd"] = Int(BatMonWire.Bet), ["bs"] = Gates(own, totals) });

    /// <summary>6005: betting opens now; the client counts <c>tFB</c> from it (EGC:329-333).</summary>
    public static JsonArray Start(long sid) => Frame(new JsonObject { ["cmd"] = Int(BatMonWire.Start), ["sid"] = Int(sid) });

    /// <summary>6007, the table's totals and how many are at it (§6.3; EGC:320-325).</summary>
    public static JsonArray UpdateBetting(long sid, IReadOnlyList<long> totals, int atTable)
    {
        var bs = new JsonArray();
        for (var gate = 0; gate < BatMonWire.Gates; gate++)
        {
            bs.Add(new JsonObject { ["eid"] = Int(BatMonWire.EidOf(gate)), ["v"] = Int(GateAt(totals, gate)) });
        }

        return Frame(new JsonObject { ["cmd"] = Int(BatMonWire.UpdateBetting), ["sid"] = Int(sid), ["tTU"] = Int(atTable), ["bs"] = bs });
    }

    /// <summary>6026, the round's X2 cells — sent once the close that drew them has committed (§6.4, §7): the cell of wheel i at i.</summary>
    public static JsonArray BonusEntries(long sid, IReadOnlyList<int> cells) =>
        Frame(new JsonObject { ["cmd"] = Int(BatMonWire.BonusEntries), ["sid"] = Int(sid), ["bse"] = Cells(cells) });

    /// <summary>
    /// 6006, to one zone once the round is paid (§6.6): the four cells, the show's length, whether it popped, the pool after it (while the
    /// jackpot runs), and what its player got back — stake and jackpot share included (<c>wm</c>; 0 for a zone that did not bet).
    /// </summary>
    public static JsonArray End(BatMonEnd end)
    {
        ArgumentNullException.ThrowIfNull(end);
        var body = new JsonObject
        {
            ["cmd"] = Int(BatMonWire.End),
            ["sid"] = Int(end.Sid),
            ["rs"] = new JsonObject { ["d"] = Cells(end.Cells) },
            ["tFP"] = Int(BatMonWire.ShowMilliseconds),
        };
        if (end.Jackpot)
        {
            body["tfjpA"] = Int(BatMonWire.JackpotShowMilliseconds);
        }

        body["iJp"] = end.Jackpot;
        if (end.PoolAfter is { } pool)
        {
            body["tJpV"] = Int(pool);
        }

        body["p"] = new JsonObject { ["wm"] = Int(end.Returned) };
        return Frame(body);
    }

    /// <summary>6016, a page of the players at the table, the asker among them (§6.7; PLU:26-50): <c>tC</c> counts them all.</summary>
    public static JsonArray Players(int count, IReadOnlyList<BatMonPlayer> page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var ps = new JsonArray();
        foreach (var player in page)
        {
            ps.Add(new JsonObject { ["dn"] = player.DisplayName, ["m"] = Int(player.Gold), ["a"] = Avatar(player.AvatarId) });
        }

        return Frame(new JsonObject { ["cmd"] = Int(BatMonWire.Players), ["tC"] = Int(count), ["ps"] = ps });
    }

    /// <summary>
    /// 6011, the jackpots popped, newest first (§6.8; PJH:44-84, PRJ:22-27): when (<c>T</c>, epoch milliseconds), how much, the four cells
    /// — a bare array, not wrapped in <c>{d}</c> — and every player shared, with its stake on the gate and its share.
    /// </summary>
    public static JsonArray JackpotHistory(IReadOnlyList<BatMonJackpotShown> jackpots)
    {
        ArgumentNullException.ThrowIfNull(jackpots);
        var jpl = new JsonArray();
        foreach (var jackpot in jackpots)
        {
            var us = new JsonArray();
            foreach (var winner in jackpot.Winners)
            {
                us.Add(new JsonObject { ["u"] = winner.DisplayName, ["b"] = Int(winner.Stake), ["jpV"] = Int(winner.Won) });
            }

            jpl.Add(new JsonObject { ["T"] = Int(jackpot.AtMilliseconds), ["tJpV"] = Int(jackpot.Amount), ["rs"] = Cells(jackpot.Cells), ["us"] = us });
        }

        return Frame(new JsonObject { ["cmd"] = Int(BatMonWire.JackpotHistory), ["jpl"] = jpl });
    }

    /// <summary>6008, a line of the table's chat, told to every zone at the table — its writer's too (§6.9; EGC:366-368).</summary>
    public static JsonArray Chat(BatMonChatShown line) => Frame(ChatLine(line));

    /// <summary>The error frame, <c>[5,{cmd:1, mgs}]</c>, with no <c>c</c>: one would silence the client (MGN:947-970).</summary>
    public static JsonArray Error(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return Frame(new JsonObject { ["cmd"] = Int(BatMonWire.Error), ["mgs"] = message });
    }

    /// <summary>"Avatar{n−1}" of avatar id n (1..<see cref="AtlasAvatars"/>), the frame name of the client's atlas (PLU:86-95); else "Avatar0".</summary>
    public static string Avatar(int avatarId) =>
        "Avatar" + (avatarId is >= 1 and <= AtlasAvatars ? avatarId - 1 : 0).ToString(CultureInfo.InvariantCulture);

    private static JsonArray Gates(IReadOnlyList<long> own, IReadOnlyList<long> totals)
    {
        var bs = new JsonArray();
        for (var gate = 0; gate < BatMonWire.Gates; gate++)
        {
            bs.Add(new JsonObject { ["eid"] = Int(BatMonWire.EidOf(gate)), ["b"] = Int(GateAt(own, gate)), ["v"] = Int(GateAt(totals, gate)) });
        }

        return bs;
    }

    /// <summary><c>p.b</c> of a table: the player's own, read under <c>v</c> (EGC:447-452 → 517-524, the default key).</summary>
    private static JsonArray OwnGates(IReadOnlyList<long> own)
    {
        var b = new JsonArray();
        for (var gate = 0; gate < BatMonWire.Gates; gate++)
        {
            b.Add(new JsonObject { ["eid"] = Int(BatMonWire.EidOf(gate)), ["v"] = Int(GateAt(own, gate)) });
        }

        return b;
    }

    private static long GateAt(IReadOnlyList<long> byGate, int gate)
    {
        ArgumentNullException.ThrowIfNull(byGate);
        if (byGate.Count != BatMonWire.Gates)
        {
            throw new ArgumentException("One amount for each of the eight gates.", nameof(byGate));
        }

        return byGate[gate];
    }

    /// <summary>Four cells, wheel by wheel, each the family's id (wheel × 8 + gate): what the client spins each wheel to (EGC:579-584).</summary>
    private static JsonArray Cells(IReadOnlyList<int> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (cells.Count != 4)
        {
            throw new ArgumentException("One cell for each of the four wheels.", nameof(cells));
        }

        var d = new JsonArray();
        for (var wheel = 0; wheel < cells.Count; wheel++)
        {
            if (cells[wheel] < wheel * BatMonWire.Gates || cells[wheel] >= (wheel + 1) * BatMonWire.Gates)
            {
                throw new ArgumentException($"Cell {cells[wheel]} is not on wheel {wheel}.", nameof(cells));
            }

            d.Add(Int(cells[wheel]));
        }

        return d;
    }

    private static JsonArray ChatLines(IReadOnlyList<BatMonChatShown> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var list = new JsonArray();
        foreach (var line in lines)
        {
            list.Add(ChatLine(line));
        }

        return list;
    }

    /// <summary>A chat line as GIC:186-232 reads it: <c>uid</c> a string, <c>c</c> 0 — a player's —, <c>tst</c> when it was said.</summary>
    private static JsonObject ChatLine(BatMonChatShown line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return new JsonObject
        {
            ["cmd"] = Int(BatMonWire.Chat),
            ["uid"] = line.PlayerId.ToString(CultureInfo.InvariantCulture),
            ["fu"] = line.DisplayName,
            ["mgs"] = line.Text,
            ["c"] = Int(0),
            ["tst"] = Int(line.SaidAtMilliseconds),
        };
    }

    private static JsonArray Frame(JsonObject body) => [Int(5), body];

    private static JsonValue Int(long value) => JsonValue.Create(value);
}

/// <summary><c>gS</c> (EGC:395-423): no round to bet on (read as 3), betting (its X2 shown once closed: <c>bse</c> given), the result shown.</summary>
public enum BatMonPhase
{
    Waiting = 1,
    Betting = 2,
    Result = 3,
}

/// <summary>A paid round of the table's road: its four cells.</summary>
public sealed record BatMonPast(long Sid, IReadOnlyList<int> Cells);

/// <summary>A chat line as the table shows it: its writer, its words, and when it was said (epoch milliseconds).</summary>
public sealed record BatMonChatShown(long PlayerId, string DisplayName, string Text, long SaidAtMilliseconds);

/// <summary>A player at the table as 6016 lists it: its gold and its avatar id.</summary>
public sealed record BatMonPlayer(string DisplayName, long Gold, int AvatarId);

/// <summary>A player shared in a jackpot: its stake on the gate and its share.</summary>
public sealed record BatMonJackpotWinner(string DisplayName, long Stake, long Won);

/// <summary>A jackpot popped, as 6011 lists it.</summary>
public sealed record BatMonJackpotShown(long AtMilliseconds, long Amount, IReadOnlyList<int> Cells, IReadOnlyList<BatMonJackpotWinner> Winners);

/// <param name="Sid">The round's number.</param>
/// <param name="Cells">The outcome: one cell per wheel.</param>
/// <param name="Jackpot">Whether the round popped the jackpot.</param>
/// <param name="PoolAfter">The pool after the round, while the jackpot runs; null otherwise.</param>
/// <param name="Returned">What the zone's player got back, stake and jackpot share included; 0 without a bet.</param>
public sealed record BatMonEnd(long Sid, IReadOnlyList<int> Cells, bool Jackpot, long? PoolAfter, long Returned);

/// <param name="Sid">The round's number.</param>
/// <param name="Phase">What the client shows (<c>gS</c>).</param>
/// <param name="RemainingMilliseconds">Until 6006 while betting; until the next 6005 otherwise (<c>rmT</c>).</param>
/// <param name="Own">The zone's player's stakes this round, by gate.</param>
/// <param name="Totals">The table's, by gate.</param>
/// <param name="AtTable">How many are at the table, the zone's player counted.</param>
/// <param name="Balance">The zone's player's gold (<c>p.m</c>).</param>
/// <param name="History">The paid rounds shown, oldest first; empty before the first.</param>
/// <param name="Result">The round's four cells, in its result phase only.</param>
/// <param name="Bonus">The round's X2 cells once its close committed — null before (never shown then, contract §7).</param>
/// <param name="Jackpot">The pool, while the jackpot runs.</param>
/// <param name="Chat">The table's last lines.</param>
public sealed record BatMonSnapshot(
    long Sid,
    BatMonPhase Phase,
    long RemainingMilliseconds,
    IReadOnlyList<long> Own,
    IReadOnlyList<long> Totals,
    int AtTable,
    long Balance,
    IReadOnlyList<BatMonPast> History,
    IReadOnlyList<int>? Result,
    IReadOnlyList<int>? Bonus,
    long? Jackpot,
    IReadOnlyList<BatMonChatShown> Chat);
