using System.Text.Json.Nodes;
using Platform.GameHost.Tables;
using Platform.Protocol.Tables;
using XiToRules = Games.XiTo;

namespace Platform.GameHost.Tests.XiTo;

/// <summary>What the Xì Tố tests share: cards by name, a source of chance that deals chosen cards, the frames' bodies, tables.</summary>
internal static class XiToKit
{
    private const string Faces = "A23456789TJQK";
    private const string Suits = "♠♣♦♥";

    /// <summary>The client's code of a card written as "Q♦", "T♥" (ten) or "A♠": (face − 1) × 4 + suit, ♠ 0 ♣ 1 ♦ 2 ♥ 3.</summary>
    public static int C(string card)
    {
        var face = Faces.IndexOf(card[0], StringComparison.Ordinal);
        var suit = Suits.IndexOf(card[1], StringComparison.Ordinal);
        Assert.True(face >= 0 && suit >= 0 && card.Length == 2, $"'{card}' is no card");
        return face * 4 + suit;
    }

    /// <summary>Cards by name, in the order a seat gets them: "A♠ 7♣ K♠ 9♦ 8♥".</summary>
    public static int[] H(string cards) => [.. cards.Split(' ').Select(C)];

    /// <summary>The answers that make <c>Deal.Shuffle</c> deal <paramref name="seats"/>' five cards each — to the seats in ascending order.</summary>
    public static IRandomSource Dealing(params int[][] seats) => new Draws(DrawsOf(seats));

    /// <summary>The draws <see cref="Dealing"/> answers, in order: one a card dealt.</summary>
    public static int[] DrawsOf(int[][] seats)
    {
        var deck = XiToRules.Card.Deck.Select(card => card.Code).ToArray();
        var draws = new List<int>();
        var cards = seats.SelectMany(seat => seat).ToArray();
        Assert.Equal(cards.Length, cards.Distinct().Count());
        for (var i = 0; i < cards.Length; i++)
        {
            var at = Array.IndexOf(deck, cards[i], i);
            Assert.True(at >= i, $"{cards[i]} is no card of Xì Tố");
            draws.Add(at - i);
            (deck[i], deck[at]) = (deck[at], deck[i]);
        }

        return [.. draws];
    }

    /// <summary>The body of a server frame <c>[5, {…}]</c>.</summary>
    public static JsonObject Body(JsonNode frame) => Assert.IsType<JsonObject>(frame[1]);

    /// <summary>The frame as compact JSON text: what a golden frame is compared with.</summary>
    public static string Text(JsonNode frame) => frame.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    /// <summary>Every answer is exactly the one scripted, within its bound: a script that runs out or overshoots fails the test.</summary>
    private sealed class Draws(int[] draws) : IRandomSource
    {
        private int _next;

        public int NextBelow(int exclusiveUpperBound)
        {
            Assert.True(_next < draws.Length, "The deal drew more than the script holds.");
            var draw = draws[_next++];
            Assert.InRange(draw, 0, exclusiveUpperBound - 1);
            return draw;
        }
    }
}

/// <summary>The deals of Xì Tố a test plans, one after the other, each drawn as <see cref="XiToKit.Dealing"/> draws it.</summary>
internal sealed class PlannedXiToDeals : IRandomSource
{
    private readonly Queue<int> _draws = new();

    public int Left => _draws.Count;

    /// <summary>The next deal: <paramref name="hands"/>' five cards to the seats dealt in, ascending.</summary>
    public void Plan(params int[][] hands)
    {
        foreach (var draw in XiToKit.DrawsOf(hands))
        {
            _draws.Enqueue(draw);
        }
    }

    public int NextBelow(int exclusiveUpperBound)
    {
        Assert.True(_draws.Count > 0, "The deal drew more than the plan holds.");
        var draw = _draws.Dequeue();
        Assert.InRange(draw, 0, exclusiveUpperBound - 1);
        return draw;
    }
}

/// <summary>A source of chance for rounds played at random: the same seed, the same rounds.</summary>
internal sealed class SeededDraws(int seed) : IRandomSource
{
    private readonly Random _random = new(seed);

    public int NextBelow(int exclusiveUpperBound) => _random.Next(exclusiveUpperBound);
}

/// <summary>A table snapshot as the frame draws one, for the game's own snapshots: five seats, as every Xì Tố table.</summary>
internal static class XiToTables
{
    public static TableSeat Seat(long playerId, int seat, long main, long chips, bool dealt = false, bool owner = false, bool ready = false) =>
        new(playerId, seat, "player" + playerId, main, owner, "https://cdn.example/avatar/" + playerId + ".png", ready, chips, dealt);

    public static TableSnapshot Of(long stake, TablePhase phase, params TableSeat[] seats) =>
        new(stake, phase, Seats: 5, ResultMilliseconds: 7_000, seats);
}
