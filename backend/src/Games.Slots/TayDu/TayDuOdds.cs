using Games.Slots.Cc30;
using static Games.Slots.TayDu.TayDuSymbols;

namespace Games.Slots.TayDu;

/// <summary>
/// The data Tây Du draws from (docs/THIET-KE-SLOT-CC30-WAYS.md §4): chosen to return 93.5% of what is bet, the jackpots at their seeds
/// and their feed counted in (W4); TayDuRtpTests measures it. Data, not logic: tuned here without a line of the rules changing.
/// </summary>
public static class TayDuOdds
{
    /// <summary>The scale of every chance here: parts of a million.</summary>
    public const int ChanceScale = 1_000_000;

    /// <summary>A cell of a paid spin, Kim Đan and the Bonus apart (they are placed by <see cref="KimDanPpm"/>, <see cref="BonusPpm"/>).</summary>
    public static readonly WeightedSymbols Cells = new(
        (Vajra, 4), (Fan, 6), (Vase, 8), (Rope, 10), (Ace, 15), (King, 19), (Queen, 23), (Jack, 27));

    /// <summary>A cell of a free spin: no Kim Đan, no Bonus — its Wilds are the ones the free game holds (TD4).</summary>
    public static readonly WeightedSymbols FreeCells = new(
        (Vajra, 3), (Fan, 5), (Vase, 6), (Rope, 8), (Ace, 14), (King, 18), (Queen, 22), (Jack, 24));

    /// <summary>The chance a reel 2, 3 or 4 of a paid spin holds a Kim Đan, at a row drawn evenly of six (TD1: one at most a reel).</summary>
    public const int KimDanPpm = 300_000;

    /// <summary>The chance a reel 1, 3 or 5 of a paid spin holds a Bonus Hồ Lô, at a row drawn evenly of six (one at most a reel).</summary>
    public const int BonusPpm = 250_000;

    /// <summary>The chance a free spin brings a new Wild, to a cell of reels 2–4 that holds none (TD4: one at most a spin).</summary>
    public const int NewWildPpm = 410_000;

    /// <summary>The jackpot Tiệc Bàn Đào is won with, drawn as it opens (TD7): MINOR 80 · MAJOR 17 · GRAND 3.</summary>
    public static readonly WeightedSymbols Winners = new(
        ((short)JackpotTier.Minor, 80), ((short)JackpotTier.Major, 17), ((short)JackpotTier.Grand, 3));
}
