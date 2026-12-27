using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Protocol.Cc30;

namespace Platform.Protocol.Baccarat.Classic;

/// <summary>
/// What a Baccarat Classic table's rules panel is told (docs/cong/go88/HOP-DONG-BACCARAT-3997.md §5, §7.1). 🔴 All three
/// travel together or none of them does: <c>_makeScriptChangePayouts</c> (GW:451-461) updates nothing unless
/// <c>mxa &amp;&amp; gr &amp;&amp; er</c> are ALL truthy, so a frame that carries two of them has written the player's rules
/// panel with nothing.
/// </summary>
/// <param name="GateLimits">The most one player may hold on each gate, BY WIRE GATE 1..5, whole coins (<c>mxa</c>).</param>
/// <param name="GateReturns">What each gate returns IN TOTAL, by wire gate 1..5, in <see cref="BaccaratClassicWire.RateUnit"/>ths (<c>gr</c> prints the NET).</param>
/// <param name="Chips">The chips the client lays out, smallest first (<c>rob</c>; GW:525-526 takes the first as the least bet).</param>
public sealed record BaccaratClassicFacts(
    IReadOnlyList<long> GateLimits,
    IReadOnlyList<int> GateReturns,
    IReadOnlyList<long> Chips);

/// <summary>
/// The newest result the table has shown, as <c>lhr</c> tells it (GW:304-316). 🔴 The client READS none of these three:
/// <c>_updateAnalytis</c> throws the parsed value away and re-asks the statistics REST call (BTAnalytics_v2.js:70-84), so
/// the field is a nudge to refresh. It is written honestly all the same, and it must be absent while no round has ended.
/// </summary>
/// <param name="WireWinner">The winning gate of the round, in this bundle's numbering (2 Player, 4 Banker, 3 Tie).</param>
public readonly record struct BaccaratClassicLastResult(int WireWinner, bool PlayerPair, bool BankerPair, int PlayerPoints, int BankerPoints);

/// <summary>One hand as <c>cif</c> tells it (GW97:388-428).</summary>
/// <param name="Cards">Two or three card numbers, 0 to 51: suit × 13 + rank − 1 — the same numbering as Games.Baccarat.Card.</param>
/// <param name="TwoCardPoints">The points of the first two cards, shown while the third is dealt.</param>
/// <param name="Points">The final points.</param>
/// <param name="Pair">Whether the first two cards are a pair: the client lights that hand's pair box by this flag.</param>
public sealed record BaccaratClassicHand(IReadOnlyList<int> Cards, int TwoCardPoints, int Points, bool Pair);

/// <summary>Both hands and the gates they win, as the phase-3 and phase-4 player frames carry them.</summary>
/// <param name="WireWinningGates">
/// The gates the coup wins, in this bundle's numbering. 🔴 On a tie send gate 3 and NOT 2 or 4: the client appends ",2,4"
/// itself when it sees a 3 (FinishState3997.js:78-80), and a server that sends them as well makes it count them twice.
/// </param>
public sealed record BaccaratClassicReveal(BaccaratClassicHand Player, BaccaratClassicHand Banker, IReadOnlyList<int> WireWinningGates);

/// <summary>What one player got back from one gate of a finished round, whole coins.</summary>
/// <param name="WireGate">The gate in this bundle's numbering.</param>
public readonly record struct BaccaratClassicGateWin(int WireGate, long Returned);

/// <summary>What one player got back in a finished round: the whole, and the part that is a tie's refund.</summary>
/// <param name="Won">What the player's winning gates returned, whole coins (its <c>wam</c>, or its row of <c>pwrs</c>).</param>
/// <param name="Refunded">What a tie gave back, whole coins (<c>tam</c>, or the third field of <c>pwrs</c>).</param>
/// <param name="Gates">The player's gates that returned something: where its chips fly back from (<c>brs</c>, <c>prd</c>).</param>
public sealed record BaccaratClassicWin(long Won, long Refunded, IReadOnlyList<BaccaratClassicGateWin> Gates);

/// <summary>
/// What a finished round paid, for the whole table: what each gate gave back (<c>tbrs</c>), and what each player did
/// (<c>pwrs</c>, <c>prd</c>, and the recipient's own <c>wam</c>/<c>tam</c>/<c>brs</c>).
/// </summary>
/// <param name="GateReturns">The table's return per gate, by wire gate, whole coins.</param>
/// <param name="Players">Every player who got something back, by player id.</param>
public sealed record BaccaratClassicWins(IReadOnlyDictionary<int, long> GateReturns, IReadOnlyDictionary<long, BaccaratClassicWin> Players);

/// <summary>
/// What changed at the table since the last frame (<c>le</c>, contract §7.2): the bets told, who came and who left. Left
/// out when nothing changed — the client redraws its player list on it.
/// </summary>
/// <param name="Bets">One entry a bettor: its player id and its money per WIRE gate, whole coins (<c>le.lbds</c>).</param>
/// <param name="Joined">The seats of the players that came (<c>le.jps</c>, each written as a <c>pi</c> row).</param>
/// <param name="Left">The player ids that left (<c>le.lps</c>).</param>
/// <param name="PlayerCount">The table's count after the change (<c>le.cps</c>).</param>
public sealed record BaccaratClassicChanges(
    IReadOnlyList<BaccaratClassicBets> Bets,
    IReadOnlyList<Cc30TableSeat> Joined,
    IReadOnlyList<long> Left,
    int PlayerCount)
{
    public bool IsEmpty => Bets.Count == 0 && Joined.Count == 0 && Left.Count == 0;
}

/// <summary>One bettor's money per wire gate in a <c>le.lbds</c> entry, whole coins.</summary>
public sealed record BaccaratClassicBets(long PlayerId, IReadOnlyDictionary<int, long> Gates);

/// <summary>
/// A Baccarat Classic TABLE frame (contract §7). Every field but the clock and the version may be left out — the client
/// keeps what it last held — but a frame that opens a phase carries the whole table, because a client may have joined one
/// frame ago.
/// </summary>
/// <param name="Version">🔴 A table frame is taken only when its version is above the last one the client holds.</param>
/// <param name="Seated">The players the table draws, in seat order; past <see cref="BaccaratClassicWire.SeatCount"/> the client stands them.</param>
/// <param name="PlayerCount">Everybody in the room, seated and standing (<c>cps</c>).</param>
/// <param name="GateTotals">The table's money per WIRE gate, whole coins — written in hundredths.</param>
/// <param name="GateBettors">How many players are on each wire gate; left out when it is not counted.</param>
/// <param name="Road">The winning gate of each finished round, NEWEST FIRST, in wire numbering — the client draws at most twelve and pops the first (TableHistoryBacarat.js:29-48). 🔴 Left out while no round has ended.</param>
public sealed record BaccaratClassicTable
{
    public required string TableId { get; init; }

    public required long Version { get; init; }

    public required long GameNumber { get; init; }

    public required int Phase { get; init; }

    public required long PhaseStartsMilliseconds { get; init; }

    public required long PhaseEndMilliseconds { get; init; }

    public required IReadOnlyList<Cc30TableSeat> Seated { get; init; }

    public required int PlayerCount { get; init; }

    public IReadOnlyDictionary<int, long>? GateTotals { get; init; }

    public IReadOnlyDictionary<int, int>? GateBettors { get; init; }

    public BaccaratClassicFacts? Facts { get; init; }

    public IReadOnlyList<int>? Road { get; init; }

    public BaccaratClassicLastResult? LastResult { get; init; }

    public BaccaratClassicChanges? Changes { get; init; }
}

/// <summary>
/// A Baccarat Classic PLAYER frame (contract §8): the player's own row and, at phase 3 and phase 4, the result — this
/// bundle draws the coup and the money from the PLAYER's frame, not the table's.
/// </summary>
/// <param name="Version">Strictly increasing for the client that receives it; an older one is dropped.</param>
/// <param name="Stakes">The player's money per WIRE gate in the round, whole coins (<c>pbds</c>).</param>
/// <param name="Staked">What it has in the round in all, whole coins (<c>ttbam</c>).</param>
/// <param name="SqueezeGate">Which hand this player may squeeze: 2 the Player's, 4 the Banker's; none when it may not (<c>gc</c>).</param>
/// <param name="CommandId">Only on the private frame that answers a command.</param>
public sealed record BaccaratClassicPlayer
{
    public required long PlayerId { get; init; }

    public required long Version { get; init; }

    public required long GameNumber { get; init; }

    public required string TableId { get; init; }

    public required int Phase { get; init; }

    public required long PhaseStartsMilliseconds { get; init; }

    public required long PhaseEndMilliseconds { get; init; }

    public required Cc30TableSeat Me { get; init; }

    public required IReadOnlyDictionary<int, long> Stakes { get; init; }

    public long Staked { get; init; }

    public int? SqueezeGate { get; init; }

    public BaccaratClassicReveal? Reveal { get; init; }

    public BaccaratClassicWins? Wins { get; init; }

    public string? CommandId { get; init; }
}

/// <summary>
/// The bodies of Baccarat Classic's two frames, each field spelled as the bundle's writer reads it
/// (subgames/ktek_rng_3997/scripts/T132/GameWriterBacarat.js = GW, …/T351/GameWriter3997.js = GW97,
/// …/T351/FinishState3997.js = FIN). Money: whole coins IN, hundredths written wherever the client multiplies by 100
/// (<c>ps</c>, <c>tbds</c>, <c>pbds</c>, <c>brs</c>, <c>tbrs</c>, <c>pwrs</c>, <c>prd</c>), whole coins where it does not
/// (<c>mxa</c>, <c>rob</c>, and 🔴 <c>wam</c>, <c>tam</c>, <c>ttbam</c>, which the client prints unscaled beside fields it
/// does scale).
/// <para>
/// 🔴 Every gate number written here is this bundle's (<see cref="BaccaratClassicGates"/>), never the family's: the
/// callers translate before they build a record, and nothing in this class translates again.
/// </para>
/// </summary>
public static class BaccaratClassicFrames
{
    /// <summary>🔴 <c>gn</c> is a STRING, "#" and the number: a number here throws inside the client while it opens a result.</summary>
    public static string GameNumber(long gn) => "#" + gn.ToString(CultureInfo.InvariantCulture);

    /// <summary>Whole coins as hundredths, shortest form: 1_950 → "19.5", 1_000 → "10".</summary>
    public static string Hundredths(long coins) => (coins / 100m).ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary><c>cs</c>: "phase:starts:end", epoch milliseconds — the client splits it and fills st, nt and clt itself (GS:2147-2175).</summary>
    public static string Cs(int phase, long startsMilliseconds, long endMilliseconds) =>
        string.Create(CultureInfo.InvariantCulture, $"{phase}:{startsMilliseconds}:{endMilliseconds}");

    /// <summary>One seat: "id:name:avatar:hundredths:" (GW:111-119 reads four fields and scales the fourth by 100).</summary>
    public static string SeatText(Cc30TableSeat seat) => string.Create(
        CultureInfo.InvariantCulture,
        $"{seat.PlayerId}:{KtekTableFrames.Clean(seat.DisplayName)}:{KtekTableFrames.Clean(seat.Avatar)}:{Hundredths(seat.Money)}:");

    /// <summary><c>ps</c>: the seats, "," between (GW:187-203 seats them in order, the recipient first).</summary>
    public static string Seats(IEnumerable<Cc30TableSeat> seats)
    {
        ArgumentNullException.ThrowIfNull(seats);
        return string.Join(',', seats.Select(SeatText));
    }

    /// <summary><c>pi</c>: the recipient's own row, "id:name:avatar:hundredths:0:" (the 0 is uenv).</summary>
    public static string PlayerInfo(Cc30TableSeat me) => SeatText(me) + "0:";

    /// <summary>"gate:hundredths,…" by ascending wire gate, zero amounts left out (<c>pbds</c>, <c>brs</c>, <c>tbrs</c>).</summary>
    public static string GateAmounts(IReadOnlyDictionary<int, long> coins)
    {
        ArgumentNullException.ThrowIfNull(coins);
        return string.Join(',', coins.Where(pair => pair.Value != 0).OrderBy(pair => pair.Key)
            .Select(pair => string.Create(CultureInfo.InvariantCulture, $"{pair.Key}:{Hundredths(pair.Value)}")));
    }

    /// <summary>
    /// <c>tbds</c>: "gate:hundredths[:bettors],…" by ascending wire gate (GW:122-140). A gate with no money is left out;
    /// the count rides only where it is known.
    /// </summary>
    public static string TableGateAmounts(IReadOnlyDictionary<int, long> coins, IReadOnlyDictionary<int, int>? bettors)
    {
        ArgumentNullException.ThrowIfNull(coins);
        return string.Join(',', coins.Where(pair => pair.Value != 0).OrderBy(pair => pair.Key).Select(pair =>
            bettors is not null && bettors.TryGetValue(pair.Key, out var count)
                ? string.Create(CultureInfo.InvariantCulture, $"{pair.Key}:{Hundredths(pair.Value)}:{count}")
                : string.Create(CultureInfo.InvariantCulture, $"{pair.Key}:{Hundredths(pair.Value)}")));
    }

    /// <summary>
    /// <c>mxa</c>: "gate:limit,…" in WHOLE coins by ascending wire gate (<c>_getMaxBet</c>, GW:204-217, scales nothing and
    /// takes the LARGEST as the tray's ceiling; GS:2159-2171 keys the client's gates by these ids). All five: a gate the
    /// client has no key for cannot be bet.
    /// </summary>
    public static string GateLimits(IReadOnlyList<long> byWireGate)
    {
        ArgumentNullException.ThrowIfNull(byWireGate);
        RequireAllGates(byWireGate.Count, nameof(byWireGate));
        return string.Join(',', byWireGate.Select((limit, index) => limit > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{index + 1}:{limit}")
            : throw new ArgumentOutOfRangeException(nameof(byWireGate), limit, "A gate's limit is above 0.")));
    }

    /// <summary>
    /// <c>gr</c>: five items by POSITION, not by key — the box at index i prints <c>gateRates[i]</c> verbatim
    /// (BTCompoBet.js:54-63 → BTBetItem.js:44-46), and <c>_getGateRates</c> only respaces "a:b" into "a : b"
    /// (GW:218-227). Each item is "1:&lt;net&gt;", the NET of the total return — Kim Tài's "gate|1:N" shape would print
    /// the gate number in the box.
    /// </summary>
    public static string GateRates(IReadOnlyList<int> totalsByWireGate)
    {
        ArgumentNullException.ThrowIfNull(totalsByWireGate);
        RequireAllGates(totalsByWireGate.Count, nameof(totalsByWireGate));
        return string.Join(',', totalsByWireGate.Select(total => "1:" + NetRate(total)));
    }

    /// <summary>
    /// The net a box prints after "1 : ": the total return less the stake — 20,000 → "1", 19,500 → "0.95",
    /// 160,000 → "15". A total at or below the stake would print "0" or a negative, which no rules image shows.
    /// </summary>
    public static string NetRate(int totalInUnits) =>
        totalInUnits > BaccaratClassicWire.RateUnit
            ? ((totalInUnits - BaccaratClassicWire.RateUnit) / (decimal)BaccaratClassicWire.RateUnit).ToString("0.####", CultureInfo.InvariantCulture)
            : throw new ArgumentOutOfRangeException(nameof(totalInUnits), totalInUnits, "A gate returns more than the stake.");

    /// <summary><c>rob</c>: the chips, whole coins, "," between; the first is the least bet (GW:525-526).</summary>
    public static string Chips(IReadOnlyList<long> chips)
    {
        ArgumentNullException.ThrowIfNull(chips);
        return chips.Count > 0
            ? string.Join(',', chips.Select(chip => chip.ToString(CultureInfo.InvariantCulture)))
            : throw new ArgumentOutOfRangeException(nameof(chips), "A table lays out at least one chip.");
    }

    /// <summary>
    /// <c>cif</c>: "&lt;p1;p2[;p3]&gt;:&lt;two-card points&gt;:&lt;final points&gt;:&lt;0|1 pair&gt;" for the Player, a
    /// comma, then the Banker's (GW97:388-428).
    /// </summary>
    public static string CardResult(BaccaratClassicReveal reveal)
    {
        ArgumentNullException.ThrowIfNull(reveal);
        return HandText(reveal.Player) + "," + HandText(reveal.Banker);
    }

    /// <summary><c>gwrs</c>: the winning gates, ascending, "," between (FIN:78-80 adds 2 and 4 itself when a 3 is there).</summary>
    public static string WinningGates(IReadOnlyList<int> wireGates)
    {
        ArgumentNullException.ThrowIfNull(wireGates);
        return string.Join(',', wireGates.Order().Select(gate => gate.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// <c>pwrs</c>: "id:won hundredths[:refunded hundredths],…" for EVERY OTHER player — the recipient's own comes from
    /// <c>wam</c> and <c>tam</c>, and a row under its own id would draw it twice (GW:143-174 skips the context player).
    /// </summary>
    public static string PlayerWins(BaccaratClassicWins wins, long me)
    {
        ArgumentNullException.ThrowIfNull(wins);
        return string.Join(',', wins.Players
            .Where(paid => paid.Key != me && (paid.Value.Won > 0 || paid.Value.Refunded > 0))
            .OrderBy(paid => paid.Key)
            .Select(paid => paid.Value.Refunded > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{paid.Key}:{Hundredths(paid.Value.Won)}:{Hundredths(paid.Value.Refunded)}")
                : string.Create(CultureInfo.InvariantCulture, $"{paid.Key}:{Hundredths(paid.Value.Won)}")));
    }

    /// <summary>
    /// <c>prd</c>: "&lt;id&gt;:&lt;gate&gt;|&lt;hundredths&gt;;…,…" — whose chips fly back out of which winning box
    /// (FIN:104-124). A player with nothing back is left out.
    /// </summary>
    public static string PlayerReturns(BaccaratClassicWins wins)
    {
        ArgumentNullException.ThrowIfNull(wins);
        return string.Join(',', wins.Players
            .Where(paid => paid.Value.Gates.Count > 0)
            .OrderBy(paid => paid.Key)
            .Select(paid => string.Create(
                CultureInfo.InvariantCulture,
                $"{paid.Key}:{string.Join(';', paid.Value.Gates.OrderBy(gate => gate.WireGate).Select(gate => string.Create(CultureInfo.InvariantCulture, $"{gate.WireGate}|{Hundredths(gate.Returned)}")))}")));
    }

    /// <summary><c>lhr</c>: "winner,playerPair;bankerPair,playerPoints;bankerPoints" (GW:304-316).</summary>
    public static string LastResult(BaccaratClassicLastResult result) => string.Create(
        CultureInfo.InvariantCulture,
        $"{result.WireWinner},{Flag(result.PlayerPair)};{Flag(result.BankerPair)},{result.PlayerPoints};{result.BankerPoints}");

    /// <summary>The body of a TABLE frame.</summary>
    public static JsonObject Table(BaccaratClassicTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var json = new JsonObject
        {
            // Both spellings: the client reads tableId, and falls back to tId (GS:1707, 1863).
            ["tableId"] = table.TableId,
            ["tId"] = table.TableId,
            ["version"] = table.Version,
            ["gn"] = GameNumber(table.GameNumber),
            ["cs"] = Cs(table.Phase, table.PhaseStartsMilliseconds, table.PhaseEndMilliseconds),
            ["ps"] = Seats(table.Seated),
            ["cps"] = table.PlayerCount,
        };
        if (table.GateTotals is { Count: > 0 })
        {
            json["tbds"] = TableGateAmounts(table.GateTotals, table.GateBettors);
        }

        if (table.Facts is { } facts)
        {
            // All three or none (GW:451-461).
            json["mxa"] = GateLimits(facts.GateLimits);
            json["gr"] = GateRates(facts.GateReturns);
            json["er"] = "1";
            json["rob"] = Chips(facts.Chips);
        }

        // 🔴 Only once a round has ended: an empty rh paints an empty strip over the table (the lead, 2026-12-27).
        if (table.Road is { Count: > 0 } road)
        {
            json["rh"] = string.Join(',', road.Select(gate => gate.ToString(CultureInfo.InvariantCulture)));
        }

        if (table.LastResult is { } last)
        {
            json["lhr"] = LastResult(last);
        }

        if (table.Changes is { } changes && !changes.IsEmpty)
        {
            json["le"] = Changes(changes);
        }

        return json;
    }

    /// <summary>The body of a PLAYER frame.</summary>
    public static JsonObject Player(BaccaratClassicPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var json = new JsonObject
        {
            ["pi"] = PlayerInfo(player.Me),
            // The frame names its table, so a multi-state push finds the table frame beside it (GS:1127).
            ["tbId"] = player.TableId,
            ["version"] = player.Version,
            ["gn"] = GameNumber(player.GameNumber),
            ["cs"] = Cs(player.Phase, player.PhaseStartsMilliseconds, player.PhaseEndMilliseconds),
            ["pbds"] = GateAmounts(player.Stakes),
            // 🔴 WHOLE coins, not hundredths: the client prints ttbam as it comes (BettingStateBacarat.js:191-196,
            // convertNumberToK(t)), while pbds beside it is scaled by 100 (GW:122-140).
            ["ttbam"] = player.Staked,
        };
        if (player.SqueezeGate is { } squeeze)
        {
            json["gc"] = squeeze;
        }

        if (player.Reveal is { } reveal)
        {
            json["cif"] = CardResult(reveal);
            json["gwrs"] = WinningGates(reveal.WireWinningGates);
        }

        if (player.Wins is { } wins)
        {
            var mine = wins.Players.GetValueOrDefault(player.PlayerId);
            json["tbrs"] = GateAmounts(wins.GateReturns);
            json["brs"] = GateAmounts(mine is null
                ? new Dictionary<int, long>()
                : mine.Gates.ToDictionary(gate => gate.WireGate, gate => gate.Returned));
            json["pwrs"] = PlayerWins(wins, player.PlayerId);
            json["prd"] = PlayerReturns(wins);
            // 🔴 WHOLE coins, where pwrs beside them is hundredths: _parseWinnerResult scales the OTHER players' amounts
            // by 100 and takes wam and tam as they come (GW:143-174), and both end in one showWonAmountFor (FIN:126-140).
            json["wam"] = mine?.Won ?? 0;
            json["tam"] = mine?.Refunded ?? 0;
        }

        KtekTableFrames.AddCommand(json, player.CommandId);
        return json;
    }

    /// <summary><c>le</c>: the bets told, who came, who left, and the count after (GW:859-907, 957-1007).</summary>
    private static JsonObject Changes(BaccaratClassicChanges changes)
    {
        var json = new JsonObject { ["cps"] = changes.PlayerCount };
        if (changes.Bets.Count > 0)
        {
            var bets = new JsonArray();
            foreach (var bettor in changes.Bets)
            {
                bets.Add(new JsonObject
                {
                    [bettor.PlayerId.ToString(CultureInfo.InvariantCulture)] = GateAmounts(bettor.Gates),
                });
            }

            json["lbds"] = bets;
        }

        if (changes.Joined.Count > 0)
        {
            json["jps"] = string.Join(',', changes.Joined.Select(SeatText));
        }

        if (changes.Left.Count > 0)
        {
            json["lps"] = string.Join(',', changes.Left.Select(id => id.ToString(CultureInfo.InvariantCulture)));
        }

        return json;
    }

    private static string HandText(BaccaratClassicHand hand)
    {
        ArgumentNullException.ThrowIfNull(hand);
        if (hand.Cards.Count is < 2 or > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(hand), hand.Cards.Count, "A hand holds two or three cards.");
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{string.Join(';', hand.Cards.Select(card => card.ToString(CultureInfo.InvariantCulture)))}:{hand.TwoCardPoints}:{hand.Points}:{Flag(hand.Pair)}");
    }

    private static string Flag(bool set) => set ? "1" : "0";

    private static void RequireAllGates(int count, string name)
    {
        if (count != BaccaratClassicWire.GateCount)
        {
            throw new ArgumentOutOfRangeException(name, count, "A gate list holds one item per gate.");
        }
    }
}
