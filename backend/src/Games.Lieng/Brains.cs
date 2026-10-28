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
