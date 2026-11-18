namespace Games.Slots.TuThanThu;

/// <summary>
/// Tứ Thần Thú's odds, as data (docs/THIET-KE-SLOT-CC30-CASCADE.md TT1, TT4, TT5, C9): one table for every cell a spin or a tumble draws,
/// the symbol Bạch Hổ lays, the symbol Chu Tước turns each gem into, and the soft cap of a chain. The client knows none of them.
/// </summary>
/// <param name="Cells">Every cell drawn, of the paid spin and of a tumble alike (TT1).</param>
/// <param name="Tiger">The symbol Bạch Hổ lays on the thirteen even cells (TT4).</param>
/// <param name="Phoenix">What Chu Tước turns each gem into, drawn once a gem a step (TT5).</param>
/// <param name="StepCap">The later steps from which a tumble's new cells are drawn again until the grid holds no cluster (C9).</param>
/// <param name="Tries">How many draws a steered or capped step tries before it takes the last.</param>
public sealed record TuThanThuOdds(WeightedSymbols Cells, WeightedSymbols Tiger, WeightedSymbols Phoenix, int StepCap, int Tries)
{
    /// <summary>The approved odds (step B, 2026-11-19): docs/THIET-KE-SLOT-CC30-CASCADE.md §7.1.</summary>
    public static TuThanThuOdds Approved { get; } = new(
        new WeightedSymbols(
            (TuThanThuSymbols.Green, 308),
            (TuThanThuSymbols.Blue, 278),
            (TuThanThuSymbols.Yellow, 238),
            (TuThanThuSymbols.Red, 208),
            (TuThanThuSymbols.Turtle, 170),
            (TuThanThuSymbols.Dragon, 144),
            (TuThanThuSymbols.Tiger, 120),
            (TuThanThuSymbols.Phoenix, 96),
            (TuThanThuSymbols.Wild, 83)),
        new WeightedSymbols(
            (TuThanThuSymbols.Turtle, 30),
            (TuThanThuSymbols.Dragon, 25),
            (TuThanThuSymbols.Tiger, 20),
            (TuThanThuSymbols.Phoenix, 15),
            (TuThanThuSymbols.Wild, 10)),
        new WeightedSymbols(
            (TuThanThuSymbols.Turtle, 30),
            (TuThanThuSymbols.Dragon, 30),
            (TuThanThuSymbols.Tiger, 30),
            (TuThanThuSymbols.Phoenix, 30),
            (TuThanThuSymbols.Wild, 1)),
        StepCap: 100,
        Tries: 2_000);
}
