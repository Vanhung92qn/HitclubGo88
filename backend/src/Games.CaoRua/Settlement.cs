using System.Collections.Immutable;

namespace Games.CaoRua;

/// <summary>A seat's money of a round: its net, and the rake it paid out of a win.</summary>
public readonly record struct SeatMoney(int Seat, long Net, long RakePaid);

/// <summary>
/// A round's money. Σ net + rake = <paramref name="HousePaid"/>: the house's bonus is the one coin that comes from outside the
/// seats (docs/cong/go88/HOP-DONG-CAO-RUA.md §18.1, I1).
/// </summary>
/// <param name="Collected">What the losers paid: the rake's base. The bonus is no part of it.</param>
/// <param name="HousePaid">What the house pays into the round: the J♥ Q♥ K♥ bonus, or 0.</param>
public sealed record RoundMoney(ImmutableArray<SeatMoney> Seats, long Collected, long Rake, long HousePaid);

/// <summary>
/// The money of a round of Cào Rùa (docs/cong/go88/HOP-DONG-CAO-RUA.md §4.4): every seat stakes the table's stake; each loser
/// loses it, the winner takes the losers' stakes less the house's rake — a whole number of basis points of them, rounded down,
/// paid by the winner. Seats that share the pot (the stock ran out on a tie) take equal shares of it; the coins a share cannot
/// split go to the first of them in the deal's order, which pays the rake. The seat dealt J♥ Q♥ K♥ is paid
/// <see cref="JqkHeartsBonusStakes"/> stakes by the HOUSE (the lead's B1, §17 Q1), outside the rake's base. Pure; whole numbers
/// only (CLAUDE.md rule 8).
/// </summary>
public static class Settlement
{
    /// <summary>The rake of every card game: 2 % of what the winner takes from the losers (§17 Q5).</summary>
    public const int DefaultRakeBasisPoints = 200;

    /// <summary>The J♥ Q♥ K♥ bonus, in stakes: "nhận thưởng ngay x3 mức cược" (the rule sheet).</summary>
    public const int JqkHeartsBonusStakes = 3;

    /// <summary>The most a seat loses in a round, in stakes: its stake.</summary>
    public const int MaximumLossInStakes = 1;

    private const long BasisPointsWhole = 10_000;

    /// <summary>What the table holds of every seat dealt in: the most it can lose (MaximumLossTests reaches it).</summary>
    public static long MaximumLoss(long stake)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(stake);
        return checked(MaximumLossInStakes * stake);
    }

    public static RoundMoney Settle(RoundOutcome outcome, long stake, int rakeBasisPoints)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(stake);
        ArgumentOutOfRangeException.ThrowIfNegative(rakeBasisPoints);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rakeBasisPoints, (int)BasisPointsWhole);

        var winners = outcome.Winners;
        var losers = outcome.Scores.Length - winners.Length;
        var collected = checked(losers * stake);
        var rake = checked(collected * rakeBasisPoints) / BasisPointsWhole;
        var pot = collected - rake;
        var share = pot / winners.Length;
        var odd = pot % winners.Length;
        var bonus = outcome.JqkHeartsSeat is null ? 0 : checked(JqkHeartsBonusStakes * stake);

        var seats = outcome.Scores.Select(score =>
        {
            var first = score.Seat == winners[0];
            var net = winners.Contains(score.Seat) ? share + (first ? odd : 0) : -stake;
            return new SeatMoney(score.Seat, checked(net + (score.Seat == outcome.JqkHeartsSeat ? bonus : 0)), first ? rake : 0);
        }).ToImmutableArray();
        return new RoundMoney(seats, collected, rake, bonus);
    }
}
