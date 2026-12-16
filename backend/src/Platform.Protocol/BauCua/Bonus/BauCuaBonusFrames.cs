using System.Globalization;
using System.Text.Json.Nodes;

namespace Platform.Protocol.BauCua.Bonus;

/// <summary>
/// Bầu Cua Bonus's frames, <c>[5,{cmd,…}]</c>, each spelled as the generation-B client reads it (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md
/// §6; BCC = T010/BauCuaBonusController.ts, GCC = T115/GbTableChipCoodinator.ts, GJR = T115/GbTablePlayerJoinRoomManager.ts). Every gate
/// given here is the family's (0 Nai .. 5 Tôm) and leaves as the client's <c>eid</c> through <see cref="BauCuaBonusWire.EidOf"/> — the one
/// place the two meet. <c>uid</c> is a string everywhere (§6), <c>bs</c> always an array of all six gates, every amount a whole number.
/// Every name is written out — no naming policy: <c>gS</c>, <c>tFB</c>, <c>tPs</c>, <c>tTU</c>, <c>cH</c> are case-exact.
/// </summary>
public static class BauCuaBonusFrames
{
    /// <summary>The avatars the client's atlas holds: Avatar0..Avatar59 (resources/c6-resources/avarta.plist).</summary>
    public const int AtlasAvatars = 60;

    /// <summary>
    /// 23000, the table as it stands for one zone (§6.1). <c>bse</c> only once the round's close has drawn its cells — never before
    /// (§7); <c>rmT</c> and <c>ps</c> while betting; <c>rs</c>, <c>eW</c>, <c>p</c> only once the round is paid (<see cref="BauCuaBonusPhase.Result"/>).
    /// </summary>
    public static JsonArray Snapshot(BauCuaBonusSnapshot table)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentOutOfRangeException.ThrowIfNegative(table.RemainingMilliseconds);
        var body = new JsonObject
        {
            ["cmd"] = Int(BauCuaBonusWire.Subscribe),
            ["sid"] = Int(table.Sid),
            ["gS"] = Int((long)table.Phase),
            ["tFB"] = Int(BauCuaBonusWire.BettingMilliseconds),
            ["tFD"] = Int(BauCuaBonusWire.DenyMilliseconds),
        };
        if (table.Phase == BauCuaBonusPhase.Betting && table.Cells is null)
        {
            body["rmT"] = Int(table.RemainingMilliseconds);
        }

        if (table.Cells is { } cells)
        {
            body["bse"] = Cells(cells);
        }

        body["bs"] = Gates(table.Own, table.Totals);
        if (table.Phase == BauCuaBonusPhase.Betting)
        {
            body["ps"] = SeatBets(table.SeatBets ?? []);
        }

        body["tPs"] = Seats(table.Seats);
        body["tTU"] = Int(table.AtTable);
        body["cH"] = ChatLines(table.Chat);
        var history = new JsonArray();
        foreach (var past in table.History)
        {
            history.Add(new JsonObject { ["sid"] = Int(past.Sid), ["d"] = Dice(past.Dice), ["bse"] = Cells(past.Cells) });
        }

        body["htr"] = history;
        if (table.Phase == BauCuaBonusPhase.Result)
        {
            var result = table.Result ?? throw new ArgumentException("A table in its result phase shows the result.", nameof(table));
            body["rs"] = ResultOf(result);
            body["eW"] = Winning(result.WinningGates);
            body["p"] = Own(table.OwnResult ?? BauCuaBonusOwnResult.Nothing);
        }

        return Frame(body);
    }

    /// <summary>
    /// 23002 or 23010, to the bettor alone (§6.2): every gate's <c>b</c> — its own total on that gate this round — and <c>v</c>, the
    /// table's. The client flies the difference from its last <c>b</c> (GCC:314-338) and rebuilds its "đặt lại" from <c>b ≠ 0</c>.
    /// </summary>
    public static JsonArray OwnBets(long command, IReadOnlyList<long> own, IReadOnlyList<long> totals)
    {
        if (command is not (BauCuaBonusWire.Bet or BauCuaBonusWire.Rebet))
        {
            throw new ArgumentOutOfRangeException(nameof(command), command, "A bet is answered 23002 or 23010.");
        }

        return Frame(new JsonObject { ["cmd"] = Int(command), ["bs"] = Gates(own, totals) });
    }

    /// <summary>23005: betting opens now; the client counts <c>tFB</c> from it (BCC:293-308).</summary>
    public static JsonArray Start(long sid) => Frame(new JsonObject { ["cmd"] = Int(BauCuaBonusWire.Start), ["sid"] = Int(sid) });

    /// <summary>
    /// 23007, the table's bets since the last (§6.3): every gate's total <c>v</c>, the chips each seated player put down since
    /// (<c>ps</c>; the rest of <c>v</c> flies from "the others", GCC:339-410), and how many are at the table.
    /// </summary>
    public static JsonArray UpdateBetting(IReadOnlyList<long> totals, IReadOnlyList<BauCuaBonusSeatBets> seatBets, int atTable)
    {
        ArgumentNullException.ThrowIfNull(seatBets);
        var bs = new JsonArray();
        for (var eid = 0; eid < 6; eid++)
        {
            bs.Add(new JsonObject { ["eid"] = Int(eid), ["v"] = Int(GateAt(totals, eid)) });
        }

        return Frame(new JsonObject { ["cmd"] = Int(BauCuaBonusWire.UpdateBetting), ["bs"] = bs, ["ps"] = SeatBets(seatBets), ["tTU"] = Int(atTable) });
    }

    /// <summary>23020, the seats and the count at the table (BCC:209-212).</summary>
    public static JsonArray Seats(IReadOnlyList<BauCuaBonusSeat> seats, int atTable) =>
        Frame(new JsonObject { ["cmd"] = Int(BauCuaBonusWire.Seats), ["tPs"] = Seats(seats), ["tTU"] = Int(atTable) });

    /// <summary>23026, the round's cells — sent once the close that drew them has committed (§6.4, §7).</summary>
    public static JsonArray BonusInfo(long sid, IReadOnlyList<BauCuaBonusCellShown> cells) =>
        Frame(new JsonObject { ["cmd"] = Int(BauCuaBonusWire.BonusInfo), ["sid"] = Int(sid), ["bse"] = Cells(cells) });

    /// <summary>
    /// 23006, to one zone once the round is paid (§6.5): the dice and the cells, the gates that won, what its player got back — stake
    /// included — and the seated players paid.
    /// </summary>
    public static JsonArray End(BauCuaBonusResult result, BauCuaBonusOwnResult own, IReadOnlyList<BauCuaBonusPaid> paid)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(paid);
        var ps = new JsonArray();
        foreach (var payee in paid)
        {
            ps.Add(new JsonObject { ["uid"] = Uid(payee.PlayerId), ["m"] = Int(payee.Gold), ["wm"] = Int(payee.Returned) });
        }

        return Frame(new JsonObject
        {
            ["cmd"] = Int(BauCuaBonusWire.End),
            ["sid"] = Int(result.Sid),
            ["rs"] = ResultOf(result),
            ["eW"] = Winning(result.WinningGates),
            ["p"] = Own(own),
            ["ps"] = ps,
        });
    }

    /// <summary>23022: the client closes the bowl and clears the gates (BCC:213-216).</summary>
    public static JsonArray Waiting() => Frame(new JsonObject { ["cmd"] = Int(BauCuaBonusWire.Waiting) });

    /// <summary>23016, the players at the table, the asker among them (§6.7).</summary>
    public static JsonArray Players(IReadOnlyList<BauCuaBonusSeat> players) =>
        Frame(new JsonObject { ["cmd"] = Int(BauCuaBonusWire.Players), ["ps"] = Seats(players) });

    /// <summary>23008, a line of the table's chat, told to every zone at the table — its writer's too (BCH:169-175).</summary>
    public static JsonArray Chat(BauCuaBonusChatShown line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return Frame(new JsonObject { ["cmd"] = Int(BauCuaBonusWire.Chat), ["uid"] = Uid(line.PlayerId), ["fu"] = line.DisplayName, ["mgs"] = line.Text });
    }

    /// <summary>The error frame, <c>[5,{cmd:1, mgs}]</c>, with no <c>c</c>: one would silence the client (MGN:954-956).</summary>
    public static JsonArray Error(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return Frame(new JsonObject { ["cmd"] = Int(BauCuaBonusWire.Error), ["mgs"] = message });
    }

    /// <summary>"Avatar{n−1}" of avatar id n (1..<see cref="AtlasAvatars"/>), the frame name of the client's atlas (GJR:113); else "Avatar0".</summary>
    public static string Avatar(int avatarId) =>
        "Avatar" + (avatarId is >= 1 and <= AtlasAvatars ? avatarId - 1 : 0).ToString(CultureInfo.InvariantCulture);

    private static JsonArray Gates(IReadOnlyList<long> own, IReadOnlyList<long> totals)
    {
        var bs = new JsonArray();
        for (var eid = 0; eid < 6; eid++)
        {
            bs.Add(new JsonObject { ["eid"] = Int(eid), ["b"] = Int(GateAt(own, eid)), ["v"] = Int(GateAt(totals, eid)) });
        }

        return bs;
    }

    /// <summary>What the family's array (by gate) holds for the client's <paramref name="eid"/>.</summary>
    private static long GateAt(IReadOnlyList<long> byGate, int eid)
    {
        ArgumentNullException.ThrowIfNull(byGate);
        if (byGate.Count != 6)
        {
            throw new ArgumentException("One amount for each of the six gates, by the family's gate.", nameof(byGate));
        }

        BauCuaBonusWire.TryGateOf(eid, out var gate);
        return byGate[gate];
    }

    private static JsonArray Cells(IReadOnlyList<BauCuaBonusCellShown> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var bse = new JsonArray();
        foreach (var cell in cells)
        {
            bse.Add(new JsonObject { ["eid"] = Int(BauCuaBonusWire.EidOf(cell.Gate)), ["mc"] = Int(cell.Dice), ["pm"] = Int(cell.Payout) });
        }

        return bse;
    }

    private static JsonArray Dice(BauCuaDice dice) =>
        [Int(BauCuaBonusWire.EidOf(dice.Die1)), Int(BauCuaBonusWire.EidOf(dice.Die2)), Int(BauCuaBonusWire.EidOf(dice.Die3))];

    private static JsonObject ResultOf(BauCuaBonusResult result) => new() { ["d"] = Dice(result.Dice), ["bse"] = Cells(result.Cells) };

    /// <summary><c>eW</c>: each gate shown on a die once, by <c>eid</c>, rising (BCC:347-348).</summary>
    private static JsonArray Winning(IReadOnlyList<int> gates)
    {
        var won = new JsonArray();
        foreach (var eid in gates.Select(BauCuaBonusWire.EidOf).Distinct().Order())
        {
            won.Add(new JsonObject { ["eid"] = Int(eid) });
        }

        return won;
    }

    private static JsonObject Own(BauCuaBonusOwnResult own)
    {
        var ews = new JsonArray();
        foreach (var gate in own.ReturnedByGate.Where(gate => gate.Amount > 0).OrderBy(gate => BauCuaBonusWire.EidOf(gate.Gate)))
        {
            ews.Add(new JsonObject { ["eid"] = Int(BauCuaBonusWire.EidOf(gate.Gate)), ["wm"] = Int(gate.Amount) });
        }

        return new JsonObject { ["wm"] = Int(own.Returned), ["ews"] = ews };
    }

    private static JsonArray SeatBets(IReadOnlyList<BauCuaBonusSeatBets> seatBets)
    {
        var ps = new JsonArray();
        foreach (var seat in seatBets)
        {
            var b = new JsonArray();
            foreach (var stake in seat.Bets.OrderBy(stake => BauCuaBonusWire.EidOf(stake.Gate)))
            {
                b.Add(new JsonObject { ["eid"] = Int(BauCuaBonusWire.EidOf(stake.Gate)), ["v"] = Int(stake.Amount) });
            }

            ps.Add(new JsonObject { ["uid"] = Uid(seat.PlayerId), ["b"] = b });
        }

        return ps;
    }

    private static JsonArray Seats(IReadOnlyList<BauCuaBonusSeat> seats)
    {
        ArgumentNullException.ThrowIfNull(seats);
        var list = new JsonArray();
        foreach (var seat in seats)
        {
            list.Add(new JsonObject
            {
                ["uid"] = Uid(seat.PlayerId),
                ["dn"] = seat.DisplayName,
                ["m"] = Int(seat.Gold),
                ["a"] = Avatar(seat.AvatarId),
            });
        }

        return list;
    }

    private static JsonArray ChatLines(IReadOnlyList<BauCuaBonusChatShown> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var list = new JsonArray();
        foreach (var line in lines)
        {
            list.Add(ChatLine(line));
        }

        return list;
    }

    private static JsonObject ChatLine(BauCuaBonusChatShown line) =>
        new() { ["uid"] = Uid(line.PlayerId), ["fu"] = line.DisplayName, ["mgs"] = line.Text };

    private static string Uid(long playerId) => playerId.ToString(CultureInfo.InvariantCulture);

    private static JsonArray Frame(JsonObject body) => [Int(5), body];

    private static JsonValue Int(long value) => JsonValue.Create(value);
}

/// <summary><c>gS</c> (BD:10-13): waiting for a round, betting (its bonus phase too: <c>bse</c> given), the result shown.</summary>
public enum BauCuaBonusPhase
{
    Waiting = 1,
    Betting = 2,
    Result = 3,
}

/// <summary>A bonus cell as shown: the family's gate, the number of dice it asks (<c>mc</c>) and its payout (<c>pm</c>).</summary>
public readonly record struct BauCuaBonusCellShown(int Gate, int Dice, int Payout);

/// <summary>A player at the table as a seat shows it: its gold and its avatar id.</summary>
public sealed record BauCuaBonusSeat(long PlayerId, string DisplayName, long Gold, int AvatarId);

/// <summary>A seated player's chips: this round's (a table), or since the last telling (23007).</summary>
public sealed record BauCuaBonusSeatBets(long PlayerId, IReadOnlyList<BauCuaStake> Bets);

/// <summary>A paid round of the table's history: its dice and its cells.</summary>
public sealed record BauCuaBonusPast(long Sid, BauCuaDice Dice, IReadOnlyList<BauCuaBonusCellShown> Cells);

/// <summary>A chat line as the table shows it: its writer and its words.</summary>
public sealed record BauCuaBonusChatShown(long PlayerId, string DisplayName, string Text);

/// <summary>A paid round's result, the same for every zone: its dice, its cells and the gates shown.</summary>
public sealed record BauCuaBonusResult(long Sid, BauCuaDice Dice, IReadOnlyList<BauCuaBonusCellShown> Cells, IReadOnlyList<int> WinningGates);

/// <summary>What one player got back from a round, stake included: in all, and gate by gate.</summary>
public sealed record BauCuaBonusOwnResult(long Returned, IReadOnlyList<BauCuaStake> ReturnedByGate)
{
    /// <summary>A player who did not bet: <c>{wm: 0, ews: []}</c>.</summary>
    public static BauCuaBonusOwnResult Nothing { get; } = new(0, []);
}

/// <summary>A seated player paid: its gold after the settlement and what it got back.</summary>
public sealed record BauCuaBonusPaid(long PlayerId, long Gold, long Returned);

/// <param name="Sid">The round's number.</param>
/// <param name="RemainingMilliseconds">Until the close, while betting; 0 otherwise.</param>
/// <param name="Cells">The round's cells once drawn — null before its close (never shown then, contract §7).</param>
/// <param name="Own">The zone's player's stakes this round, by the family's gate.</param>
/// <param name="Totals">The table's, by the family's gate.</param>
/// <param name="SeatBets">The seated players' stakes this round, while betting.</param>
/// <param name="Seats">The players at the table.</param>
/// <param name="AtTable">How many are at the table, the zone's player counted.</param>
/// <param name="History">The paid rounds shown, oldest first.</param>
/// <param name="Result">The round's result, in its result phase only.</param>
/// <param name="OwnResult">What the zone's player got back, in its result phase.</param>
public sealed record BauCuaBonusSnapshot(
    long Sid,
    BauCuaBonusPhase Phase,
    long RemainingMilliseconds,
    IReadOnlyList<BauCuaBonusCellShown>? Cells,
    IReadOnlyList<long> Own,
    IReadOnlyList<long> Totals,
    IReadOnlyList<BauCuaBonusSeatBets>? SeatBets,
    IReadOnlyList<BauCuaBonusSeat> Seats,
    int AtTable,
    IReadOnlyList<BauCuaBonusChatShown> Chat,
    IReadOnlyList<BauCuaBonusPast> History,
    BauCuaBonusResult? Result = null,
    BauCuaBonusOwnResult? OwnResult = null);
