using System.Collections.Immutable;

namespace Games.XiTo;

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

/// <summary>A pot while the round is played, as the table sees it: the client's <c>pots[]</c> of a street's end (<c>{id, m}</c>).</summary>
public readonly record struct PotSoFar(int Index, long Amount);

/// <summary>What a finished round did to one seat.</summary>
/// <param name="Bet">What it put in over the round, the ante included.</param>
/// <param name="Won">What it received from the pots it took, rake deducted.</param>
/// <param name="RakePaid">The rake of the pots it took.</param>
/// <param name="ChipsAfter">What it has on the table now: its chips at the deal plus <see cref="Net"/>.</param>
public readonly record struct SeatResult(int Seat, long Bet, long Won, long RakePaid, long ChipsAfter, bool Folded)
{
    /// <summary>What the round gave (+) or took (−): never below −<see cref="Bet"/>.</summary>
    public long Net => Won - Bet;
}

/// <summary>A hand shown at the showdown: its five cards as the table lays them — the hole card first — and what they make.</summary>
public sealed record ShownHand(int Seat, ImmutableArray<Card> Cards, Hand Hand);

/// <summary>
/// How a round ended. Everything here is public: the hands of the seats still in at a showdown — and none of the seats
/// that folded, nor of a seat left alone that never had to show (<see cref="Shown"/>).
/// <para>
/// Only the rules make one: an outcome that exists is the end of a round the rules played.
/// </para>
/// </summary>
public sealed record RoundOutcome
{
    internal RoundOutcome(ImmutableArray<Pot> pots, ImmutableArray<SeatResult> seats, ImmutableArray<ShownHand> shown, LastMove? lastMove)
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
    public ImmutableArray<ShownHand> Shown { get; }

    /// <summary>The hands were compared: two seats or more were still in at the end.</summary>
    public bool Showdown => !Shown.IsEmpty;

    /// <summary>The move that ended the round; null when the betting never opened to anybody.</summary>
    public LastMove? LastMove { get; }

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
/// Who takes what at the end of a round — as Liêng (docs/THIET-KE-XI-TO.md X13, docs/THIET-KE-LIENG.md §3). The bets of the
/// whole round are cut at every level a seat still in stopped at: a seat that put all its chips in cannot take what the
/// others put in above it. Each slice is a pot; it goes to the best hand among the seats still in that reached it. What
/// the seats that folded put in stays in the pots; the top pot takes everything above the last level, so no chip is left
/// over, and a raise nobody called comes back to its seat as a pot only that seat contests — no rake on it, nothing taken
/// from anybody.
/// <para>
/// The rake: of each pot, on what its winner takes from the others, rounded down; the winner keeps the remainder of the
/// division — no chip disappears.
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

        var hands = contenders.ToDictionary(s => s.Seat, s => new Hand(s.Cards));
        var levels = contenders.Select(s => s.Committed).Distinct().Order().ToArray();
        var pots = ImmutableArray.CreateBuilder<Pot>(levels.Length);
        var below = 0L;
        for (var i = 0; i < levels.Length; i++)
        {
            var top = i == levels.Length - 1 ? long.MaxValue : levels[i];
            var floor = below;
            var amount = seats.Sum(s => Pots.Slice(s.Committed, floor, top));
            var reached = contenders.Where(s => s.Committed >= levels[i]).ToArray();
            var winner = reached.MaxBy(s => hands[s.Seat], Hand.Strength);
            var take = amount - Pots.Slice(winner.Committed, floor, top);
            var rake = (long)((Int128)take * rakeBasisPoints / RoundSetup.BasisPointsWhole);
            pots.Add(new Pot(i, amount, [.. reached.Select(s => s.Seat)], winner.Seat, take, rake));
            below = levels[i];
        }

        var settledPots = pots.MoveToImmutable();
        ImmutableArray<SeatResult> results =
        [
            .. seats.Select(s =>
            {
                var taken = settledPots.Where(p => p.Winner == s.Seat).ToArray();
                var won = taken.Sum(p => p.Paid);
                return new SeatResult(s.Seat, s.Committed, won, taken.Sum(p => p.Rake), s.Chips - s.Committed + won, s.Folded);
            }),
        ];
        ImmutableArray<ShownHand> shown = contenders.Length >= 2 ? [.. contenders.Select(s => new ShownHand(s.Seat, s.ShowdownCards(), hands[s.Seat]))] : [];
        return new RoundOutcome(settledPots, results, shown, lastMove);
    }
}

/// <summary>The pots while a round is played: what the bets of the streets already over make, cut as the settlement will cut them.</summary>
public static class Pots
{
    /// <summary>
    /// The pots of the streets already over (the bets of the street being played are still in front of their seats): the
    /// same slices, numbered the same way, as <see cref="Settlement"/> makes of them — a later street only adds to a pot or
    /// opens a new one above. Empty in the first street.
    /// </summary>
    public static ImmutableArray<PotSoFar> SoFar(ImmutableArray<SeatState> seats)
    {
        static long Before(SeatState seat) => seat.Committed - seat.StreetBet;

        var levels = seats.Where(s => !s.Folded).Select(Before).Where(level => level > 0).Distinct().Order().ToArray();
        var pots = ImmutableArray.CreateBuilder<PotSoFar>(levels.Length);
        var below = 0L;
        for (var i = 0; i < levels.Length; i++)
        {
            var top = i == levels.Length - 1 ? long.MaxValue : levels[i];
            var floor = below;
            pots.Add(new PotSoFar(i, seats.Sum(s => Slice(Before(s), floor, top))));
            below = levels[i];
        }

        return pots.MoveToImmutable();
    }

    // What a seat that put in `bet` has in the slice of the bets above `floor` and up to `top`.
    internal static long Slice(long bet, long floor, long top) => Math.Max(0, Math.Min(bet, top) - floor);
}
