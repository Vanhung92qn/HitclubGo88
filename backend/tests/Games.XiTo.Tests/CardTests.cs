using static Games.XiTo.Tests.TestCards;

namespace Games.XiTo.Tests;

public sealed class CardTests
{
    [Fact]
    public void The_deck_is_the_32_cards_from_seven_to_ace_in_the_clients_codes()
    {
        Assert.Equal(Card.DeckSize, Card.Deck.Length);
        Assert.Equal([0, 1, 2, 3, .. Enumerable.Range(24, 28)], Card.Deck.Select(c => c.Code));
        Assert.Equal(Card.DeckSize, Card.Deck.Distinct().Count());

        // The client's encoding (MauBinh_CardLib.ts:46-52): code = (face − 1) × 4 + suit, ♠ 0 ♣ 1 ♦ 2 ♥ 3.
        Assert.Equal(0, C("A♠").Code);
        Assert.Equal(3, C("A♥").Code);
        Assert.Equal(24, C("7♠").Code);
        Assert.Equal(38, C("10♦").Code);
        Assert.Equal(51, C("K♥").Code);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(4)]
    [InlineData(23)]
    [InlineData(52)]
    public void A_code_of_a_two_to_a_six_or_off_the_deck_is_no_card(int code)
    {
        Assert.False(Card.IsOfDeck(code));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Card(code));
    }

    [Fact]
    public void A_card_ranks_by_its_face_first_then_by_spades_hearts_diamonds_clubs()
    {
        // "quân bài cao nhất là quân A và thấp nhất sẽ là quân 7"; "Về phần chất sẽ từ ♠ > ♥ > ♦ > ♣" (lc_xito.png).
        Assert.True(C("A♣") > C("K♠"));
        Assert.True(C("8♣") > C("7♠"));
        Assert.True(C("9♠") > C("9♥"));
        Assert.True(C("9♥") > C("9♦"));
        Assert.True(C("9♦") > C("9♣"));
        var ordered = Card.Deck.Order().ToArray();
        Assert.Equal(C("7♣"), ordered[0]);
        Assert.Equal(C("A♠"), ordered[^1]);
    }
}
