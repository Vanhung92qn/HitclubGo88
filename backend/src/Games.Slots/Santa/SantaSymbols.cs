using Games.Slots.Cc30;

namespace Games.Slots.Santa;

/// <summary>
/// One cell of Santa's grid: its symbol and what it carries — an Elf its multiplier, a gift its coins or its multiplier — which falls with it
/// in a tumble. 0 for a cell that carries nothing.
/// </summary>
public readonly record struct SantaCell(short Symbol, int Value = 0);

/// <summary>
/// Santa Hậu Đậu's symbols (docs/HOP-DONG-SLOT-CC30-CASCADE.md §3.2; 9780_Info_5): the ten that pay over the 1024 ways, the Wild, the Scatter,
/// Santa, the Elf and the three gifts Santa opens. The codes are the lane's; the wire names are the client's (<see cref="Name"/>): both
/// reindeer gifts are "R4" on the wire, the frame's lists telling a money one from a multiplier.
/// </summary>
public static class SantaSymbols
{
    public const int Reels = 5;

    public const int Rows = 4;

    public const int Cells = Reels * Rows;

    /// <summary>The snow globe, "2".</summary>
    public const short Globe = 2;

    /// <summary>The bell wreath, "3".</summary>
    public const short Wreath = 3;

    /// <summary>The candy cane, "4".</summary>
    public const short Cane = 4;

    /// <summary>The gingerbread man, "5".</summary>
    public const short Gingerbread = 5;

    /// <summary>The green bauble, "6".</summary>
    public const short Bauble = 6;

    /// <summary>A, "7".</summary>
    public const short Ace = 7;

    /// <summary>K, "8".</summary>
    public const short King = 8;

    /// <summary>Q, "9".</summary>
    public const short Queen = 9;

    /// <summary>J, "B".</summary>
    public const short Jack = 11;

    /// <summary>10, "C".</summary>
    public const short Ten = 12;

    /// <summary>The Wild, "K": every paying symbol but the Scatter, Santa and the Elf (9780_Info_5).</summary>
    public const short Wild = 20;

    /// <summary>The Scatter "Dear Santa", "A": three open the free game, three in it add five spins.</summary>
    public const short Scatter = 30;

    /// <summary>Santa, "R1": at a spin's last step every cell of his reel from the top down to him becomes a gift.</summary>
    public const short Santa = 31;

    /// <summary>The Elf, "R2": its multiplier joins the spin's (the free game's) multiplier; a step takes it away.</summary>
    public const short Elf = 32;

    /// <summary>The gold coin gift, "R3": coins.</summary>
    public const short Coin = 33;

    /// <summary>The reindeer gift that pays, "R4": coins.</summary>
    public const short Reindeer = 34;

    /// <summary>The reindeer gift that multiplies, "R4" too: every money gift of the spin times it.</summary>
    public const short Multiplier = 35;

    /// <summary>The red-nosed reindeer gift, "JP": the level's GRAND.</summary>
    public const short Jackpot = 36;

    /// <summary>Each paying symbol with its coins a way for a run of 3, 4 and 5 reels (9780_Info_5), in the table's order.</summary>
    public static WaysTable Ways { get; } = new(
    [
        (Globe, 20, 40, 100),
        (Wreath, 15, 30, 60),
        (Cane, 10, 20, 40),
        (Gingerbread, 8, 15, 30),
        (Bauble, 5, 10, 15),
        (Ace, 2, 5, 8),
        (King, 2, 5, 8),
        (Queen, 1, 2, 5),
        (Jack, 1, 2, 5),
        (Ten, 1, 2, 5),
    ]);

    /// <summary>The symbols that pay, as the paytable lists them.</summary>
    public static IReadOnlyList<short> Paying { get; } = [.. Ways.Symbols];

    /// <summary>Whether a cell is a gift Santa opened.</summary>
    public static bool IsGift(short symbol) => symbol is >= Coin and <= Jackpot;

    /// <summary>A symbol's name on the wire.</summary>
    public static string Name(short symbol) => symbol switch
    {
        >= Globe and <= Queen => symbol.ToString(System.Globalization.CultureInfo.InvariantCulture),
        Jack => "B",
        Ten => "C",
        Wild => "K",
        Scatter => "A",
        Santa => "R1",
        Elf => "R2",
        Coin => "R3",
        Reindeer or Multiplier => "R4",
        Jackpot => "JP",
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a symbol of Santa."),
    };

    /// <summary>The symbol a wire name names; "R4" the reindeer that pays (a frame's mulF / mulN tells the ones that multiply).</summary>
    public static short Parse(string name) => name switch
    {
        "B" => Jack,
        "C" => Ten,
        "K" => Wild,
        "A" => Scatter,
        "R1" => Santa,
        "R2" => Elf,
        "R3" => Coin,
        "R4" => Reindeer,
        "JP" => Jackpot,
        _ when name.Length == 1 && name[0] is >= '2' and <= '9' => (short)(name[0] - '0'),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Not a symbol of Santa."),
    };
}

/// <summary>A way win as a <c>pl</c> line tells it, with the cells of its run (<c>tw</c>): the symbol's and the Wilds' on its reels.</summary>
public sealed record SantaLine(short Symbol, int Reels, int Ways, int Pay, IReadOnlyList<int> Cells)
{
    public long Coins => (long)Ways * Pay;
}

/// <summary>Santa's reading of a grid over the 1024 ways (9780_Info_6): the family's <see cref="WaysTable"/> on five reels of four, the Wild K.</summary>
public static class SantaLines
{
    /// <summary>
    /// The way wins of a grid, each with the cells of its run, in the order the recorded server told them (<c>pl</c>): by the row its symbol
    /// first stands at on reel 1, from the top (SAT k2 "2" then "3", k9 "5" then "4", k10 "9" then "7"; the Wild is never on reel 1).
    /// </summary>
    public static IReadOnlyList<SantaLine> Read(IReadOnlyList<SantaCell> grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        Span<short> symbols = stackalloc short[SantaSymbols.Cells];
        for (var cell = 0; cell < SantaSymbols.Cells; cell++)
        {
            symbols[cell] = grid[cell].Symbol;
        }

        var wins = SantaSymbols.Ways.Read(symbols, SantaSymbols.Rows, SantaSymbols.Wild);
        if (wins.Count == 0)
        {
            return [];
        }

        var lines = new List<SantaLine>(wins.Count);
        foreach (var win in wins)
        {
            var cells = new List<int>();
            for (var cell = 0; cell < win.Reels * SantaSymbols.Rows; cell++)
            {
                if (symbols[cell] == win.Symbol || symbols[cell] == SantaSymbols.Wild)
                {
                    cells.Add(cell);
                }
            }

            lines.Add(new SantaLine(win.Symbol, win.Reels, win.Ways, win.Pay, cells));
        }

        return [.. lines.OrderBy(line => line.Cells[0])];
    }
}
