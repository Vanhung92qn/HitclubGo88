namespace Games.DaoVang;

/// <summary>Why a turn was refused, or that it was not.</summary>
public enum TurnVerdict
{
    Accepted = 0,

    /// <summary>Below the least stake or above the most (the portal lead, 2026-12-27).</summary>
    BadStake,

    /// <summary>A bomb count the client's two buttons cannot reach.</summary>
    BadMines,

    /// <summary>A rock off the board, a rock named twice, or more rocks than the board holds gold.</summary>
    BadCells,
}

/// <summary>
/// What a turn may be, checked before anything reaches the database (docs/cong/go88/HOP-DONG-DAO-VANG.md §5). The client sends
/// the stake and the bomb count with the first rock of a session, and the whole list of rocks with an automatic turn.
/// </summary>
public static class BetAdmission
{
    /// <summary>The least stake: the client's smallest chip (BoardBet.ts, <c>btn_1K</c>).</summary>
    public const long LeastStake = 1_000;

    /// <summary>The most a session may stake (the portal lead, 2026-12-27): the client adds chips up to the whole balance.</summary>
    public const long MostStake = 100_000_000;

    /// <summary>
    /// A turn that opens a session: its stake, its bomb count, and the rocks it breaks at once — one rock in the ordinary mode,
    /// one to 20 − <paramref name="mines"/> in the automatic one (MineSweeperController.ts:555-557).
    /// </summary>
    public static TurnVerdict Check(long stake, int mines, IReadOnlyList<int> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (stake is < LeastStake or > MostStake)
        {
            return TurnVerdict.BadStake;
        }

        if (!Board.IsMineCount(mines))
        {
            return TurnVerdict.BadMines;
        }

        return AreCells(cells, Board.GoldOf(mines)) ? TurnVerdict.Accepted : TurnVerdict.BadCells;
    }

    /// <summary>Rocks of the board, none named twice, at least one and at most <paramref name="most"/>.</summary>
    public static bool AreCells(IReadOnlyList<int> cells, int most)
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (cells.Count == 0 || cells.Count > most)
        {
            return false;
        }

        var seen = 0;
        foreach (var cell in cells)
        {
            if (!Board.IsCell(cell) || Board.Holds(seen, cell))
            {
                return false;
            }

            seen |= 1 << cell;
        }

        return true;
    }
}
