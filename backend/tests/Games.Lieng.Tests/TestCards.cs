using System.Collections.Immutable;
using System.Globalization;
using Games.Lieng.OneBettingRound;

namespace Games.Lieng.Tests;

/// <summary>Cards and hands written as the rule sheet writes them: "Q♦", "10♠", "A♥".</summary>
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

    /// <summary>"Q♦ K♦ A♦" — three cards.</summary>
    public static Hand H(string cards)
    {
        var parsed = cards.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(C).ToArray();
        return new Hand(parsed);
    }

    /// <summary>Every set of three cards of a deck, ascending codes: 22,100.</summary>
    public static IEnumerable<Hand> EveryHand()
    {
        for (var a = 0; a < Card.DeckSize; a++)
        {
            for (var b = a + 1; b < Card.DeckSize; b++)
            {
                for (var c = b + 1; c < Card.DeckSize; c++)
                {
                    yield return Hand.Of(new Card(a), new Card(b), new Card(c));
                }
            }
        }
    }

    /// <summary>A deal of the given hands to seats 0, 1, 2…</summary>
    public static Deal DealOf(params string[] hands) => new(hands.Select((h, seat) => new SeatHand(seat, H(h))));

    /// <summary>
    /// A round dealt from <paramref name="deal"/>, every seat with the same chips unless given, under Sunwin's rules unless
    /// <paramref name="rules"/> are given.
    /// </summary>
    public static LiengRoundState Started(Deal deal, long stake, long chips, int firstSeat = 0, int rakeBasisPoints = 0, IReadOnlyDictionary<int, long>? chipsBySeat = null, LiengRuleSet? rules = null)
    {
        var all = chipsBySeat ?? deal.Seats.ToImmutableDictionary(seat => seat, _ => chips);
        return Round.Start(new RoundSetup(rules ?? OneBettingRoundRules.Rules, deal, all, stake, rakeBasisPoints, firstSeat)).State;
    }

    /// <summary>The round with its betting open.</summary>
    public static LiengRoundState Open(LiengRoundState state)
    {
        var opened = Round.OpenBetting(state);
        Assert.True(opened.Accepted);
        return opened.State;
    }

    /// <summary>A move that must be taken.</summary>
    public static LiengRoundState Do(LiengRoundState state, int seat, Move move)
    {
        var result = Round.Apply(state, seat, move);
        Assert.True(result.Accepted, $"seat {seat} {move}: {result.Refusal}");
        return result.State;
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
