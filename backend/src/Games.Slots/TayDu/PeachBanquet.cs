using Games.Slots.Cc30;

namespace Games.Slots.TayDu;

/// <summary>
/// Tiệc Bàn Đào as drawn when the spin opened it (docs/THIET-KE-SLOT-CC30-WAYS.md TD7): the jackpot it is won with, and the tiers its picks
/// reveal, in order. The last reveal is the third of <see cref="Winner"/>; before it no tier reached three.
/// </summary>
public sealed record PeachBoard(JackpotTier Winner, IReadOnlyList<JackpotTier> Reveals);

/// <summary>
/// Tiệc Bàn Đào in play: which peaches are open, in the order they were picked. Whatever peach the player picks gets the next tier of the
/// board, so the same picks always reveal the same tiers and an operator's chosen jackpot is the one won.
/// </summary>
/// <param name="Board">The drawn board.</param>
/// <param name="Opened">The peaches picked, 0 to 8 (the client's <c>cOp</c> less one), in order.</param>
public sealed record PeachState(PeachBoard Board, IReadOnlyList<int> Opened)
{
    /// <summary>Whether the last pick revealed the winner's third peach.</summary>
    public bool Won => Opened.Count == Board.Reveals.Count;

    /// <summary>The tier the pick at this place revealed.</summary>
    public JackpotTier RevealAt(int pick) => Board.Reveals[pick];
}

/// <summary>One pick: the peach, the tier it revealed, and the board as it stands after.</summary>
public sealed record PeachReveal(int Cell, JackpotTier Tier, PeachState After)
{
    public bool Won => After.Won;
}

/// <summary>
/// Tiệc Bàn Đào (docs/HOP-DONG-SLOT-CC30-WAYS.md §3.7; TDIMG 6): nine peaches, three of each jackpot of the bet; the third alike wins that
/// jackpot, its whole pool and nothing more. Every peach is a jackpot's: none is empty.
/// </summary>
public static class PeachBanquet
{
    public const int CellCount = 9;

    /// <summary>Shuffles a board can take before it reveals the drawn winner first; far more than it needs (one in three).</summary>
    public const int Shuffles = 10_000;

    private static readonly JackpotTier[] Board =
    [
        JackpotTier.Minor, JackpotTier.Minor, JackpotTier.Minor,
        JackpotTier.Major, JackpotTier.Major, JackpotTier.Major,
        JackpotTier.Grand, JackpotTier.Grand, JackpotTier.Grand,
    ];

    /// <summary>
    /// The board of a pick won with <paramref name="winner"/>: the nine peaches shuffled until the first jackpot to reach three is the
    /// winner, then cut there: a fairly shuffled board opened peach by peach, given that the winner reaches three first (as Lì Xì's,
    /// LuckyEnvelopes.Draw). Only the winner moves money.
    /// </summary>
    public static PeachBoard Draw(JackpotTier winner, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (Array.IndexOf(Board, winner) < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(winner), winner, "Not a jackpot of Tây Du.");
        }

        var values = Board.ToArray();
        for (var shuffle = 0; shuffle < Shuffles; shuffle++)
        {
            for (var at = values.Length - 1; at > 0; at--)
            {
                var other = random.NextBelow(at + 1);
                (values[at], values[other]) = (values[other], values[at]);
            }

            var (first, length) = FirstToThree(values);
            if (first == winner)
            {
                return new PeachBoard(winner, values[..length]);
            }
        }

        throw new InvalidOperationException($"No board won with {winner} in {Shuffles} shuffles.");
    }

    /// <summary>The board of a pick won with a jackpot drawn from <see cref="TayDuOdds.Winners"/>.</summary>
    public static PeachBoard Draw(IRandomSource random) => Draw((JackpotTier)TayDuOdds.Winners.Draw(random), random);

    /// <summary>A pick that opens nothing yet.</summary>
    public static PeachState Open(PeachBoard board)
    {
        ArgumentNullException.ThrowIfNull(board);
        return new PeachState(board, []);
    }

    /// <summary>The player picks <paramref name="cell"/> (0 to 8); null when it is no peach, is open already, or the pick is over.</summary>
    public static PeachReveal? Pick(PeachState state, int cell)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Won || cell < 0 || cell >= CellCount || state.Opened.Contains(cell))
        {
            return null;
        }

        var tier = state.Board.Reveals[state.Opened.Count];
        return new PeachReveal(cell, tier, state with { Opened = [.. state.Opened, cell] });
    }

    /// <summary>Whether a board is one Tiệc Bàn Đào can draw: three of each tier at the most, the last the third of the winner, none at three before.</summary>
    public static bool Fits(PeachBoard board)
    {
        ArgumentNullException.ThrowIfNull(board);
        if (board.Reveals.Count is < 3 or > CellCount || board.Reveals.Any(tier => Array.IndexOf(Board, tier) < 0)
            || board.Reveals.GroupBy(tier => tier).Any(group => group.Count() > 3))
        {
            return false;
        }

        var (first, length) = FirstToThree(board.Reveals);
        return first == board.Winner && length == board.Reveals.Count;
    }

    // The first tier to reach three in these reveals and how many reveals it took; (null, count) when none does.
    private static (JackpotTier? First, int Length) FirstToThree(IReadOnlyList<JackpotTier> reveals)
    {
        Span<int> counts = stackalloc int[5];
        for (var at = 0; at < reveals.Count; at++)
        {
            if (++counts[(int)reveals[at]] == 3)
            {
                return (reveals[at], at + 1);
            }
        }

        return (null, reveals.Count);
    }
}
