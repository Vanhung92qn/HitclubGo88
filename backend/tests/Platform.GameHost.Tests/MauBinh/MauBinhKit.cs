using System.Text.Json.Nodes;
using Games.MauBinh;
using Platform.GameHost.Realtime;
using TableRandom = Platform.GameHost.Tables.IRandomSource;

namespace Platform.GameHost.Tests.MauBinh;

/// <summary>Cards as a test writes them — "As", "Td", "7c" (T = ten), rows split by "|" — and the bodies a page sends.</summary>
internal static class MauBinhKit
{
    private static readonly Dictionary<char, int> Faces = new() { ['A'] = 14, ['K'] = 13, ['Q'] = 12, ['J'] = 11, ['T'] = 10 };
    private static readonly Dictionary<char, Suit> Suits = new() { ['s'] = Suit.Spades, ['c'] = Suit.Clubs, ['d'] = Suit.Diamonds, ['h'] = Suit.Hearts };

    public static Card[] Cards(string hand) =>
        [.. hand.Replace("|", " ", StringComparison.Ordinal).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(c => Card.Of(Faces.TryGetValue(c[0], out var face) ? face : c[0] - '0', Suits[c[1]]))];

    public static int[] Codes(string hand) => [.. Cards(hand).Select(c => c.Code)];

    /// <summary>A body as the page sends it, <c>cs</c> as the codecs read it: whole numbers are longs.</summary>
    public static JsonObject Body(long command, IEnumerable<int>? cs = null)
    {
        var body = new JsonObject { ["cmd"] = command };
        if (cs is not null)
        {
            body["cs"] = new JsonArray([.. cs.Select(c => (JsonNode)(long)c)]);
        }

        return body;
    }

    /// <summary>The codes of a frame's <c>cs</c>.</summary>
    public static int[] CodesOf(JsonNode? cs) =>
        [.. cs!.AsArray().Select(code => FrameValues.TryInteger(code, out var value) ? (int)value : throw new Xunit.Sdk.XunitException($"{code} is no card code."))];
}

/// <summary>
/// The frame's source of chance as a test writes it: it makes <c>Deal.Shuffle</c> deal exactly the order planned — the
/// first thirteen cards to the lowest seat dealt in, the next thirteen to the next. Each answer is where the card wanted
/// at that place lies at that moment. Past the plans it answers from <paramref name="otherwise"/>; without one, a draw that
/// was not planned throws.
/// </summary>
internal sealed class PlannedShuffle(Random? otherwise = null) : TableRandom
{
    private readonly Queue<(int Answer, int Bound)> _answers = new();

    public PlannedShuffle(params Card[][] hands)
        : this(otherwise: null) => Plan(hands.SelectMany(hand => hand));

    /// <summary>The numbers planned and not drawn yet.</summary>
    public int Left => _answers.Count;

    /// <summary>The next shuffle: the deck in this order, every card not named after them in the order of its code.</summary>
    public void Plan(IEnumerable<Card> order)
    {
        List<int> wanted = [.. order.Select(card => card.Code)];
        wanted.AddRange(Enumerable.Range(0, Card.DeckSize).Except(wanted).ToList());
        List<int> deck = [.. Enumerable.Range(0, Card.DeckSize)];
        for (var last = deck.Count - 1; last > 0; last--)
        {
            var at = deck.IndexOf(wanted[last], 0, last + 1);
            _answers.Enqueue((at, last + 1));
            (deck[last], deck[at]) = (deck[at], deck[last]);
        }
    }

    public int NextBelow(int exclusiveUpperBound)
    {
        if (!_answers.TryDequeue(out var planned))
        {
            return otherwise?.Next(exclusiveUpperBound) ?? throw new InvalidOperationException("A number was drawn that no deal of the test planned.");
        }

        return planned.Bound == exclusiveUpperBound ? planned.Answer
            : throw new InvalidOperationException($"Drawn below {exclusiveUpperBound}, planned below {planned.Bound}.");
    }
}
