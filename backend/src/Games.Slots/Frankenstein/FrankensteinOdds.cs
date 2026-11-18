using static Games.Slots.Frankenstein.FrankensteinSymbol;

namespace Games.Slots.Frankenstein;

/// <summary>
/// What Frankenstein draws with (docs/THIET-KE-SLOT-CC30-RESPIN.md §3.3, FK1–FK6 approved 2026-11-18): the paid game's reel, the free
/// game's, what a respin draws again its cells from, and the paid spin's chance of a whole Mega pin and of a cut one. Data: the client
/// knows none of it (§3.10.2 1–2); FrankensteinRtpTests reckons the return by simulation (~93.5% with the jackpot).
/// </summary>
public sealed class FrankensteinOdds
{
    /// <param name="normalReel">Each cell of a paid spin the Mega pin leaves: the symbols, the Wild and the Mini pin.</param>
    /// <param name="freeReel">Each cell of a free spin: no Mega pin in the free game (FRIMG Info_3).</param>
    /// <param name="respinReel">Each cell a respin draws again: its Mini pin is the chance of a new pin.</param>
    /// <param name="wholeMegaBp">A paid spin's chance, in parts of ten thousand, of a whole Mega pin: the free game.</param>
    /// <param name="cutMegaBp">A paid spin's chance of a cut Mega pin: two cells of pins.</param>
    public FrankensteinOdds(WeightedSymbols normalReel, WeightedSymbols freeReel, WeightedSymbols respinReel, int wholeMegaBp, int cutMegaBp)
    {
        ArgumentNullException.ThrowIfNull(normalReel);
        ArgumentNullException.ThrowIfNull(freeReel);
        ArgumentNullException.ThrowIfNull(respinReel);
        if (new[] { normalReel, freeReel, respinReel }.Any(reel => reel.Holds((short)MegaPin) || !reel.Holds((short)MiniPin) || reel.Weights.All(entry => entry.Symbol == (short)MiniPin)))
        {
            throw new ArgumentException("Every reel holds the Mini pin and a symbol besides; none the Mega pin, which is laid as a block.");
        }

        if (wholeMegaBp < 0 || cutMegaBp < 0 || wholeMegaBp + cutMegaBp > PayRates.Scale)
        {
            throw new ArgumentException("Chances are parts of ten thousand.");
        }

        NormalReel = normalReel;
        FreeReel = freeReel;
        RespinReel = respinReel;
        WholeMegaBp = wholeMegaBp;
        CutMegaBp = cutMegaBp;
    }

    public WeightedSymbols NormalReel { get; }

    public WeightedSymbols FreeReel { get; }

    public WeightedSymbols RespinReel { get; }

    public int WholeMegaBp { get; }

    public int CutMegaBp { get; }

    /// <summary>The odds the game plays by (the lane's, 2026-11-19; FrankensteinRtpTests holds a short run to the long one).</summary>
    public static FrankensteinOdds Approved { get; } = new(
        new WeightedSymbols(
            ((short)Monster, 8), ((short)Scientist, 10), ((short)Brain, 12), ((short)Potion, 16), ((short)Dna, 22),
            ((short)Ace, 36), ((short)King, 36), ((short)Queen, 80), ((short)Jack, 80), ((short)Wild, 48), ((short)MiniPin, 40)),
        new WeightedSymbols(
            ((short)Monster, 8), ((short)Scientist, 10), ((short)Brain, 12), ((short)Potion, 16), ((short)Dna, 22),
            ((short)Ace, 36), ((short)King, 36), ((short)Queen, 80), ((short)Jack, 80), ((short)Wild, 47), ((short)MiniPin, 92)),
        new WeightedSymbols(
            ((short)Monster, 8), ((short)Scientist, 10), ((short)Brain, 12), ((short)Potion, 16), ((short)Dna, 22),
            ((short)Ace, 36), ((short)King, 36), ((short)Queen, 80), ((short)Jack, 80), ((short)Wild, 47), ((short)MiniPin, 34)),
        wholeMegaBp: 68,
        cutMegaBp: 1_000);
}
