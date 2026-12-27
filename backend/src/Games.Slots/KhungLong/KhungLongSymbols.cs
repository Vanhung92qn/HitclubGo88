using Games.Slots.Cc30;

namespace Games.Slots.KhungLong;

/// <summary>
/// Khủng Long's symbols and what its food pays (Sprites/9809_Content_FreeSpins2.png of bundle ktek_slotv3_9809 — the rule
/// page that carries the pay table, whatever its file is called; Sprites/_2/9809_Content_Payout.png for the arithmetic).
/// The client names each cell by a short text in the grid it is sent (<c>mx</c>) and maps it to a sprite itself: the four
/// dinosaurs are "2".."5", each colour's food is that same digit with "O", "P" or "Q" for its three levels, the Wild is "K",
/// the Scatter "A", the four special symbols "F1".."F4", a cleared cell "E", and a multiplier "M-" and its number
/// (T468/TableModuleConfig9809.ts:38 RANDOM_SYMBOLS_CODE and :44 BEAUTY_MATRIX, T465/MovingSymbolConfig9809.ts:6-110).
/// </summary>
/// <remarks>
/// 🔴 A colour's digit is NOT its order of value: "2" is the T-Rex, whose meat is the DEAREST food, and "3" is Prota, whose
/// leaves are the cheapest. The names here follow what the picture shows, the codes what the wire carries.
/// </remarks>
public static class KhungLongSymbols
{
    /// <summary>The four dinosaurs, in the order their codes run: each hunts the food of its own colour.</summary>
    public const short Rex = 1;

    /// <summary>Prota, the green one ("3"): leaves.</summary>
    public const short Prota = 2;

    /// <summary>Pisou, the blue one ("4"): fish.</summary>
    public const short Pisou = 3;

    /// <summary>Terou, the yellow one ("5"): fruit.</summary>
    public const short Terou = 4;

    /// <summary>The first food code: meat at level 1. Food runs colour by colour, three levels each (<see cref="FoodOf"/>).</summary>
    public const short FirstFood = 5;

    /// <summary>The last food code: fruit at level 3.</summary>
    public const short LastFood = 16;

    /// <summary>"K", the Wild: it stands for any food, taking the colour of the dinosaur that eats it (9809_Content_Wild.png).</summary>
    public const short Wild = 17;

    /// <summary>"A", the Scatter: three of them collected give free spins, and it alone feeds no progress point.</summary>
    public const short Scatter = 18;

    /// <summary>"F1", the rain cloud: eaten, it raises the eater's own food one level (9809_Content_SpecialSymbols2.png).</summary>
    public const short Rain = 19;

    /// <summary>"F2", the thundercloud: eaten, it raises ALL four foods one level.</summary>
    public const short Storm = 20;

    /// <summary>"F3", the volcano: eaten, it starts erupting (<see cref="Erupting"/>) instead of being cleared.</summary>
    public const short Volcano = 21;

    /// <summary>"F4", the hurricane: eaten, it turns a few food cells into the eater's food or into special symbols.</summary>
    public const short Hurricane = 22;

    /// <summary>
    /// "F33", the volcano mid-eruption: where a volcano stood when it was eaten. It stays on the board for the player to see
    /// (the client's escape animation reads it: T461/GameDataStore9809.ts:94-116 _getExplodeInfo looks for "F33-&lt;n&gt;"), and
    /// the next fall blows it up — clearing the plain cells around it and growing the board (9809_Content_SpecialSymbols3.png).
    /// </summary>
    public const short Erupting = 23;

    /// <summary>"E", a cell that has been cleared and not yet refilled.</summary>
    public const short Empty = 24;

    /// <summary>The first multiplier code; <see cref="MultiplierValues"/> holds what each is worth in total bets.</summary>
    public const short FirstMultiplier = 25;

    /// <summary>
    /// What a multiplier symbol pays, in TOTAL BETS, one code each from <see cref="FirstMultiplier"/>
    /// (9809_Content_SpecialSymbols4.png: "Multiplier symbols grant instant valuable rewards proportional to the spin bet
    /// value"; the client reads the number out of the code itself, T461/GameDataStore9809.ts:230-234 _calcWin multiplying the
    /// total bet by it). The recorded frames show ×3, ×5, ×20 and ×99 (_frompack/9809_Tutorial_VND.json), and the rule
    /// pictures ×50 and ×100; these six are what this server draws.
    /// </summary>
    public static readonly IReadOnlyList<int> MultiplierValues = [3, 5, 10, 20, 50, 99];

    /// <summary>The last multiplier code.</summary>
    public static readonly short LastMultiplier = (short)(FirstMultiplier + MultiplierValues.Count - 1);

    /// <summary>The four colours, by the index their codes run on: 0 is the T-Rex's red, 3 Terou's yellow.</summary>
    public const int Colours = 4;

    /// <summary>A food's three levels (9809_Content_SpecialSymbols2.png: "Each food type has 3 levels with increasing rewards").</summary>
    public const int Levels = 3;

    /// <summary>The board a session opens on: five reels of five (GameConfig9809.ts:17 TABLE_FORMAT).</summary>
    public const int FirstSize = 5;

    /// <summary>The largest the volcano grows it: seven of seven (9809_Content_SpecialSymbols3.png, T468/TableModuleConfig9809.ts:54-73).</summary>
    public const int LastSize = 7;

    /// <summary>One coin a base bet, twenty base bets a spin (GameConfig9809.ts:14 TOTAL_BET_CREDIT, "Tổng cược = 20 x Mức Cược").</summary>
    public const int CoinsASpin = 20;

    /// <summary>
    /// What ONE cell of each colour's food pays at levels 1, 2 and 3, in coins — the pay table of the rule page, read 2026-12-27:
    /// meat 5 · 10 · 20, fruit 3 · 8 · 15, fish 2 · 5 · 10, leaves 1 · 3 · 5. A win is the cells collected times this
    /// ("Tổng xu thắng = Số biểu tượng thu thập được x Bảng trả thưởng"), and the coins times the bet size. The recorded frames
    /// prove four of the twelve: "4O;40000.0;4;1;2" (four fish at level 1, two coins each, a coin of 5,000),
    /// "5Q;525000.0;7;1;15", "2Q;100000.0;1;1;20" and "3Q;25000.0;1;1;5".
    /// </summary>
    public static readonly IReadOnlyList<IReadOnlyList<int>> Pays =
    [
        [5, 10, 20],
        [1, 3, 5],
        [2, 5, 10],
        [3, 8, 15],
    ];

    /// <summary>The four dinosaurs, in the order they take their turn at the board.</summary>
    public static readonly IReadOnlyList<short> Dinosaurs = [Rex, Prota, Pisou, Terou];

    /// <summary>The four special symbols that do something when they are eaten, in code order.</summary>
    public static readonly IReadOnlyList<short> Specials = [Rain, Storm, Volcano, Hurricane];

    /// <summary>The dinosaur of a colour index.</summary>
    public static short DinosaurOf(int colour) => colour is >= 0 and < Colours
        ? (short)(Rex + colour)
        : throw new ArgumentOutOfRangeException(nameof(colour), colour, "A colour is 0 to 3.");

    /// <summary>The food of a colour at a level, 1 to <see cref="Levels"/>.</summary>
    public static short FoodOf(int colour, int level) => colour is >= 0 and < Colours && level is >= 1 and <= Levels
        ? (short)(FirstFood + (colour * Levels) + level - 1)
        : throw new ArgumentOutOfRangeException(nameof(level), (colour, level), "A colour is 0 to 3 and a level 1 to 3.");

    /// <summary>Whether the symbol is one of the four dinosaurs.</summary>
    public static bool IsDinosaur(short symbol) => symbol is >= Rex and <= Terou;

    /// <summary>Whether the symbol is a food of any colour at any level.</summary>
    public static bool IsFood(short symbol) => symbol is >= FirstFood and <= LastFood;

    /// <summary>Whether the symbol is one of the multipliers.</summary>
    public static bool IsMultiplier(short symbol) => symbol >= FirstMultiplier && symbol <= LastMultiplier;

    /// <summary>
    /// The colour a symbol belongs to — a dinosaur's or a food's — and −1 for a symbol that belongs to none. A dinosaur hunts
    /// the food of its own colour, and nothing else.
    /// </summary>
    public static int ColourOf(short symbol) => symbol switch
    {
        >= Rex and <= Terou => symbol - Rex,
        >= FirstFood and <= LastFood => (symbol - FirstFood) / Levels,
        _ => -1,
    };

    /// <summary>A food's level, 1 to <see cref="Levels"/>; 0 for a symbol that is not food.</summary>
    public static int LevelOf(short symbol) => IsFood(symbol) ? ((symbol - FirstFood) % Levels) + 1 : 0;

    /// <summary>What one cell of this food pays in coins; 0 for a symbol that is not food.</summary>
    public static int PayOf(short symbol) => IsFood(symbol) ? Pays[ColourOf(symbol)][LevelOf(symbol) - 1] : 0;

    /// <summary>What a multiplier symbol is worth in total bets; 0 for a symbol that is not one.</summary>
    public static int MultiplierOf(short symbol) => IsMultiplier(symbol) ? MultiplierValues[symbol - FirstMultiplier] : 0;

    /// <summary>The multiplier symbol worth this many total bets.</summary>
    public static short MultiplierFor(int totalBets)
    {
        var at = MultiplierValues.ToList().IndexOf(totalBets);
        return at >= 0
            ? (short)(FirstMultiplier + at)
            : throw new ArgumentOutOfRangeException(nameof(totalBets), totalBets, "Not a multiplier of Khủng Long.");
    }

    /// <summary>
    /// Whether a dinosaur of <paramref name="colour"/> can take this cell: its own food at any level, a Wild, a Scatter, a
    /// multiplier, or one of the four special symbols. The flood runs THROUGH a special, so a special can join two patches of
    /// one colour (T461/GameDataStore9809.ts:126-168 getTargetIndices, the client's own reading of the same rule).
    /// </summary>
    public static bool Eatable(short symbol, int colour) =>
        symbol == Wild || symbol == Scatter || IsMultiplier(symbol) || Specials.Contains(symbol)
            || (IsFood(symbol) && ColourOf(symbol) == colour);

    /// <summary>
    /// Whether the client draws this symbol with a name beginning "F" — the four specials and an erupting volcano. An eruption
    /// spares exactly these (T468/SlotTableData9809.ts:38 <c>"F" != u[0]</c>).
    /// </summary>
    public static bool Fiery(short symbol) => symbol is Rain or Storm or Volcano or Hurricane or Erupting;

    /// <summary>The symbol's name in the client's grid; the grid carries nothing else.</summary>
    public static string NameOf(short symbol) => symbol switch
    {
        >= Rex and <= Terou => Digit(symbol - Rex),
        >= FirstFood and <= LastFood => Digit(ColourOf(symbol)) + "OPQ"[LevelOf(symbol) - 1],
        Wild => "K",
        Scatter => "A",
        Rain => "F1",
        Storm => "F2",
        Volcano => "F3",
        Hurricane => "F4",
        Empty => "E",
        _ when IsMultiplier(symbol) => "M-" + MultiplierOf(symbol).ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a symbol of Khủng Long."),
    };

    /// <summary>
    /// An erupting volcano's name, which carries the order its eruption plays in (the client sorts by it:
    /// T461/GameDataStore9809.ts:94-116). Only <see cref="Erupting"/> is ever written this way.
    /// </summary>
    public static string EruptingName(int sequence) => "F33-" + sequence.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The colour's digit in the client's codes: the T-Rex is "2", Prota "3", Pisou "4", Terou "5".</summary>
    private static string Digit(int colour) => ((char)('2' + colour)).ToString();
}
