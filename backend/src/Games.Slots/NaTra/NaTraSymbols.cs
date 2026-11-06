using System.Globalization;
using Games.Slots.Cc30;

namespace Games.Slots.NaTra;

/// <summary>
/// Na Tra's symbols. The numbers are the client's own names (Config9929.ts:113-126, sprites staticSymbols/normal/*.png);
/// the letters, which the client names "A", "K", "A1", carry codes of ours above every number. docs/HOP-DONG-SLOT-CC30.md §5, §14.
/// </summary>
public static class NaTraSymbols
{
    /// <summary>Hồng Lăng, the red ribbon: the same at every extra level.</summary>
    public const short Ribbon = 2;

    // The four characters before their upgrade (IMG 3): they pay 5/10/20 coins.
    public const short Fat = 3;
    public const short Tower = 4;
    public const short Woman = 5;
    public const short Ring = 6;

    // The same four upgraded (EXTRA_BET_SYMBOL, Config9929.ts:113): 66 from extra level 2, 55 from 3, 44 from 4, 33 at 5.
    public const short GoldFat = 33;
    public const short GoldTower = 44;
    public const short GoldWoman = 55;
    public const short GoldRing = 66;

    /// <summary>A, K and Q (normal/7.png, 8.png, 9.png).</summary>
    public const short Ace = 7;
    public const short King = 8;
    public const short Queen = 9;

    /// <summary>Sơn Hà Xã Tắc Đồ, the Scatter ("A"): it pays nothing on a line, it carries coins.</summary>
    public const short Scatter = 100;

    /// <summary>The Wild ("K"), on reels 2 to 4 only (NORMAL_SYMBOLS, Config9929.ts:223).</summary>
    public const short Wild = 101;

    /// <summary>Nguyên Thần Na Tra ("A1"), the free game's Wild and Scatter at once (IMG 8; FREE_SYMBOLS, Config9929.ts:224).</summary>
    public const short Spirit = 102;

    /// <summary>
    /// The pays in coins for a run of 3, 4 and 5 reels (IMG 2; PAY_TABLE, Config9929.ts:115-126; A K Q from IMG 2 only). A
    /// symbol's wins are told in this order.
    /// </summary>
    public static readonly WaysTable Pays = new(
    [
        (GoldFat, 35, 65, 250),
        (GoldTower, 15, 50, 200),
        (GoldWoman, 15, 35, 150),
        (GoldRing, 10, 30, 100),
        (Ribbon, 10, 15, 50),
        (Fat, 5, 10, 20),
        (Tower, 5, 10, 20),
        (Woman, 5, 10, 20),
        (Ring, 5, 10, 20),
        (Ace, 5, 9, 12),
        (King, 5, 9, 12),
        (Queen, 5, 9, 12),
    ]);

    /// <summary>The client's name of a symbol, as <c>mx</c> and <c>pl</c> carry it.</summary>
    public static string NameOf(short symbol) => symbol switch
    {
        Scatter => "A",
        Wild => "K",
        Spirit => "A1",
        _ => symbol.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>The symbol the client names so; null for a name that is not one of Na Tra's.</summary>
    public static short? Parse(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name switch
        {
            "A" => Scatter,
            "K" => Wild,
            "A1" => Spirit,
            _ when short.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && Pays.PayOf(number, 5) > 0 => number,
            _ => null,
        };
    }
}
