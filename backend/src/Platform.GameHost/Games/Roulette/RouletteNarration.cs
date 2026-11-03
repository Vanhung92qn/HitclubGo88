using Games.Roulette;
using Platform.Infrastructure.Games.Roulette;
using Platform.Protocol.Roulette;

namespace Platform.GameHost.Games.Roulette;

/// <summary>The table as this host shows it now: the round, the phase it is told in, the money on its gates, its facts.</summary>
/// <param name="Wins">What the round paid: in phase 4 of a settled round only.</param>
/// <param name="TableVersion">
/// The version of the <c>tsu</c> that told this phase. A join or a catch-up tells the table one below it: a <c>tsu</c> of this phase or a
/// later one, queued after the join by the narrator, is then never older than what the client holds (BTGameStateTable.ts:209-224 panics on that).
/// </param>
internal sealed record RouletteView(
    RouletteRoundRecord Round,
    RoulettePhase Phase,
    DateTimeOffset Starts,
    DateTimeOffset End,
    IReadOnlyDictionary<int, long> GateTotals,
    RouletteTableFacts Facts,
    RouletteRoundWins? Wins,
    long TableVersion = 0,
    RouletteJackpotShown? Jackpot = null)
{
    /// <summary>The number may be told: phase 4 of a settled round, and of no other.</summary>
    public bool ResultShown => Phase == RoulettePhase.Finish && Round.Status == RouletteRoundStatus.Settled;

    public long StartsMilliseconds => Starts.ToUnixTimeMilliseconds();

    public long EndMilliseconds => End.ToUnixTimeMilliseconds();
}

/// <summary>Pure rules of what the table tells: the phase a round is shown in, the result, the wins, the table's facts.</summary>
internal static class RouletteNarration
{
    private const int LuckyBonusType = 5;

    /// <summary>The results the road and the hot and cold numbers are drawn from at a round's opening: the smallest statistics block.</summary>
    public const int ResultsRead = 50;

    /// <summary>Who the virtual crowd's bets are settled as, within <see cref="Wins"/> only: no player's id (ids start at 1).</summary>
    public const long CrowdBettor = 0;

    /// <summary>A phase held past its end (a settlement late, no next round yet) is told to end this much later.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(3);

    /// <summary>The chips the client is told (<c>rob</c>, approved Q2): 1K to 50M, whole coins; the first is the least bet (GameWriter3959.ts:116).</summary>
    public static readonly IReadOnlyList<long> Chips =
        [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 50_000_000];

    /// <summary>
    /// The phase a round is told in at <paramref name="now"/> (the database's clock), and its window. The clock decides, the round's status bounds it: an
    /// open round past its close is shown locked (no bet is taken after closes_at whatever the status); a closed one is held locked until it is settled: its
    /// <c>pfe</c> needs the settlement. A refunded one is held LOCKED, never phase 4: it has no number, and without one the client spins to nothing
    /// (docs/HOP-DONG-ROULETTE.md §4.6); the next round's phase 0 clears it. A phase past its end is told to end <see cref="Hold"/> later, so the client
    /// waits rather than giving up on it.
    /// </summary>
    public static (RoulettePhase Phase, DateTimeOffset Starts, DateTimeOffset End) Shown(RouletteRoundRecord round, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(round);
        var times = round.Times;
        var window = times.PhaseAt(now);
        (RoulettePhase Phase, DateTimeOffset Starts, DateTimeOffset End) shown = round.Status switch
        {
            RouletteRoundStatus.Open or RouletteRoundStatus.Closed when window.Phase >= RoulettePhase.EndBetting => (RoulettePhase.EndBetting, times.Closes, times.Settles),
            RouletteRoundStatus.Voiding or RouletteRoundStatus.Voided when window.Phase >= RoulettePhase.EndBetting => (RoulettePhase.EndBetting, times.Closes, times.Settles),
            RouletteRoundStatus.Voiding or RouletteRoundStatus.Voided => (RoulettePhase.EndBetting, round.ClosedAt ?? now, times.Settles),
            _ => (window.Phase, window.Starts, window.DeclaredEnd),
        };

        return shown.End < now + Hold && now >= shown.Starts && IsHeld(round, shown.Phase, now)
            ? shown with { End = now + Hold }
            : shown;
    }

    /// <summary>What phase 4 reveals of a settled round. A round without a number has nothing to reveal: asking is a bug of the narrator.</summary>
    public static RouletteResult Result(RouletteRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        var number = round.Result ?? throw new InvalidOperationException($"Roulette round {round.Id} has no number to tell.");
        return new RouletteResult(number, Gates.Winning(number));
    }

    /// <summary>The table's facts with the numbers of the newest settled rounds, newest first: its rules, chips, road, hot and cold numbers.</summary>
    public static RouletteTableFacts Facts(RouletteOptions options, IReadOnlyList<RouletteRoadRow> newestFirst, long? jackpot = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(newestFirst);
        var block = newestFirst.Count == 0 ? null : RoundStatistics.Of([.. newestFirst.Select(row => row.Number)], RouletteNarration.ResultsRead);
        return new RouletteTableFacts(
            [.. GateLimits.AllGroups.Select(group => new RouletteGroupRule((int)group, Paytable.Odds(group), options.Limits.OfGroup(group)))],
            Chips,
            [.. newestFirst.Take(RouletteWire.RoadLength).Select(Cell)],
            block?.Hot ?? [],
            block?.Cold ?? [],
            jackpot);
    }

    /// <summary>A settled round on the bar and in the statistics: 5 where the Wealth God came (the client frames the cell, GateBonus3959.ts:59), 1 where the jackpot popped.</summary>
    public static RouletteRoadCell Cell(RouletteRoadRow row) => new(row.Number, row.Lucky ? LuckyBonusType : 0, row.Popped ? 1 : 0);

    /// <summary>A block of the statistics popups, as the rules counted it.</summary>
    public static RouletteStatisticBlock Block(StatisticsBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return new RouletteStatisticBlock(
            block.Hot,
            block.Cold,
            [.. block.Numbers.Select(share => share.Percent)],
            block.Red.Percent,
            block.Black.Percent,
            block.Odd.Percent,
            block.Even.Percent,
            block.Low.Percent,
            block.High.Percent,
            [.. block.Columns.Select(share => share.Percent)],
            [.. block.Dozens.Select(share => share.Percent)]);
    }

    /// <summary>
    /// What the round paid, gate by gate and player by player, from its live bets and its number: the settlement's own rules
    /// (<see cref="RoundRules.Settle"/>), so the frames tell exactly what the ledger moved. With what the virtual table showed bet (<paramref name="shown"/>), settled by the same rules on the same number: its guests
    /// among the players, under their ids; its crowd as one more bettor, <see cref="CrowdBettor"/> — never seated, never a recipient —, which the frames tell under "a" with every other player who is not seated.
    /// </summary>
    public static RouletteRoundWins Wins(RouletteRoundRecord round, IReadOnlyList<PlacedBet> bets, IReadOnlyList<long> seated, RouletteShownBets? shown = null)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(seated);
        var number = round.Result ?? throw new InvalidOperationException($"Roulette round {round.Id} has no number to settle by.");
        if (shown is { } virtualBets && (virtualBets.Guests.Count > 0 || virtualBets.Crowd.Count > 0))
        {
            // The virtual bets after the players', in their order: the rules take every bet once, in the order it was placed.
            var next = bets.Count > 0 ? bets.Max(bet => bet.BetId) : 0;
            bets =
            [
                .. bets,
                .. virtualBets.Guests.Select(bet => bet with { BetId = ++next }),
                .. virtualBets.Crowd.OrderBy(gate => gate.Key).Select(gate => new PlacedBet(++next, CrowdBettor, gate.Key, gate.Value)),
            ];
        }

        var outcome = RoundRules.Settle(bets, number);
        var players = outcome.Bets
            .GroupBy(bet => bet.PlayerId)
            .ToDictionary(
                group => group.Key,
                group => new RoulettePlayerWins(
                    group.Key,
                    [.. group.GroupBy(bet => bet.GateId)
                        .OrderBy(gate => gate.Key)
                        .Select(gate => new RouletteGateWin(gate.Key, gate.Sum(bet => bet.Amount), gate.Sum(bet => bet.Returned)))]));
        return new RouletteRoundWins(seated, players);
    }

    /// <summary>
    /// The bets placed since the table's last <c>tbr</c>, as its <c>lbd</c> tells them: a seated player's by gate under its id, in seat order; everybody
    /// else's summed by gate, with the virtual table's crowd (<paramref name="crowd"/>, by gate).
    /// </summary>
    public static RouletteNewBets NewBets(IReadOnlyList<PlacedBet> bets, IReadOnlyList<long> seated, IReadOnlyDictionary<int, long>? crowd = null)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(seated);
        if (bets.Count == 0 && (crowd is null || crowd.Count == 0))
        {
            return RouletteNewBets.None;
        }

        var seatOf = new Dictionary<long, int>(seated.Count);
        for (var seat = 0; seat < seated.Count; seat++)
        {
            seatOf.TryAdd(seated[seat], seat);
        }

        var bySeated = new Dictionary<long, Dictionary<int, long>>();
        var others = new Dictionary<int, long>();
        foreach (var bet in bets)
        {
            var gates = others;
            if (seatOf.ContainsKey(bet.PlayerId) && !bySeated.TryGetValue(bet.PlayerId, out gates))
            {
                bySeated[bet.PlayerId] = gates = [];
            }

            gates[bet.GateId] = gates.GetValueOrDefault(bet.GateId) + bet.Amount;
        }

        foreach (var (gate, amount) in crowd ?? new Dictionary<int, long>())
        {
            others[gate] = others.GetValueOrDefault(gate) + amount;
        }

        return new RouletteNewBets(
            [.. bySeated.OrderBy(pair => seatOf[pair.Key]).Select(pair => new RoulettePlayerBets(pair.Key, pair.Value))],
            others);
    }

    /// <summary>Whether the phase stays past its end: the settlement or the next round has not come yet.</summary>
    private static bool IsHeld(RouletteRoundRecord round, RoulettePhase phase, DateTimeOffset now) =>
        phase switch
        {
            RoulettePhase.Finish => now >= round.Times.Ends,
            RoulettePhase.EndBetting => round.IsLive || round.Status == RouletteRoundStatus.Voided,
            _ => false,
        };
}
