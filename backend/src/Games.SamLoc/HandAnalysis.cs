using System.Collections.Immutable;
using System.Numerics;
using Games.SamLoc.FoursOnly;

namespace Games.SamLoc;

/// <summary>
/// Everything a hand can play, and how few plays empty it — the measure a strong player reads a hand by
/// (docs/THIET-KE-BOT-GAME-BAI.md §5.2), as Tiến Lên's bots read theirs. Every subset of the hand is classified once — a
/// hand is ten cards, 1,024 subsets — and the fewest plays of every subset is solved once, on first asking. Two fours of a
/// kind are no step of that count: they never lead (owner, answer S12), so they empty nothing — each four leads alone.
/// </summary>
public sealed class HandAnalysis
{
    // The hand, weakest first: bit i of a mask is _cards[i].
    private readonly Card[] _cards;

    // Each combination that may lead, by mask, and the masks by the index of their weakest card: a subset's fewest plays
    // need only the plays of its weakest card.
    private readonly Combination?[] _leads;
    private readonly List<int>[] _byWeakest;

    // The fewest plays that empty each subset, by mask; solved on first asking.
    private int[]? _turns;

    public HandAnalysis(CardSet hand)
    {
        if (hand.Count > Deal.HandSize)
        {
            throw new ArgumentException($"A hand is {Deal.HandSize} cards at most, not {hand.Count}.", nameof(hand));
        }

        Hand = hand;
        _cards = [.. hand];
        _byWeakest = new List<int>[_cards.Length];
        for (var i = 0; i < _cards.Length; i++)
        {
            _byWeakest[i] = [];
        }

        var subsets = 1 << _cards.Length;
        var sets = new CardSet[subsets];
        _leads = new Combination?[subsets];
        var combinations = ImmutableArray.CreateBuilder<Combination>();
        for (var mask = 1; mask < subsets; mask++)
        {
            var weakest = BitOperations.TrailingZeroCount(mask);
            sets[mask] = sets[mask & (mask - 1)].Union(CardSet.Of(_cards[weakest]));
            if (FoursOnlyRules.Rules.Classify(sets[mask]) is not { } combination)
            {
                continue;
            }

            combinations.Add(combination);
            if (FoursOnlyRules.Rules.CanLead(combination))
            {
                _leads[mask] = combination;
                _byWeakest[weakest].Add(mask);
            }
        }

        Combinations = combinations.ToImmutable();
    }

    public CardSet Hand { get; }

    /// <summary>Every combination the hand can play, each set of cards once — two fours of a kind included.</summary>
    public ImmutableArray<Combination> Combinations { get; }

    /// <summary>The fewest plays that empty the whole hand.</summary>
    public int Turns => Solved()[^1];

    /// <summary>The plays that may go on <paramref name="onTable"/>: when the seat leads, everything that may lead.</summary>
    public IEnumerable<Combination> Legal(Combination? onTable) =>
        onTable is null ? Combinations.Where(FoursOnlyRules.Rules.CanLead) : Combinations.Where(play => FoursOnlyRules.Rules.Beats(play, onTable));

    /// <summary>The fewest plays that empty what is left of the hand after <paramref name="play"/>, which must be cards of the hand.</summary>
    public int TurnsAfter(CardSet play)
    {
        if (!Hand.ContainsAll(play))
        {
            throw new ArgumentException("A play is made of cards of the hand.", nameof(play));
        }

        return Solved()[MaskOf(Hand.Except(play))];
    }

    /// <summary>
    /// The ways to empty the hand in <see cref="Turns"/> plays, each play one that may lead — at most
    /// <paramref name="most"/> of them, in no order that means anything.
    /// </summary>
    public IReadOnlyList<ImmutableArray<Combination>> FewestSplits(int most)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(most);
        var found = new List<ImmutableArray<Combination>>();
        Split(MaskOf(Hand), [], found, most);
        return found;
    }

    private void Split(int mask, List<Combination> path, List<ImmutableArray<Combination>> found, int most)
    {
        if (mask == 0)
        {
            found.Add([.. path]);
            return;
        }

        var turns = Solved();
        foreach (var play in _byWeakest[BitOperations.TrailingZeroCount(mask)])
        {
            if (found.Count >= most)
            {
                return;
            }

            if ((play & ~mask) == 0 && turns[mask ^ play] == turns[mask] - 1)
            {
                path.Add(_leads[play]!);
                Split(mask ^ play, path, found, most);
                path.RemoveAt(path.Count - 1);
            }
        }
    }

    private int MaskOf(CardSet cards)
    {
        var mask = 0;
        for (var i = 0; i < _cards.Length; i++)
        {
            if (cards.Contains(_cards[i]))
            {
                mask |= 1 << i;
            }
        }

        return mask;
    }

    private int[] Solved()
    {
        if (_turns is { } solved)
        {
            return solved;
        }

        var turns = new int[1 << _cards.Length];
        for (var mask = 1; mask < turns.Length; mask++)
        {
            // A single card always leads, so some play of the weakest card fits and the fewest is finite.
            var fewest = int.MaxValue;
            foreach (var play in _byWeakest[BitOperations.TrailingZeroCount(mask)])
            {
                if ((play & ~mask) == 0 && turns[mask ^ play] + 1 < fewest)
                {
                    fewest = turns[mask ^ play] + 1;
                }
            }

            turns[mask] = fewest;
        }

        return _turns = turns;
    }
}
