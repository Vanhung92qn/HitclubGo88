namespace Games.Slots.Aztec;

/// <summary>
/// A tall symbol standing on one reel: two to four cells high, counted as ONE symbol by the ways
/// (assets/resources/c6-resources/c6-aztec/textures/i18n/vi/, the rule page on ways). The client draws it as a single block
/// (T778/C6_AZTEC_FullApiAdapter.ts:238-277 <c>blocksFromReelCells</c>, which takes <c>size</c> cells at the box's bottom and
/// skips the rest).
/// </summary>
/// <param name="Reel">The reel it stands on: 1 to 4, never the outer two (<see cref="AztecBoard.FirstBoxReel"/>).</param>
/// <param name="Bottom">Its lowest row, counting from the bottom as the wire does: 0 to <c>5 − Height</c>.</param>
/// <param name="Height">How many cells it fills, 2 to 4.</param>
/// <param name="BoxType">
/// 2 silver, 3 gold, exactly as the wire's <c>extra_box.box_type</c> (T778/C6_AZTEC_FullApiAdapter.ts:288 <c>toFrame</c>).
/// </param>
public sealed record AztecBox(int Reel, int Bottom, int Height, short BoxType)
{
    public const short Silver = 2;
    public const short Gold = 3;

    /// <summary>The lowest row it fills, as the wire numbers the thirty cells: <c>reel × 5 + Bottom</c>.</summary>
    public int FirstPosition => (Reel * AztecBoard.Rows) + Bottom;

    /// <summary>The highest row it fills, as the wire numbers the thirty cells.</summary>
    public int LastPosition => FirstPosition + Height - 1;

    /// <summary>Whether it covers this row of its own reel.</summary>
    public bool Covers(int row) => row >= Bottom && row < Bottom + Height;
}

/// <summary>
/// One symbol a reel shows, as the ways count it: a plain cell, a tall box of two to four cells, or a cell of the top row.
/// </summary>
/// <param name="Reel">The reel it belongs to, 0 to 5. A top cell belongs to the reel it sits over.</param>
/// <param name="Symbol">What it shows.</param>
/// <param name="TopCell">Its place in the top row, 0 to 3; −1 for a symbol of the five main rows.</param>
/// <param name="Bottom">Its lowest main row; −1 for a symbol of the top row.</param>
/// <param name="Height">How many main cells it fills; 0 for a symbol of the top row.</param>
public readonly record struct AztecUnit(int Reel, short Symbol, int TopCell, int Bottom, int Height)
{
    public bool IsTop => TopCell >= 0;

    /// <summary>Whether this symbol is a tall box.</summary>
    public bool IsBox => Height > 1;

    /// <summary>The main cells it fills, as the wire numbers the thirty; empty for a symbol of the top row.</summary>
    public IEnumerable<int> Cells => IsTop
        ? []
        : Enumerable.Range((Reel * AztecBoard.Rows) + Bottom, Height);
}

/// <summary>
/// The board of Kho Báu Aztec: six reels of five, and a top row of four cells over the middle four reels. 🔴 Row 0 is the
/// BOTTOM row, which is how the wire numbers the thirty cells of <c>reel_layout</c> (T778/C6_AZTEC_FullApiAdapter.ts:252-256,
/// where cell index <c>s</c> of a reel becomes <c>y = bottomYFromBottomIndex(s)</c> and the client draws y 0 lowest); an
/// operator's page is the only place that turns it the other way up (<c>AztecGame.ReadGrid</c>).
/// </summary>
/// <param name="Main">The thirty main cells, <c>Main[reel × 5 + row]</c>. Every cell a box covers carries the box's symbol.</param>
/// <param name="Top">The four cells of the top row: <c>Top[reel − 1]</c>, over reels 1 to 4.</param>
/// <param name="Boxes">The tall symbols standing on the board, at most one a reel, ordered by reel.</param>
public sealed record AztecBoard(IReadOnlyList<short> Main, IReadOnlyList<short> Top, IReadOnlyList<AztecBox> Boxes)
{
    /// <summary>The six reels.</summary>
    public const int Reels = 6;

    /// <summary>The five main rows of every reel.</summary>
    public const int Rows = 5;

    /// <summary>The four cells of the top row.</summary>
    public const int TopCells = 4;

    /// <summary>The first reel the top row covers, and the first a box may stand on.</summary>
    public const int FirstBoxReel = 1;

    /// <summary>The last reel the top row covers, and the last a box may stand on.</summary>
    public const int LastBoxReel = 4;

    /// <summary>The shortest box.</summary>
    public const int ShortestBox = 2;

    /// <summary>The tallest box.</summary>
    public const int TallestBox = 4;

    /// <summary>The tall symbols standing on the board; a board that is not one of Kho Báu Aztec is refused here.</summary>
    public IReadOnlyList<AztecBox> Boxes { get; init; } = Checked(Main, Top, Boxes);

    /// <summary>Every board is checked as it is built: the shape, one box a reel, and each box inside its own reel.</summary>
    private static IReadOnlyList<AztecBox> Checked(IReadOnlyList<short> main, IReadOnlyList<short> top, IReadOnlyList<AztecBox> boxes)
    {
        ArgumentNullException.ThrowIfNull(main);
        ArgumentNullException.ThrowIfNull(top);
        ArgumentNullException.ThrowIfNull(boxes);
        if (main.Count != Reels * Rows || top.Count != TopCells)
        {
            throw new ArgumentException("A board of Kho Báu Aztec is thirty main cells and four top cells.");
        }

        if (boxes.Select(box => box.Reel).Distinct().Count() != boxes.Count)
        {
            throw new ArgumentException("A reel carries at most one box.");
        }

        if (boxes.Any(box =>
            box.Reel is < FirstBoxReel or > LastBoxReel
            || box.Height is < ShortestBox or > TallestBox
            || box.Bottom < 0
            || box.Bottom + box.Height > Rows))
        {
            throw new ArgumentException("A box is two to four cells high, inside its reel, on one of the middle four reels.");
        }

        return boxes;
    }

    /// <summary>Where the wire numbers this cell among the thirty.</summary>
    public static int At(int reel, int row) => (reel * Rows) + row;

    /// <summary>Whether this reel carries the top row: only the middle four do.</summary>
    public static bool HasTop(int reel) => reel is >= FirstBoxReel and <= LastBoxReel;

    /// <summary>The box standing on this reel; null for a reel that carries none.</summary>
    public AztecBox? BoxOn(int reel) => Boxes.FirstOrDefault(box => box.Reel == reel);

    /// <summary>
    /// The symbols of one reel as the ways count them, lowest first and the top cell last: every main cell a box does not
    /// cover, the box itself as one, and the cell of the top row for a reel that has one.
    /// </summary>
    public IReadOnlyList<AztecUnit> Units(int reel)
    {
        var box = BoxOn(reel);
        var units = new List<AztecUnit>(Rows + 1);
        for (var row = 0; row < Rows;)
        {
            if (box is not null && box.Bottom == row)
            {
                units.Add(new AztecUnit(reel, Main[At(reel, row)], -1, row, box.Height));
                row += box.Height;
                continue;
            }

            units.Add(new AztecUnit(reel, Main[At(reel, row)], -1, row, 1));
            row++;
        }

        if (HasTop(reel))
        {
            units.Add(new AztecUnit(reel, Top[reel - FirstBoxReel], reel - FirstBoxReel, -1, 0));
        }

        return units;
    }

    /// <summary>Every symbol of the board as the ways count them, reel by reel.</summary>
    public IEnumerable<AztecUnit> AllUnits() => Enumerable.Range(0, Reels).SelectMany(Units);

    /// <summary>How many Scatters stand on the board. A box never holds one, so this counts cells.</summary>
    public int Scatters() =>
        Main.Where((_, at) => Boxes.All(box => !(box.Reel == at / Rows && box.Covers(at % Rows)))).Count(cell => cell == AztecSymbols.Scatter)
        + Top.Count(cell => cell == AztecSymbols.Scatter);
}
