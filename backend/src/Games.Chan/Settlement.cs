using System.Collections.Immutable;

namespace Games.Chan;

/// <summary>What a table's money rules are (docs/THIET-KE-CHAN.md §5, owner decision Q5/Q11, 2026-11-07).</summary>
/// <param name="Stake">Tiền bàn: what one point costs.</param>
/// <param name="MostPoints">M, "Xướng tối đa": the most points one seat pays another for a win or a penalty.</param>
/// <param name="CoversTable">Đền làng: a flagged seat pays the winner for the whole table.</param>
/// <param name="Rule">The win rule.</param>
/// <param name="RakeBasisPoints">Phế, in basis points of each seat's gain (200 = 2 %).</param>
public sealed record TableTerms(long Stake, int MostPoints, bool CoversTable, WinRule Rule, int RakeBasisPoints)
{
    public const int BasisPoints = 10_000;
}

/// <summary>One seat paying another, after the caps.</summary>
public sealed record Bill(int Payer, int Receiver, long Amount);

/// <param name="Net">Per seat: what its wallet gains (+) or loses (−) after the rake.</param>
/// <param name="Rake">Per seat: the rake taken from its gain.</param>
/// <param name="Bills">Who paid whom, after the caps and the holds.</param>
/// <param name="WinPoints">The points the win was paid for (0 when it paid nothing).</param>
/// <param name="PenaltyPoints">The points the winner paid each seat as a penalty (0 when none).</param>
/// <param name="Covering">The flagged seats that paid for the whole table (đền làng).</param>
public sealed record SettlementResult(
    ImmutableArray<long> Net,
    ImmutableArray<long> Rake,
    ImmutableArray<Bill> Bills,
    int WinPoints,
    int PenaltyPoints,
    ImmutableArray<int> Covering)
{
    public long TotalRake => Rake.Sum();
}

/// <summary>
/// The money of a round (help picture IMG-TT; docs/THIET-KE-CHAN.md §5). Integer money only; every amount rounds down, and what a
/// rounding leaves stays with the seat that would have paid it — nothing appears or vanishes: Σ net + rake = 0.
/// </summary>
public static class Settlement
{
    /// <summary>"Phạt trả cho mỗi nhà 12 điểm": a win after letting one go, or after a fault of the second kind.</summary>
    public const int PenaltyFaultPoints = 12;

    /// <summary>Under 4-7 and 4-11 a win must be worth at least this many points.</summary>
    public const int LeastWinPoints = 4;

    /// <summary>
    /// The round's cap C (the client's <c>ram</c>, "Bàn chơi thắng tối đa C / người chơi"): the smallest wallet at the table, kept
    /// within [least × stake, most × stake] (the table's entry range, help picture IMG-TT).
    /// </summary>
    public static long Cap(IEnumerable<long> wallets, long stake, int leastStakes, int mostStakes)
    {
        ArgumentNullException.ThrowIfNull(wallets);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(stake);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(leastStakes);
        ArgumentOutOfRangeException.ThrowIfLessThan(mostStakes, leastStakes);
        return Math.Clamp(wallets.Min(), checked(leastStakes * stake), checked(mostStakes * stake));
    }

    /// <summary>What a seat's wallet holds for the round: the most it can lose — (seats − 1) parts of at most C each — or its wallet.</summary>
    public static long Hold(long wallet, int seats, long cap)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(wallet);
        ArgumentOutOfRangeException.ThrowIfLessThan(seats, Round.MinSeats);
        return Math.Min(wallet, checked((seats - 1) * cap));
    }

    /// <summary>
    /// The penalty points the winner pays each seat not flagged (0 when none): a wrong call (or one short of a mandatory pattern)
    /// costs its called points; under 4-7 / 4-11 a right call under 4 points costs 7 / 11; a win after letting one go costs 12
    /// (4-7, 4-11, and Tự do with đền làng); a fault of the second kind costs 12 where the table has đền làng.
    /// </summary>
    public static int PenaltyOf(Round round, TableTerms terms)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(terms);
        if (round.Winner is not { } winner || round.Verdict is not { } verdict)
        {
            return 0;
        }

        var seat = round.Seats[winner];
        var penalty = 0;
        if (verdict.Outcome == CallOutcome.Wrong)
        {
            penalty += verdict.Called.Points;
        }

        var leastRule = terms.Rule is WinRule.FourSeven or WinRule.FourEleven;
        if (verdict.Outcome == CallOutcome.Right && leastRule && verdict.Points < LeastWinPoints)
        {
            penalty += terms.Rule == WinRule.FourSeven ? 7 : 11;
        }

        if (seat.Faults.Contains(Fault.SkippedWinThenWon) && (leastRule || (terms.Rule == WinRule.Free && terms.CoversTable)))
        {
            penalty += PenaltyFaultPoints;
        }

        if (terms.CoversTable && seat.Faults.Any(fault => fault != Fault.SkippedWinThenWon && Faults.WeightOf(fault) == FaultWeight.PenaltyIfWin))
        {
            penalty += PenaltyFaultPoints;
        }

        return penalty;
    }

    /// <param name="round">An ended round.</param>
    /// <param name="terms">The table's money rules.</param>
    /// <param name="cap">The round's cap C (<see cref="Cap"/>).</param>
    /// <param name="holds">Per seat: what its wallet holds for the round (<see cref="Hold"/>).</param>
    public static SettlementResult Settle(Round round, TableTerms terms, long cap, IReadOnlyList<long> holds)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(terms);
        ArgumentNullException.ThrowIfNull(holds);
        if (round.Stage != Stage.Ended)
        {
            throw new ArgumentException("The round has not ended.", nameof(round));
        }

        var seats = round.SeatCount;
        if (holds.Count != seats || holds.Any(hold => hold < 0))
        {
            throw new ArgumentException("One hold per seat, none negative.", nameof(holds));
        }

        var asked = new List<Bill>();
        var winPoints = 0;
        var penalty = PenaltyOf(round, terms);
        var covering = ImmutableArray<int>.Empty;
        if (round.Winner is { } winner && round.Verdict is { } verdict)
        {
            long Part(int points) => Math.Min(checked(Math.Min(points, terms.MostPoints) * terms.Stake), cap);
            var others = Enumerable.Range(0, seats).Where(seat => seat != winner).ToList();
            var standing = others.Where(seat => !round.Seats[seat].Flagged).ToList();
            var flagged = others.Where(seat => round.Seats[seat].Flagged).ToList();

            if (penalty > 0)
            {
                asked.AddRange(standing.Select(seat => new Bill(winner, seat, Part(penalty))));
            }
            else if (verdict.Outcome == CallOutcome.Right && !round.Seats[winner].Hanging)
            {
                winPoints = verdict.Points;
                if (terms.CoversTable && flagged.Count > 0)
                {
                    covering = [.. flagged];
                    asked.AddRange(flagged.Select(seat => new Bill(seat, winner, (seats - 1) * Part(winPoints))));
                }
                else
                {
                    asked.AddRange(others.Select(seat => new Bill(seat, winner, Part(winPoints))));
                }
            }
        }

        // No seat pays beyond what its wallet holds: its bills shrink in proportion, rounded down.
        var bills = new List<Bill>();
        foreach (var payer in asked.GroupBy(bill => bill.Payer))
        {
            var total = payer.Sum(bill => bill.Amount);
            var hold = holds[payer.Key];
            bills.AddRange(total <= hold
                ? payer
                : payer.Select(bill => bill with { Amount = (long)(new Int128(0, (ulong)bill.Amount) * hold / total) }));
        }

        bills.RemoveAll(bill => bill.Amount == 0);
        var gross = new long[seats];
        foreach (var bill in bills)
        {
            gross[bill.Payer] -= bill.Amount;
            gross[bill.Receiver] += bill.Amount;
        }

        var rake = gross.Select(amount => amount > 0 ? amount * terms.RakeBasisPoints / TableTerms.BasisPoints : 0).ToImmutableArray();
        var net = gross.Select((amount, seat) => amount - rake[seat]).ToImmutableArray();
        return new SettlementResult(net, rake, [.. bills], winPoints, penalty, covering);
    }
}
