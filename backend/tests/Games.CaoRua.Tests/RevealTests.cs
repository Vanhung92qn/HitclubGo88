using static Games.CaoRua.Tests.TestCards;

namespace Games.CaoRua.Tests;

/// <summary>Turning cards over (HOP-DONG-CAO-RUA.md §7.2): only a seat's own cards; only what is new is turned and told.</summary>
public sealed class RevealTests
{
    private static RoundState Started() =>
        Round.Start(DealOf(new Dictionary<int, string> { [0] = "Jh Qh Kh", [4] = "9s 9c 9d" }));

    [Fact]
    public void A_card_of_ones_own_is_turned_over()
    {
        var result = Round.Reveal(Started(), 4, [C("9c").Code]);
        Assert.Null(result.Refusal);
        Assert.Equal([C("9c")], result.Turned);
        Assert.Equal([C("9c")], result.State.RevealedOf(4));
        Assert.Empty(result.State.RevealedOf(0));
    }

    [Fact]
    public void Turning_all_three_after_one_turns_the_two_others_in_the_order_named_and_twice_named_once()
    {
        var first = Round.Reveal(Started(), 0, [C("Qh").Code]).State;
        var result = Round.Reveal(first, 0, [C("Kh").Code, C("Qh").Code, C("Jh").Code, C("Kh").Code]);
        Assert.Null(result.Refusal);
        Assert.Equal([C("Kh"), C("Jh")], result.Turned);
        Assert.Equal([C("Qh"), C("Kh"), C("Jh")], result.State.RevealedOf(0));
    }

    [Fact]
    public void Nothing_new_turns_nothing_and_is_no_refusal()
    {
        var all = Round.Reveal(Started(), 4, [.. H("9s 9c 9d").Select(card => card.Code)]).State;
        var again = Round.Reveal(all, 4, [.. H("9d 9s 9c").Select(card => card.Code)]);
        Assert.Null(again.Refusal);
        Assert.Empty(again.Turned);
        Assert.Same(all, again.State);

        var empty = Round.Reveal(all, 4, []);
        Assert.Null(empty.Refusal);
        Assert.Empty(empty.Turned);
    }

    [Theory]
    [InlineData(4, "9s Jh")]
    [InlineData(4, "Ah")]
    public void A_card_that_is_not_the_seats_turns_nothing_at_all(int seat, string cards)
    {
        var state = Started();
        var result = Round.Reveal(state, seat, [.. H(cards).Select(card => card.Code)]);
        Assert.Equal(RevealRefusal.NotInHand, result.Refusal);
        Assert.Empty(result.Turned);
        Assert.Same(state, result.State);
        Assert.Equal(RevealRefusal.NotInHand, Round.Reveal(state, seat, [52]).Refusal);
        Assert.Equal(RevealRefusal.NotInHand, Round.Reveal(state, seat, [-1]).Refusal);
    }

    [Fact]
    public void A_seat_not_dealt_in_turns_nothing()
    {
        Assert.Equal(RevealRefusal.NotDealt, Round.Reveal(Started(), 3, [C("9s").Code]).Refusal);
    }

    [Fact]
    public void Every_card_is_turned_over_only_when_every_seat_has_turned_its_three()
    {
        var state = Round.Reveal(Started(), 0, [.. H("Jh Qh Kh").Select(card => card.Code)]).State;
        Assert.False(state.AllRevealed);
        state = Round.Reveal(state, 4, [.. H("9s 9c").Select(card => card.Code)]).State;
        Assert.False(state.AllRevealed);
        state = Round.Reveal(state, 4, [C("9d").Code]).State;
        Assert.True(state.AllRevealed);
    }
}
