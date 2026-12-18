using System.Collections.Immutable;
using System.Numerics;

namespace Games.TienLen;

/// <summary>
/// Everything a hand can play, and how few plays it needs to be emptied — the measure a strong player reads a hand by: not
/// how high its cards are, but how many turns it takes to be rid of them (docs/THIET-KE-BOT-GAME-BAI.md §5.1). Every subset
/// of the hand is classified once — a hand is thirteen cards at most, 8,192 subsets — and the fewest plays of every subset
/// is solved once, on first asking, so the turns a hand needs after any move are a lookup.
/// </summary>
public sealed class HandAnalysis
{
    // The hand, weakest first: bit i of a mask is _cards[i].
    private readonly Card[] _cards;

    // Each combination's mask, by the index of its weakest card: a subset's fewest plays need only the plays of its weakest card.
    private readonly List<int>[] _byWeakest;

    // The fewest plays that empty each subset, by mask; solved on first asking.
    private int[]? _turns;

    /// <param name="rules">The rules of the round the hand is played in: what may lead.</param>
    public HandAnalysis(CardSet hand, TienLenRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if (hand.Count > Deal.HandSize)
        {
            throw new ArgumentException($"A hand is {Deal.HandSize} cards at most, not {hand.Count}.", nameof(hand));
        }

        Hand = hand;
        Rules = rules;
        _cards = [.. hand];
        _byWeakest = new List<int>[_cards.Length];
        for (var i = 0; i < _cards.Length; i++)
        {
            _byWeakest[i] = [];
        }

        var subsets = 1 << _cards.Length;
        var sets = new CardSet[subsets];
        var combinations = ImmutableArray.CreateBuilder<Combination>();
        for (var mask = 1; mask < subsets; mask++)
        {
            var weakest = BitOperations.TrailingZeroCount(mask);
            sets[mask] = sets[mask & (mask - 1)].Union(CardSet.Of(_cards[weakest]));
            if (Combination.Classify(sets[mask]) is { } combination)
            {
                _byWeakest[weakest].Add(mask);
                combinations.Add(combination);
            }
        }

        Combinations = combinations.ToImmutable();
    }

    public CardSet Hand { get; }

    public TienLenRules Rules { get; }

    /// <summary>Every combination the hand can play, each set of cards once — every choice of suits included, those that may not lead too.</summary>
    public ImmutableArray<Combination> Combinations { get; }

    /// <summary>The fewest plays that empty the whole hand.</summary>
    public int Turns => Solved()[^1];

    /// <summary>The plays that may go on <paramref name="onTable"/>: when the seat leads, every combination that may lead (<see cref="TienLenRules.MayLead"/>).</summary>
    public IEnumerable<Combination> Legal(Combination? onTable) => onTable is null ? Combinations.Where(Rules.MayLead) : Combinations.Where(play => play.Beats(onTable));

    /// <summary>The fewest plays that empty what is left of the hand after <paramref name="play"/>, which must be cards of the hand.</summary>
    public int TurnsAfter(CardSet play)
    {
        if (!Hand.ContainsAll(play))
        {
            throw new ArgumentException("A play is made of cards of the hand.", nameof(play));
        }

        var mask = 0;
        for (var i = 0; i < _cards.Length; i++)
        {
            if (!play.Contains(_cards[i]))
            {
                mask |= 1 << i;
            }
        }

        return Solved()[mask];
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
            // A single card is always a play, so some play of the weakest card fits and the fewest is finite.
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
