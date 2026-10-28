using Platform.Core.Ledger;

namespace Games.RongHo;

/// <summary>One bet as it was taken: <see cref="BetId"/> orders bets by placement.</summary>
public readonly record struct PlacedBet(long BetId, long PlayerId, int GateId, long Amount);

/// <summary>What one bet got back: 0 when its gate lost, its stake when a tie refunds it.</summary>
public readonly record struct BetResult(long BetId, long PlayerId, int GateId, long Amount, long Returned);

/// <summary>One player's round: everything they staked, on every gate, and everything the round gives back.</summary>
public readonly record struct PlayerOutcome(long PlayerId, long Stake, long Returned)
{
    public long Net => Returned - Stake;
}

/// <param name="WinningGates">Every gate the coup wins, ascending — whether anyone bet on it or not (refunds are not wins).</param>
/// <param name="Bets">Every bet, in placement order.</param>
/// <param name="Players">Every player of the round, by player id.</param>
public sealed record RoundOutcome(
    Coup Coup,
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
/// Settles a round against the house. Every bet stands alone — no balancing, no rake: a bet gets back
/// stake × <see cref="Paytable.ReturnMultiple"/> (0 when it loses, 1 when a tie refunds it). Integers only and no
/// division: the house's share is <c>Σ stake − Σ returned</c>, so the round balances to the coin (CLAUDE.md rule 8).
/// Pure and deterministic.
/// </summary>
public static class RoundRules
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
            if (!Gates.IsValid(bet.GateId))
            {
                throw new ArgumentException($"Bet {bet.BetId} names gate {bet.GateId}, which is not 1 to 7.", nameof(bets));
            }

            if (bet.Amount is < 1 or > MoneyLimits.MaxAbsoluteAmount)
            {
                throw new ArgumentException($"Bet {bet.BetId} has an amount out of range: {bet.Amount}.", nameof(bets));
            }

            var returned = Returned(bet, coup);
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
            Gates.Winning(coup),
            results,
            [.. players.Select(pair => new PlayerOutcome(pair.Key, pair.Value.Stake, pair.Value.Returned))],
            totalStake,
            totalReturned);
    }

    /// <summary>
    /// The most a bet of <paramref name="amount"/> on <paramref name="gateId"/> can ever get back. Exact for every
    /// JavaScript-safe amount — what a gate's limit is checked against.
    /// </summary>
    public static Int128 MostReturned(int gateId, long amount) =>
        (Int128)amount * Gates.Of(gateId) switch
        {
            Gate.Tie => Paytable.HighestReturn,
            Gate.Dragon or Gate.Tiger => 2,
            _ => 4,
        };

    private static long Returned(PlacedBet bet, Coup coup)
    {
        var multiple = Paytable.ReturnMultiple(Gates.Of(bet.GateId), coup);
        if (multiple == 0)
        {
            return 0;
        }

        Int128 returned = (Int128)bet.Amount * multiple;
        return returned <= MoneyLimits.MaxAbsoluteAmount
            ? (long)returned
            : throw new ArgumentException($"Bet {bet.BetId} would get back more than the JavaScript-safe range.", nameof(bet));
    }
}
