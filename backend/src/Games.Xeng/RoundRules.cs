using Platform.Core.Ledger;

namespace Games.Xeng;

/// <summary>One bet as it was taken: <see cref="BetId"/> orders bets by placement.</summary>
public readonly record struct PlacedBet(long BetId, long PlayerId, int GateId, long Amount);

/// <summary>What one bet got back: 0 when its gate lost.</summary>
public readonly record struct BetResult(long BetId, long PlayerId, int GateId, long Amount, long Returned);

/// <summary>One player's round: everything they staked, on every gate, and everything the round gives back.</summary>
public readonly record struct PlayerOutcome(long PlayerId, long Stake, long Returned)
{
    public long Net => Returned - Stake;
}

/// <param name="Result">The round's result.</param>
/// <param name="WinningGates">Every gate it pays, ascending — whether anyone bet on it or not (all ten on JACKPOT).</param>
/// <param name="Bets">Every bet, in placement order.</param>
/// <param name="Players">Every player of the round, by player id.</param>
public sealed record RoundOutcome(
    RoundResult Result,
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
/// Settles a round against the house. Every bet stands alone — no balancing, no rake: a bet returns its stake times its gate's
/// multiple for the result (<see cref="Paytable.ReturnOf(Gate, RoundResult)"/>), nothing when that is 0. Only multiplications,
/// so nothing is left to round (CLAUDE.md rule 8). The house's share is <c>Σ stake − Σ returned</c>, so the round balances to
/// the coin. Pure and deterministic.
/// </summary>
public static class RoundRules
{
    /// <summary>
    /// The smallest chip (<c>rob</c>'s first, Config3985.ts:47), and what every stake is a whole number of: the wire writes table
    /// money in hundredths of what is staked, so a whole number of chips always writes whole.
    /// </summary>
    public const long StakeUnit = 1_000;

    /// <summary>The gates a result pays, ascending.</summary>
    public static IReadOnlyList<int> WinningGates(RoundResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return [.. Gates.All.Where(gate => Paytable.ReturnOf(gate, result) > 0).Select(gate => (int)gate)];
    }

    /// <param name="bets">In placement order (ascending <see cref="PlacedBet.BetId"/>).</param>
    public static RoundOutcome Settle(IReadOnlyList<PlacedBet> bets, RoundResult result)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(result);
        var multiples = Gates.All.ToDictionary(gate => (int)gate, gate => Paytable.ReturnOf(gate, result));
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

            // A bet on a gate that does not exist is a bug in the caller, not a loss.
            if (!multiples.TryGetValue(bet.GateId, out var multiple))
            {
                throw new ArgumentException($"Bet {bet.BetId} is on gate {bet.GateId}, which does not exist.", nameof(bets));
            }

            var returned = checked(bet.Amount * multiple);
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
            result,
            WinningGates(result),
            results,
            [.. players.Select(pair => new PlayerOutcome(pair.Key, pair.Value.Stake, pair.Value.Returned))],
            totalStake,
            totalReturned);
    }
}
