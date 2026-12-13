namespace Games.SamLoc;

/// <summary>
/// "Mới tập" (docs/THIET-KE-BOT-GAME-BAI.md §5.0): never declares, plays a random play the round's rules allow, and passes one time in four when
/// a pass is allowed — the floor every other way of playing is measured against. A measurement that cannot tell a real brain
/// from this one is broken.
/// </summary>
public sealed class NoviceBrain : ISeatBrain
{
    private const int PassOneIn = 4;

    private readonly SamLocRules _rules;

    public NoviceBrain(SamLocRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        _rules = rules;
    }

    public bool Declares(CardSet hand, int players, IShuffleSource random) => false;

    public Move Decide(SeatMemory memory, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(random);
        if (memory.Hand.IsEmpty)
        {
            throw new ArgumentException("A seat with no card left has no move to make.", nameof(memory));
        }

        var legal = new HandAnalysis(memory.Hand, _rules).Legal(memory.OnTable).ToList();
        if (memory.OnTable is not null && (legal.Count == 0 || random.NextBelow(PassOneIn) == 0))
        {
            return Move.Pass;
        }

        return Move.Play(legal[random.NextBelow(legal.Count)].Cards);
    }
}
