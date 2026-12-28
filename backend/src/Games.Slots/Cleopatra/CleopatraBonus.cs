using static Games.Slots.Cleopatra.CleopatraSymbols;

namespace Games.Slots.Cleopatra;

/// <summary>
/// The bonus board of Bí Mật Cleopatra: the same fifteen cells as the reels, each empty, a scarab worth so many coins, or Ra
/// holding what it collected. The client draws it from <c>matrix</c> (the cells), <c>bonus</c> (the scarabs, "index;value") and
/// <c>bonus1</c> (Ra), and sums it into <c>totalBonusCredit</c> (T519/InterlacedTable9988.js changeMatrix).
/// </summary>
/// <param name="Cells">The fifteen cells, by reel, row 0 at the top: <see cref="CleopatraSymbols.Empty"/>, <see cref="CleopatraSymbols.Scarab"/> or <see cref="CleopatraSymbols.Ra"/>.</param>
/// <param name="Values">What each cell is worth, in coins; 0 for an empty one.</param>
public sealed record CleopatraBoard(IReadOnlyList<short> Cells, IReadOnlyList<int> Values)
{
    /// <summary>A board of fifteen empty cells.</summary>
    public static CleopatraBoard Blank { get; } = new([.. Enumerable.Repeat(Empty, CleopatraSymbols.Cells)], new int[CleopatraSymbols.Cells]);

    /// <summary>What the board is worth, in coins: the client's <c>totalBonusCredit</c>.</summary>
    public long Total => Values.Sum(value => (long)value);

    /// <summary>How many cells hold something.</summary>
    public int Filled => Cells.Count(cell => cell != Empty);

    /// <summary>How many scarabs are on the board, waiting for a Ra to collect them.</summary>
    public int Scarabs => Cells.Count(cell => cell == Scarab);

    /// <summary>Whether every cell holds something: the bonus game ends, however many respins are left.</summary>
    public bool Full => Filled == CleopatraSymbols.Cells;

    /// <summary>The cells holding the symbol with what each is worth, ascending: the client's <c>bonus</c> and <c>bonus1</c>.</summary>
    public IReadOnlyList<(int Cell, int Value)> Holding(short symbol)
    {
        var holding = new List<(int Cell, int Value)>();
        for (var cell = 0; cell < Cells.Count; cell++)
        {
            if (Cells[cell] == symbol)
            {
                holding.Add((cell, Values[cell]));
            }
        }

        return holding;
    }
}

/// <summary>
/// One respin of the bonus board: what landed, and the board after Ra took what it collected. The client is told both — the
/// board as it landed (<c>matrixTransform</c>, <c>bonusTransform</c>, <c>bonus1Transform</c>) and the board that stays
/// (<c>matrix</c>, <c>bonus</c>, <c>bonus1</c>) — so that it can play the collecting.
/// </summary>
/// <param name="Landed">The board as it landed, before Ra collected.</param>
/// <param name="Board">The board that stays: every scarab a landing Ra collected is gone from it.</param>
/// <param name="Landing">The cells that took a symbol this respin, ascending: none, and the board's respins run down.</param>
public sealed record CleopatraRespin(CleopatraBoard Landed, CleopatraBoard Board, IReadOnlyList<int> Landing)
{
    /// <summary>How many cells took a symbol.</summary>
    public int Caught => Landing.Count;
}

/// <summary>
/// Bí Mật Cleopatra's bonus game — hold and respin (Sprites/Info_Page4.png): five scarabs on a paid spin open a board of the
/// scarabs that landed, and three respins. Every respin that lands a symbol gives the three back; three in a row that land
/// nothing, or a full board, end it, and the board's whole worth is paid at once. Ra collects every scarab then on the board
/// and holds their sum, which no later Ra takes again.
/// </summary>
public static class CleopatraBonus
{
    /// <summary>How many scarabs a paid spin needs to open the bonus game (Sprites/Info_Page4.png).</summary>
    public const int ScarabsForBonus = 5;

    /// <summary>How many respins the board has, and goes back to whenever a respin lands a symbol.</summary>
    public const int Respins = 3;

    /// <summary>
    /// The scarabs a paid spin laid, each worth what it draws — however many there are: a spin of fewer than
    /// <see cref="ScarabsForBonus"/> opens no bonus game and its scarabs are still worth something, which the client paints on
    /// the normal grid (TDATA step 4, one scarab and "totalBonusCredit": 68).
    /// </summary>
    public static CleopatraBoard Open(IReadOnlyList<short> matrix, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(random);
        if (matrix.Count != CleopatraSymbols.Cells)
        {
            throw new ArgumentException("Five reels of three.", nameof(matrix));
        }

        var values = new int[CleopatraSymbols.Cells];
        for (var cell = 0; cell < CleopatraSymbols.Cells; cell++)
        {
            if (matrix[cell] == Scarab)
            {
                values[cell] = CleopatraReels.ScarabValues.Draw(random);
            }
        }

        return Opened(matrix, values);
    }

    /// <summary>The board of a paid spin whose scarabs are worth these coins, cell by cell. Pure; public for the tests of recorded sessions.</summary>
    /// <param name="values">What each cell's scarab is worth; 0 where the cell is not a scarab.</param>
    public static CleopatraBoard Opened(IReadOnlyList<short> matrix, IReadOnlyList<int> values)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(values);
        if (matrix.Count != CleopatraSymbols.Cells || values.Count != CleopatraSymbols.Cells)
        {
            throw new ArgumentException("Five reels of three.", nameof(matrix));
        }

        var cells = new short[CleopatraSymbols.Cells];
        var worth = new int[CleopatraSymbols.Cells];
        for (var cell = 0; cell < CleopatraSymbols.Cells; cell++)
        {
            var scarab = matrix[cell] == Scarab;
            if (scarab == (values[cell] == 0))
            {
                throw new ArgumentException("Every scarab of the grid is worth something, and no other cell is.", nameof(values));
            }

            cells[cell] = scarab ? Scarab : Empty;
            worth[cell] = scarab ? values[cell] : 0;
        }

        return new CleopatraBoard(cells, worth);
    }

    /// <summary>
    /// One respin of the board, drawn: every empty cell may take a symbol, and Ra may land only where there is a scarab on the
    /// board for it to collect, so it is never a dead cell.
    /// </summary>
    public static CleopatraRespin Spin(CleopatraBoard board, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(random);
        var ra = board.Scarabs > 0;
        var landing = new List<(int Cell, short Symbol, int Value)>();
        for (var cell = 0; cell < CleopatraSymbols.Cells; cell++)
        {
            if (board.Cells[cell] != Empty || random.NextBelow(CleopatraReels.LandIn) >= CleopatraReels.LandOf)
            {
                continue;
            }

            landing.Add(ra && random.NextBelow(CleopatraReels.RaIn) < CleopatraReels.RaOf
                ? (cell, Ra, 0)
                : (cell, Scarab, CleopatraReels.ScarabValues.Draw(random)));
        }

        return Laid(board, landing);
    }

    /// <summary>
    /// One respin that lands these symbols on these cells. Pure; public for the tests of recorded sessions.
    /// </summary>
    /// <param name="landing">Each cell that takes a symbol, with the symbol and what a scarab is worth (0 for Ra).</param>
    public static CleopatraRespin Laid(CleopatraBoard board, IReadOnlyList<(int Cell, short Symbol, int Value)> landing)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(landing);
        var cells = board.Cells.ToArray();
        var values = board.Values.ToArray();
        foreach (var (cell, symbol, value) in landing)
        {
            if (cell < 0 || cell >= CleopatraSymbols.Cells || cells[cell] != Empty
                || (symbol != Scarab && symbol != Ra) || (symbol == Scarab) != (value > 0))
            {
                throw new ArgumentException("A scarab worth something, or Ra, on an empty cell of the board.", nameof(landing));
            }

            cells[cell] = symbol;
            values[cell] = value;
        }

        var landed = new CleopatraBoard(cells, values);

        // Only a Ra that landed on THIS respin collects, and every one of them takes the whole sum: the recorded bonus landed
        // two at once and gave each the 424 of the eight scarabs then on the board, while the Ra of later respins took nothing
        // more (TDATA steps 16 to 27, where bonus1 stays "0;424", "10;424").
        var caught = landing.Select(land => land.Cell).Order().ToArray();
        var collecting = landing.Where(land => land.Symbol == Ra).Select(land => land.Cell).ToArray();
        if (collecting.Length == 0 || landed.Scarabs == 0)
        {
            return new CleopatraRespin(landed, landed, caught);
        }

        var collected = (int)landed.Holding(Scarab).Sum(held => (long)held.Value);
        var after = cells.ToArray();
        var worth = values.ToArray();
        for (var cell = 0; cell < CleopatraSymbols.Cells; cell++)
        {
            if (after[cell] == Scarab)
            {
                after[cell] = Empty;
                worth[cell] = 0;
            }
        }

        foreach (var cell in collecting)
        {
            worth[cell] = collected;
        }

        return new CleopatraRespin(landed, new CleopatraBoard(after, worth), caught);
    }
}
