using Platform.Core.Ledger;

namespace Games.Baccarat;

/// <summary>One bet as it was taken: <see cref="BetId"/> orders bets by placement.</summary>
public readonly record struct PlacedBet(long BetId, long PlayerId, int GateId, long Amount);

/// <summary>What one bet got back: 0 when its gate lost, its stake when a tie gave it back.</summary>
public readonly record struct BetResult(long BetId, long PlayerId, int GateId, long Amount, long Returned);

/// <summary>One player's round: everything they staked, on every gate, and everything the round gives back.</summary>
public readonly record struct PlayerOutcome(long PlayerId, long Stake, long Returned)
{
    public long Net => Returned - Stake;
}

/// <param name="WinningGates">Every gate the coup wins, ascending — whether anyone bet on it or not (<see cref="Gates.Winning"/>).</param>
/// <param name="Bets">Every bet, in placement order.</param>
/// <param name="Players">Every player of the round, by player id.</param>
public sealed record RoundOutcome(
    OutcomeClass Outcome,
    IReadOnlyList<int> WinningGates,
    IReadOnlyList<BetResult> Bets,
    IReadOnlyList<PlayerOutcome> Players,
    long TotalStake,
    long TotalReturned)
{
    /// <summary>What the house keeps: negative when the round pays out more than it took.</summary>
    public long HouseNet => TotalStake - TotalReturned;
}

/// <summary>
/// Settles a round against the house by the version's table (<see cref="Paytable"/>, <see cref="BaccaratVariants"/>). Every
/// bet stands alone — no balancing, no rake (the Banker's commission is in its rate): a bet gets back
/// stake × <see cref="Paytable.ReturnOf"/> / <see cref="Paytable.Unit"/>, nothing when it loses.
/// Every stake is a whole number of the smallest chip (<see cref="StakeUnit"/>), so every return is whole: the division is
/// exact, and a remainder — which would mean a coin with nowhere to go (CLAUDE.md rule 8) — is refused loudly, never
/// rounded away. The house's share is <c>Σ stake − Σ returned</c>, so the round balances to the coin. Pure and
/// deterministic: what a round pays depends on its <see cref="OutcomeClass"/> alone.
/// </summary>
public static class RoundRules
{
    /// <summary>
    /// The smallest chip (Config3971.ts CHIPS.rob, the server's <c>rob</c>): every stake is a multiple of it (owner 2026-10-28),
    /// so 1.95 × a stake, and a stake / 100 on the wire, are whole.
    /// </summary>
    public const long StakeUnit = 1_000;

    /// <param name="bets">In placement order (ascending <see cref="PlacedBet.BetId"/>).</param>
    /// <param name="paytable">The version's rates (<see cref="BaccaratVariants.PaytableOf"/>): never another version's.</param>
    public static RoundOutcome Settle(IReadOnlyList<PlacedBet> bets, Coup coup, Paytable paytable)
    {
        ArgumentNullException.ThrowIfNull(coup);
        return Settle(bets, OutcomeClass.Of(coup), paytable);
    }

    /// <summary>The settlement a coup of <paramref name="outcome"/> would make: what the admin levers score.</summary>
    /// <param name="bets">In placement order (ascending <see cref="PlacedBet.BetId"/>).</param>
    /// <param name="paytable">The version's rates (<see cref="BaccaratVariants.PaytableOf"/>): never another version's.</param>
    public static RoundOutcome Settle(IReadOnlyList<PlacedBet> bets, OutcomeClass outcome, Paytable paytable)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(paytable);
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
            if (bet.Amount is < 1 or > MoneyLimits.MaxAbsoluteAmount || bet.Amount % StakeUnit != 0)
            {
                throw new ArgumentException($"Bet {bet.BetId} has an amount that is not a whole number of chips: {bet.Amount}.", nameof(bets));
            }

            var returned = Returned(bet.Amount, paytable.ReturnOf(Gates.Of(bet.GateId), outcome));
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
            outcome,
            Gates.Winning(outcome),
            results,
            [.. players.Select(pair => new PlayerOutcome(pair.Key, pair.Value.Stake, pair.Value.Returned))],
            totalStake,
            totalReturned);
    }

    /// <summary>
    /// The most a bet of <paramref name="amount"/> on <paramref name="gateId"/> can ever get back. Exact for every
    /// JavaScript-safe amount — what a gate's limit is checked against.
    /// </summary>
    public static Int128 MostReturned(int gateId, long amount, Paytable paytable)
    {
        ArgumentNullException.ThrowIfNull(paytable);
        return (Int128)amount * paytable.ListedReturn(Gates.Of(gateId)) / Paytable.Unit;
    }

    private static long Returned(long amount, int rate)
    {
        var scaled = (Int128)amount * rate;
        if (scaled % Paytable.Unit != 0)
        {
            throw new ArgumentException($"A stake of {amount} at {rate}/{Paytable.Unit} does not return a whole coin.", nameof(amount));
        }

        var returned = scaled / Paytable.Unit;
        return returned <= MoneyLimits.MaxAbsoluteAmount
            ? (long)returned
            : throw new ArgumentException($"A stake of {amount} would get back more than the JavaScript-safe range.", nameof(amount));
    }
}
