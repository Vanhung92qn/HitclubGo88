using System.Collections.Immutable;

namespace Games.Lieng;

/// <summary>
/// One pot of a finished round: the main pot (index 0) or a side pot, the seats that contested it and the one that took it.
/// </summary>
/// <param name="Index">0 for the main pot, then up: the client's <c>pots[].id</c>.</param>
/// <param name="Amount">Everything put into it, by every seat — the seats that folded included.</param>
/// <param name="Contenders">The seats still in that put in up to it, ascending: only they may take it.</param>
/// <param name="Winner">The best hand among the contenders; the only one when there is one.</param>
/// <param name="Take">What the winner takes from the OTHER seats: <paramref name="Amount"/> less its own share. The rake's base.</param>
/// <param name="Rake">⌊<paramref name="Take"/> × rate / 10,000⌋: what the house keeps of the pot. The winner gets the rest.</param>
public sealed record Pot(int Index, long Amount, ImmutableArray<int> Contenders, int Winner, long Take, long Rake)
{
    /// <summary>What the winner receives.</summary>
    public long Paid => Amount - Rake;
}

/// <summary>What a finished round did to one seat.</summary>
/// <param name="Bet">What it put in, the ante included.</param>
/// <param name="Won">What it received from the pots it took, rake deducted.</param>
/// <param name="RakePaid">The rake of the pots it took.</param>
/// <param name="ChipsAfter">What it has on the table now: its chips at the deal plus <see cref="Net"/>.</param>
public readonly record struct SeatResult(int Seat, long Bet, long Won, long RakePaid, long ChipsAfter, bool Folded)
{
    /// <summary>What the round gave (+) or took (−): never below −<see cref="Bet"/>.</summary>
    public long Net => Won - Bet;
}

/// <summary>
/// How a round ended. Everything here is public: the hands of the seats still in at a showdown — and none of the seats
/// that folded, nor of a seat left alone that never had to show (<see cref="Shown"/>).
/// <para>
/// Only the rules make one: an outcome that exists is the end of a round the rules played.
/// </para>
/// </summary>
public sealed record RoundOutcome
{
    internal RoundOutcome(ImmutableArray<Pot> pots, ImmutableArray<SeatResult> seats, ImmutableArray<SeatHand> shown, LastMove? lastMove)
    {
        Pots = pots;
        Seats = seats;
        Shown = shown;
        LastMove = lastMove;
    }

    /// <summary>The main pot first, then the side pots: every chip the round took in, each in one pot.</summary>
    public ImmutableArray<Pot> Pots { get; }

    /// <summary>Every seat of the round, ascending. Σ <see cref="SeatResult.Net"/> + <see cref="Rake"/> = 0.</summary>
    public ImmutableArray<SeatResult> Seats { get; }

    /// <summary>The hands that were shown — the seats still in, when two or more were — ascending. Empty when one seat was left alone.</summary>
    public ImmutableArray<SeatHand> Shown { get; }

    /// <summary>The hands were compared: two seats or more were still in at the end.</summary>
    public bool Showdown => !Shown.IsEmpty;

    /// <summary>The move that ended the round; null when the betting never opened to anybody.</summary>
    public LastMove? LastMove { get; }

    /// <summary>The winner of the main pot: who bets first after them in the table's next round (<see cref="Deal.ChooseFirstSeat"/>).</summary>
    public int Winner => Pots[0].Winner;

    /// <summary>The rake's base: what the winners took from the other seats, Σ <see cref="Pot.Take"/>.</summary>
    public long Collected => Pots.Sum(p => p.Take);

    /// <summary>What the house keeps: Σ <see cref="Pot.Rake"/>.</summary>
    public long Rake => Pots.Sum(p => p.Rake);

    public SeatResult ResultOf(int seat)
    {
        foreach (var result in Seats)
        {
            if (result.Seat == seat)
            {
                return result;
            }
        }

        throw new ArgumentException($"Seat {seat} was not in the round.", nameof(seat));
    }
}

/// <summary>
/// Who takes what at the end of a round. The bets are cut at every level a seat still in stopped at — a seat that put all
/// its chips in cannot take what the others put in above it ("Người tất tay 300 không thể ăn phần tiền mà hai người khác
/// đặt thêm 700 sau lưng họ", the inherited LiengPot.cs). Each slice is a pot; it goes to the best hand among the seats
/// still in that reached it. What the seats that folded put in stays in the pots (they lose it: "sẽ bị mất đi số tiền
/// cược"); the top pot takes everything above the last level, so no chip is left over, and a raise nobody called comes
/// back to its seat as a pot only that seat contests — no rake on it, nothing taken from anybody.
/// <para>
/// The rake (decided by the owner, docs/THIET-KE-LIENG.md §3): of each pot, on what its winner takes from the others,
/// rounded down; the winner keeps the remainder of the division — no chip disappears.
/// </para>
/// </summary>
public static class Settlement
{
    internal static RoundOutcome Settle(ImmutableArray<SeatState> seats, int rakeBasisPoints, LastMove? lastMove)
    {
        var contenders = seats.Where(s => !s.Folded).ToArray();
        if (contenders.Length == 0)
        {
            throw new InvalidOperationException("A round ends with a seat still in.");
        }

        var levels = contenders.Select(s => s.Bet).Distinct().Order().ToArray();
        var pots = ImmutableArray.CreateBuilder<Pot>(levels.Length);
        var below = 0L;
        for (var i = 0; i < levels.Length; i++)
        {
            var top = i == levels.Length - 1 ? long.MaxValue : levels[i];
            var floor = below;
            var amount = seats.Sum(s => Slice(s.Bet, floor, top));
            var reached = contenders.Where(s => s.Bet >= levels[i]).ToArray();
            var winner = reached.MaxBy(s => s.Hand, Hand.Strength);
            var take = amount - Slice(winner.Bet, floor, top);
            var rake = (long)((Int128)take * rakeBasisPoints / RoundSetup.BasisPointsWhole);
            pots.Add(new Pot(i, amount, [.. reached.Select(s => s.Seat)], winner.Seat, take, rake));
            below = levels[i];
        }

        var settledPots = pots.MoveToImmutable();
        ImmutableArray<SeatResult> results =
        [
            .. seats.Select(s =>
            {
                var won = settledPots.Where(p => p.Winner == s.Seat).Sum(p => p.Paid);
                return new SeatResult(s.Seat, s.Bet, won, settledPots.Where(p => p.Winner == s.Seat).Sum(p => p.Rake), s.Chips - s.Bet + won, s.Folded);
            }),
        ];
        ImmutableArray<SeatHand> shown = contenders.Length >= 2 ? [.. contenders.Select(s => new SeatHand(s.Seat, s.Hand))] : [];
        return new RoundOutcome(settledPots, results, shown, lastMove);
    }

    // What a seat that put in `bet` has in the slice of the bets above `floor` and up to `top`.
    private static long Slice(long bet, long floor, long top) => Math.Max(0, Math.Min(bet, top) - floor);
}
