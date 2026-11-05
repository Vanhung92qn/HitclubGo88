using Platform.Core.Ledger;

namespace Games.Qilin;

/// <summary>One bet as it was taken: <see cref="BetId"/> orders bets by placement.</summary>
public readonly record struct PlacedBet(long BetId, long PlayerId, Gate Gate, long Amount);

/// <summary>What one bet got back: 0 when its gate lost.</summary>
public readonly record struct BetResult(long BetId, long PlayerId, Gate Gate, long Amount, long Returned);

/// <summary>One player's round: everything they staked, on every gate, and everything the round gives back.</summary>
public readonly record struct PlayerOutcome(long PlayerId, long Stake, long Returned)
{
    public long Net => Returned - Stake;
}

/// <param name="Walk">The round's walk — from where the qilin stood to where it stopped — whether anyone bet or not.</param>
/// <param name="Bets">Every bet, in placement order.</param>
/// <param name="Players">Every player of the round, by player id.</param>
public sealed record RoundOutcome(
    Walk Walk,
    IReadOnlyList<BetResult> Bets,
    IReadOnlyList<PlayerOutcome> Players,
    long TotalStake,
    long TotalReturned)
{
    /// <summary>What the house keeps: negative when the round pays out more than it took.</summary>
    public long HouseNet => TotalStake - TotalReturned;
}

/// <summary>
/// Settles a round against the house. Every bet stands alone — no balancing, no rake: a bet gets back
/// <see cref="Paytable.Returned"/>, 0 when its gate lost. Integers only; the one division (the triple's ×1.5) rounds down
/// and its coin stays in the house's share <c>Σ stake − Σ returned</c>, so the round balances to the coin (CLAUDE.md rule 8).
/// Pure and deterministic.
/// </summary>
public static class RoundRules
{
    /// <param name="bets">In placement order (ascending <see cref="PlacedBet.BetId"/>).</param>
    public static RoundOutcome Settle(IReadOnlyList<PlacedBet> bets, Walk walk)
    {
        ArgumentNullException.ThrowIfNull(bets);
        if (!Board.IsTile(walk.Start))
        {
            throw new ArgumentOutOfRangeException(nameof(walk), walk.Start, "The walk starts on no tile.");
        }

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
            if (!Enum.IsDefined(bet.Gate))
            {
                throw new ArgumentException($"Bet {bet.BetId} names gate {(int)bet.Gate}, which is not 0 to 6.", nameof(bets));
            }

            if (bet.Amount is < 1 or > MoneyLimits.MaxAbsoluteAmount)
            {
                throw new ArgumentException($"Bet {bet.BetId} has an amount out of range: {bet.Amount}.", nameof(bets));
            }

            var exact = Paytable.Returned(bet.Gate, bet.Amount, walk);
            if (exact > MoneyLimits.MaxAbsoluteAmount)
            {
                throw new ArgumentException($"Bet {bet.BetId} would get back more than the JavaScript-safe range.", nameof(bets));
            }

            var returned = (long)exact;
            results.Add(new BetResult(bet.BetId, bet.PlayerId, bet.Gate, bet.Amount, returned));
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
            walk,
            results,
            [.. players.Select(pair => new PlayerOutcome(pair.Key, pair.Value.Stake, pair.Value.Returned))],
            totalStake,
            totalReturned);
    }
}
