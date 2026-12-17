using System.Collections.Immutable;

namespace Games.Catte;

/// <summary>A seat's money of a round: its net, and the rake it paid out of a win.</summary>
public readonly record struct SeatMoney(int Seat, long Net, long RakePaid);

/// <summary>
/// A round's money: every seat's net, the base of the rake and the rake. Σ net + rake = 0; the winner alone has a net above
/// zero, and pays the rake out of what it collected.
/// </summary>
/// <param name="Collected">What the losers paid the winner: the rake's base.</param>
public sealed record RoundMoney(ImmutableArray<SeatMoney> Seats, long Collected, long Rake);

/// <summary>
/// The money of a round of Catte (docs/cong/go88/HOP-DONG-CATTE.md §4.7): every loser pays the winner its bill times the stake
/// (<see cref="SeatResult.Bill"/>); the house takes its rake — a whole number of basis points of what the winner collected,
/// rounded down — from the winner. Pure; whole numbers only (CLAUDE.md rule 8).
/// </summary>
public static class Settlement
{
    /// <summary>The rake of every card game: 2 % of the winner's take (the lead's answer, Q6).</summary>
    public const int DefaultRakeBasisPoints = 200;

    /// <summary>The most a seat loses in a round, in stakes: shut out with two aces in hand (8 + 2 × 2), as much as an instant win takes (12).</summary>
    public const int MaximumLossInStakes = 12;

    private const long BasisPointsWhole = 10_000;

    /// <summary>What the table holds of every seat dealt in: the most it can lose (Games.Catte.Tests: MaximumLossTests reaches it).</summary>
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

        var collected = 0L;
        foreach (var seat in outcome.Seats)
        {
            if (seat.Seat != outcome.WinnerSeat && (seat.Bill <= 0 || seat.Bill > MaximumLossInStakes))
            {
                throw new InvalidOperationException($"Seat {seat.Seat} owes {seat.Bill} stakes: a loser owes 1 to {MaximumLossInStakes}.");
            }

            collected = checked(collected + (seat.Seat == outcome.WinnerSeat ? 0 : seat.Bill * stake));
        }

        var rake = checked(collected * rakeBasisPoints) / BasisPointsWhole;
        var seats = outcome.Seats.Select(seat => seat.Seat == outcome.WinnerSeat
            ? new SeatMoney(seat.Seat, collected - rake, rake)
            : new SeatMoney(seat.Seat, -(seat.Bill * stake), 0)).ToImmutableArray();
        return new RoundMoney(seats, collected, rake);
    }
}
