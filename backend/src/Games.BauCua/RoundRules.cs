using Platform.Core.Ledger;

namespace Games.BauCua;

/// <summary>One bet as it was taken: <see cref="BetId"/> orders bets by placement.</summary>
public readonly record struct PlacedBet(long BetId, long PlayerId, int GateId, long Amount);

/// <summary>What one bet got back: 0 when its gate lost.</summary>
public readonly record struct BetResult(long BetId, long PlayerId, int GateId, long Amount, long Returned);

/// <summary>One player's round: everything they staked, on every gate, and everything the round gives back.</summary>
public readonly record struct PlayerOutcome(long PlayerId, long Stake, long Returned)
{
    public long Net => Returned - Stake;
}

/// <param name="WinningGates">Every gate the dice win, ascending — whether anyone bet on it or not.</param>
/// <param name="Bets">Every bet, in placement order.</param>
/// <param name="Players">Every player of the round, by player id.</param>
public sealed record RoundOutcome(
    Dice Dice,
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
/// Settles a round against the house. Every bet stands alone — no balancing, no rake: a winning bet gets back
/// stake × <see cref="Paytable.ReturnMultiple"/>; a losing bet gets nothing. Integers only and no division: the house's
/// share is <c>Σ stake − Σ returned</c>, so the round balances to the coin (CLAUDE.md rule 8). Pure and deterministic.
/// </summary>
public static class RoundRules
{
    /// <param name="bets">In placement order (ascending <see cref="PlacedBet.BetId"/>).</param>
    public static RoundOutcome Settle(IReadOnlyList<PlacedBet> bets, Dice dice) => Settle(bets, dice, []);

    /// <summary>
    /// <see cref="Settle(IReadOnlyList{PlacedBet}, Dice)"/> under the round's bonus cells (<see cref="BonusCell"/>,
    /// docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §8.1): each bet is paid <see cref="Paytable.ReturnMultiple(Animal, Dice, IReadOnlyList{BonusCell})"/>.
    /// No cells: the classic settlement, coin for coin.
    /// </summary>
    /// <param name="bets">In placement order (ascending <see cref="PlacedBet.BetId"/>).</param>
    /// <param name="bonus">The round's cells, at most one a gate; none for a version without them.</param>
    public static RoundOutcome Settle(IReadOnlyList<PlacedBet> bets, Dice dice, IReadOnlyList<BonusCell> bonus)
    {
        ArgumentNullException.ThrowIfNull(bets);
        BonusCell.Valid(bonus, nameof(bonus));
        var winning = Gates.Winning(dice);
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
                throw new ArgumentException($"Bet {bet.BetId} names gate {bet.GateId}, which is not 0 to 5.", nameof(bets));
            }

            if (bet.Amount is < 1 or > MoneyLimits.MaxAbsoluteAmount)
            {
                throw new ArgumentException($"Bet {bet.BetId} has an amount out of range: {bet.Amount}.", nameof(bets));
            }

            var returned = Returned(bet, dice, bonus);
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
            dice,
            winning,
            results,
            [.. players.Select(pair => new PlayerOutcome(pair.Key, pair.Value.Stake, pair.Value.Returned))],
            totalStake,
            totalReturned);
    }

    /// <summary>
    /// The most a bet of <paramref name="amount"/> on <paramref name="gateId"/> can ever get back: its animal on all three
    /// dice. Exact for every JavaScript-safe amount — what a bet's admission checks against the safe range.
    /// </summary>
    public static Int128 MostReturned(int gateId, long amount) => MostReturned(gateId, amount, Paytable.HighestReturn);

    /// <summary>
    /// <see cref="MostReturned(int, long)"/> for a version whose bets can get back up to <paramref name="highestReturn"/> times
    /// their stake (a bonus cell's 1 + profit): what its admission checks against the safe range.
    /// </summary>
    public static Int128 MostReturned(int gateId, long amount, int highestReturn)
    {
        if (!Gates.IsValid(gateId))
        {
            throw new ArgumentOutOfRangeException(nameof(gateId), gateId, "A gate id is 0 to 5.");
        }

        if (highestReturn < Paytable.HighestReturn)
        {
            throw new ArgumentOutOfRangeException(nameof(highestReturn), highestReturn, "A bet can get back at least the classic odds' highest.");
        }

        return (Int128)amount * highestReturn;
    }

    private static long Returned(PlacedBet bet, Dice dice, IReadOnlyList<BonusCell> bonus)
    {
        var multiple = Paytable.ReturnMultiple(Gates.Of(bet.GateId), dice, bonus);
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
