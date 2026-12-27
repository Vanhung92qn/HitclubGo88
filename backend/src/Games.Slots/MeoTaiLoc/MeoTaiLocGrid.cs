namespace Games.Slots.MeoTaiLoc;

/// <summary>
/// What every Mèo Tài Lộc version shares (the Hitclub and Go88 clients' SlotCandyController.ts, bundle slotcandy;
/// docs/cong/go88/HOP-DONG-SLOT-LON.md §6): a grid of six columns by five rows that pays by COUNT, not by line, and tumbles —
/// every cell of a symbol that shows eight times or more is cleared, what is left falls, and fresh cells drop in from the top until
/// no symbol reaches eight. A version is its pay table, its weights and how deep it lets a tumble run; no gid here.
/// </summary>
public static class MeoTaiLocGrid
{
    // The codes of the item skeleton's animations (assets/Spines/Cat_Symbol/Cat_Symbol.json: "<code>_idle" shows one slot each,
    // read 2026-12-27). ItemCandy.setAnim plays "<serverID>_idle" (ItemCandy.ts:13-19).
    public const short Jackpot = 0;
    public const short Scatter = 1;

    /// <summary>The emerald heart: the top symbol of the help page's table.</summary>
    public const short Gem = 2;
    public const short Blossom = 3;
    public const short Fan = 4;
    public const short Lantern = 5;
    public const short Firecracker = 6;
    public const short Ace = 7;
    public const short King = 8;
    public const short Queen = 9;
    public const short Jack = 10;

    /// <summary>An empty cell of a tumble's refill: a place no new symbol fell into (ColumnCandy.ts:146-150).</summary>
    public const short Empty = -1;

    public const int Columns = 6;
    public const int Rows = 5;

    /// <summary>The cells of one grid: what the help page calls "30 ô".</summary>
    public const int Cells = Columns * Rows;

    /// <summary>How many of one symbol a grid must show to pay (help page 1: "số lượng từ 8 trở lên thì thắng").</summary>
    public const int WinningCount = 8;

    /// <summary>How many Scatters pay and award the free spins, and how many Jackpots pop (help pages 1, 3, 4).</summary>
    public const int SpecialCount = 4;

    /// <summary>The free spins four Scatters award, and that four more award again (help page 3).</summary>
    public const int FreeSpinsAwarded = 10;

    /// <summary>What a spin of this family costs: the stake on each of the thirty cells (SlotCandyController.ts:275, 879, 913).</summary>
    public const int CellsBet = Cells;

    /// <summary>The one line its client names: <c>ls:[0]</c> (SlotRequestHandle.ts:34-46), no line at all in truth.</summary>
    public static readonly IReadOnlyList<IReadOnlyList<int>> TheLine = [[]];

    /// <summary>The stakes of the help page's seed table (page 4), ascending. The client's stake buttons are 1300's <c>Js</c>, in this order.</summary>
    public static readonly IReadOnlyList<long> Stakes = [100, 500, 1_000, 5_000, 10_000];

    /// <summary>The nine symbols that pay by count, by descending pay.</summary>
    public static readonly IReadOnlyList<short> Paying = [Gem, Blossom, Fan, Lantern, Firecracker, Ace, King, Queen, Jack];

    /// <summary>Whether a code is one of the eleven this family lays.</summary>
    public static bool IsSymbol(short symbol) => symbol >= Jackpot && symbol <= Jack;

    /// <summary>What a spin of this stake on these lines costs; null for a stake or lines this family does not take.</summary>
    public static long? TotalBet(long stake, IReadOnlyList<int> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return Stakes.Contains(stake) && lines.Count == 1 && lines[0] == 0 ? checked(stake * CellsBet) : null;
    }

    /// <summary>The cell of a column and a row of one grid, row 0 the BOTTOM one (ColumnCandy.ts:136-166 packs survivors low).</summary>
    public static short Cell(ReadOnlySpan<short> grid, int column, int row) => grid[(row * Columns) + column];
}
