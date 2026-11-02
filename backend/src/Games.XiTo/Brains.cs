namespace Games.XiTo;

/// <summary>
/// "Mốc" (docs/THIET-KE-BOT-GAME-BAI.md §5.7): the brain of a bot its table showed no truth, and the player the super-expert is
/// measured against. It keeps the higher card as its hole card and bets by how often its hand wins against the seats still in
/// (<see cref="XiToOdds"/>): raises a hand that wins most of the time, by more the surer it is, three times in a round at the
/// most; calls when what the pot pays covers the risk of the call; checks for free; folds the rest. It reads no player and never bluffs.
/// </summary>
public sealed class BaselineBrain : ISeatBrain
{
    /// <summary>The deals of the unseen cards a decision is measured over.</summary>
    public const int Deals = 400;

    // A hand that wins this often is raised; above the next, by twice the stake; above the last, by four times.
    private const double RaiseAt = 0.62;
    private const double DoubleAt = 0.78;
    private const double QuadrupleAt = 0.9;

    private const int MostRaises = 3;

    public Card Reveal(Card first, Card second, IShuffleSource random) => first < second ? first : second;

    public Move Decide(SeatMemory memory, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(random);
        var chance = XiToOdds.ChanceOf(memory, Deals, random);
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
/// "Mới tập": turns either card up, checks or calls mostly, raises the least now and then, folds one time in four when there
/// is something to call — whatever it holds. The floor every other way of betting is measured against.
/// </summary>
public sealed class NoviceBrain : ISeatBrain
{
    public Card Reveal(Card first, Card second, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return random.NextBelow(2) == 0 ? first : second;
    }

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
