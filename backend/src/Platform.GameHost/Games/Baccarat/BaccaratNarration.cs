using Games.Baccarat;
using Platform.Infrastructure.Games.Baccarat;
using Platform.Protocol.Baccarat;

namespace Platform.GameHost.Games.Baccarat;

/// <summary>The table as this host shows it now: the round, the phase it is told in, the money on its gates, its facts.</summary>
/// <param name="Wins">What the round paid: in phase 4 of a settled round only.</param>
/// <param name="TableVersion">
/// The version of the <c>tsu</c> that told this phase. A join or a catch-up tells the table one below it: a <c>tsu</c> of
/// this phase or a later one, queued after the join by the narrator, is then never older than what the client holds
/// (BTGameStateTable.ts:209-224 panics on that).
/// </param>
internal sealed record BaccaratView(
    BaccaratRoundRecord Round,
    BaccaratPhase Phase,
    DateTimeOffset Starts,
    DateTimeOffset End,
    IReadOnlyDictionary<int, long> GateTotals,
    BaccaratTableFacts Facts,
    BaccaratRoundWins? Wins,
    long TableVersion = 0)
{
    /// <summary>The coup may be told: phase 3 or 4 of a round whose bets were closed — never of one refunded.</summary>
    public bool ResultShown => Phase >= BaccaratPhase.ShowResult && Round.Status is BaccaratRoundStatus.Closed or BaccaratRoundStatus.Settled;

    public long StartsMilliseconds => Starts.ToUnixTimeMilliseconds();

    public long EndMilliseconds => End.ToUnixTimeMilliseconds();
}

/// <summary>Pure rules of what the table tells: the phase a round is shown in, the reveal, the wins, the table's facts.</summary>
internal static class BaccaratNarration
{
    /// <summary>
    /// The finished rounds the table's road (<c>rh2</c>) is told with, newest first: the mini road shows its 6 × 7 last cells,
    /// a tie folded into its column, and the chain its run (docs/HOP-DONG-BACCARAT.md §6) — a hundred covers them.
    /// </summary>
    public const int RoadLength = 100;

    /// <summary>Who the virtual crowd's bets are settled as, within <see cref="Wins"/> only: no player's id (ids start at 1).</summary>
    public const long CrowdBettor = 0;

    /// <summary>A phase held past its end (a settlement late, no next round yet) is told to end this much later.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(3);

    /// <summary>The client's chips (Config3971.ts:62-69, the server's <c>rob</c>), whole coins; the first is the least bet.</summary>
    public static readonly IReadOnlyList<long> Chips =
        [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 2_000_000, 5_000_000, 10_000_000, 50_000_000];

    /// <summary>
    /// The phase a round is told in at <paramref name="now"/> (the database's clock), and its window. The clock decides, the
    /// round's status bounds it: an open round past its close is shown locked (no bet is taken after closes_at whatever the
    /// status); a closed one is held in phase 3 until it is settled — its <c>pfe</c> needs the settlement. A refunded one is
    /// held LOCKED — never phase 3 or 4: the client draws a phase-4 table's cards without a check (GameDirector3971.ts:737-750)
    /// and a refunded round has none to show; the next round's phase 0 clears it. A phase past its end is told to end
    /// <see cref="Hold"/> later, so the client waits rather than giving up on it.
    /// </summary>
    public static (BaccaratPhase Phase, DateTimeOffset Starts, DateTimeOffset End) Shown(BaccaratRoundRecord round, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(round);
        var times = round.Times;
        var window = times.PhaseAt(now);
        (BaccaratPhase Phase, DateTimeOffset Starts, DateTimeOffset End) shown = round.Status switch
        {
            BaccaratRoundStatus.Open when window.Phase >= BaccaratPhase.EndBetting => (BaccaratPhase.EndBetting, times.Closes, times.Reveals),
            BaccaratRoundStatus.Closed when window.Phase == BaccaratPhase.Finish => (BaccaratPhase.ShowResult, times.Reveals, times.Settles),
            BaccaratRoundStatus.Voiding or BaccaratRoundStatus.Voided when window.Phase >= BaccaratPhase.EndBetting =>
                (BaccaratPhase.EndBetting, times.Closes, times.Reveals),
            BaccaratRoundStatus.Voiding or BaccaratRoundStatus.Voided =>
                (BaccaratPhase.EndBetting, round.ClosedAt ?? now, times.Reveals),
            _ => (window.Phase, window.Starts, window.DeclaredEnd),
        };

        return shown.End < now + Hold && now >= shown.Starts && IsHeld(round, shown.Phase, now)
            ? shown with { End = now + Hold }
            : shown;
    }

    /// <summary>What phase 3 reveals of a closed or settled round: both hands, the gates they win, the key.</summary>
    public static BaccaratReveal Reveal(BaccaratRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        return Reveal(round.Coup, round.Key, round.KeyIndex);
    }

    public static BaccaratReveal Reveal(Coup coup, string key, int keyIndex)
    {
        ArgumentNullException.ThrowIfNull(coup);
        return new BaccaratReveal(
            new BaccaratHand([.. coup.Player.Select(card => card.Code)], coup.PlayerTwoCardPoints, coup.PlayerPoints),
            new BaccaratHand([.. coup.Banker.Select(card => card.Code)], coup.BankerTwoCardPoints, coup.BankerPoints),
            Gates.Winning(OutcomeClass.Of(coup)),
            Commitment.KeyROf(coup),
            key,
            keyIndex);
    }

    /// <summary>A finished round as the roads draw it.</summary>
    public static BaccaratRoadResult Road(Coup coup)
    {
        ArgumentNullException.ThrowIfNull(coup);
        return new BaccaratRoadResult((int)coup.Winner, coup.PlayerPair, coup.BankerPair, coup.IsNatural, coup.PlayerPoints, coup.BankerPoints);
    }

    /// <summary>The table's facts with the rounds whose coup has been shown, newest first: its limits, rates, chips and road.</summary>
    public static BaccaratTableFacts Facts(BaccaratOptions options, IReadOnlyList<BaccaratRoundRecord> shownNewestFirst)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(shownNewestFirst);
        return new BaccaratTableFacts(
            [.. Gates.All.Select(gate => options.Limits.Of((int)gate))],
            [.. Gates.All.Select(options.Paytable.ListedReturn)],
            Chips,
            [.. shownNewestFirst.Take(RoadLength).Select(round => Road(round.Coup))]);
    }

    /// <summary>
    /// What the round paid, gate by gate and player by player, from its bets and its coup — the settlement's own rules
    /// (<see cref="RoundRules.Settle"/>), so the frames tell exactly what the ledger moved. With what the virtual table showed
    /// bet (<paramref name="shown"/>, <see cref="BaccaratVirtualTable"/>), settled by the same rules on the same coup: its
    /// guests among the players, under their ids; its crowd as one more bettor, <see cref="CrowdBettor"/> — never seated,
    /// never a recipient —, which the frames tell under "a" with every other player who is not seated.
    /// </summary>
    /// <param name="paytable">The version's rates (<see cref="BaccaratOptions.Paytable"/>): what the ledger paid by.</param>
    public static BaccaratRoundWins Wins(
        BaccaratRoundRecord round,
        IReadOnlyList<PlacedBet> bets,
        IReadOnlyList<long> seated,
        Paytable paytable,
        BaccaratShownBets? shown = null)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(seated);
        ArgumentNullException.ThrowIfNull(paytable);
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

        var outcome = RoundRules.Settle(bets, round.Coup, paytable);
        var players = outcome.Bets
            .GroupBy(bet => bet.PlayerId)
            .ToDictionary(
                group => group.Key,
                group => new BaccaratPlayerWins(
                    group.Key,
                    [.. group.GroupBy(bet => bet.GateId)
                        .OrderBy(gate => gate.Key)
                        .Select(gate => new BaccaratGateWin(gate.Key, gate.Sum(bet => bet.Amount), gate.Sum(bet => bet.Returned)))]));
        return new BaccaratRoundWins(seated, players);
    }

    /// <summary>
    /// The bets placed since the table's last <c>tbr</c>, as its <c>lbd</c> tells them: a seated player's by gate under its id,
    /// in seat order; everybody else's summed by gate, with the virtual table's crowd (<paramref name="crowd"/>, by gate) — the
    /// players' and the virtual table's guests' alike (<see cref="BaccaratVirtualTable"/>).
    /// </summary>
    public static BaccaratNewBets NewBets(IReadOnlyList<PlacedBet> bets, IReadOnlyList<long> seated, IReadOnlyDictionary<int, long>? crowd = null)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(seated);
        if (bets.Count == 0 && (crowd is null || crowd.Count == 0))
        {
            return BaccaratNewBets.None;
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

        return new BaccaratNewBets(
            [.. bySeated.OrderBy(pair => seatOf[pair.Key]).Select(pair => new BaccaratPlayerBets(pair.Key, pair.Value))],
            others);
    }

    /// <summary>Whether the phase stays past its end: the settlement or the next round has not come yet.</summary>
    private static bool IsHeld(BaccaratRoundRecord round, BaccaratPhase phase, DateTimeOffset now) =>
        phase switch
        {
            BaccaratPhase.ShowResult => round.Status == BaccaratRoundStatus.Closed,
            BaccaratPhase.Finish => now >= round.Times.Ends,
            BaccaratPhase.EndBetting => round.Status is BaccaratRoundStatus.Open or BaccaratRoundStatus.Voiding or BaccaratRoundStatus.Voided,
            _ => false,
        };
}
