namespace Games.Slots;

/// <summary>What a bonus prize is a whole multiple of: the spin's total bet (Than Tai, ASBonusView.ts:204-207) or its line stake.</summary>
public enum PickBonusBasis
{
    TotalBet = 1,
    LineStake = 2,
}

/// <summary>
/// A bonus round, drawn whole when the spin opens it and laid out as the client reads it (<c>MG</c>): the multiplier, and the
/// items in the order the player opens them, the last one the lamp that ends the round.
/// </summary>
public sealed record PickBonusRound(int Multiplier, IReadOnlyList<short> Items);

/// <summary>
/// A big slot's pick bonus (docs/THIET-KE-SLOT-LON.md Q9): the client sends nothing during the round, so the server draws it
/// whole with the spin — the multiplier among those the client offers for the bonus symbols on the grid, how many prizes
/// before the lamp, and what each prize holds. The client lets the player open them and prints <c>Σ prize × basis</c> "X"
/// multiplier "=" the money. Prizes are whole multiples of the basis, so no fraction ever reaches the wire.
/// </summary>
public sealed class PickBonus : ISlotBonus
{
    private readonly WeightedSymbols _prizes;
    private readonly WeightedSymbols _picks;
    private readonly Dictionary<short, int> _prizeOf;
    private readonly int[][] _multipliers;

    /// <param name="basis">What a prize multiplies.</param>
    /// <param name="lamp">The item that ends the round; it holds nothing.</param>
    /// <param name="prizes">Each prize item with what it holds (a whole multiple of the basis, 1 or more) and its weight.</param>
    /// <param name="picks">How many prizes open before the lamp, each with its weight: 1 or more.</param>
    /// <param name="leastSymbols">The bonus symbols that open the round, at the least.</param>
    /// <param name="multipliers">The multipliers offered for <paramref name="leastSymbols"/>, then one more symbol, and so on; the last set serves any more.</param>
    public PickBonus(
        PickBonusBasis basis,
        short lamp,
        IReadOnlyList<(short Item, int Prize, int Weight)> prizes,
        IReadOnlyList<(short Picks, int Weight)> picks,
        int leastSymbols,
        int[][] multipliers)
    {
        ArgumentNullException.ThrowIfNull(prizes);
        ArgumentNullException.ThrowIfNull(picks);
        ArgumentNullException.ThrowIfNull(multipliers);
        if (prizes.Count == 0 || prizes.Any(prize => prize.Prize < 1 || prize.Item == lamp) || prizes.Select(prize => prize.Item).Distinct().Count() != prizes.Count)
        {
            throw new ArgumentException("Each prize is its own item, not the lamp, and holds 1 or more.", nameof(prizes));
        }

        if (picks.Count == 0 || picks.Any(pick => pick.Picks < 1))
        {
            throw new ArgumentException("A round opens one prize at the least.", nameof(picks));
        }

        if (leastSymbols < 1 || multipliers.Length == 0 || multipliers.Any(set => set.Length == 0 || set.Any(multiplier => multiplier < 1)))
        {
            throw new ArgumentException("Every count of bonus symbols offers multipliers of 1 or more.", nameof(multipliers));
        }

        Basis = basis;
        Lamp = lamp;
        LeastSymbols = leastSymbols;
        _multipliers = multipliers;
        _prizes = new WeightedSymbols([.. prizes.Select(prize => (prize.Item, prize.Weight))]);
        _picks = new WeightedSymbols([.. picks.Select(pick => (pick.Picks, pick.Weight))]);
        _prizeOf = prizes.ToDictionary(prize => prize.Item, prize => prize.Prize);
        _prizeOf[lamp] = 0;
        MostPrizes = picks.Max(pick => pick.Picks);
        Table = [.. prizes.Select(prize => (prize.Item, prize.Prize)), (lamp, 0)];
    }

    public PickBonusBasis Basis { get; }

    public short Lamp { get; }

    public int LeastSymbols { get; }

    /// <summary>The most prizes a round opens before its lamp.</summary>
    public int MostPrizes { get; }

    /// <summary>Every item and what it holds, the lamp last: the client's <c>stg</c>, where it looks each item up.</summary>
    public IReadOnlyList<(short Item, int Prize)> Table { get; }

    /// <summary>The table of every round: this bonus's prizes do not change from round to round.</summary>
    public IReadOnlyList<(short Item, int Prize)> TableOf(PickBonusRound round) => Table;

    /// <summary>The prize weights and the round lengths, as data for the return's exact reckoning.</summary>
    public WeightedSymbols Prizes => _prizes;

    public WeightedSymbols Picks => _picks;

    /// <summary>The multipliers the client offers for this many bonus symbols (ASBonusView.ts:117); empty below the least.</summary>
    public IReadOnlyList<int> MultipliersFor(int bonusSymbols) =>
        bonusSymbols < LeastSymbols ? [] : _multipliers[Math.Min(bonusSymbols - LeastSymbols, _multipliers.Length - 1)];

    /// <summary>What a prize item holds; null for an item this bonus does not have.</summary>
    public int? PrizeOf(short item) => _prizeOf.TryGetValue(item, out var prize) ? prize : null;

    /// <summary>A round for this many bonus symbols: one of the offered multipliers, each equally likely; its prizes; then the lamp.</summary>
    public PickBonusRound Draw(IRandomSource random, int bonusSymbols)
    {
        ArgumentNullException.ThrowIfNull(random);
        var offered = MultipliersFor(bonusSymbols);
        if (offered.Count == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bonusSymbols), bonusSymbols, "Too few bonus symbols to open the round.");
        }

        var multiplier = offered[random.NextBelow(offered.Count)];
        var count = _picks.Draw(random);
        var items = new short[count + 1];
        for (var at = 0; at < count; at++)
        {
            items[at] = _prizes.Draw(random);
        }

        items[count] = Lamp;
        return new PickBonusRound(multiplier, items);
    }

    /// <summary>Whether a round is one this bonus can draw for this many symbols: what a stored round must be to be told again.</summary>
    public bool Holds(PickBonusRound round, int bonusSymbols)
    {
        ArgumentNullException.ThrowIfNull(round);
        var items = round.Items;
        return MultipliersFor(bonusSymbols).Contains(round.Multiplier)
            && items.Count >= 2
            && items.Count <= MostPrizes + 1
            && items[^1] == Lamp
            && items.Take(items.Count - 1).All(item => item != Lamp && _prizeOf.ContainsKey(item));
    }

    /// <summary>What a round pays: <c>Σ prize × basis × multiplier</c>, the client's own sum (ASBonusView.ts:204-207).</summary>
    public long Pays(PickBonusRound round, long stake, int lineCount)
    {
        ArgumentNullException.ThrowIfNull(round);
        var basis = Basis == PickBonusBasis.TotalBet ? checked(stake * lineCount) : stake;
        long prizes = 0;
        foreach (var item in round.Items)
        {
            prizes = checked(prizes + (PrizeOf(item) ?? throw new ArgumentException($"Item {item} is not one of this bonus.", nameof(round))));
        }

        return checked(prizes * basis * round.Multiplier);
    }
}
