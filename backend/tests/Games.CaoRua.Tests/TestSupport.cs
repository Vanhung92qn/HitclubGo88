using System.Collections.Immutable;
using System.Globalization;

namespace Games.CaoRua.Tests;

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

/// <summary>
/// The client's own scoring, transcribed line for line: GameCardSprite.ts decodeCard :126-142 (the code's <c>N</c>; the ace is 14,
/// the two stays 2 for BACAY) and BaCayController.ts getTotalScore :1074-1094, getScoreOfCard :1095-1108 (Go88 T002; Hitclub
/// T001 the same lines). What the rules must agree with for every card and every hand: the client draws its own points.
/// </summary>
internal static class ClientScoring
{
    public static int N(int code)
    {
        var n = (code / 4) + 1;
        if (n == 1)
        {
            n = 14;
        }

        return n;
    }

    public static int GetTotalScore(IEnumerable<int> codes)
    {
        var e = 0;
        var i = 0;
        foreach (var code in codes)
        {
            var o = N(code);
            if (o == 14)
            {
                e++;
            }
            else if (o < 10)
            {
                e += o;
            }
            else if (o > 10 && o <= 13)
            {
                i++;
            }
        }

        e %= 10;
        if (i == 3)
        {
            e = 999;
        }

        return e;
    }

    public static int GetScoreOfCard(int code)
    {
        var e = 0;
        var n = N(code);
        if (n == 14)
        {
            e++;
        }
        else if (n < 10)
        {
            e += n;
        }

        if (e > 10)
        {
            e %= 10;
        }

        return e;
    }
}

/// <summary>Cards written the short way: a face (A, 2…10, J, Q, K) and a suit letter (s ♠, c ♣, d ♦, h ♥) — "As 2s 3s", "10h Kd".</summary>
internal static class TestCards
{
    public static Card C(string text)
    {
        var suit = char.ToLowerInvariant(text[^1]) switch
        {
            's' => Suit.Spades,
            'c' => Suit.Clubs,
            'd' => Suit.Diamonds,
            'h' => Suit.Hearts,
            _ => throw new ArgumentException($"No suit in \"{text}\".", nameof(text)),
        };
        var face = text[..^1].ToUpperInvariant() switch
        {
            "A" => Card.AceFace,
            "J" => Card.JackFace,
            "Q" => Card.QueenFace,
            "K" => Card.KingFace,
            var number => int.Parse(number, CultureInfo.InvariantCulture),
        };
        return Card.Of(face, suit);
    }

    public static ImmutableArray<Card> H(string text) => [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(C)];

    /// <summary>
    /// A deal whose tie the stock runs out on: seats 0 and 1 at 6 (A 2 3 of spades, of clubs), seat 2 at 4. The stock is laid
    /// out so that every round of drawing ties: cards of one points side by side — 0 has 15 cards left, every other points an
    /// even number, so the zeros go last, and the 43rd card is left alone with two seats to draw.
    /// </summary>
    public static Deal TiedToTheEnd()
    {
        var hands = new Dictionary<int, string> { [0] = "As 2s 3s", [1] = "Ac 2c 3c", [2] = "2d 2h Kd" };
        var used = H(string.Join(' ', hands.Values)).Select(card => card.Code).ToHashSet();
        var rest = Enumerable.Range(0, Card.DeckSize).Where(code => !used.Contains(code)).Select(code => new Card(code)).ToArray();
        var odd = rest.GroupBy(card => card.Points).Where(group => group.Count() % 2 == 1).Select(group => group.Key).ToHashSet();
        Assert.Equal([0], odd);
        var stock = rest.OrderBy(card => odd.Contains(card.Points)).ThenBy(card => card.Points).ThenBy(card => card.Code);
        return new Deal(hands.Select(hand => new SeatHand(hand.Key, H(hand.Value))), stock);
    }

    /// <summary>
    /// A deal of chosen hands; the stock starts with <paramref name="stockFirst"/>, in that order, and goes on with every other
    /// card by ascending code.
    /// </summary>
    public static Deal DealOf(IReadOnlyDictionary<int, string> hands, string stockFirst = "")
    {
        var seats = hands.Select(hand => new SeatHand(hand.Key, H(hand.Value))).ToArray();
        var first = H(stockFirst);
        var used = seats.SelectMany(seat => seat.Cards).Concat(first).Select(card => card.Code).ToHashSet();
        var rest = Enumerable.Range(0, Card.DeckSize).Where(code => !used.Contains(code)).Select(code => new Card(code));
        return new Deal(seats, first.Concat(rest));
    }
}
