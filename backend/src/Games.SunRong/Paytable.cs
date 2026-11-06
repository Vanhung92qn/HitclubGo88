namespace Games.SunRong;

/// <summary>
/// What a bet on a colour returns when the wheel stops on that colour, in times its stake, the stake included — the client's
/// paytable (superdragonball/data/sprites/big/hd_sdb.png, "TRẢ THƯỞNG"): Vàng and Hồng 1:36, Đỏ 1:18, Tím 1:12, Lam 1:9, Lục
/// 1:4, Trắng 1:2. "1:N" is N times back with the stake: read as N times the stake on top of it, Lục and Trắng would return
/// more than they take (45/38 and 54/38). The owner approved these on 2026-11-05 (docs/THIET-KE-SUN-RONG.md §13 Q1).
/// <para>
/// Every colour returns exactly <c>segments × multiple = 36</c> coins of 38 staked over the wheel: 36/38 ≈ 94.74%, the house
/// keeping 2/38 of every colour alike. A losing bet returns 0. This is the one place the odds live; the client's buttons
/// print them from the table's <c>odds</c> (SDBBetButton.ts:92-94).
/// </para>
/// </summary>
public static class Paytable
{
    /// <summary>The most a bet can get back per coin: Vàng or Hồng.</summary>
    public const int HighestReturn = 36;

    /// <summary>What every colour returns over a whole wheel, per coin staked on each of its 38 stops.</summary>
    public const int ReturnOverTheWheel = 36;

    /// <summary>How many times its stake a bet on <paramref name="gem"/> gets back when the wheel stops on it.</summary>
    public static int ReturnMultiple(Gem gem) => gem switch
    {
        Gem.Yellow => 36,
        Gem.Pink => 36,
        Gem.Red => 18,
        Gem.Purple => 12,
        Gem.Blue => 9,
        Gem.Green => 4,
        Gem.White => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(gem), gem, "An undefined gem."),
    };

    /// <summary>What a bet on <paramref name="bet"/> gets back, per coin, when the wheel stops on <paramref name="stop"/>.</summary>
    public static int ReturnMultiple(Gem bet, Gem stop) => bet == stop ? ReturnMultiple(bet) : 0;
}
