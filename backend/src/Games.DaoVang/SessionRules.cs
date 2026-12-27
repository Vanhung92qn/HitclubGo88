namespace Games.DaoVang;

/// <summary>How a session stands.</summary>
public enum SessionStatus : short
{
    /// <summary>The player may break another rock, or take the money.</summary>
    Open = 1,

    /// <summary>The money was taken — by the player, by the clock, or because the board was cleared.</summary>
    Taken = 2,

    /// <summary>A bomb: the stake is the house's.</summary>
    Blown = 3,
}

/// <summary>What breaking one rock made of a session.</summary>
/// <param name="Opened">Every rock broken so far, the one just broken last — the client's <c>sPos</c>.</param>
/// <param name="Gold">How many of them were gold.</param>
/// <param name="Blown">The rock just broken was a bomb: the session is over, nothing is paid.</param>
/// <param name="Cleared">Every rock of gold is broken: nothing is left to break, and the factor is the row's last.</param>
public readonly record struct Breaking(IReadOnlyList<int> Opened, int Gold, bool Blown, bool Cleared);

/// <summary>
/// One session of Đào Vàng, pure (docs/cong/go88/HOP-DONG-DAO-VANG.md §1): a stake, a board of bombs the player never sees, and
/// rocks broken one at a time until a bomb, until the player takes the money, or until the board is cleared.
/// </summary>
public static class SessionRules
{
    /// <summary>
    /// Breaks <paramref name="cells"/>, in the order given, on <paramref name="layout"/>, starting from the rocks in
    /// <paramref name="opened"/>. Stops at the first bomb: the rocks after it are never broken. One cell is the ordinary move;
    /// a list of them is one turn of the client's automatic mode.
    /// </summary>
    /// <exception cref="ArgumentException">A cell is not on the board, is already broken, or is named twice.</exception>
    public static Breaking Break(int layout, int mines, IReadOnlyCollection<int> opened, IReadOnlyList<int> cells)
    {
        ArgumentNullException.ThrowIfNull(opened);
        ArgumentNullException.ThrowIfNull(cells);
        if (!Board.IsLayout(layout, mines))
        {
            throw new ArgumentException($"A board of {mines} bombs is not this layout.", nameof(layout));
        }

        if (cells.Count == 0)
        {
            throw new ArgumentException("A turn breaks at least one rock.", nameof(cells));
        }

        var broken = 0;
        var order = new List<int>(opened.Count + cells.Count);
        foreach (var cell in opened)
        {
            if (!Board.IsCell(cell) || Board.Holds(broken, cell))
            {
                throw new ArgumentException($"Rock {cell} is not a rock this session has broken.", nameof(opened));
            }

            broken |= 1 << cell;
            order.Add(cell);
        }

        var asked = 0;
        foreach (var cell in cells)
        {
            if (!Board.IsCell(cell))
            {
                throw new ArgumentException($"Rock {cell} is not on the board.", nameof(cells));
            }

            if (Board.Holds(asked, cell))
            {
                throw new ArgumentException($"Rock {cell} is named twice.", nameof(cells));
            }

            if (Board.Holds(broken, cell))
            {
                throw new ArgumentException($"Rock {cell} is broken already.", nameof(cells));
            }

            asked |= 1 << cell;
        }

        foreach (var cell in cells)
        {
            broken |= 1 << cell;
            order.Add(cell);
            if (Board.Holds(layout, cell))
            {
                return new Breaking(order, Board.Count(broken & ~layout), Blown: true, Cleared: false);
            }
        }

        var gold = Board.Count(broken);
        return new Breaking(order, gold, Blown: false, Cleared: gold == Board.GoldOf(mines));
    }

    /// <summary>
    /// What the session holds now: nothing before the first gold, else the stake at the factor of the gold found
    /// (<see cref="Paytable.Paid"/>). A session that hit a bomb holds nothing.
    /// </summary>
    public static long Held(long stake, int mines, int gold, bool blown) => blown ? 0 : Paytable.Paid(stake, mines, gold);
}
