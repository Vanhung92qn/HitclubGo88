namespace Games.Slots.LocMaNhuY;

/// <summary>
/// What Lộc Mã Như Ý draws with (docs/THIET-KE-LOC-MA-NHU-Y.md §2): each grid cell's reel, each bonus cell's table — the paid game's and the
/// free game's — and what a Horse that leaves the grid drops: how many cells (1 to 5, IMG 1) and which high-paying symbol. The client knows
/// none of it; LocMaNhuYRtpTests reckons the return by a long chain of paid spins, each level's board carried as the game carries it.
/// </summary>
public sealed class LocMaNhuYOdds
{
    /// <param name="paidReel">Each cell of a paid spin's grid: the nine symbols, no Horse.</param>
    /// <param name="freeReel">Each cell of a free spin's grid.</param>
    /// <param name="paidLeft">The left bonus cell of a paid spin: nothing, the Scatter, the Drum, the Firework.</param>
    /// <param name="paidRight">The right bonus cell of a paid spin: nothing, the Scatter, a Horse.</param>
    /// <param name="freeLeft">The left bonus cell of a free spin.</param>
    /// <param name="freeRight">The right bonus cell of a free spin.</param>
    /// <param name="dropCount">The cells one leaving Horse drops, 1 to 5.</param>
    /// <param name="dropSymbol">The high-paying symbol a step's drops are: one for the step.</param>
    public LocMaNhuYOdds(
        WeightedSymbols paidReel,
        WeightedSymbols freeReel,
        WeightedSymbols paidLeft,
        WeightedSymbols paidRight,
        WeightedSymbols freeLeft,
        WeightedSymbols freeRight,
        WeightedSymbols dropCount,
        WeightedSymbols dropSymbol)
    {
        WeightedSymbols[] all = [paidReel, freeReel, paidLeft, paidRight, freeLeft, freeRight, dropCount, dropSymbol];
        if (all.Any(table => table is null))
        {
            throw new ArgumentNullException(nameof(paidReel), "Every table is given.");
        }

        if (new[] { paidReel, freeReel }.Any(reel => reel.Weights.Any(entry => entry.Symbol is < (short)LocMaNhuYSymbol.GoldBag or > (short)LocMaNhuYSymbol.Queen)))
        {
            throw new ArgumentException("A reel draws the nine symbols alone: a Horse comes from the right bonus cell.");
        }

        if (new[] { paidLeft, freeLeft }.Any(table => table.Weights.Any(entry => entry.Symbol is not ((short)LocMaNhuYBonus.Empty or (short)LocMaNhuYBonus.Scatter or (short)LocMaNhuYBonus.Drum or (short)LocMaNhuYBonus.Firework))))
        {
            throw new ArgumentException("The left bonus cell shows nothing, the Scatter, the Drum or the Firework (IMG 2).");
        }

        // The right table holds a Horse (the free game's first spin draws one) and a cell that is none (a reel 5 a Wild stands on, Q6).
        if (new[] { paidRight, freeRight }.Any(table =>
                table.Weights.Any(entry => entry.Symbol is not ((short)LocMaNhuYBonus.Empty or (short)LocMaNhuYBonus.Scatter or (short)LocMaNhuYBonus.BronzeHorse or (short)LocMaNhuYBonus.JadeHorse))
                || !table.Weights.Any(entry => IsHorse(entry.Symbol))
                || table.Weights.All(entry => IsHorse(entry.Symbol))))
        {
            throw new ArgumentException("The right bonus cell shows nothing, the Scatter or a Horse (IMG 1), with a Horse and a cell that is none.");
        }

        if (!freeRight.Holds((short)LocMaNhuYBonus.BronzeHorse))
        {
            throw new ArgumentException("The free game's right cell holds the Bronze Horse: an ordered GRAND brings it every spin.");
        }

        if (dropCount.Weights.Any(entry => entry.Symbol is < 1 or > 5))
        {
            throw new ArgumentException("A leaving Horse drops one to five cells (IMG 1).");
        }

        if (dropSymbol.Weights.Any(entry => !LocMaNhuYSymbols.HighPays.Contains((LocMaNhuYSymbol)entry.Symbol)))
        {
            throw new ArgumentException("A leaving Horse drops a high-paying symbol (IMG 1).");
        }

        PaidReel = paidReel;
        FreeReel = freeReel;
        PaidLeft = paidLeft;
        PaidRight = paidRight;
        FreeLeft = freeLeft;
        FreeRight = freeRight;
        DropCount = dropCount;
        DropSymbol = dropSymbol;
    }

    public WeightedSymbols PaidReel { get; }
    public WeightedSymbols FreeReel { get; }
    public WeightedSymbols PaidLeft { get; }
    public WeightedSymbols PaidRight { get; }
    public WeightedSymbols FreeLeft { get; }
    public WeightedSymbols FreeRight { get; }
    public WeightedSymbols DropCount { get; }
    public WeightedSymbols DropSymbol { get; }

    /// <summary>The odds the game plays by (the lane's, LocMaNhuYRtpTests holds a short run to the long one).</summary>
    public static LocMaNhuYOdds Approved { get; } = new(
        Reel(8, 10, 12, 16, 22, 30, 40, 40, 40),
        Reel(8, 10, 12, 16, 22, 30, 40, 40, 40),
        Cells((LocMaNhuYBonus.Empty, 76), (LocMaNhuYBonus.Scatter, 8), (LocMaNhuYBonus.Drum, 8), (LocMaNhuYBonus.Firework, 8)),
        Cells((LocMaNhuYBonus.Empty, 3461), (LocMaNhuYBonus.Scatter, 320), (LocMaNhuYBonus.BronzeHorse, 172), (LocMaNhuYBonus.JadeHorse, 47)),
        Cells((LocMaNhuYBonus.Empty, 76), (LocMaNhuYBonus.Scatter, 6), (LocMaNhuYBonus.Drum, 9), (LocMaNhuYBonus.Firework, 9)),
        Cells((LocMaNhuYBonus.Empty, 73), (LocMaNhuYBonus.Scatter, 6), (LocMaNhuYBonus.BronzeHorse, 19), (LocMaNhuYBonus.JadeHorse, 2)),
        new WeightedSymbols((1, 10), (2, 20), (3, 30), (4, 25), (5, 15)),
        new WeightedSymbols(((short)LocMaNhuYSymbol.GoldBag, 1), ((short)LocMaNhuYSymbol.CoinTree, 1), ((short)LocMaNhuYSymbol.JadeRing, 1)));

    internal static bool IsHorse(short bonus) => bonus is (short)LocMaNhuYBonus.BronzeHorse or (short)LocMaNhuYBonus.JadeHorse;

    // The nine symbols, gold bag first, by their weights.
    private static WeightedSymbols Reel(params int[] weights) =>
        new([.. weights.Select((weight, at) => ((short)(at + (int)LocMaNhuYSymbol.GoldBag), weight))]);

    private static WeightedSymbols Cells(params (LocMaNhuYBonus Cell, int Weight)[] weights) =>
        new([.. weights.Select(entry => ((short)entry.Cell, entry.Weight))]);
}
