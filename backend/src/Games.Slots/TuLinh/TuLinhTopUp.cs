using Games.Slots.Cc30;
using static Games.Slots.TuLinh.TuLinhSymbols;

namespace Games.Slots.TuLinh;

/// <summary>
/// A TOP UP board (the second choice of free game, page_5.png; the recorded session 3). It opens on the paid board's Scatters,
/// which stay where they fell with the values they fell with, and every spin fills more of the empty cells:
/// <list type="bullet">
/// <item>a GREEN gem is worth the blue Scatters added up — the same number all round;</item>
/// <item>a GOLD gem is worth the WHOLE board, counted once the spin's green gems are down, so every gold gem of one spin is worth
/// the same (the recorded spin where two gold gems both took 576 = 288 blue + 288 of the green that fell beside them, and the
/// later one that took 1,728 = 288 + 288 + 1,152);</item>
/// <item>a "J" gives one more spin and leaves its cell empty.</item>
/// </list>
/// The round pays once, at its last spin: everything on the board, in coins.
/// </summary>
/// <param name="Blue">The paid board's Scatters, never moved and never revalued.</param>
/// <param name="Green">The green gems, ascending by cell.</param>
/// <param name="Gold">The gold gems, ascending by cell.</param>
/// <param name="Plus">The cells that showed a "J" on the spin just played; they are empty again on the next.</param>
public sealed record TuLinhTopUp(
    IReadOnlyList<TuLinhCell> Blue, IReadOnlyList<TuLinhCell> Green, IReadOnlyList<TuLinhCell> Gold, IReadOnlyList<int> Plus)
{
    public int BlueCoins => Blue.Sum(cell => cell.Value);

    public int GreenCoins => Green.Sum(cell => cell.Value);

    public long GoldCoins => Gold.Sum(cell => (long)cell.Value);

    /// <summary>What the board is worth, in coins of the pay table: what the round pays at its last spin.</summary>
    public long TotalCoins => checked(BlueCoins + GreenCoins + GoldCoins);

    /// <summary>How many of the fifteen cells carry a value.</summary>
    public int Filled => Blue.Count + Green.Count + Gold.Count;

    /// <summary>Whether every cell carries a value: the round stops here, however many spins were left.</summary>
    public bool Full => Filled >= Cells;

    /// <summary>The board as the client reads it: a Scatter, a gem, a gold gem, a "J", or an empty cell.</summary>
    public IReadOnlyList<short> Matrix
    {
        get
        {
            var cells = new short[TuLinhSymbols.Cells];
            Array.Fill(cells, Blank);
            foreach (var cell in Blue)
            {
                cells[cell.Cell] = Scatter;
            }

            foreach (var cell in Green)
            {
                cells[cell.Cell] = Gem;
            }

            foreach (var cell in Gold)
            {
                cells[cell.Cell] = GoldGem;
            }

            foreach (var cell in Plus)
            {
                cells[cell] = TuLinhSymbols.Plus;
            }

            return cells;
        }
    }

    /// <summary>The board the choice opens: the paid spin's Scatters, and nothing else.</summary>
    public static TuLinhTopUp Open(IReadOnlyList<TuLinhCell> scatters)
    {
        ArgumentNullException.ThrowIfNull(scatters);
        if (scatters.Count is < ScattersForFreeGame or > Cells)
        {
            throw new ArgumentException("A TOP UP opens on the six Scatters or more that opened the choice.", nameof(scatters));
        }

        return new TuLinhTopUp([.. scatters.OrderBy(cell => cell.Cell)], [], [], []);
    }

    /// <summary>One spin of the board: what falls on every cell that is still empty.</summary>
    public TuLinhTopUp Spin(IRandomSource random, int extraLevel)
    {
        ArgumentNullException.ThrowIfNull(random);
        var green = TuLinhReels.TopUpGreen(extraLevel);
        var gold = green + TuLinhReels.TopUpGoldWeight;
        var plus = gold + TuLinhReels.TopUpPlusWeight;
        var taken = new bool[Cells];
        foreach (var cell in Blue.Concat(Green).Concat(Gold))
        {
            taken[cell.Cell] = true;
        }

        var greens = new List<int>();
        var golds = new List<int>();
        var pluses = new List<int>();
        for (var cell = 0; cell < Cells; cell++)
        {
            if (taken[cell])
            {
                continue;
            }

            var draw = random.NextBelow(TuLinhReels.Per);
            if (draw < green)
            {
                greens.Add(cell);
            }
            else if (draw < gold)
            {
                golds.Add(cell);
            }
            else if (draw < plus)
            {
                pluses.Add(cell);
            }
        }

        // The green gems of this spin take the blue total; the gold gems then take the whole board, all of them the same number.
        var afterGreen = new List<TuLinhCell>(Green);
        afterGreen.AddRange(greens.Select(cell => new TuLinhCell(cell, BlueCoins)));
        var boardCoins = checked(BlueCoins + afterGreen.Sum(cell => (long)cell.Value) + GoldCoins);
        var afterGold = new List<TuLinhCell>(Gold);
        afterGold.AddRange(golds.Select(cell => new TuLinhCell(cell, checked((int)boardCoins))));
        return this with
        {
            Green = [.. afterGreen.OrderBy(cell => cell.Cell)],
            Gold = [.. afterGold.OrderBy(cell => cell.Cell)],
            Plus = [.. pluses],
        };
    }
}

/// <summary>
/// The golden bowl (page_0.png: "[K] có cơ hội mở bát vàng"; the recorded session 2). Twelve pots in three rows of four; the
/// player opens one at a time and three of a kind ends it, paying that jackpot.
/// </summary>
/// <remarks>
/// 🔴 The jackpot is drawn BEFORE the first pot is opened and the pots are laid around it: six pots of the drawn tier and two of
/// each of the other three. No other tier can reach three, so the order the player opens in cannot change what they win, and a
/// player who comes back to a half-open bowl still wins what the session already holds (the lead, 2026-12-27).
/// </remarks>
public static class TuLinhBowl
{
    public const int Pots = 12;

    /// <summary>Three rows of four: the client's own index is <c>4 · (row − 1) + col − 1</c> (T559/MiniGameDirector9991.js:363).</summary>
    public const int Columns = 4;

    public const int Rows = 3;

    /// <summary>Three of a kind ends the bowl.</summary>
    public const int Match = 3;

    /// <summary>How many pots the drawn tier takes: enough that only it can reach three.</summary>
    public const int OfTheTier = 6;

    /// <summary>How many pots each of the other tiers takes.</summary>
    public const int OfTheRest = 2;

    /// <summary>The twelve pots, shuffled, around the tier the bowl will pay.</summary>
    public static short[] Lay(JackpotTier tier, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var pots = new List<short>();
        foreach (var other in JackpotTiers.All)
        {
            var count = other == tier ? OfTheTier : OfTheRest;
            for (var at = 0; at < count; at++)
            {
                pots.Add((short)other);
            }
        }

        if (pots.Count != Pots)
        {
            throw new InvalidOperationException("The golden bowl holds twelve pots.");
        }

        for (var at = pots.Count - 1; at > 0; at--)
        {
            var with = random.NextBelow(at + 1);
            (pots[at], pots[with]) = (pots[with], pots[at]);
        }

        return [.. pots];
    }

    /// <summary>The tier three open pots agree on; null while none has three.</summary>
    public static JackpotTier? Won(IReadOnlyList<short> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        foreach (var tier in JackpotTiers.All)
        {
            if (open.Count(pot => pot == (short)tier) >= Match)
            {
                return tier;
            }
        }

        return null;
    }
}
