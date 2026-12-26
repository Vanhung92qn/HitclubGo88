using System.Security.Cryptography;

namespace Games.DaoVang;

/// <summary>
/// Where every random choice of a session comes from: injected, so the rules hold no randomness of their own (CLAUDE.md §8).
/// </summary>
public interface IRandomSource
{
    /// <summary>A whole number in [0, <paramref name="exclusiveMax"/>), each equally likely.</summary>
    int NextBelow(int exclusiveMax);
}

/// <summary>
/// The source for money (CLAUDE.md rule 15): the operating system's cryptographic generator. <c>GetInt32</c> draws by rejection, so
/// every value is exactly equally likely — no modulo bias.
/// </summary>
public sealed class CryptoRandomSource : IRandomSource
{
    public int NextBelow(int exclusiveMax) => RandomNumberGenerator.GetInt32(exclusiveMax);
}

/// <summary>
/// Đào Vàng's board: twenty rocks in a 4×5 grid, numbered 0…19 as the client numbers them — its grid's children in order, and the
/// two it flips the hint bubble for are 17 and 19, the right-hand edge (BoardGridMines.ts:39, :93). Some of them hide a bomb; the
/// rest hide gold. A layout is a bit set over the twenty cells: bit <c>c</c> set means cell <c>c</c> is a bomb.
/// </summary>
/// <remarks>
/// 🔴 A layout is drawn once, when the session opens, and never leaves the server until the session ends
/// (docs/cong/go88/HOP-DONG-DAO-VANG.md §7; CLAUDE.md rule 17). An <c>int</c> holds it: twenty bits.
/// </remarks>
public static class Board
{
    /// <summary>The rocks of a board.</summary>
    public const int Cells = 20;

    /// <summary>The fewest bombs the client's "−" button leaves (BoardMines.ts:27, :54-56).</summary>
    public const int LeastMines = 1;

    /// <summary>The most bombs its "+" button reaches (BoardMines.ts:31, :46-48).</summary>
    public const int MostMines = 15;

    /// <summary>Every bit of a full board: the mask a layout stays within.</summary>
    public const int FullMask = (1 << Cells) - 1;

    public static bool IsCell(int cell) => cell is >= 0 and < Cells;

    public static bool IsMineCount(int mines) => mines is >= LeastMines and <= MostMines;

    /// <summary>How many rocks hide gold when <paramref name="mines"/> of them hide a bomb: what the client calls 20 − nBp.</summary>
    public static int GoldOf(int mines) => IsMineCount(mines)
        ? Cells - mines
        : throw new ArgumentOutOfRangeException(nameof(mines), mines, "Not a bomb count the client can send.");

    /// <summary>
    /// Draws the layout of a board with <paramref name="mines"/> bombs: a partial Fisher–Yates over the twenty cells, so every
    /// set of that many cells is exactly as likely as any other and no cell is drawn twice.
    /// </summary>
    public static int Draw(int mines, IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!IsMineCount(mines))
        {
            throw new ArgumentOutOfRangeException(nameof(mines), mines, "Not a bomb count the client can send.");
        }

        Span<int> cells = stackalloc int[Cells];
        for (var cell = 0; cell < Cells; cell++)
        {
            cells[cell] = cell;
        }

        var layout = 0;
        for (var taken = 0; taken < mines; taken++)
        {
            var at = taken + source.NextBelow(Cells - taken);
            (cells[taken], cells[at]) = (cells[at], cells[taken]);
            layout |= 1 << cells[taken];
        }

        return layout;
    }

    /// <summary>The layout whose bombs are exactly <paramref name="cells"/>: what an admin's set board becomes.</summary>
    public static int LayoutOf(IReadOnlyCollection<int> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var layout = 0;
        foreach (var cell in cells)
        {
            if (!IsCell(cell))
            {
                throw new ArgumentOutOfRangeException(nameof(cells), cell, "Not a cell of the board.");
            }

            layout |= 1 << cell;
        }

        return System.Numerics.BitOperations.PopCount((uint)layout) == cells.Count
            ? layout
            : throw new ArgumentException("A board names a cell twice.", nameof(cells));
    }

    public static bool IsLayout(int layout, int mines) =>
        (layout & ~FullMask) == 0 && System.Numerics.BitOperations.PopCount((uint)layout) == mines;

    public static bool Holds(int set, int cell) => IsCell(cell) && (set & (1 << cell)) != 0;

    public static int Count(int set) => System.Numerics.BitOperations.PopCount((uint)(set & FullMask));

    /// <summary>The cells of <paramref name="set"/>, smallest first.</summary>
    public static IReadOnlyList<int> CellsOf(int set)
    {
        var cells = new List<int>(Count(set));
        for (var cell = 0; cell < Cells; cell++)
        {
            if ((set & (1 << cell)) != 0)
            {
                cells.Add(cell);
            }
        }

        return cells;
    }
}
