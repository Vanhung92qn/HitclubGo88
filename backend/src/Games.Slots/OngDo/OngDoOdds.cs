using static Games.Slots.OngDo.OngDoSymbols;

namespace Games.Slots.OngDo;

/// <summary>
/// What Ông Đồ draws with (docs/THIET-KE-SLOT-CC30.md §16, OD1–OD3 approved 2026-11-07): the cells of each reel, the Scatter's
/// chance on each reel it may land on, and the cells that enter the ribbon. Data: the client knows none of it; the tests reckon it
/// (OngDoRtpTests): ~93.5% with the jackpots — the ways ~50.8%, the words a paid spin takes ~13%, the free game ~27.3%, the jackpots
/// ~2.5% with the 1.5% every paid spin feeds them.
/// </summary>
public static class OngDoOdds
{
    /// <summary>A Scatter's chance on a reel is told in parts of a million.</summary>
    public const int ChanceScale = 1_000_000;

    /// <summary>
    /// A paid spin's Scatter, on reels 1, 3 and 5 only (NORMAL_SYMBOLS, Config9932.ts:183): ~1 spin in 29 shows one there. Each takes
    /// the word or the gold over its reel.
    /// </summary>
    public const int NormalScatterPpm = 11_490;

    /// <summary>A free spin's Scatter, on every reel (FREE_SYMBOLS, Config9932.ts:184).</summary>
    public const int FreeScatterPpm = 170_000;

    /// <summary>Each cell of reels 1 and 5, but the Scatter: no Wild (NORMAL_SYMBOLS, FREE_SYMBOLS).</summary>
    public static readonly WeightedSymbols Edge = new(
        (Seal, 60), (Inkstone, 70), (RedEnvelope, 80), (Fan, 90), (Apricot, 100), (Chrysanthemum, 100), (Ace, 110), (King, 110), (Queen, 120), (Jack, 120));

    /// <summary>Each cell of reels 2 to 4, but the Scatter: the Wild among them.</summary>
    public static readonly WeightedSymbols Middle = new(
        (Seal, 60), (Inkstone, 70), (RedEnvelope, 80), (Fan, 90), (Apricot, 100), (Chrysanthemum, 100), (Ace, 110), (King, 110), (Queen, 120), (Jack, 120), (Wild, 92));

    /// <summary>
    /// The glyph of a cell that enters a ribbon, paid or free (OD2): the six words alike, so that no jackpot leans on a rare word,
    /// and the three golds alike — 8% of the cells.
    /// </summary>
    public static readonly WeightedSymbols EnteringGlyphs = new(
        ((short)Glyph.Greeting, 23), ((short)Glyph.Joy, 23), ((short)Glyph.Prosperity, 23), ((short)Glyph.Wealth, 23), ((short)Glyph.Advance, 23),
        ((short)Glyph.Fortune, 23), ((short)Glyph.Blessing, 4), ((short)Glyph.Peace, 4), ((short)Glyph.Health, 4));

    /// <summary>The coins of a word entering the paid spins' ribbon: mostly 100 and 200 (TutorialData9932.json: 100 to 500).</summary>
    public static readonly WeightedSymbols NormalCredits = new((100, 50), (200, 25), (300, 12), (400, 7), (500, 4), (1000, 2));

    /// <summary>The coins of a word entering a free game's ribbon: 400, 500, 1000 (TutorialData9932.json's free ribbon).</summary>
    public static readonly WeightedSymbols FreeCredits = new((400, 50), (500, 35), (1000, 15));

    /// <summary>The Scatter's chance on a reel: a paid spin's on reels 1, 3, 5, a free spin's on every reel; 0 where it never lands.</summary>
    public static int ScatterPpm(int reel, bool free) => free ? FreeScatterPpm : reel is 1 or 3 or 5 ? NormalScatterPpm : 0;

    /// <summary>The table of a reel's cells but the Scatter.</summary>
    public static WeightedSymbols CellsOf(int reel) => reel is 1 or 5 ? Edge : Middle;
}
