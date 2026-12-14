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
