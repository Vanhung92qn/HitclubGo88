using System.Collections.Immutable;
using System.Globalization;
using Games.XiTo.CappedFourStreets;

namespace Games.XiTo.Tests;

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

    /// <summary>"Q♦ K♦ A♦ 7♠ 8♣" — cards in the order written.</summary>
    public static ImmutableArray<Card> Cs(string cards) => [.. cards.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(C)];

    /// <summary>Five cards.</summary>
    public static Hand H(string cards) => new(Cs(cards));

    /// <summary>One to four cards face up.</summary>
    public static Showing S(string cards) => new(Cs(cards));

    /// <summary>Every set of five cards of the 32, ascending codes: 201,376.</summary>
    public static IEnumerable<ImmutableArray<Card>> EveryFive()
    {
        var deck = Card.Deck;
        for (var a = 0; a < deck.Length; a++)
        {
            for (var b = a + 1; b < deck.Length; b++)
            {
                for (var c = b + 1; c < deck.Length; c++)
                {
                    for (var d = c + 1; d < deck.Length; d++)
                    {
                        for (var e = d + 1; e < deck.Length; e++)
                        {
                            yield return [deck[a], deck[b], deck[c], deck[d], deck[e]];
                        }
                    }
                }
            }
        }
    }

    /// <summary>A deal of the given cards (five each, in the order the seat gets them) to seats 0, 1, 2…</summary>
    public static Deal DealOf(params string[] seats) => new(seats.Select((cards, seat) => new SeatCards(seat, Cs(cards))));

    /// <summary>A round dealt from <paramref name="deal"/>, every seat with the same chips unless given, under Sunwin's rules unless given.</summary>
    public static XiToRoundState Started(Deal deal, long stake, long chips, int rakeBasisPoints = 0, IReadOnlyDictionary<int, long>? chipsBySeat = null, XiToRuleSet? rules = null)
    {
        var all = chipsBySeat ?? deal.SeatNumbers.ToImmutableDictionary(seat => seat, _ => chips);
        return Round.Start(new RoundSetup(rules ?? CappedFourStreetsRules.Rules, deal, all, stake, rakeBasisPoints)).State;
    }

    /// <summary>Every seat turns up the card written first in its deal ("the first of its two").</summary>
    public static XiToRoundState RevealFirst(XiToRoundState state)
    {
        foreach (var seat in state.Seats)
        {
            state = Reveal(state, seat.Seat, seat.Cards[0]);
        }

        return state;
    }

    /// <summary>A choice that must be taken.</summary>
    public static XiToRoundState Reveal(XiToRoundState state, int seat, Card card)
    {
        var result = Round.Reveal(state, seat, card.Code);
        Assert.True(result.Accepted, $"seat {seat} reveals {card}: {result.Refusal}");
        return result.State;
    }

    /// <summary>A move that must be taken.</summary>
    public static XiToRoundState Do(XiToRoundState state, int seat, Move move)
    {
        var result = Round.Apply(state, seat, move);
        Assert.True(result.Accepted, $"seat {seat} {move}: {result.Refusal}");
        return result.State;
    }

    /// <summary>The seat to act checks or calls until the street ends — or the round.</summary>
    public static XiToRoundState CallAround(XiToRoundState state)
    {
        var street = state.Street;
        while (!state.IsFinished && state.Street == street)
        {
            state = Do(state, state.TurnSeat!.Value, Move.Call);
        }

        return state;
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
