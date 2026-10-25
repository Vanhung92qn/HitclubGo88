using static Games.Lieng.Tests.TestCards;

namespace Games.Lieng.Tests;

public sealed class CardTests
{
    [Fact]
    public void Codes_are_the_clients()
    {
        // MauBinh_CardLib.ts:46-52: S = code % 4 + 1, N = floor(code / 4) + 1.
        Assert.Equal(0, C("A♠").Code);
        Assert.Equal(4, C("2♠").Code);
        Assert.Equal(2, C("A♦").Code);
        Assert.Equal(51, C("K♥").Code);
        Assert.Equal(Suit.Clubs, new Card(37).Suit);
        Assert.Equal(10, new Card(37).Face);
    }

    [Theory]
    [InlineData("A♣", 1)]
    [InlineData("2♣", 2)]
    [InlineData("9♣", 9)]
    [InlineData("10♣", 0)]
    [InlineData("J♣", 0)]
    [InlineData("K♣", 0)]
    public void Points_are_the_rule_sheets(string card, int points) => Assert.Equal(points, C(card).Points);

    [Fact]
    public void A_card_is_stronger_by_its_suit_first_then_its_rank()
    {
        // ♦ > ♥ > ♣ > ♠ — whatever the ranks.
        Assert.True(C("2♦") > C("A♥"));
        Assert.True(C("2♥") > C("A♣"));
        Assert.True(C("2♣") > C("A♠"));

        // One suit: A > K > … > 2.
        Assert.True(C("A♠") > C("K♠"));
        Assert.True(C("3♠") > C("2♠"));
    }

    [Fact]
    public void Two_different_cards_are_never_equal()
    {
        for (var a = 0; a < Card.DeckSize; a++)
        {
            for (var b = 0; b < Card.DeckSize; b++)
            {
                Assert.Equal(a == b, new Card(a).CompareTo(new Card(b)) == 0);
            }
        }
    }

    [Fact]
    public void A_code_outside_the_deck_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Card(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Card(52));
        Assert.Throws<ArgumentOutOfRangeException>(() => Card.Of(14, Suit.Spades));
    }
}
