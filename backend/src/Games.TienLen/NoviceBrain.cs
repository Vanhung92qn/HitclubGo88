namespace Games.TienLen;

/// <summary>
/// "Mới tập" (docs/THIET-KE-BOT-GAME-BAI.md §5.0): a random legal play, and a pass one time in four when a pass is allowed —
/// the floor every other way of playing is measured against. A measurement that cannot tell a real brain from this one is
/// broken.
/// </summary>
public sealed class NoviceBrain : ISeatBrain
{
    private const int PassOneIn = 4;

    private readonly TienLenRules _rules;

    /// <param name="rules">The rules of the table's rounds: its plays are theirs.</param>
    public NoviceBrain(TienLenRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        _rules = rules;
    }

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
