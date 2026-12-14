using Games.Phom.FlatEats;
using static Games.Phom.Tests.TestCards;

namespace Games.Phom.Tests;

public sealed class RoundViewTests
{
    [Fact]
    public void Another_seat_is_a_count_its_discards_and_its_eaten_cards_never_its_hand()
    {
        // The shape is the guard: a value with no room for another seat's cards cannot carry them (CLAUDE.md rule 17).
        Assert.Equal(
            ["CardsLeft", "Discards", "Eaten", "HasLaid", "Seat"],
            typeof(OtherSeat).GetProperties().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Single(typeof(RoundView).GetProperties(), p => p.Name == nameof(RoundView.Hand));
    }

    [Fact]
    public void A_seat_sees_its_hand_arranged_and_the_others_as_the_table_sees_them()
    {
        var deal = DealOf(0, new Dictionary<int, string> { [0] = "As 2s 3s 7h 8c 9d Jc Qh Kd 5c", [1] = "Ks Kc 4h 6d 10s Js 2h 9c 5d" });
        var state = Round.Start(deal, FlatEatsRules.Rules).State.Do(0, Move.Discard(C("Kd"))).Do(1, Move.Eat);

        var first = Round.ViewOf(state, 0);
        Assert.Equal(S("As 2s 3s 7h 8c 9d Jc Qh 5c"), first.Hand);
        Assert.Equal([C("As"), C("2s"), C("3s"), C("5c"), C("7h"), C("8c"), C("9d"), C("Jc"), C("Qh")], first.Arranged);
        var other = Assert.Single(first.Others);
        Assert.Equal((1, 10, S("Kd"), false), (other.Seat, other.CardsLeft, other.Eaten, other.HasLaid));
        Assert.Empty(other.Discards);
        Assert.Equal((false, false, (MoveKind?)null), (first.MayEat, first.MayDeclareDry, first.LastMove));
        Assert.True(first.ToLay.IsEmpty && first.Sendable.IsEmpty);

        var second = Round.ViewOf(state, 1);
        Assert.Equal((MoveKind?)MoveKind.Eat, second.LastMove);
        Assert.Equal([C("Ks"), C("Kc"), C("Kd")], second.Arranged.Take(3));
        Assert.Equal(7, second.StockLeft);
    }
}
