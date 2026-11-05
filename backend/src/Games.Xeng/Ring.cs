namespace Games.Xeng;

/// <summary>
/// The 24 cells the light runs round, clockwise from the top left corner — the client's default board (R3985L.scene, the
/// <c>layerSymbols</c> nodes <c>symbol1..symbol24</c>; docs/HOP-DONG-XENG.md §10), which the server sends as the table's <c>s</c>
/// (<c>"&lt;cell&gt;:&lt;kind&gt;,…"</c>, GameWriter3985.ts:390-400). Every fruit has two cells of its own and one of its small
/// "x3" picture, except the bell and the 777 (one and one); three BARs; one JACKPOT; one LUCKY. tools/xeng-diff holds this
/// table against the client's scene.
/// </summary>
public static class Ring
{
    public const int Cells = 24;

    private static readonly SymbolKind[] Layout =
    [
        SymbolKind.Watermelon, SymbolKind.OrangeX3, SymbolKind.Bell, SymbolKind.BarX25, SymbolKind.BarX50, SymbolKind.BarX100,
        SymbolKind.Mango, SymbolKind.Star, SymbolKind.Orange, SymbolKind.AppleX3, SymbolKind.Lucky, SymbolKind.Watermelon,
        SymbolKind.Apple, SymbolKind.WatermelonX3, SymbolKind.Star, SymbolKind.TripleSevenX3, SymbolKind.TripleSeven, SymbolKind.Mango,
        SymbolKind.BellX3, SymbolKind.Orange, SymbolKind.StarX3, SymbolKind.Apple, SymbolKind.Jackpot, SymbolKind.MangoX3,
    ];

    /// <summary>The cell (1..24) of the LUCKY symbol.</summary>
    public static int LuckyCell { get; } = Array.IndexOf(Layout, SymbolKind.Lucky) + 1;

    /// <summary>The cell (1..24) of the JACKPOT symbol.</summary>
    public static int JackpotCell { get; } = Array.IndexOf(Layout, SymbolKind.Jackpot) + 1;

    /// <summary>The kinds of the 24 cells, cell 1 first.</summary>
    public static IReadOnlyList<SymbolKind> Kinds => Layout;

    /// <summary>The 22 cells a LUCKY pick may land on: every cell but JACKPOT's and LUCKY's.</summary>
    public static IReadOnlyList<int> OrdinaryCells { get; } =
        [.. Enumerable.Range(1, Cells).Where(cell => IsOrdinary(KindAt(cell)))];

    /// <summary>The 17 kinds of <see cref="OrdinaryCells"/>, ascending.</summary>
    public static IReadOnlyList<SymbolKind> OrdinaryKinds { get; } =
        [.. Layout.Where(IsOrdinary).Distinct().OrderBy(kind => (int)kind)];

    public static bool IsCell(int cell) => cell is >= 1 and <= Cells;

    public static SymbolKind KindAt(int cell) =>
        IsCell(cell) ? Layout[cell - 1] : throw new ArgumentOutOfRangeException(nameof(cell), cell, "A cell is 1 to 24.");

    /// <summary>A kind that pays a gate: not JACKPOT, not LUCKY.</summary>
    public static bool IsOrdinary(SymbolKind kind) => kind is not (SymbolKind.Jackpot or SymbolKind.Lucky);

    /// <summary>The cells showing <paramref name="kind"/>, ascending; empty for no such kind.</summary>
    public static IReadOnlyList<int> CellsOf(SymbolKind kind) =>
        [.. Enumerable.Range(1, Cells).Where(cell => Layout[cell - 1] == kind)];
}
