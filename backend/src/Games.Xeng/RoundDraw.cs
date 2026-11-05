namespace Games.Xeng;

/// <summary>
/// How likely the light stops on each cell: a whole-number weight per cell, the same for every cell of a kind. Neither the
/// client nor its rules pages give any (docs/HOP-DONG-XENG.md §9) — a light stopping evenly would return 729 % on BAR. The
/// owner approved these (Q1, 2026-11-05, docs/THIET-KE-XENG.md §4.1b): JACKPOT 0.4 % of the rounds, LUCKY 3 %, and every fruit
/// gate returning about 96 % — about 32 % of a gate's return from its small "x3" picture, BAR's split evenly over its three.
/// Exact returns, by enumeration of every LUCKY sequence: Games.Xeng.Tests ExactReturnTests.
/// </summary>
public static class RingWeights
{
    /// <summary>The weight of ONE cell of <paramref name="kind"/>, in parts per (about) a million.</summary>
    public static int Of(SymbolKind kind) => kind switch
    {
        SymbolKind.MangoX3 or SymbolKind.WatermelonX3 or SymbolKind.AppleX3 or SymbolKind.OrangeX3 or SymbolKind.BellX3
            or SymbolKind.StarX3 or SymbolKind.TripleSevenX3 => 91_775,
        SymbolKind.Star => 57_839,
        SymbolKind.Apple => 28_920,
        SymbolKind.Mango => 19_280,
        SymbolKind.Watermelon => 14_460,
        SymbolKind.Orange => 14_460,
        SymbolKind.Bell => 19_280,
        SymbolKind.TripleSeven => 14_460,
        SymbolKind.BarX25 => 11_383,
        SymbolKind.BarX50 => 5_691,
        SymbolKind.BarX100 => 2_846,
        SymbolKind.Jackpot => 4_000,
        SymbolKind.Lucky => 30_000,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a symbol of the ring."),
    };

    /// <summary>The weight of a cell.</summary>
    public static int AtCell(int cell) => Of(Ring.KindAt(cell));

    /// <summary>All 24 cells' weights.</summary>
    public static int Total { get; } = Enumerable.Range(1, Ring.Cells).Sum(AtCell);

    /// <summary>The chance, in parts of <see cref="ThreePicksOutOf"/>, that LUCKY makes 3 picks rather than 2: one half.</summary>
    public const int ThreePicksIn = 1;

    public const int ThreePicksOutOf = 2;
}

/// <summary>A fair round: the score, then where the light stops, every choice from the injected source. Pure.</summary>
public static class RoundDraw
{
    public static RoundResult Draw(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var score = 1 + random.NextBelow(Paytable.HighestScore);
        return RoundResult.Of(score, Cells(random));
    }

    /// <summary>The ring's part of a fair round: one stop, or LUCKY then its picks.</summary>
    public static IReadOnlyList<int> Cells(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var stop = Weighted(Enumerable.Range(1, Ring.Cells).ToList(), random);
        return stop != Ring.LuckyCell ? [stop] : [stop, .. Picks(random)];
    }

    /// <summary>LUCKY's 2 or 3 picks: by the same weights, among the ordinary cells, never a picture twice.</summary>
    public static IReadOnlyList<int> Picks(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var count = random.NextBelow(RingWeights.ThreePicksOutOf) < RingWeights.ThreePicksIn ? RoundResult.MostPicks : RoundResult.LeastPicks;
        var left = Ring.OrdinaryCells.ToList();
        var picks = new List<int>(count);
        while (picks.Count < count)
        {
            var pick = Weighted(left, random);
            picks.Add(pick);
            var kind = Ring.KindAt(pick);
            left.RemoveAll(cell => Ring.KindAt(cell) == kind);
        }

        return picks;
    }

    /// <summary>One of <paramref name="cells"/>, each as likely as its weight.</summary>
    public static int Weighted(IReadOnlyList<int> cells, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(random);
        var total = cells.Sum(RingWeights.AtCell);
        var roll = random.NextBelow(total);
        foreach (var cell in cells)
        {
            roll -= RingWeights.AtCell(cell);
            if (roll < 0)
            {
                return cell;
            }
        }

        throw new InvalidOperationException("A weighted draw ran past its cells.");
    }
}
