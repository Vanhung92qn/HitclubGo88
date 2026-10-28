using System.Collections.Immutable;

namespace Games.Poker;

/// <summary>What one winner of a pot gets of it.</summary>
/// <param name="Share">Its part of the pot: an equal part, one chip more for the first winners after the button while the division leaves chips (R16).</param>
/// <param name="Take">What it takes from the OTHER seats: <paramref name="Share"/> less what it put into this pot. The rake's base.</param>
/// <param name="Rake">⌊<paramref name="Take"/> × rate / 10,000⌋: what the house keeps of it. The winner gets the rest.</param>
public readonly record struct PotShare(int Seat, long Share, long Take, long Rake)
{
    /// <summary>What the winner receives of the pot.</summary>
    public long Paid => Share - Rake;
}

/// <summary>
/// One pot of a finished round: the main pot (index 0) or a side pot, the seats that contested it and those that took it.
/// </summary>
/// <param name="Index">0 for the main pot, then up: the client's <c>pots[].id</c>.</param>
/// <param name="Amount">Everything put into it, by every seat — the seats that folded included.</param>
/// <param name="Contenders">The seats still in that put in up to it, ascending: only they may take it.</param>
/// <param name="Shares">Its winners — the best hands among the contenders, every one of them when they tie — in the order of the table after the button: Σ <see cref="PotShare.Share"/> = <paramref name="Amount"/>.</param>
public sealed record Pot(int Index, long Amount, ImmutableArray<int> Contenders, ImmutableArray<PotShare> Shares)
{
    public IEnumerable<int> Winners => Shares.Select(s => s.Seat);
}

/// <summary>What a finished round did to one seat.</summary>
/// <param name="Committed">What it put in over the round, its blind included.</param>
/// <param name="Won">What it received from the pots it took, rake deducted.</param>
/// <param name="RakePaid">The rake of its shares of the pots it took.</param>
/// <param name="ChipsAfter">What it has on the table now: its chips at the deal plus <see cref="Net"/>.</param>
public readonly record struct SeatResult(int Seat, long Committed, long Won, long RakePaid, long ChipsAfter, bool Folded)
{
    /// <summary>What the round gave (+) or took (−): never below −<see cref="Committed"/>.</summary>
    public long Net => Won - Committed;
}

/// <summary>A hand shown at the showdown: the seat's hole, what its best five are worth, and those five.</summary>
public readonly record struct ShownHand(int Seat, Hole Hole, HandValue Value, ImmutableArray<Card> BestFive);

/// <summary>
/// How a round ended. Everything here is public: the board as far as it was turned, the holes of the seats still in at a
/// showdown — and none of the seats that folded, nor of a seat left alone that never had to show (<see cref="Shown"/>).
/// <para>
/// Only the rules make one: an outcome that exists is the end of a round the rules played.
/// </para>
/// </summary>
public sealed record RoundOutcome
{
    internal RoundOutcome(ImmutableArray<Pot> pots, ImmutableArray<SeatResult> seats, ImmutableArray<ShownHand> shown, ImmutableArray<Card> board, LastMove? lastMove)
    {
        Pots = pots;
        Seats = seats;
        Shown = shown;
        Board = board;
        LastMove = lastMove;
    }

    /// <summary>The main pot first, then the side pots: every chip the round took in, each in one pot.</summary>
    public ImmutableArray<Pot> Pots { get; }

    /// <summary>Every seat of the round, ascending. Σ <see cref="SeatResult.Net"/> + <see cref="Rake"/> = 0.</summary>
    public ImmutableArray<SeatResult> Seats { get; }

    /// <summary>The hands that were shown — the seats still in, when two or more were — ascending. Empty when one seat was left alone.</summary>
    public ImmutableArray<ShownHand> Shown { get; }

    /// <summary>The cards of the board that were turned: all five at a showdown.</summary>
    public ImmutableArray<Card> Board { get; }

    /// <summary>The hands were compared: two seats or more were still in at the end.</summary>
    public bool Showdown => !Shown.IsEmpty;

    /// <summary>The move that ended the round; null when the board ran out to its end.</summary>
    public LastMove? LastMove { get; }

    /// <summary>The rake's base: what the winners took from the other seats, Σ <see cref="PotShare.Take"/>.</summary>
    public long Collected => Pots.Sum(p => p.Shares.Sum(s => s.Take));

    /// <summary>What the house keeps: Σ <see cref="PotShare.Rake"/>.</summary>
    public long Rake => Pots.Sum(p => p.Shares.Sum(s => s.Rake));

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
/// its chips in cannot take what the others put in above it. Each slice is a pot; it goes to the best hands among the
/// seats still in that reached it, split equally when they tie, the chips the division leaves going one by one to the
/// tied winners in the order of the table after the button (R16). What the seats that folded put in stays in the pots;
/// the top pot takes everything above the last level, so no chip is left over, and a bet nobody could call comes back to
/// its seat as a pot only that seat contests — nothing taken from anybody, no rake on it (R15).
/// <para>
/// The rake (decided by the owner, docs/THIET-KE-POKER.md §3 R17): of each share of each pot, on what its winner takes
/// from the others, rounded down; the winner keeps the remainder of the division — no chip disappears.
/// </para>
/// </summary>
public static class Settlement
{
    /// <summary>
    /// What each pot holds, main pot first, for what the seats have put in (<paramref name="seats"/>: what each put in,
    /// and whether it folded) — the same cut as the settlement's. Nothing put in: no pot.
    /// </summary>
    public static ImmutableArray<long> PotAmounts(IEnumerable<(long Put, bool Folded)> seats)
    {
        ArgumentNullException.ThrowIfNull(seats);
        var all = seats.ToArray();
        var levels = all.Where(s => !s.Folded && s.Put > 0).Select(s => s.Put).Distinct().Order().ToArray();
        if (levels.Length == 0)
        {
            var dead = all.Sum(s => s.Put);
            return dead > 0 ? [dead] : [];
        }

        var pots = ImmutableArray.CreateBuilder<long>(levels.Length);
        var below = 0L;
        for (var i = 0; i < levels.Length; i++)
        {
            var top = i == levels.Length - 1 ? long.MaxValue : levels[i];
            var floor = below;
            pots.Add(all.Sum(s => Slice(s.Put, floor, top)));
            below = levels[i];
        }

        return pots.MoveToImmutable();
    }

    internal static RoundOutcome Settle(RoundSetup setup, ImmutableArray<SeatState> seats, ImmutableArray<Card> board, LastMove? lastMove)
    {
        var contenders = seats.Where(s => !s.Folded).ToArray();
        if (contenders.Length == 0)
        {
            throw new InvalidOperationException("A round ends with a seat still in.");
        }

        var showdown = contenders.Length >= 2;
        if (showdown && board.Length != Deal.BoardSize)
        {
            throw new InvalidOperationException("Hands are shown with the whole board turned.");
        }

        var values = showdown ? contenders.ToDictionary(s => s.Seat, s => Value(s.Hole, board)) : new Dictionary<int, HandValue>();
        var levels = contenders.Select(s => s.Committed).Distinct().Order().ToArray();
        var pots = ImmutableArray.CreateBuilder<Pot>(levels.Length);
        var below = 0L;
        for (var i = 0; i < levels.Length; i++)
        {
            var top = i == levels.Length - 1 ? long.MaxValue : levels[i];
            var floor = below;
            var amount = seats.Sum(s => Slice(s.Committed, floor, top));
            var reached = contenders.Where(s => s.Committed >= levels[i]).ToArray();
            var best = showdown ? reached.Max(s => values[s.Seat]) : default;
            var winners = reached.Where(s => !showdown || values[s.Seat] == best).OrderBy(s => AfterButton(seats, setup.Button, s.Seat)).ToArray();
            var each = amount / winners.Length;
            var odd = amount % winners.Length;
            var shares = ImmutableArray.CreateBuilder<PotShare>(winners.Length);
            for (var w = 0; w < winners.Length; w++)
            {
                var share = each + (w < odd ? 1 : 0);
                var take = share - Slice(winners[w].Committed, floor, top);
                var rake = (long)((Int128)take * setup.RakeBasisPoints / RoundSetup.BasisPointsWhole);
                shares.Add(new PotShare(winners[w].Seat, share, take, rake));
            }

            pots.Add(new Pot(i, amount, [.. reached.Select(s => s.Seat)], shares.MoveToImmutable()));
            below = levels[i];
        }

        var settledPots = pots.MoveToImmutable();
        ImmutableArray<SeatResult> results =
        [
            .. seats.Select(s =>
            {
                var mine = settledPots.SelectMany(p => p.Shares).Where(share => share.Seat == s.Seat).ToArray();
                var won = mine.Sum(share => share.Paid);
                return new SeatResult(s.Seat, s.Committed, won, mine.Sum(share => share.Rake), s.Chips - s.Committed + won, s.Folded);
            }),
        ];
        ImmutableArray<ShownHand> shown = showdown
            ? [.. contenders.Select(s => new ShownHand(s.Seat, s.Hole, values[s.Seat], HandEvaluator.BestFive([s.Hole.First, s.Hole.Second, .. board])))]
            : [];
        return new RoundOutcome(settledPots, results, shown, board, lastMove);
    }

    private static HandValue Value(Hole hole, ImmutableArray<Card> board) => HandEvaluator.Evaluate([hole.First, hole.Second, .. board]);

    // How far after the button a seat sits, around the table: the seat after the button 0, the button itself last.
    private static int AfterButton(ImmutableArray<SeatState> seats, int button, int seat)
    {
        int At(int s)
        {
            for (var i = 0; i < seats.Length; i++)
            {
                if (seats[i].Seat == s)
                {
                    return i;
                }
            }

            throw new ArgumentException($"Seat {s} is not in the round.", nameof(seat));
        }

        return (At(seat) - At(button) - 1 + seats.Length) % seats.Length;
    }

    // What a seat that put in `put` has in the slice of the bets above `floor` and up to `top`.
    private static long Slice(long put, long floor, long top) => Math.Max(0, Math.Min(put, top) - floor);
}
