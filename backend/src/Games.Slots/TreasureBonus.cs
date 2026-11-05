namespace Games.Slots;

/// <summary>
/// "Kho báu", Thủy Cung's bonus round (docs/THIET-KE-SLOT-LON.md TC5, §16.1; the client's MIBBonusView.ts:119-294). Its items open
/// one after another: a compass (<see cref="Compass"/>, holding nothing) raises the multiplier by one; a pearl
/// (<see cref="Pearl"/>) holds the round's pearl price; a pot (1 and up, one a round at the most) opens the second screen and holds
/// its own price. The client sums every item's price × the line's stake × the last multiplier (1 + the compasses): that sum is
/// what the round pays. A round's size - the run of bonus symbols on a line that opened it, 3, 4 or 5 - sets how many items it
/// has, from ranges that never overlap, and what a pearl holds: the round's table is told again from its items alone.
/// </summary>
public sealed class TreasureBonus : ISlotBonus
{
    /// <summary>The compass (spine "OPEN 2"): the multiplier up by one (MIBBonusView.ts:206).</summary>
    public const short Compass = -1;

    /// <summary>The pearl (spine "OPEN 4"): the client looks its price up under id 0, one price for every pearl of a round.</summary>
    public const short Pearl = 0;

    private readonly Size[] _sizes;
    private readonly int[] _pots;
    private readonly int[] _compassWeights;

    /// <param name="sizes">Each size of round, by the bonus run that opens it.</param>
    /// <param name="pots">What each pot holds, pot 1 first, as whole multiples of the line's stake; equally likely.</param>
    /// <param name="compassWeights">The weight of 0, 1, 2 … compasses in a round: never as many as its items.</param>
    public TreasureBonus(IReadOnlyList<Size> sizes, IReadOnlyList<int> pots, IReadOnlyList<int> compassWeights)
    {
        ArgumentNullException.ThrowIfNull(sizes);
        ArgumentNullException.ThrowIfNull(pots);
        ArgumentNullException.ThrowIfNull(compassWeights);
        if (sizes.Count == 0 || sizes.Select(size => size.Run).Distinct().Count() != sizes.Count || sizes.Any(size => size.Pearl < 1 || size.PotPercent is < 0 or > 100))
        {
            throw new ArgumentException("Each run its own size, a pearl holding 1 or more, a pot's chance a percentage.", nameof(sizes));
        }

        var counts = sizes.SelectMany(size => size.Items.Weights.Select(entry => (int)entry.Symbol)).ToList();
        if (counts.Any(count => count < 2) || counts.Distinct().Count() != counts.Count)
        {
            // Two items at the least (slot_spin's CHECK); a count belongs to one size, or a round's size could not be told again.
            throw new ArgumentException("A round has two items or more, and no two sizes share a count.", nameof(sizes));
        }

        if (pots.Count == 0 || pots.Any(price => price < 1) || compassWeights.Count == 0 || compassWeights.Any(weight => weight < 0) || compassWeights[0] < 1)
        {
            throw new ArgumentException("Pots hold 1 or more; a round may always have no compass.", nameof(pots));
        }

        _sizes = [.. sizes];
        _pots = [.. pots];
        _compassWeights = [.. compassWeights];
    }

    /// <summary>A size of round.</summary>
    /// <param name="Run">The run of bonus symbols that opens it.</param>
    /// <param name="Items">How many items it has, each count weighted.</param>
    /// <param name="Pearl">What a pearl holds, as a whole multiple of the line's stake.</param>
    /// <param name="PotPercent">The chance, in percent, that one of its items is a pot.</param>
    public sealed record Size(int Run, WeightedSymbols Items, int Pearl, int PotPercent);

    public IReadOnlyList<Size> Sizes => _sizes;

    public IReadOnlyList<int> Pots => _pots;

    public IReadOnlyList<int> CompassWeights => _compassWeights;

    /// <summary>The most compasses a round has: the multiplier is 1 more at the most.</summary>
    public int MostCompasses => _compassWeights.Length - 1;

    /// <summary>A round for a run of this many bonus symbols: its items in a random order, its multiplier 1 + its compasses.</summary>
    public PickBonusRound Draw(IRandomSource random, int bonusSymbols)
    {
        ArgumentNullException.ThrowIfNull(random);
        var size = SizeOf(bonusSymbols) ?? throw new ArgumentOutOfRangeException(nameof(bonusSymbols), bonusSymbols, "No round opens on this run.");
        var count = size.Items.Draw(random);
        var compasses = DrawCompasses(random, count - 1);
        var items = new List<short>(count);
        items.AddRange(Enumerable.Repeat(Compass, compasses));
        if (items.Count < count && random.NextBelow(100) < size.PotPercent)
        {
            items.Add(checked((short)(1 + random.NextBelow(_pots.Length))));
        }

        while (items.Count < count)
        {
            items.Add(Pearl);
        }

        // The order the client opens them in (Fisher-Yates): a compass may come before or after what it multiplies, the sum is the same.
        for (var at = items.Count - 1; at > 0; at--)
        {
            var other = random.NextBelow(at + 1);
            (items[at], items[other]) = (items[other], items[at]);
        }

        return new PickBonusRound(1 + compasses, items);
    }

    /// <summary>Σ held × line stake × multiplier: the client's own sum of every item (MIBBonusView.ts:286-289).</summary>
    public long Pays(PickBonusRound round, long stake, int lineCount)
    {
        ArgumentNullException.ThrowIfNull(round);
        var table = TableOf(round);
        long held = 0;
        foreach (var item in round.Items)
        {
            var price = table.FirstOrDefault(entry => entry.Item == item);
            if (price.Item != item)
            {
                throw new ArgumentException($"Item {item} is not one of this bonus.", nameof(round));
            }

            held = checked(held + price.Prize);
        }

        return checked(held * stake * round.Multiplier);
    }

    /// <summary>What each item holds in this round: the compass nothing, the pearl its size's price, each pot its own.</summary>
    public IReadOnlyList<(short Item, int Prize)> TableOf(PickBonusRound round)
    {
        ArgumentNullException.ThrowIfNull(round);
        var size = SizeByCount(round.Items.Count) ?? throw new ArgumentException($"No round has {round.Items.Count} items.", nameof(round));
        var table = new List<(short Item, int Prize)>(_pots.Length + 2) { (Compass, 0), (Pearl, size.Pearl) };
        for (var pot = 0; pot < _pots.Length; pot++)
        {
            table.Add(((short)(pot + 1), _pots[pot]));
        }

        return table;
    }

    /// <summary>Whether a round is one this bonus draws for this run: its count, its compasses, its one pot at the most, its multiplier.</summary>
    public bool Holds(PickBonusRound round, int bonusSymbols)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (SizeOf(bonusSymbols) is not { } size || !size.Items.Holds(checked((short)round.Items.Count)))
        {
            return false;
        }

        var compasses = round.Items.Count(item => item == Compass);
        var pots = round.Items.Count(item => item >= 1);
        // A pot always comes into a size whose chance is 100%, never into one whose chance is 0 (review C9: Holds was looser).
        return compasses <= MostCompasses
            && compasses < round.Items.Count
            && _compassWeights[compasses] > 0
            && pots <= 1
            && (pots == 1 || size.PotPercent < 100)
            && (pots == 0 || size.PotPercent > 0)
            && round.Items.All(item => item is Compass or Pearl || (item >= 1 && item <= _pots.Length))
            && round.Multiplier == 1 + compasses;
    }

    private Size? SizeOf(int run) => _sizes.FirstOrDefault(size => size.Run == run);

    private Size? SizeByCount(int count) => _sizes.FirstOrDefault(size => size.Items.Holds(checked((short)count)));

    /// <summary>Compasses by their weights, never more than <paramref name="most"/>.</summary>
    private int DrawCompasses(IRandomSource random, int most)
    {
        var allowed = Math.Min(most, MostCompasses);
        var total = 0;
        for (var compasses = 0; compasses <= allowed; compasses++)
        {
            total += _compassWeights[compasses];
        }

        var draw = random.NextBelow(total);
        for (var compasses = 0; compasses <= allowed; compasses++)
        {
            draw -= _compassWeights[compasses];
            if (draw < 0)
            {
                return compasses;
            }
        }

        return allowed;
    }
}
