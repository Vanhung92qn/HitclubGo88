using Games.Slots.Cc30;
using static Games.Slots.LanSinh.LanSinhSymbols;

namespace Games.Slots.LanSinh;

/// <summary>
/// What Lân Sinh Phú Quý draws with (docs/THIET-KE-SLOT-CC30-WAYS.md §3, LS1-LS11 approved 2026-11-19): the cells of each reel, the
/// golden stacks, the Wild that turns, the chance of Lì Xì Phát Lộc and the jackpot it is won with. Data: the client knows none of it;
/// LanSinhRtpTests reckons it at ~93.5% with the jackpots (20 million paid spins: 93.51% ± 0.13% — the paid ways 55.8%, the free game 25.5%,
/// Lì Xì 11.4% at the pools' seeds, the 0.8% every paid spin feeds the pools; a free game 1 paid spin in 82, Lì Xì 1 in 1,084).
/// </summary>
public static class LanSinhOdds
{
    /// <summary>A chance is told in parts of a million.</summary>
    public const int ChanceScale = 1_000_000;

    /// <summary>Each cell of reels 1 and 5: no Wild there (NORMAL_SYMBOLS, FREE_SYMBOLS, Config9738.ts:201-202).</summary>
    public static readonly WeightedSymbols Edge = new(
        (Horse, 15), (Pouch, 20), (Orange, 25), (Ingot, 30), (Firecracker, 30),
        (Ace, 130), (King, 130), (Queen, 130), (Jack, 160), (Ten, 160), (Nine, 160), (Scatter, 31));

    /// <summary>Each cell of reels 2 to 4: the Wild among them (LSIMG 1: "WILD chỉ xuất hiện ở các cột 2-3-4").</summary>
    public static readonly WeightedSymbols Middle = new(
        (Horse, 15), (Pouch, 20), (Orange, 25), (Ingot, 30), (Firecracker, 30),
        (Ace, 130), (King, 130), (Queen, 130), (Jack, 160), (Ten, 160), (Nine, 160), (Scatter, 31), (Wild, 72));

    /// <summary>A paid spin's chance of a golden stack (LS2).</summary>
    public const int NormalStackPpm = 30_000;

    /// <summary>A free spin's chance of a golden stack (LS2: thicker than a paid spin's).</summary>
    public const int FreeStackPpm = 150_000;

    /// <summary>How many reels side by side a paid spin's golden stack covers: one to three (LS2).</summary>
    public static readonly WeightedSymbols NormalStackReels = new((1, 60), (2, 30), (3, 10));

    /// <summary>How many reels side by side a free spin's golden stack covers: one to four (LS2; TutorialData9738.json shows 1, 2 and 4).</summary>
    public static readonly WeightedSymbols FreeStackReels = new((1, 50), (2, 30), (3, 15), (4, 5));

    /// <summary>The symbol a golden stack shows ("giá trị trả thưởng cao", LSIMG 1): the five pictures, the cheapest most often.</summary>
    public static readonly WeightedSymbols StackSymbols = new((Horse, 10), (Pouch, 15), (Orange, 20), (Ingot, 25), (Firecracker, 30));

    /// <summary>The chance a reel's Wild turns purple and fills its reel with gold (LS3): once a reel that shows one.</summary>
    public const int TurnPpm = 150_000;

    /// <summary>A paid spin's chance of Lì Xì Phát Lộc for each Wild cell it shows (LS4).</summary>
    public const int NormalEnvelopesPerWildPpm = 845;

    /// <summary>A free spin's chance of Lì Xì Phát Lộc for each Wild cell (LS4): lower, a free spin shows many more.</summary>
    public const int FreeEnvelopesPerWildPpm = 300;

    /// <summary>The most a spin's chance of Lì Xì Phát Lộc comes to, however many Wilds it shows (LS4).</summary>
    public const int EnvelopesMostPpm = 20_000;

    /// <summary>The jackpot Lì Xì Phát Lộc is won with, drawn when it opens (LS6).</summary>
    public static readonly WeightedSymbols Winners = new(
        ((short)JackpotTier.Mini, 70), ((short)JackpotTier.Minor, 22), ((short)JackpotTier.Major, 6), ((short)JackpotTier.Grand, 2));

    /// <summary>The Wilds a bet level gathers for the Lân to reach level 1, 2 and 3 (LS5): shown only, never a chance.</summary>
    public static IReadOnlyList<int> LionLevels { get; } = [30, 100, 250];

    /// <summary>The table of a reel's cells, reel 0 to 4.</summary>
    public static WeightedSymbols CellsOf(int reel) => reel is 0 or 4 ? Edge : Middle;

    /// <summary>A spin's chance of Lì Xì Phát Lộc: so much a Wild cell, up to <see cref="EnvelopesMostPpm"/>.</summary>
    public static int EnvelopesPpm(int wilds, bool free) =>
        Math.Min(EnvelopesMostPpm, wilds * (free ? FreeEnvelopesPerWildPpm : NormalEnvelopesPerWildPpm));
}
