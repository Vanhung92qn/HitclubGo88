using Games.Slots.Cc30;

namespace Games.Slots.NaTra;

/// <summary>
/// A jackpot pick (Thiên Kiếp) as drawn when the spin opened it (docs/THIET-KE-SLOT-CC30.md Q8): the jackpot it is won with,
/// and the values its picks reveal, in order. The last reveal is the third of <see cref="Winner"/>; before it no open tier
/// reached three. Locked cells (33, 44, and 55, 66, 77) may be revealed but never win.
/// </summary>
/// <param name="Winner">The jackpot the pick is won with.</param>
/// <param name="Reveals">The board values the picks reveal, in the order of the picks; the last one completes the winner.</param>
public sealed record PickBoard(JackpotTier Winner, IReadOnlyList<short> Reveals);

/// <summary>
/// A jackpot pick in play: what is open and where. Whatever cell the player picks gets the next value of the board
/// (Q8), so the same picks always reveal the same values and an operator's chosen jackpot is the one won.
/// </summary>
/// <param name="Board">The drawn board.</param>
/// <param name="Cells">The fifteen cells as the client's <c>bMx</c>: each picked cell's value, 0 where nothing is open yet.</param>
/// <param name="Opened">How many cells are open.</param>
/// <param name="BonusPercent">The bonuses revealed so far, added (IMG 4: each adds its percent of every seed).</param>
public sealed record PickState(PickBoard Board, IReadOnlyList<short> Cells, int Opened, int BonusPercent)
{
    /// <summary>The picks left before the board is exhausted, as the client's <c>bpRe</c>: fifteen less the open cells.</summary>
    public int PicksLeft => JackpotPick.CellCount - Opened;

    /// <summary>Whether the last pick revealed the winner's third value.</summary>
    public bool Won => Opened == Board.Reveals.Count;
}

/// <summary>One pick: the value it revealed, and the pick as it stands after.</summary>
public sealed record PickReveal(int Cell, short Value, PickState After)
{
    public bool Won => After.Won;
}

public static class JackpotPick
{
    public const int CellCount = 15;

    /// <summary>Shuffles a board can take before it reveals the drawn winner first; far more than any level needs (one in four at worst).</summary>
    public const int Shuffles = 10_000;

    /// <summary>
    /// The board of a pick won with <paramref name="winner"/>: the level's fifteen values shuffled until the first open tier
    /// to reach three is the winner, then cut there. Each order of reveals that ends with the winner is equally likely.
    /// </summary>
    public static PickBoard Draw(NaTraLevel level, JackpotTier winner, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(random);
        if (!level.Unlocks(winner))
        {
            throw new ArgumentException($"Extra level {level.Extra} keeps {winner} locked.", nameof(winner));
        }

        var values = level.PickBoard.ToArray();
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
                return new PickBoard(winner, values[..length]);
            }
        }

        throw new InvalidOperationException($"No board won with {winner} in {Shuffles} shuffles.");
    }

    /// <summary>The board of a pick won with a tier drawn from the level's weights.</summary>
    public static PickBoard Draw(NaTraLevel level, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(level);
        return Draw(level, (JackpotTier)level.PickWinners.Draw(random), random);
    }

    /// <summary>A pick that opens nothing yet.</summary>
    public static PickState Open(PickBoard board)
    {
        ArgumentNullException.ThrowIfNull(board);
        return new PickState(board, new short[CellCount], 0, 0);
    }

    /// <summary>
    /// The player picks <paramref name="cell"/> (the client's <c>cOp</c>, 0 to 14: MiniTable9929.ts initBoxes); null when the
    /// cell is not one of the board's, is open already, or the pick is over.
    /// </summary>
    public static PickReveal? Pick(PickState state, int cell)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Won || cell < 0 || cell >= CellCount || state.Cells[cell] != 0)
        {
            return null;
        }

        var value = state.Board.Reveals[state.Opened];
        var cells = state.Cells.ToArray();
        cells[cell] = value;
        var after = new PickState(state.Board, cells, state.Opened + 1, state.BonusPercent + NaTraLevel.BonusPercentOf(value));
        return new PickReveal(cell, value, after);
    }

    /// <summary>
    /// Whether a board is one this level can draw: its values come from the level's board, no more of each than it holds, the
    /// last is the third of the winner, and no open tier reached three before it.
    /// </summary>
    public static bool Fits(NaTraLevel level, PickBoard board)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(board);
        if (!level.Unlocks(board.Winner) || board.Reveals.Count is < 3 or > CellCount)
        {
            return false;
        }

        foreach (var group in board.Reveals.GroupBy(value => value))
        {
            if (group.Count() > level.PickBoard.Count(value => value == group.Key))
            {
                return false;
            }
        }

        var (first, length) = FirstToThree(board.Reveals);
        return first == board.Winner && length == board.Reveals.Count;
    }

    // The first open tier to reach three in these values, and how many values it took; (null, count) when none does.
    private static (JackpotTier? First, int Length) FirstToThree(IReadOnlyList<short> values)
    {
        Span<int> counts = stackalloc int[5];
        for (var at = 0; at < values.Count; at++)
        {
            if (NaTraLevel.IsOpenTier(values[at]) && ++counts[values[at]] == 3)
            {
                return ((JackpotTier)values[at], at + 1);
            }
        }

        return (null, values.Count);
    }
}
