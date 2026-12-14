using Games.Phom;

namespace Platform.Admin.Tests;

/// <summary>
/// The admin's replay of a Phỏm round (<see cref="CardReplays"/>) plays it again under the version of its own game id
/// (<see cref="PhomVariants"/>): a record of the Hitclub and Go88 version, 2008, under its rules, one of Sunwin's, 8, under Sunwin's —
/// and a Sunwin round that played on after a lay down to one card is no round of 2008, where that lay won.
/// </summary>
public sealed class CardReplayPhomTests
{
    // Seat 1 eats three of seat 0's cards before its laying turn, draws 8♣ in it and lays all its melds down to that card: at
    // Hitclub's and Go88's tables a win that ends the round; at Sunwin's the seat throws 8♣ and the round goes on.
    private static readonly Deal ThreePlainEats = DealOf(
        0, [(0, "7s 9c Kd 2h 3c 8h 10c Qs Jh 6d"), (1, "5s 6s 9h 9d Jd Qd Ac 2d 4s")], "10h 3d 5c 8c");

    private static readonly RoundTranscript LaidDown = new RoundTranscript(ThreePlainEats)
        .With(0, Move.Discard(Card("7s")), byMachine: false)
        .With(1, Move.Eat, byMachine: false)
        .With(1, Move.Discard(Card("2d")), byMachine: false)
        .With(0, Move.Draw, byMachine: false)
        .With(0, Move.Discard(Card("9c")), byMachine: false)
        .With(1, Move.Eat, byMachine: false)
        .With(1, Move.Discard(Card("4s")), byMachine: false)
        .With(0, Move.Draw, byMachine: false)
        .With(0, Move.Discard(Card("Kd")), byMachine: false)
        .With(1, Move.Eat, byMachine: false)
        .With(1, Move.Discard(Card("Ac")), byMachine: false)
        .With(0, Move.Draw, byMachine: false)
        .With(0, Move.Discard(Card("5c")), byMachine: false)
        .With(1, Move.Draw, byMachine: false)
        .With(1, Move.Lay(Cards("5s 6s 7s 9h 9d 9c Jd Qd Kd")), byMachine: false);

    [Fact]
    public void A_round_of_each_version_plays_again_under_its_own_rules_and_sunwins_lay_down_to_one_card_is_no_round_of_2008()
    {
        // 2008: the round ends on the lay, the last step of its record.
        Assert.True(LaidDown.Replay(PhomVariants.Of(PhomVariants.RisingEatsGameId).Rules).Outcome is { Ending: RoundEnding.LaidWin });
        var rising = Assert.IsType<CardReplay>(CardReplays.Of(PhomVariants.RisingEatsGameId, RoundTranscript.Format, LaidDown.Encode(), "{}"));
        Assert.True(rising.Replayed, rising.Problem);
        Assert.Equal(15, rising.Steps.Count);
        Assert.Equal("lay", rising.Steps[^1].Kind);

        // 8: the same seat throws 8♣ after its lay, as Sunwin's rules let it.
        var thrownOn = LaidDown.With(1, Move.Discard(Card("8c")), byMachine: false).Encode();
        var sunwin = Assert.IsType<CardReplay>(CardReplays.Of(PhomVariants.FlatEatsGameId, RoundTranscript.Format, thrownOn, "{}"));
        Assert.True(sunwin.Replayed, sunwin.Problem);
        Assert.Equal("discard", sunwin.Steps[^1].Kind);

        // That record named a round of 2008: its lay won there, and nothing moves after a win; the page says so.
        var crossed = Assert.IsType<CardReplay>(CardReplays.Of(PhomVariants.RisingEatsGameId, RoundTranscript.Format, thrownOn, "{}"));
        Assert.False(crossed.Replayed);
        Assert.StartsWith("Luật không chơi lại được bản chép: Move 15, by seat 1, is refused", crossed.Problem, StringComparison.Ordinal);

        // An id no game of the card tables has is no replay at all.
        Assert.Null(CardReplays.Of(1008, RoundTranscript.Format, LaidDown.Encode(), "{}"));
    }

    // A deal of chosen hands and the first cards of the stock; the rest of the stock is the cards nobody holds, lowest code first.
    private static Deal DealOf(int firstSeat, (int Seat, string Cards)[] hands, string stockStart)
    {
        var seatHands = hands.Select(hand => new SeatHand(hand.Seat, Cards(hand.Cards))).ToList();
        var stock = stockStart.Split(' ').Select(Card).ToList();
        var used = seatHands.Aggregate(CardSet.Of([.. stock]), (all, hand) => all.Union(hand.Hand));
        stock.AddRange(CardSet.FullDeck.Except(used).Take(Deal.StockSize(hands.Length) - stock.Count));
        return new Deal(seatHands, firstSeat, stock);
    }

    private static CardSet Cards(string text) => CardSet.Of([.. text.Split(' ').Select(Card)]);

    private static Card Card(string text) => global::Games.Phom.Card.Of(
        text[..^1] switch { "A" => 1, "J" => 11, "Q" => 12, "K" => 13, var number => int.Parse(number, System.Globalization.CultureInfo.InvariantCulture) },
        (Suit)"scdh".IndexOf(text[^1], StringComparison.Ordinal));
}
