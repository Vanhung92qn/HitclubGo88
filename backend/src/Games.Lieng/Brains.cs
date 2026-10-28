namespace Games.Lieng;

/// <summary>
/// "Mốc" (docs/THIET-KE-BOT-GAME-BAI.md §5.4): bets by how often its hand wins against the seats still in
/// (<see cref="LiengOdds"/>) — raises a hand that wins most of the time, by more the surer it is and twice in a round at the
/// most; calls when what the pot pays covers the risk of the call; checks for free; folds the rest. It reads no player and
/// never bluffs: the baseline the expert must beat.
/// </summary>
public sealed class BaselineBrain : ISeatBrain
{
    /// <summary>The deals of the unseen cards a decision is measured over.</summary>
    public const int Deals = 400;

    // A hand that wins this often is raised; above the next, by twice the stake; above the last, by four times.
    private const double RaiseAt = 0.62;
    private const double DoubleAt = 0.78;
    private const double QuadrupleAt = 0.9;

    // Raises in one round at the most: two strong hands do not raise each other all in for nothing.
    private const int MostRaises = 2;

    public Move Decide(SeatMemory memory, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(random);
        var chance = LiengOdds.WinChance(memory.Hand, memory.Opponents, Deals, random);
        if (chance >= RaiseAt && memory.Raises < MostRaises && memory.RaiseRange is { } range)
        {
            var times = chance >= QuadrupleAt ? 4 : chance >= DoubleAt ? 2 : 1;
            return Move.Raise(Math.Clamp(memory.Stake * times, range.Least, range.Most));
        }

        if (memory.ToCall == 0)
        {
            return Move.Check;
        }

        // The pot after the call, against what the call puts at risk.
        return chance * (memory.Pot + memory.ToCall) >= memory.ToCall ? Move.Call : Move.Fold;
    }
}

/// <summary>
/// "Cao thủ" (docs/THIET-KE-BOT-GAME-BAI.md §5.4): the baseline's way of betting, on a chance that READS the table. Each deal
/// of the unseen cards counts as often as the seats still in would have bet as they did with the hands it gave them: a seat
/// that raised holds a strong hand more likely — each raise weighs a hand by its strength (<see cref="HandStrength"/>)
/// cubed — and one that only put more than the ante in, by its strength. So a raise is not called with a hand that only
/// beats a hand dealt at random, and its own raises are paid by those that do not read. Every figure is public: what each
/// seat put in, its raises, its cards shown.
/// </summary>
public sealed class ExpertBrain : ISeatBrain
{
    /// <summary>The deals of the unseen cards a decision is measured over: more than the baseline's, for the weights thin them out.</summary>
    public const int Deals = 800;

    /// <summary>The power of a hand's strength each raise of a seat weighs its deals by.</summary>
    public const double RaiseSharpness = 3;

    /// <summary>The power for a seat that put more than the ante in without raising: it called a raise.</summary>
    public const double CallSharpness = 1;

    private const double RaiseAt = 0.62;
    private const double DoubleAt = 0.78;
    private const double QuadrupleAt = 0.9;
    private const int MostRaises = 2;

    public Move Decide(SeatMemory memory, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(random);
        var chance = LiengOdds.WinChance(memory.Hand, memory.Opponents, Deals, random, (opponent, hand) => Weight(opponent, hand, memory.Stake));
        if (chance >= RaiseAt && memory.Raises < MostRaises && memory.RaiseRange is { } range)
        {
            var times = chance >= QuadrupleAt ? 4 : chance >= DoubleAt ? 2 : 1;
            return Move.Raise(Math.Clamp(memory.Stake * times, range.Least, range.Most));
        }

        if (memory.ToCall == 0)
        {
            return Move.Check;
        }

        return chance * (memory.Pot + memory.ToCall) >= memory.ToCall ? Move.Call : Move.Fold;
    }

    /// <summary>How likely a seat that bet as <paramref name="opponent"/> did holds <paramref name="hand"/>, but for a factor every hand shares.</summary>
    internal static double Weight(Opponent opponent, Hand hand, long ante)
    {
        var power = opponent.Raises > 0 ? RaiseSharpness * opponent.Raises : opponent.Bet > ante ? CallSharpness : 0;
        return power == 0 ? 1 : Math.Pow(HandStrength.Of(hand), power);
    }
}

/// <summary>
/// "Mới tập": checks or calls mostly, raises the least now and then, folds one time in four when there is something to
/// call — whatever it holds. The floor every other way of betting is measured against.
/// </summary>
public sealed class NoviceBrain : ISeatBrain
{
    public Move Decide(SeatMemory memory, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(random);
        var draw = random.NextBelow(8);
        if (draw == 0 && memory.RaiseRange is { } range)
        {
            return Move.Raise(range.Least);
        }

        if (memory.ToCall == 0)
        {
            return Move.Check;
        }

        return draw <= 2 ? Move.Fold : Move.Call;
    }
}
