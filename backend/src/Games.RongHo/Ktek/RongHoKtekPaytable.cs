using System.Globalization;

namespace Games.RongHo.Ktek;

/// <summary>
/// What a gate of the Ktek bundle returns, in <see cref="Unit"/>ths of the stake, the stake INCLUDED — "1 ăn N" means N times
/// back. Counted in ten-thousandths because three of the rates are not whole: a Rồng or Hổ stake gets HALF of itself back on a
/// tie, and the colour and suit gates pay 1.95 and 3.9.
/// <para>
/// 🔴 The bundle's rules image (subgames/ktek_rng_3919/Sprites/content_info1.png) prints "+ Tỷ lệ trả thưởng" with NO number:
/// the client takes every rate from the server's <c>gr</c> (subgames/ktek_rng_3919/scripts/T404/DynamicPayout3919.js:21-29), as
/// Baccarat Kim Tài and Sicbo Dragon do. So the numbers below are the project's, proposed by the Rồng Hổ 3919 lane and written
/// in docs/cong/go88/HOP-DONG-RONG-HO-3919.md §2.2 — the ONE place they live. What the image DOES decide is kept exactly: the
/// 50 % refund of a main gate on a tie, Tài = 8..13, Xỉu = 1..6 with a 7 losing both, and the suits of red and black.
/// </para>
/// <para>
/// With one deck reshuffled each round the house keeps 2.94 % of the main gates, 5.88 % of the tie gate, 2.50 % of the colour
/// and suit gates and 3.08 % of Tài/Xỉu. No rake: the house's share of a round is <c>Σ stake − Σ returned</c> (CLAUDE.md §3.2
/// rule 8), and the coins a division drops go there too — to the house account, which is named, not nowhere.
/// </para>
/// </summary>
public static class RongHoKtekPaytable
{
    /// <summary>A return of <see cref="Unit"/> is the stake once.</summary>
    public const int Unit = 10_000;

    /// <summary>Rồng and Hổ: 1 ăn 2.</summary>
    public const long MainReturn = 2 * Unit;

    /// <summary>Rồng and Hổ on a tie: half the stake back ("Hòa: Hoàn 50% tiền cược").</summary>
    public const long MainTieRefund = Unit / 2;

    /// <summary>Hòa: 1 ăn 16 (the lead 2026-12-27, raised from the lane's 12 — 3/51 × 16 = 94.12 %, in line with the rest of the line).</summary>
    public const long TieReturn = 16 * Unit;

    /// <summary>Đỏ and Đen, each side: 1 ăn 1.95 (the gate is exactly even money, so 2 would leave the house nothing).</summary>
    public const long ColourReturn = 19_500;

    /// <summary>Tài and Xỉu, each side: 1 ăn 2.1.</summary>
    public const long HighLowReturn = 21_000;

    /// <summary>One suit, each side: 1 ăn 3.9.</summary>
    public const long SuitReturn = 39_000;

    /// <summary>The most any gate returns per unit of stake: the tie gate.</summary>
    public const long HighestReturnUnits = TieReturn;

    /// <summary>
    /// How much a stake on <paramref name="gate"/> gets back on <paramref name="coup"/>, in <see cref="Unit"/>ths of itself:
    /// 0 when it loses, <see cref="MainTieRefund"/> when a tie gives a main gate half of itself back, more when it wins.
    /// </summary>
    public static long ReturnedUnits(RongHoKtekGate gate, Coup coup)
    {
        if (gate is RongHoKtekGate.Dragon or RongHoKtekGate.Tiger && coup.Winner == Winner.Tie)
        {
            return MainTieRefund;
        }

        return RongHoKtekGates.Hits(gate, coup) ? ListedReturnUnits(gate) : 0;
    }

    /// <summary>What the gate's box prints after "1 ăn " (the server's <c>gr</c>): its return when it hits.</summary>
    public static long ListedReturnUnits(RongHoKtekGate gate) => gate switch
    {
        RongHoKtekGate.Dragon or RongHoKtekGate.Tiger => MainReturn,
        RongHoKtekGate.Tie => TieReturn,
        RongHoKtekGate.DragonBlack or RongHoKtekGate.DragonRed or RongHoKtekGate.TigerBlack or RongHoKtekGate.TigerRed => ColourReturn,
        RongHoKtekGate.DragonHigh or RongHoKtekGate.DragonLow or RongHoKtekGate.TigerHigh or RongHoKtekGate.TigerLow => HighLowReturn,
        RongHoKtekGate.DragonHeart or RongHoKtekGate.TigerHeart or RongHoKtekGate.DragonDiamond or RongHoKtekGate.TigerDiamond
            or RongHoKtekGate.DragonClub or RongHoKtekGate.TigerClub or RongHoKtekGate.DragonSpade or RongHoKtekGate.TigerSpade
            => SuitReturn,
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "A gate id is 1 to 19."),
    };

    /// <summary>The rate as the client prints it: 2 → "2", 19,500 → "1.95".</summary>
    public static string Rate(long returnUnits) =>
        returnUnits > 0
            ? (returnUnits / (decimal)Unit).ToString("0.####", CultureInfo.InvariantCulture)
            : throw new ArgumentOutOfRangeException(nameof(returnUnits), returnUnits, "A listed return is above 0.");

    /// <summary>What a stake of <paramref name="amount"/> gets back, rounded DOWN to the coin: the dropped coins stay with the house.</summary>
    public static long Returned(RongHoKtekGate gate, Coup coup, long amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        return (long)((Int128)amount * ReturnedUnits(gate, coup) / Unit);
    }

    /// <summary>The most a stake of <paramref name="amount"/> on <paramref name="gateId"/> can ever get back: what a gate's limit is checked against.</summary>
    public static Int128 MostReturned(int gateId, long amount) =>
        (Int128)amount * ListedReturnUnits(RongHoKtekGates.Of(gateId)) / Unit;
}
