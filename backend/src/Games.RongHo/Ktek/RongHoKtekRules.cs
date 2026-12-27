using Platform.Core.Ledger;

namespace Games.RongHo.Ktek;

/// <summary>
/// Settles a round of the Ktek bundle against the house. Every bet stands alone — no balancing, no rake: a bet gets back
/// <c>⌊stake × <see cref="RongHoKtekPaytable.ReturnedUnits"/> / 10 000⌋</c>, which is 0 when it loses and half the stake when a
/// tie refunds a main gate. Integers only; the house's share is <c>Σ stake − Σ returned</c>, so the round balances to the coin
/// (CLAUDE.md §3.2 rule 8). Pure and deterministic.
/// </summary>
public static class RongHoKtekRules
{
    /// <param name="bets">In placement order (ascending <see cref="PlacedBet.BetId"/>).</param>
    public static RoundOutcome Settle(IReadOnlyList<PlacedBet> bets, Coup coup)
    {
        ArgumentNullException.ThrowIfNull(bets);
        var results = new List<BetResult>(bets.Count);
        var players = new SortedDictionary<long, (long Stake, long Returned)>();
        long totalStake = 0;
        long totalReturned = 0;
        var previousId = long.MinValue;
        foreach (var bet in bets)
        {
            if (bet.BetId <= previousId)
            {
                throw new ArgumentException("Bets must be in placement order, each id once.", nameof(bets));
            }

            previousId = bet.BetId;
            if (!RongHoKtekGates.IsValid(bet.GateId))
            {
                throw new ArgumentException($"Bet {bet.BetId} names gate {bet.GateId}, which is not 1 to 19.", nameof(bets));
            }

            if (bet.Amount is < 1 or > MoneyLimits.MaxAbsoluteAmount)
            {
                throw new ArgumentException($"Bet {bet.BetId} has an amount out of range: {bet.Amount}.", nameof(bets));
            }

            var returned = RongHoKtekPaytable.Returned(RongHoKtekGates.Of(bet.GateId), coup, bet.Amount);
            if (returned > MoneyLimits.MaxAbsoluteAmount)
            {
                throw new ArgumentException($"Bet {bet.BetId} would get back more than the JavaScript-safe range.", nameof(bets));
            }

            results.Add(new BetResult(bet.BetId, bet.PlayerId, bet.GateId, bet.Amount, returned));
            players.TryGetValue(bet.PlayerId, out var player);
            players[bet.PlayerId] = (checked(player.Stake + bet.Amount), checked(player.Returned + returned));
            totalStake = checked(totalStake + bet.Amount);
            totalReturned = checked(totalReturned + returned);
        }

        // Every sum travels to the ledger and to a JavaScript client: keep them all exactly representable.
        if (totalStake > MoneyLimits.MaxAbsoluteAmount || totalReturned > MoneyLimits.MaxAbsoluteAmount)
        {
            throw new ArgumentException("The round's stakes or returns exceed the JavaScript-safe range.", nameof(bets));
        }

        return new RoundOutcome(
            coup,
            RongHoKtekGates.Winning(coup),
            results,
            [.. players.Select(pair => new PlayerOutcome(pair.Key, pair.Value.Stake, pair.Value.Returned))],
            totalStake,
            totalReturned);
    }

    /// <summary>
    /// The most a bet of <paramref name="amount"/> on <paramref name="gateId"/> can ever get back — what a gate's limit is
    /// checked against.
    /// </summary>
    public static Int128 MostReturned(int gateId, long amount) => RongHoKtekPaytable.MostReturned(gateId, amount);
}

/// <summary>
/// Admin "auto thua" for the Ktek bundle: the deal that keeps the house the most over the round's bets. Nineteen gates on two
/// cards leave no small set of outcome kinds the way the Dual version's five did, so the search walks all
/// <see cref="RongHoKtekShoe.Deals"/> deals — cheaply, because what every deal pays is read off nineteen per-gate sums worked
/// out once. One deal is drawn uniformly among the best ones, so with nobody betting (or the bets cancelling) the forced deal
/// is a plain deal of the shoe and the cards look like any other round's. Pure (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2).
/// </summary>
public static class RongHoKtekAutoLose
{
    /// <summary>
    /// The coup that keeps the house the most over <paramref name="bets"/>. The caller forces it and settles against it, so
    /// what the player sees equals what is paid.
    /// </summary>
    public static Coup Worst(IReadOnlyList<PlacedBet> bets, IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(source);
        var paid = Paid(bets);
        var least = long.MaxValue;
        var best = new List<int>();
        for (var index = 0; index < RongHoKtekShoe.Deals; index++)
        {
            var returned = Returned(paid, RongHoKtekShoe.DealAt(index));
            if (returned < least)
            {
                least = returned;
                best.Clear();
                best.Add(index);
            }
            else if (returned == least)
            {
                best.Add(index);
            }
        }

        return RongHoKtekShoe.DealAmong(best, source);
    }

    /// <summary>
    /// Whether this round is forced to lose, given the standing percentage and a uniform roll in [0, 100). percent ≤ 0 never
    /// strikes (off), ≥ 100 always; otherwise the round is forced when roll &lt; percent. The caller draws the roll from a
    /// cryptographic source (CLAUDE.md rule 15).
    /// </summary>
    public static bool Strikes(int percent, int roll) => AutoLose.Strikes(percent, roll);

    /// <summary>
    /// Per gate (index 1..19): what the round pays on it when it HITS, and — for the two main gates — what it refunds on a
    /// tie. Each bet is floored on its own, exactly as <see cref="RongHoKtekRules.Settle"/> floors it, so the search ranks the
    /// deals by what the settlement will really pay.
    /// </summary>
    private static (long[] OnHit, long[] OnTie) Paid(IReadOnlyList<PlacedBet> bets)
    {
        var onHit = new long[RongHoKtekGates.Count + 1];
        var onTie = new long[RongHoKtekGates.Count + 1];
        foreach (var bet in bets)
        {
            var gate = RongHoKtekGates.Of(bet.GateId);
            onHit[bet.GateId] = checked(onHit[bet.GateId] + (long)((Int128)bet.Amount * RongHoKtekPaytable.ListedReturnUnits(gate) / RongHoKtekPaytable.Unit));
            if (gate is RongHoKtekGate.Dragon or RongHoKtekGate.Tiger)
            {
                onTie[bet.GateId] = checked(onTie[bet.GateId] + (long)((Int128)bet.Amount * RongHoKtekPaytable.MainTieRefund / RongHoKtekPaytable.Unit));
            }
        }

        return (onHit, onTie);
    }

    private static long Returned((long[] OnHit, long[] OnTie) paid, Coup coup)
    {
        long returned = 0;
        var tie = coup.Winner == Winner.Tie;
        for (var id = 1; id <= RongHoKtekGates.Count; id++)
        {
            var gate = (RongHoKtekGate)id;
            if (tie && gate is RongHoKtekGate.Dragon or RongHoKtekGate.Tiger)
            {
                returned += paid.OnTie[id];
            }
            else if (RongHoKtekGates.Hits(gate, coup))
            {
                returned += paid.OnHit[id];
            }
        }

        return returned;
    }
}
