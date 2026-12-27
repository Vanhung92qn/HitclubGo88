using Games.Slots.Cc30;

namespace Games.Slots.NgoKhong;

/// <summary>
/// Hắc Thoại Ngộ Không's symbols and what they pay (Sprites/9831_Info_1.png, 9831_Info_4.png of bundle ktek_slot_9831). The
/// client names each one by a short text in the grid it is sent (<c>mx</c>), which it maps to a sprite by itself: the six paying
/// symbols are "2" to "7" (Spines/9831_Symbol_2/9831_Symbol_2…_7, in this order of value), Wukong's wild "K", the Scatter "A",
/// the three small monsters "C1" to "C3", the six Yêu Vương "D1" to "D6" and Erlang Shen "B"
/// (Config9831.js:21-58 SYMBOL_NAME_LIST, BIG_MONSTERS, SMALL_MONSTERS; Spines/9831_Symbol_* names them one for one).
/// </summary>
public static class NgoKhongSymbols
{
    /// <summary>The golden armour, the top symbol ("2").</summary>
    public const short Armour = 2;

    /// <summary>The dragon helm ("3").</summary>
    public const short Helm = 3;

    /// <summary>The greaves ("4").</summary>
    public const short Boots = 4;

    /// <summary>The horned mask ("5").</summary>
    public const short Mask = 5;

    /// <summary>The stone beast ("6").</summary>
    public const short Beast = 6;

    /// <summary>The bell ("7"), the symbol worth least.</summary>
    public const short Bell = 7;

    /// <summary>
    /// Wukong's wild ("K"), which stands for every paying symbol (Info_4.png, "Thay thế cho tất cả biểu tượng trả thưởng").
    /// It lands on reels 2, 3 and 4 only (<see cref="TakesWukong"/>), and it is what destroys the monsters.
    /// </summary>
    public const short Wukong = 10;

    /// <summary>The Scatter ("A"): three, four or five of them open the free game (Info_2.png).</summary>
    public const short Scatter = 11;

    /// <summary>The smallest of the three small monsters ("C1"), which pays the least when Wukong destroys it.</summary>
    public const short Imp1 = 21;

    public const short Imp2 = 22;

    public const short Imp3 = 23;

    /// <summary>The first Yêu Vương ("D1"), the one the free game sends first and the one that pays least.</summary>
    public const short Demon1 = 31;

    public const short Demon2 = 32;

    public const short Demon3 = 33;

    public const short Demon4 = 34;

    public const short Demon5 = 35;

    /// <summary>The sixth Yêu Vương ("D6"): the sixth kill of a free game is the one that pops the jackpot (Info_3.png).</summary>
    public const short Demon6 = 36;

    /// <summary>
    /// Erlang Shen ("B"), the hidden mission of the free game (Info_3.png): he appears at no fixed time, takes damage and
    /// recovers like a Yêu Vương, and killing him trebles what the jackpot pays.
    /// </summary>
    public const short Erlang = 40;

    /// <summary>Five reels of four: 1,024 ways (Info_5.png, "1024 cách thắng").</summary>
    public const int Rows = 4;

    public const int Reels = 5;

    public const int Cells = Reels * Rows;

    /// <summary>How many ways the grid reads: four rows on each of five reels.</summary>
    public const int Ways = 1024;

    /// <summary>What a spin costs in coins, at every bet level (Config9831.js:130 TOTAL_BET_CREDIT 50; Info_5.png "Tổng cược = 50 × giá xu").</summary>
    public const int SpinCoins = 50;

    /// <summary>The paying symbols, from the one worth most.</summary>
    public static readonly IReadOnlyList<short> Paying = [Armour, Helm, Boots, Mask, Beast, Bell];

    /// <summary>The small monsters, from the one that pays least.</summary>
    public static readonly IReadOnlyList<short> Imps = [Imp1, Imp2, Imp3];

    /// <summary>The six Yêu Vương, in the order the free game sends them (Info_2.png, "lần lượt").</summary>
    public static readonly IReadOnlyList<short> Demons = [Demon1, Demon2, Demon3, Demon4, Demon5, Demon6];

    /// <summary>What a run of three, four and five reels pays in coins, symbol by symbol (Info_4.png).</summary>
    public static readonly WaysTable Table = new(
    [
        (Armour, 25, 50, 100),
        (Helm, 15, 30, 60),
        (Boots, 10, 20, 40),
        (Mask, 5, 10, 20),
        (Beast, 3, 6, 10),
        (Bell, 2, 5, 8),
    ]);

    /// <summary>The symbol's name in the client's grid; the grid carries nothing else.</summary>
    public static string NameOf(short symbol) => symbol switch
    {
        Armour => "2",
        Helm => "3",
        Boots => "4",
        Mask => "5",
        Beast => "6",
        Bell => "7",
        Wukong => "K",
        Scatter => "A",
        Imp1 => "C1",
        Imp2 => "C2",
        Imp3 => "C3",
        Demon1 => "D1",
        Demon2 => "D2",
        Demon3 => "D3",
        Demon4 => "D4",
        Demon5 => "D5",
        Demon6 => "D6",
        Erlang => "B",
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a symbol of Hắc Thoại Ngộ Không."),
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

        throw new ArgumentOutOfRangeException(nameof(name), name, "Not a symbol of Hắc Thoại Ngộ Không.");
    }

    /// <summary>Every symbol of the version.</summary>
    public static readonly IReadOnlyList<short> All =
        [.. Paying, Wukong, Scatter, .. Imps, .. Demons, Erlang];

    /// <summary>Whether the symbol pays by itself: not the wild, not the Scatter, not a monster.</summary>
    public static bool Pays(short symbol) => symbol is >= Armour and <= Bell;

    /// <summary>Whether the symbol is one of the three small monsters, which Wukong destroys for its credit.</summary>
    public static bool IsImp(short symbol) => symbol is >= Imp1 and <= Imp3;

    /// <summary>Whether the symbol is one of the six Yêu Vương.</summary>
    public static bool IsDemon(short symbol) => symbol is >= Demon1 and <= Demon6;

    /// <summary>Whether the symbol is a boss Wukong must wear down: a Yêu Vương or Erlang Shen. One of these at a time, at most.</summary>
    public static bool IsBoss(short symbol) => IsDemon(symbol) || symbol == Erlang;

    /// <summary>
    /// Whether the wild may land on this reel, counted from 0: reels 2, 3 and 4 as the client counts them
    /// (Info_1.png, "WILD chỉ xuất hiện ở cột 2, 3, 4"; Config9831.js:30-45, where only those three reels list "K").
    /// Every Wukong of the recorded session stands on one of them (TutorialData9831.json, 45 cells over reels 1, 2 and 3).
    /// </summary>
    public static bool TakesWukong(int reel) => reel is >= 1 and <= 3;

    /// <summary>
    /// What killing this Yêu Vương pays, in coins: ten, fourteen, twenty-four, fifty, seventy and a hundred times the spin
    /// (Info_2.png, the multipliers down the left of the mission; the recorded session's iCs pays exactly these —
    /// D1 100,000 and D6 1,000,000 of a 10,000 spin). Erlang Shen pays nothing of his own (his iCs credit is 0.0).
    /// </summary>
    public static int PrizeCoins(short boss) => boss switch
    {
        Demon1 => 10 * SpinCoins,
        Demon2 => 14 * SpinCoins,
        Demon3 => 24 * SpinCoins,
        Demon4 => 50 * SpinCoins,
        Demon5 => 70 * SpinCoins,
        Demon6 => 100 * SpinCoins,
        Erlang => 0,
        _ => throw new ArgumentOutOfRangeException(nameof(boss), boss, "Not a boss of Hắc Thoại Ngộ Không."),
    };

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

    /// <summary>The reel a cell of the grid stands on, counted from 0: the grid is laid out by reel (CustomUtils9831.js:121-128).</summary>
    public static int ReelOf(int cell) => cell / Rows;

    /// <summary>The row a cell of the grid stands on, 0 at the top.</summary>
    public static int RowOf(int cell) => cell % Rows;
}
