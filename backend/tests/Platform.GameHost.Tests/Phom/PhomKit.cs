using System.Globalization;
using System.Text.Json.Nodes;
using Games.Phom;
using Platform.GameHost.Games.Phom;
using Platform.GameHost.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Phom;

/// <summary>
/// Cards as a test writes them: a face (A, 2…10, J, Q, K) and a suit letter (s ♠, c ♣, d ♦, h ♥) — "As 2s 3s", "10h Kd".
/// The wire's codes are pinned elsewhere (Games.Phom.Tests.MeldTests); this notation only makes a round readable.
/// </summary>
internal static class PhomCards
{
    public static Card C(string text)
    {
        var suit = "scdh".IndexOf(text[^1], StringComparison.Ordinal);
        var face = text[..^1] switch
        {
            "A" => Card.AceFace,
            "J" => 11,
            "Q" => 12,
            "K" => Card.KingFace,
            var number => int.Parse(number, CultureInfo.InvariantCulture),
        };
        Assert.True(suit >= 0, $"'{text}' is not a card.");
        return Card.Of(face, (Suit)suit);
    }

    public static CardSet S(string text) => CardSet.Of([.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(C)]);

    /// <summary>
    /// A deal of chosen hands and the first cards of the stock; the rest of the stock is filled with cards nobody holds,
    /// lowest code first.
    /// </summary>
    public static Deal DealOf(int firstSeat, IReadOnlyList<(int Seat, string Cards)> hands, string stockStart = "")
    {
        var seatHands = hands.Select(hand => new SeatHand(hand.Seat, S(hand.Cards))).ToList();
        var used = seatHands.Aggregate(CardSet.Empty, (all, hand) => all.Union(hand.Hand));
        var stock = stockStart.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(C).ToList();
        used = stock.Aggregate(used, (all, card) => all.With(card));
        foreach (var filler in CardSet.FullDeck.Except(used))
        {
            if (stock.Count == Deal.StockSize(hands.Count))
            {
                break;
            }

            stock.Add(filler);
        }

        return new Deal(seatHands, firstSeat, stock);
    }
}

/// <summary>The frame's source of chance as a test fixes it: the same seed deals the same cards. Never for money.</summary>
internal sealed class SeededRandom(int seed) : IRandomSource
{
    private readonly Random _random = new(seed);

    public int NextBelow(int exclusiveUpperBound) => _random.Next(exclusiveUpperBound);
}

/// <summary>
/// Phỏm of a version dealing the hands it is given — to the players dealt in, lowest player id first, the first of them to play
/// first — and a stock that starts with the cards named (<see cref="PhomCards.DealOf"/>); everything else is the game's.
/// </summary>
internal sealed class ScriptedPhom(PhomGame game, string[] hands, string stock) : ITableGame
{
    public int GameId => game.GameId;

    public TableRules Rules => game.Rules;

    public IReadOnlySet<long> RoomCommands => game.RoomCommands;

    public long HoldFor(long stake, int dealt) => game.HoldFor(stake, dealt);

    public string ParametersOf(DealRequest request) => game.ParametersOf(request);

    public ITableRound Deal(DealRequest request, IRandomSource random)
    {
        var seats = request.Seats.OrderBy(seat => seat.PlayerId).ToList();
        return game.Round(request, PhomCards.DealOf(seats[0].Seat, [.. seats.Select((seat, i) => (seat.Seat, hands[i]))], stock));
    }

    public JsonArray Snapshot(TableSnapshot table) => game.Snapshot(table);
}

/// <summary>
/// The draws that make the real <see cref="PhomGame"/> deal the hands a test names (<see cref="PhomCards.DealOf"/>): the host's own
/// source of chance planned — for a test of the whole host, which deals with the game it registers, not a scripted one. Each deal is
/// the 51 draws of <c>Deal.Shuffle</c>'s Fisher–Yates read backwards from the deck it must end on, then the draw of the seat that plays
/// first; a plan is checked at once by dealing it, so a plan that would deal anything else never reaches a table.
/// </summary>
internal sealed class PlannedPhomDeals : IRandomSource
{
    private readonly Queue<int> _draws = new();

    public int Left => _draws.Count;

    /// <summary>
    /// The next deal: <paramref name="hands"/> to the seats dealt in, ascending — the first of them plays first (a table's first round:
    /// no last winner) — and a stock that starts with <paramref name="stockStart"/>.
    /// </summary>
    public void Plan(string[] hands, string stockStart)
    {
        var seats = Enumerable.Range(0, hands.Length).ToArray();
        var wanted = PhomCards.DealOf(0, [.. seats.Select(seat => (seat, hands[seat]))], stockStart);

        // The deck Shuffle must end on: nine cards a seat, ascending; the first seat's tenth; the stock; every other card after it.
        var first = wanted.Hands[0].Hand.ToList();
        var deck = new List<Card>(first.Take(Deal.HandSize));
        foreach (var hand in wanted.Hands.Skip(1))
        {
            Assert.Equal(Deal.HandSize, hand.Hand.Count);
            deck.AddRange(hand.Hand);
        }

        Assert.Equal(Deal.HandSize + 1, first.Count);
        deck.Add(first[^1]);
        deck.AddRange(wanted.Stock);
        deck.AddRange(CardSet.FullDeck.Except(CardSet.Of([.. deck])));
        Assert.Equal(Card.DeckSize, deck.Count);

        // Fisher–Yates backwards: from the last place down, the draw is where the card that must end there stands now.
        var shuffled = Enumerable.Range(0, Card.DeckSize).Select(code => new Card(code)).ToList();
        var draws = new List<int>();
        for (var last = Card.DeckSize - 1; last > 0; last--)
        {
            var chosen = shuffled.IndexOf(deck[last]);
            draws.Add(chosen);
            (shuffled[last], shuffled[chosen]) = (shuffled[chosen], shuffled[last]);
        }

        draws.Add(0);
        var dealt = Deal.Shuffle(seats, firstSeat: null, new Replay(draws));
        Assert.Equal(wanted.Hands, dealt.Hands);
        Assert.Equal(wanted.Stock, dealt.Stock);
        Assert.Equal(0, dealt.FirstSeat);
        foreach (var draw in draws)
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

    private sealed class Replay(IEnumerable<int> draws) : IShuffleSource
    {
        private readonly Queue<int> _draws = new(draws);

        public int NextBelow(int exclusiveUpperBound) => _draws.Dequeue();
    }
}
