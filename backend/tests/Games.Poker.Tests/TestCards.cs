using System.Collections.Immutable;
using System.Globalization;

namespace Games.Poker.Tests;

/// <summary>Cards written as a player reads them: "Q♦", "10♠", "A♥".</summary>
internal static class TestCards
{
    public static Card C(string text)
    {
        var face = text[..^1] switch
        {
            "A" => Card.AceFace,
            "J" => Card.JackFace,
            "Q" => Card.QueenFace,
            "K" => Card.KingFace,
            var number => int.Parse(number, CultureInfo.InvariantCulture),
        };
        var suit = text[^1] switch
        {
            '♠' => Suit.Spades,
            '♣' => Suit.Clubs,
            '♦' => Suit.Diamonds,
            '♥' => Suit.Hearts,
            var other => throw new ArgumentException($"No suit {other}.", nameof(text)),
        };
        return Card.Of(face, suit);
    }

    /// <summary>"Q♦ K♦ A♦ 10♠ 2♣" — cards in the order written.</summary>
    public static Card[] Cs(string cards) => [.. cards.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(C)];

    public static HandValue V(string cards) => HandEvaluator.Evaluate(Cs(cards));

    /// <summary>"A♠ K♠" — a hole.</summary>
    public static Hole Hole(string cards)
    {
        var two = Cs(cards);
        return new Hole(two[0], two[1]);
    }

    /// <summary>A deal of the given holes to seats 0, 1, 2… and the board.</summary>
    public static Deal DealOf(string board, params string[] holes) => new(holes.Select((h, seat) => new SeatHole(seat, Hole(h))), Cs(board));

    /// <summary>A round dealt from <paramref name="deal"/>, every seat with the same chips unless given.</summary>
    public static PokerRoundState Started(Deal deal, long stake, long chips, int button = 0, int rakeBasisPoints = 0, IReadOnlyDictionary<int, long>? chipsBySeat = null) =>
        Round.Start(Setup(deal, stake, chips, button, rakeBasisPoints, chipsBySeat)).State;

    public static RoundSetup Setup(Deal deal, long stake, long chips, int button = 0, int rakeBasisPoints = 0, IReadOnlyDictionary<int, long>? chipsBySeat = null) =>
        new(deal, chipsBySeat ?? deal.Seats.ToImmutableDictionary(seat => seat, _ => chips), stake, rakeBasisPoints, button);

    /// <summary>A move that must be taken.</summary>
    public static PokerRoundState Do(PokerRoundState state, int seat, Move move)
    {
        var result = Round.Apply(state, seat, move);
        Assert.True(result.Accepted, $"seat {seat} {move}: {result.Refusal}");
        return result.State;
    }

    /// <summary>A street of a board nobody bets on, turned.</summary>
    public static PokerRoundState Run(PokerRoundState state)
    {
        var result = Round.RunOut(state);
        Assert.True(result.Accepted);
        return result.State;
    }

    /// <summary>Every set of five cards of a deck, ascending codes: 2,598,960. The array is reused: read it before the next.</summary>
    public static IEnumerable<Card[]> EveryFive()
    {
        var five = new Card[HandEvaluator.HandSize];
        for (var a = 0; a < Card.DeckSize; a++)
        {
            five[0] = new Card(a);
            for (var b = a + 1; b < Card.DeckSize; b++)
            {
                five[1] = new Card(b);
                for (var c = b + 1; c < Card.DeckSize; c++)
                {
                    five[2] = new Card(c);
                    for (var d = c + 1; d < Card.DeckSize; d++)
                    {
                        five[3] = new Card(d);
                        for (var e = d + 1; e < Card.DeckSize; e++)
                        {
                            five[4] = new Card(e);
                            yield return five;
                        }
                    }
                }
            }
        }
    }
}

/// <summary>A deterministic shuffle source for tests: the same seed deals the same cards, so a failure replays. Never for money.</summary>
internal sealed class SeededShuffleSource(int seed) : IShuffleSource
{
    private readonly Random _random = new(seed);

    public int NextBelow(int exclusiveUpperBound) => _random.Next(exclusiveUpperBound);
}

/// <summary>A shuffle source that answers what the test tells it to, and remembers every bound it was asked for.</summary>
internal sealed class ScriptedShuffleSource(Func<int, int> answer) : IShuffleSource
{
    public List<int> Bounds { get; } = [];

    public int NextBelow(int exclusiveUpperBound)
    {
        Bounds.Add(exclusiveUpperBound);
        return answer(exclusiveUpperBound);
    }
}
