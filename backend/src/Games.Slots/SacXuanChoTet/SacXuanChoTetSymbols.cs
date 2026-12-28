using Games.Slots.Cc30;

namespace Games.Slots.SacXuanChoTet;

/// <summary>
/// Sắc Xuân Chợ Tết's symbols and what they pay (Sprites/_2/Info_4.png, _2/Info_1.png, _2/Info_5.png of bundle
/// ktek_slot_9906). The client names each one by a short text in the grid it is sent (<c>mx</c>) and maps it to a sprite by
/// itself: the ten paying symbols are "2" to "9", "J" and "Q" (Config9906.js:62-69 SYMBOL_NAME_LIST), the wild is "K", the
/// Scatter "A", and the free game adds the jackpot symbol "JP" (Config9906.js:70-77 SYMBOL_NAME_LIST_FREE).
///
/// Two of the ten do a second job. The red envelope "2" is what the snake Rắn Rộn Ràng absorbs and the gold pouch "3" what the
/// horse Ngựa Nghịch Ngợm absorbs (Info_1.png), each raising its own side's multiplier; they are the top payers all the same.
/// </summary>
public static class SacXuanChoTetSymbols
{
    /// <summary>The red envelope ("2"), the top payer, and what raises the LEFT multiplier (Info_1.png, "Rắn Rộn Ràng").</summary>
    public const short Envelope = 2;

    /// <summary>The gold pouch ("3"), the top payer, and what raises the RIGHT multiplier (Info_1.png, "Ngựa Nghịch Ngợm").</summary>
    public const short Pouch = 3;

    /// <summary>Bánh tét ("4").</summary>
    public const short BanhTet = 4;

    /// <summary>Bánh chưng ("5").</summary>
    public const short BanhChung = 5;

    /// <summary>The tangerines ("6").</summary>
    public const short Tangerine = 6;

    /// <summary>The basket of chrysanthemums ("7").</summary>
    public const short Chrysanthemum = 7;

    /// <summary>The card eight ("8"); not the Scatter, which the wire writes "A" (<see cref="Scatter"/>).</summary>
    public const short Eight = 8;

    /// <summary>The card nine ("9"); not the wild, which the wire writes "K" (<see cref="Wild"/>).</summary>
    public const short Nine = 9;

    /// <summary>The card jack ("J").</summary>
    public const short Jack = 10;

    /// <summary>The card queen ("Q"), with "J" the symbol worth least.</summary>
    public const short Queen = 11;

    /// <summary>
    /// The red fan "喜" ("K"), which stands for every paying symbol but not for the Scatter nor the jackpot symbol, and lands on
    /// reels 2 to 5 only (Info_4.png, "Wild có chức năng thay thế các biểu tượng khác (trừ Scatter và Jackpot). Chỉ xuất hiện ở
    /// cột 2-3-4-5"; Config9906.js:62-69, where only those four reels list "K"). Absorbing it raises no multiplier: the snake and
    /// the horse take the envelope and the pouch themselves (MainGameWriter9906.js, SlotTablePayline9906.js:setupMulSymbols,
    /// which collects "2" and "3" and nothing else).
    /// </summary>
    public const short Wild = 12;

    /// <summary>The Scatter ("A"): three of them open the free game, and each one inside it adds a spin (Info_2.png).</summary>
    public const short Scatter = 13;

    /// <summary>
    /// The jackpot symbol ("JP"), which lands in the FREE game only (Config9906.js:70-77 lists it in SYMBOL_NAME_LIST_FREE and
    /// nowhere else): three of them pop the GRAND (Info_3.png "Khai Lộc Đầu Xuân").
    /// </summary>
    public const short Jackpot = 14;

    /// <summary>Six reels (Config9906.js:114 TABLE_FORMAT).</summary>
    public const int Reels = 6;

    /// <summary>
    /// How many rows the tallest reel shows. The rules keep the grid as a RECTANGLE this tall, as Ngũ Long's free game is kept,
    /// and leave <see cref="Cc30SlotGrid.NoCell"/> at the FOOT of a reel shorter than it: one index then means one cell
    /// everywhere, and the family's reading of the ways counts a cell that is not there neither as a way nor as a break.
    /// </summary>
    public const int Rows = 4;

    /// <summary>The cells of the rectangle the rules keep: six reels of four.</summary>
    public const int Cells = Reels * Rows;

    /// <summary>
    /// What each reel really shows, from reel 1: [2, 3, 4, 4, 3, 2] (Config9906.js:114 TABLE_FORMAT; Info_5.png draws the
    /// diamond). Eighteen cells go on the wire, in this order, reel by reel and top to bottom
    /// (utils.js:413-421 convertSlotMatrixTBLR).
    /// </summary>
    public static readonly IReadOnlyList<int> Heights = [2, 3, 4, 4, 3, 2];

    /// <summary>How many cells the player sees: the heights added up, and the length of the client's <c>mx</c>.</summary>
    public const int Shown = 18;

    /// <summary>What a spin costs in coins, at every bet level (Config9906.js:113 TOTAL_BET_CREDIT 25; Info_5.png "20 xu" for two ways of ten).</summary>
    public const int SpinCoins = 25;

    /// <summary>The paying symbols, from the one worth most.</summary>
    public static readonly IReadOnlyList<short> Paying =
        [Envelope, Pouch, BanhTet, BanhChung, Tangerine, Chrysanthemum, Eight, Nine, Jack, Queen];

    /// <summary>
    /// What a run of three, four, five and SIX reels pays in coins, symbol by symbol (Info_4.png, the five cards). Seven of the
    /// forty steps are confirmed to the coin against the recorded session's own paylines (TutorialData9906.json: "5" over three
    /// reels at 10 and over four at 12, "6" over five at 12, "7" over three at 6, "9" over three at 5, "Q" over three at 4 and
    /// over six at 10).
    /// </summary>
    public static readonly WaysTable Table = new(
    [
        (Envelope, 15, 20, 25, 30),
        (Pouch, 15, 20, 25, 30),
        (BanhTet, 10, 12, 18, 20),
        (BanhChung, 10, 12, 18, 20),
        (Tangerine, 6, 10, 12, 15),
        (Chrysanthemum, 6, 10, 12, 15),
        (Eight, 5, 8, 10, 12),
        (Nine, 5, 8, 10, 12),
        (Jack, 4, 6, 8, 10),
        (Queen, 4, 6, 8, 10),
    ]);

    /// <summary>Every symbol of the version.</summary>
    public static readonly IReadOnlyList<short> All = [.. Paying, Wild, Scatter, Jackpot];

    /// <summary>The symbol's name in the client's grid; the grid carries nothing else.</summary>
    public static string NameOf(short symbol) => symbol switch
    {
        Envelope => "2",
        Pouch => "3",
        BanhTet => "4",
        BanhChung => "5",
        Tangerine => "6",
        Chrysanthemum => "7",
        Eight => "8",
        Nine => "9",
        Jack => "J",
        Queen => "Q",
        Wild => "K",
        Scatter => "A",
        Jackpot => "JP",
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a symbol of Sắc Xuân Chợ Tết."),
    };

    /// <summary>The symbol a name in the client's grid stands for; the reverse of <see cref="NameOf"/>, for reading a recording.</summary>
    public static short Of(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        foreach (var symbol in All)
        {
            if (NameOf(symbol) == name)
            {
                return symbol;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(name), name, "Not a symbol of Sắc Xuân Chợ Tết.");
    }

    /// <summary>Whether the symbol pays a run of its own: one of the ten, the wild and the Scatter and the jackpot symbol left out.</summary>
    public static bool Pays(short symbol) => symbol is >= Envelope and <= Queen;

    /// <summary>Whether the wild may land on this reel, counted from 0: reels 2 to 5 as the client counts them (Info_4.png).</summary>
    public static bool TakesWild(int reel) => reel is >= 1 and <= 4;

    /// <summary>The reel a cell of the rectangle stands on, counted from 0.</summary>
    public static int ReelOf(int cell) => cell / Rows;

    /// <summary>The row a cell of the rectangle stands on, 0 at the top.</summary>
    public static int RowOf(int cell) => cell % Rows;

    /// <summary>Whether the reel really has this row: a reel of two shows rows 0 and 1, and rows 2 and 3 of it are no cell.</summary>
    public static bool Has(int reel, int row) => row >= 0 && row < Heights[reel];

    /// <summary>How many of the symbol the grid shows.</summary>
    public static int Count(IReadOnlyList<short> cells, short symbol)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var count = 0;
        foreach (var cell in cells)
        {
            if (cell == symbol)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// 🔴 How many of <paramref name="symbol"/> ARRIVED on this board: on a fresh spin every cell of it, and on a board a fall
    /// dropped in, only the cells that fell. A mascot eats a symbol ONCE — the client marks every symbol it has eaten
    /// (SlotTablePayline9906.js:404-412 skips one whose <c>isPlayedParticle</c> is set, and SlotReel9906.js:78 clears the mark
    /// only when the reel spins afresh, SlotTablePayline9906.js:311, 334 only when a win destroys the symbol), and its own count
    /// has to land on the number the server sent: setupProjectiles (MultiplyResult9906.js:370-390) starts at what the free game
    /// carries, or at 1 in the paid game, adds one step for each symbol it has, and draws the SERVER's <c>lmul</c> on the last of
    /// them. Count a survivor twice and the player watches the number jump with nothing flying into the mascot.
    /// </summary>
    /// <param name="cells">The board as it now stands.</param>
    /// <param name="symbol">The symbol to count.</param>
    /// <param name="fell">
    /// The cells the board BEFORE this one lost, which this one dropped into; null for a fresh spin, where every cell is new.
    /// A fall refills the top of each reel (<c>SacXuanChoTetReels.Cascade</c>), so a reel's new cells are its topmost as many.
    /// </param>
    public static int Arrived(IReadOnlyList<short> cells, short symbol, IReadOnlyCollection<int>? fell)
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (fell is null)
        {
            return Count(cells, symbol);
        }

        var dropped = new int[Reels];
        foreach (var at in fell)
        {
            dropped[ReelOf(at)]++;
        }

        var count = 0;
        for (var reel = 0; reel < Reels; reel++)
        {
            var rows = Math.Min(dropped[reel], Heights[reel]);
            for (var row = 0; row < rows; row++)
            {
                if (cells[(reel * Rows) + row] == symbol)
                {
                    count++;
                }
            }
        }

        return count;
    }

    /// <summary>
    /// The same grid with its reels in the other order, for reading the ways from the right (Info_5.png's "All Ways" runs both
    /// ways: the recorded session's <c>rpl</c> is always a run that starts on reel 6). The heights read the same backwards —
    /// [2, 3, 4, 4, 3, 2] — so the mirror leaves every <see cref="Cc30SlotGrid.NoCell"/> at the foot of its reel.
    /// </summary>
    public static short[] Mirror(IReadOnlyList<short> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (cells.Count != Cells)
        {
            throw new ArgumentException("Six reels of four.", nameof(cells));
        }

        var mirrored = new short[Cells];
        for (var cell = 0; cell < Cells; cell++)
        {
            mirrored[cell] = cells[MirrorOf(cell)];
        }

        return mirrored;
    }

    /// <summary>The cell of <see cref="Mirror"/> that holds this cell of the grid, and the other way about: the map is its own reverse.</summary>
    public static int MirrorOf(int cell) => ((Reels - 1 - ReelOf(cell)) * Rows) + RowOf(cell);

    /// <summary>
    /// The eighteen cells the client is sent, from the rectangle the rules keep: the rectangle with every
    /// <see cref="Cc30SlotGrid.NoCell"/> taken out, which leaves the reels in order and each of its own height.
    /// </summary>
    public static short[] Pack(IReadOnlyList<short> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (cells.Count != Cells)
        {
            throw new ArgumentException("Six reels of four.", nameof(cells));
        }

        var packed = new short[Shown];
        var at = 0;
        for (var reel = 0; reel < Reels; reel++)
        {
            for (var row = 0; row < Heights[reel]; row++)
            {
                packed[at++] = cells[(reel * Rows) + row];
            }
        }

        return packed;
    }

    /// <summary>The rectangle the rules keep, from the eighteen cells of a client's grid: the reverse of <see cref="Pack"/>.</summary>
    public static short[] Unpack(IReadOnlyList<short> packed)
    {
        ArgumentNullException.ThrowIfNull(packed);
        if (packed.Count != Shown)
        {
            throw new ArgumentException("Eighteen cells, reel by reel.", nameof(packed));
        }

        var cells = new short[Cells];
        var at = 0;
        for (var reel = 0; reel < Reels; reel++)
        {
            for (var row = 0; row < Heights[reel]; row++)
            {
                cells[(reel * Rows) + row] = packed[at++];
            }
        }

        return cells;
    }
}
