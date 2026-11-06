namespace Games.Qilin;

/// <summary>
/// The board: 32 tiles in a ring, numbered 1..32 as the client numbers them (QilinBoard.settitleCount → configById(index + 1)).
/// Each tile's colour is the client's table (QilinTileConfig.ts:17-114), which matches the guide picture tile by tile: Vàng 3
/// tiles, Hồng 3, Đỏ 6, Tím 10, Lam 10. A tile's parity is its NUMBER's (owner Q3, 2026-11-06): the player sees the numbers,
/// and the client's own <c>isEven</c> column is read by nothing (QilinTile.ts:277) and runs against the numbers from tile 24 on.
/// </summary>
public static class Board
{
    public const int TileCount = 32;

    /// <summary>The fewest tiles the qilin walks in a round: three dice showing one each (the guide: "tối thiểu là 3 ô").</summary>
    public const int LeastSteps = 3;

    /// <summary>The most: three sixes (the guide: "tối đa là 18 ô").</summary>
    public const int MostSteps = 18;

    /// <summary>Where the qilin stands before the first round a game ever plays.</summary>
    public const int FirstTile = 1;

    private static readonly Gate[] ColourTable =
    [
        Gate.Yellow, Gate.Blue, Gate.Purple, Gate.Red, Gate.Blue, Gate.Pink, Gate.Blue, Gate.Purple,     // 1..8
        Gate.Red, Gate.Blue, Gate.Yellow, Gate.Purple, Gate.Blue, Gate.Red, Gate.Purple, Gate.Blue,      // 9..16
        Gate.Pink, Gate.Purple, Gate.Red, Gate.Purple, Gate.Blue, Gate.Yellow, Gate.Purple, Gate.Red,    // 17..24
        Gate.Purple, Gate.Blue, Gate.Pink, Gate.Blue, Gate.Purple, Gate.Red, Gate.Purple, Gate.Blue,     // 25..32
    ];

    /// <summary>Every tile, 1..32.</summary>
    public static IReadOnlyList<int> Tiles { get; } = [.. Enumerable.Range(1, TileCount)];

    public static bool IsTile(int tile) => tile is >= 1 and <= TileCount;

    /// <summary>The tile's colour gate.</summary>
    public static Gate ColourOf(int tile) => ColourTable[Index(tile)];

    /// <summary>The tile's parity gate: its number's.</summary>
    public static Gate ParityOf(int tile)
    {
        Index(tile);
        return tile % 2 == 0 ? Gate.Even : Gate.Odd;
    }

    /// <summary>The two gates a stop on <paramref name="tile"/> wins, by ascending id: the parity gate, then the colour gate.</summary>
    public static IReadOnlyList<Gate> WinningGates(int tile) => [ParityOf(tile), ColourOf(tile)];

    /// <summary>Whether a stop on <paramref name="tile"/> wins <paramref name="gate"/>.</summary>
    public static bool Wins(Gate gate, int tile) => gate == ParityOf(tile) || gate == ColourOf(tile);

    /// <summary>
    /// Where the qilin stops after <paramref name="steps"/> tiles from <paramref name="start"/>, round the ring:
    /// <c>(start − 1 + steps) mod 32 + 1</c> — the client walks it so and never corrects (QilinPayoutController.ts:97-113).
    /// </summary>
    public static int Walk(int start, int steps)
    {
        Index(start);
        if (steps is < LeastSteps or > MostSteps)
        {
            throw new ArgumentOutOfRangeException(nameof(steps), steps, "The qilin walks 3 to 18 tiles.");
        }

        return ((start - 1 + steps) % TileCount) + 1;
    }

    /// <summary>
    /// The tiles reachable from <paramref name="start"/> in one round, in walking order: the 16 tiles 3..18 steps ahead.
    /// </summary>
    public static IReadOnlyList<int> Reachable(int start)
    {
        Index(start);
        return [.. Enumerable.Range(LeastSteps, MostSteps - LeastSteps + 1).Select(steps => Walk(start, steps))];
    }

    /// <summary>How many steps take the qilin from <paramref name="start"/> to <paramref name="tile"/>: 0 to 31 round the ring.</summary>
    public static int Distance(int start, int tile)
    {
        Index(start);
        Index(tile);
        return ((tile - start) % TileCount + TileCount) % TileCount;
    }

    private static int Index(int tile) =>
        IsTile(tile) ? tile - 1 : throw new ArgumentOutOfRangeException(nameof(tile), tile, "A tile is 1 to 32.");
}
