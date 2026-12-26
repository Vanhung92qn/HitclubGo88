namespace Games.Slots;

/// <summary>
/// "Bonus Game", Avenger's six infinity stones (docs/THIET-KE-SLOT-LON.md §17, AV7; the client's DiabloBonusView.ts:76-148): a round drawn whole
/// with its spin, its items opened one stone at a time, in their order, whichever stone the player taps. An item's id is its price, in line
/// stakes (<c>stg</c> <c>{id: g, b2: g}</c>); the client shows each stone as rate × the line's stake × its price and prints <c>m</c> on its total
/// board, so the round pays rate × the line's stake × Σ prices. Its rate grows with the bonus symbols that opened it; it has two to six items -
/// never more than the six stones to open - and none that holds nothing, which a stone would show as "+0".
/// </summary>
public sealed class StoneBonus : ISlotBonus
{
    /// <summary>The stones of the client's round (DiabloBonusView: item-000 … item-005): a round's items, at the most.</summary>
    public const int Stones = 6;

    private readonly WeightedSymbols _counts;
    private readonly WeightedSymbols _prices;
    private readonly (short Item, int Prize)[] _table;

    /// <param name="counts">How many items a round has, each count weighted: 2 to <see cref="Stones"/>.</param>
    /// <param name="prices">What an item holds, in line stakes, each weighted; an item's id is its price.</param>
    /// <param name="leastSymbols">The bonus symbols that open a round, at the least: its rate is 1.</param>
    /// <param name="doubleFrom">The bonus symbols from which its rate is 2; none, where a round never doubles.</param>
    public StoneBonus(WeightedSymbols counts, WeightedSymbols prices, int leastSymbols, int? doubleFrom)
    {
        ArgumentNullException.ThrowIfNull(counts);
        ArgumentNullException.ThrowIfNull(prices);
        if (counts.Weights.Any(count => count.Symbol < 2 || count.Symbol > Stones))
        {
            // Two at the least: slot_spin's CHECK; six at the most: the stones a player can open.
            throw new ArgumentException($"A round has two to {Stones} items.", nameof(counts));
        }

        if (prices.Weights.Any(price => price.Symbol < 1))
        {
            throw new ArgumentException("Every item holds a line stake or more.", nameof(prices));
        }

        if (leastSymbols < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(leastSymbols), leastSymbols, "A round opens on one bonus symbol or more.");
        }

        if (doubleFrom <= leastSymbols)
        {
            throw new ArgumentOutOfRangeException(nameof(doubleFrom), doubleFrom, "A round doubles on more bonus symbols than open it.");
        }

        _counts = counts;
        _prices = prices;
        _table = [.. prices.Weights.Select(price => (price.Symbol, (int)price.Symbol)).OrderBy(entry => entry.Symbol)];
        LeastSymbols = leastSymbols;
        DoubleFrom = doubleFrom;
    }

    public WeightedSymbols Counts => _counts;

    public WeightedSymbols Prices => _prices;

    public int LeastSymbols { get; }

    /// <summary>The bonus symbols from which a round's rate is 2; none, where it never doubles (every round pays its items once).</summary>
    public int? DoubleFrom { get; }

    /// <summary>Every item and what it holds: its own id (<c>stg</c>).</summary>
    public IReadOnlyList<(short Item, int Prize)> Table => _table;

    /// <summary>A round's rate for this many bonus symbols: 0 when they open none.</summary>
    public int RateFor(int bonusSymbols) => bonusSymbols < LeastSymbols ? 0 : bonusSymbols >= DoubleFrom ? 2 : 1;

    public PickBonusRound Draw(IRandomSource random, int bonusSymbols)
    {
        ArgumentNullException.ThrowIfNull(random);
        var rate = RateFor(bonusSymbols);
        if (rate == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bonusSymbols), bonusSymbols, "No round opens on so few bonus symbols.");
        }

        var items = new short[_counts.Draw(random)];
        for (var at = 0; at < items.Length; at++)
        {
            items[at] = _prices.Draw(random);
        }

        return new PickBonusRound(rate, items);
    }

    /// <summary>rate × the line's stake × Σ prices: what the client prints on its total board (DiabloBonusView.ts:105, 108).</summary>
    public long Pays(PickBonusRound round, long stake, int lineCount)
    {
        ArgumentNullException.ThrowIfNull(round);
        long held = 0;
        foreach (var item in round.Items)
        {
            if (!_prices.Holds(item))
            {
                throw new ArgumentException($"Item {item} is not one of this bonus.", nameof(round));
            }

            held = checked(held + item);
        }

        return checked(held * stake * round.Multiplier);
    }

    public IReadOnlyList<(short Item, int Prize)> TableOf(PickBonusRound round)
    {
        ArgumentNullException.ThrowIfNull(round);
        return _table;
    }

    /// <summary>Whether a round is one this bonus draws for this many bonus symbols: its rate, its count, its items.</summary>
    public bool Holds(PickBonusRound round, int bonusSymbols)
    {
        ArgumentNullException.ThrowIfNull(round);
        var rate = RateFor(bonusSymbols);
        return rate > 0
            && round.Multiplier == rate
            && round.Items.Count <= Stones
            && _counts.Holds(checked((short)round.Items.Count))
            && round.Items.All(_prices.Holds);
    }
}
