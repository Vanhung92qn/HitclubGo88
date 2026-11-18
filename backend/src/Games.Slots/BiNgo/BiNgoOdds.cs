using static Games.Slots.BiNgo.BiNgoSymbol;

namespace Games.Slots.BiNgo;

/// <summary>
/// What Bí Ngô draws with (docs/THIET-KE-SLOT-CC30-RESPIN.md §3.2, BN1–BN7 approved 2026-11-18): the paid game's reel and the free
/// game's, the chance a Wild turns a high symbol beside it in the paid game, the multipliers of a turned Wild, and a Scatter's chance
/// to push the moon. Data: the client knows none of it; BiNgoRtpTests reckons the return by simulation (~93.5% with the jackpot).
/// </summary>
public sealed class BiNgoOdds
{
    /// <param name="normalReel">Each cell of the paid game (and its respins): every symbol, the Scatter and the Wild among them.</param>
    /// <param name="freeReel">Each cell of the free game: no Scatter (FREE_SYMBOLS, Config9801.ts:148).</param>
    /// <param name="spreadBp">The paid game's chance, in parts of ten thousand, that a high symbol beside a Wild turns (BN3).</param>
    /// <param name="timesTwoBp">A turned Wild's chance to carry ×2 (BN4).</param>
    /// <param name="timesThreeBp">A turned Wild's chance to carry ×3.</param>
    /// <param name="pushBp">A Scatter's chance to push the moon a step ("A-1", BN5).</param>
    public BiNgoOdds(WeightedSymbols normalReel, WeightedSymbols freeReel, int spreadBp, int timesTwoBp, int timesThreeBp, int pushBp)
    {
        ArgumentNullException.ThrowIfNull(normalReel);
        ArgumentNullException.ThrowIfNull(freeReel);
        if (freeReel.Holds((short)Scatter) || !normalReel.Holds((short)Scatter) || !normalReel.Holds((short)Wild) || !freeReel.Holds((short)Wild))
        {
            throw new ArgumentException("Both reels hold the Wild; only the paid game's the Scatter.");
        }

        if (spreadBp is < 0 or > PayRates.Scale || timesTwoBp < 0 || timesThreeBp < 0 || timesTwoBp + timesThreeBp > PayRates.Scale || pushBp is < 0 or > PayRates.Scale)
        {
            throw new ArgumentException("Chances are parts of ten thousand.");
        }

        NormalReel = normalReel;
        FreeReel = freeReel;
        SpreadBp = spreadBp;
        TimesTwoBp = timesTwoBp;
        TimesThreeBp = timesThreeBp;
        PushBp = pushBp;
    }

    public WeightedSymbols NormalReel { get; }

    public WeightedSymbols FreeReel { get; }

    public int SpreadBp { get; }

    public int TimesTwoBp { get; }

    public int TimesThreeBp { get; }

    public int PushBp { get; }

    /// <summary>
    /// The odds the game plays by (the lane's, 2026-11-19): over 20,000,000 paid spins at one bet level, its moon carried from spin to
    /// spin, 92.99% ± 0.47% with the jackpot — the paid spins' lines 14.1%, their respins 45.7% (a chain 1 paid spin in 9.2, 1.46
    /// respins), the free game 30.7% (1 in 123, 8.4 spins, 37.8 bets), the GRAND 2.5% (1 in 44,500, at its seed, with the 1% fed).
    /// </summary>
    public static BiNgoOdds Approved { get; } = new(
        new WeightedSymbols(
            ((short)Spider, 40), ((short)Cat, 46), ((short)Bat, 46), ((short)Frog, 54), ((short)Bird, 60),
            ((short)Ace, 50), ((short)King, 54), ((short)Queen, 54), ((short)Jack, 54), ((short)Ten, 58),
            ((short)Scatter, 2), ((short)Wild, 4)),
        new WeightedSymbols(
            ((short)Spider, 13), ((short)Cat, 15), ((short)Bat, 15), ((short)Frog, 19), ((short)Bird, 23),
            ((short)Ace, 100), ((short)King, 110), ((short)Queen, 110), ((short)Jack, 110), ((short)Ten, 120),
            ((short)Wild, 3)),
        spreadBp: 1_480,
        timesTwoBp: 1_600,
        timesThreeBp: 1_000,
        pushBp: 5_000);
}
