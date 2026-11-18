using static Games.Slots.Momotaro.MomotaroSymbol;

namespace Games.Slots.Momotaro;

/// <summary>
/// What one kind of Momotaro's grid draws with: the plain symbols' weights, and each figure's chance to show on it (at most one of each, on a cell
/// drawn) — Momotaro, the dog, the monkey, the pheasant — and, for the paid game, how many Oni soldiers show (weights of 0, 1, 2…).
/// </summary>
/// <param name="Plain">The eight plain symbols' weights, every cell no figure took.</param>
/// <param name="HeroBp">Momotaro's chance, in parts of ten thousand.</param>
/// <param name="DogBp">The dog's (a respin draws none: MO1).</param>
/// <param name="MonkeyBp">The monkey's.</param>
/// <param name="PheasantBp">The pheasant's.</param>
/// <param name="OniCounts">The weights of 0, 1, 2 … Oni soldiers; the free game summons its own (MO4) and draws none.</param>
public sealed record MomotaroGridOdds(WeightedSymbols Plain, int HeroBp, int DogBp, int MonkeyBp, int PheasantBp, IReadOnlyList<int> OniCounts);

/// <summary>
/// What Momotaro draws with (docs/THIET-KE-SLOT-CC30-RESPIN.md §3.4, MO1–MO5 approved 2026-11-18): the paid game's grid and the free game's, the
/// chance a plain monkey turns each plain cell of its reach, and the soldiers the Oni King summons a free spin. Data: the client knows none of it
/// (§4.10.2); MomotaroRtpTests reckons the return by simulation (~93.5% with the jackpot).
/// </summary>
public sealed class MomotaroOdds
{
    public MomotaroOdds(MomotaroGridOdds paid, MomotaroGridOdds free, int monkeyTurnsBp, IReadOnlyList<int> summoned)
    {
        ArgumentNullException.ThrowIfNull(paid);
        ArgumentNullException.ThrowIfNull(free);
        ArgumentNullException.ThrowIfNull(summoned);
        if (new[] { paid, free }.Any(odds => odds.Plain.Weights.Any(entry => !MomotaroSymbols.IsPlain((MomotaroSymbol)entry.Symbol))
            || new[] { odds.HeroBp, odds.DogBp, odds.MonkeyBp, odds.PheasantBp }.Any(bp => bp is < 0 or > PayRates.Scale)
            || odds.OniCounts.Count == 0 || odds.OniCounts.Any(weight => weight < 0) || odds.OniCounts.Sum() == 0))
        {
            throw new ArgumentException("A grid draws plain symbols and figures by chances of ten thousand, and some count of Oni.");
        }

        if (free.OniCounts.Count != 1 || monkeyTurnsBp is < 0 or > PayRates.Scale || summoned.Count < 2 || summoned[0] != 0 || summoned.Sum() == 0)
        {
            throw new ArgumentException("The free game draws no Oni; the King summons one or more, by weights from 0 (none) up.");
        }

        Paid = paid;
        Free = free;
        MonkeyTurnsBp = monkeyTurnsBp;
        Summoned = summoned;
    }

    public MomotaroGridOdds Paid { get; }

    public MomotaroGridOdds Free { get; }

    public int MonkeyTurnsBp { get; }

    /// <summary>The weights of 0, 1, 2 … soldiers the King summons a free spin once its hearts fall below 6 (MOT: 2, 2, 2, 1); 0 never drawn.</summary>
    public IReadOnlyList<int> Summoned { get; }

    /// <summary>
    /// The odds the game plays by (the lane's, 2026-11-19): over 20,000,000 paid spins at one bet level, its bar carried from spin to spin,
    /// 93.61% ± 0.17% with the jackpot — the paid spins 53.34%, their dogs' respins 7.58% (1 paid spin in 10.0), the free game 30.28% (1 in 149,
    /// 5.12 spins), the GRAND 2.40% (1 free game in 382, at its seed, with the 1% fed). MomotaroRtpTests holds a short run to the long one.
    /// </summary>
    public static MomotaroOdds Approved { get; } = new(
        new MomotaroGridOdds(
            new WeightedSymbols(((short)Peach, 10), ((short)Armor, 12), ((short)Geta, 14), ((short)Flag, 14), ((short)Ace, 20), ((short)MomotaroSymbol.King, 20), ((short)Queen, 30), ((short)Jack, 30)),
            HeroBp: 2_510, DogBp: 1_000, MonkeyBp: 1_550, PheasantBp: 1_550, OniCounts: [50, 30, 14, 6]),
        new MomotaroGridOdds(
            new WeightedSymbols(((short)Peach, 10), ((short)Armor, 12), ((short)Geta, 14), ((short)Flag, 14), ((short)Ace, 20), ((short)MomotaroSymbol.King, 20), ((short)Queen, 30), ((short)Jack, 30)),
            HeroBp: 3_400, DogBp: 1_200, MonkeyBp: 2_500, PheasantBp: 2_500, OniCounts: [1]),
        monkeyTurnsBp: 5_000,
        summoned: [0, 1, 1]);
}
