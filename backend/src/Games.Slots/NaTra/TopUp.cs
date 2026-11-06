namespace Games.Slots.NaTra;

/// <summary>A cell of the grid and the coins it carries: a Scatter's (<c>s0</c>) or a top-up fire's (<c>s1</c>, <c>s2</c>), as "index;coins".</summary>
public readonly record struct CellValue(int Index, long Value);

/// <summary>
/// Luyện Công as it stands between spins (docs/HOP-DONG-SLOT-CC30.md §8; IMG 7; Q11): the fires on the board, each kept where
/// it landed with its coins, in the order they landed.
/// </summary>
/// <param name="Purples">The Scatters of the spin that opened the option (lửa tím, "A"): they keep their place and coins.</param>
/// <param name="Greens">Lửa xanh lá ("A1"), each worth the purples' coins when it landed.</param>
/// <param name="Blues">Lửa xanh lam ("A2"), each worth every fire's coins when it landed (§8).</param>
/// <param name="Left">Spins left (<c>fRe</c>).</param>
/// <param name="Total">Spins awarded so far, the +1 SPINs among them (<c>fta</c>).</param>
public sealed record TopUpState(IReadOnlyList<CellValue> Purples, IReadOnlyList<CellValue> Greens, IReadOnlyList<CellValue> Blues, int Left, int Total)
{
    public long PurpleCoins => Purples.Sum(fire => fire.Value);

    public long GreenCoins => Greens.Sum(fire => fire.Value);

    public long BlueCoins => Blues.Sum(fire => fire.Value);

    /// <summary>Every fire's coins: what the top-up pays when it ends.</summary>
    public long Coins => checked(PurpleCoins + GreenCoins + BlueCoins);

    /// <summary>How many cells hold a fire.</summary>
    public int Fires => Purples.Count + Greens.Count + Blues.Count;

    /// <summary>Fifteen fires: the board pops the level's top jackpot (IMG 7) and nothing is left to land.</summary>
    public bool Full => Fires == TopUp.CellCount;

    /// <summary>Whether a cell holds a fire.</summary>
    public bool Holds(int index) => Purples.Any(fire => fire.Index == index) || Greens.Any(fire => fire.Index == index) || Blues.Any(fire => fire.Index == index);
}

/// <summary>What lands on an empty cell of a top-up spin.</summary>
public enum TopUpLanding : short
{
    Nothing = 0,
    Green = 1,
    Blue = 2,

    /// <summary>"+1 SPIN" ("J"): one more spin; the cell is empty again after (TopUpWriter9929.ts _cleanPlusSymbol).</summary>
    PlusSpin = 3,
}

/// <summary>One top-up spin and what it did.</summary>
/// <param name="Greens">The greens of this spin, ascending.</param>
/// <param name="Blues">The blues of this spin, ascending.</param>
/// <param name="Pluses">The cells a +1 SPIN landed on, ascending.</param>
/// <param name="After">The top-up after this spin.</param>
public sealed record TopUpSpin(IReadOnlyList<CellValue> Greens, IReadOnlyList<CellValue> Blues, IReadOnlyList<int> Pluses, TopUpState After)
{
    /// <summary>The top-up is over: no spin left, or the board is full.</summary>
    public bool Finished => After.Left <= 0;

    /// <summary>The board is full: the level's top jackpot pops.</summary>
    public bool Pops => After.Full;

    /// <summary>What this spin pays, in coins: every fire's coins on the last spin (IMG 7, TDATA session 3), nothing before.</summary>
    public long WonCoins => Finished ? After.Coins : 0;
}

public static class TopUp
{
    public const int CellCount = 15;

    /// <summary>The spins of Luyện Công (IMG 6).</summary>
    public const int Spins = 6;

    // What lands on an empty cell, parts of ten thousand: the same greens and +1 SPINs at every level, the blues chosen per level
    // so that the top-up is worth what Đại Chiến is (Q2). Few greens: a green fills a cell for one more share of the purples,
    // a blue for every fire's coins, so with greens as common as blues the board fills, and pops Lam Hỏa, far too often.
    private const int GreenBp = 200;
    private const int PlusSpinBp = 150;

    /// <summary>The table of an empty cell of a top-up spin, with this level's blues.</summary>
    public static WeightedSymbols Cell(int blueBp) => new(
        ((short)TopUpLanding.Green, GreenBp),
        ((short)TopUpLanding.Blue, blueBp),
        ((short)TopUpLanding.PlusSpin, PlusSpinBp),
        ((short)TopUpLanding.Nothing, PayRates.Scale - GreenBp - blueBp - PlusSpinBp));

    /// <summary>The top-up the option opens: the Scatters stay as purple fires.</summary>
    public static TopUpState Open(IReadOnlyList<CellValue> scatters)
    {
        ArgumentNullException.ThrowIfNull(scatters);
        return new TopUpState([.. scatters.OrderBy(fire => fire.Index)], [], [], Spins, Spins);
    }

    /// <summary>A top-up spin: each empty cell, ascending, draws what lands on it.</summary>
    public static TopUpSpin Spin(NaTraLevel level, TopUpState state, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(random);
        var landed = new TopUpLanding[CellCount];
        for (var cell = 0; cell < CellCount; cell++)
        {
            if (!state.Holds(cell))
            {
                landed[cell] = (TopUpLanding)level.TopUpCell.Draw(random);
            }
        }

        return Read(state, landed);
    }

    /// <summary>
    /// What a top-up spin with these landings does. A green is worth the purples' coins; a blue every fire's coins when it lands —
    /// the purples, all greens (this spin's too) and the blues of the spins before (TDATA session 3: the two blues of one spin
    /// are both 2,988). Pure.
    /// </summary>
    public static TopUpSpin Read(TopUpState state, IReadOnlyList<TopUpLanding> landed)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(landed);
        if (state.Left <= 0 || state.Full)
        {
            throw new InvalidOperationException("The top-up has no spin left.");
        }

        if (landed.Count != CellCount || Enumerable.Range(0, CellCount).Any(cell => state.Holds(cell) && landed[cell] != TopUpLanding.Nothing))
        {
            throw new ArgumentException("Fifteen landings, nothing on a cell that holds a fire.", nameof(landed));
        }

        var green = state.PurpleCoins;
        var greens = new List<CellValue>();
        var blueCells = new List<int>();
        var pluses = new List<int>();
        for (var cell = 0; cell < CellCount; cell++)
        {
            switch (landed[cell])
            {
                case TopUpLanding.Green:
                    greens.Add(new CellValue(cell, green));
                    break;
                case TopUpLanding.Blue:
                    blueCells.Add(cell);
                    break;
                case TopUpLanding.PlusSpin:
                    pluses.Add(cell);
                    break;
            }
        }

        var blue = checked(state.PurpleCoins + state.GreenCoins + (greens.Count * green) + state.BlueCoins);
        var blues = blueCells.Select(cell => new CellValue(cell, blue)).ToList();
        var full = state.Fires + greens.Count + blues.Count == CellCount;
        var after = new TopUpState(
            state.Purples,
            [.. state.Greens, .. greens],
            [.. state.Blues, .. blues],
            full ? 0 : state.Left - 1 + pluses.Count,
            state.Total + pluses.Count);
        return new TopUpSpin(greens, blues, pluses, after);
    }
}
