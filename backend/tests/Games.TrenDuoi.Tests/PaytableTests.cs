namespace Games.TrenDuoi.Tests;

public sealed class PaytableTests
{
    [Fact]
    public void The_rules_image_nine_of_spades_pays_its_numbers()
    {
        var nine = Card.OfValue(9, 0);

        Assert.Equal(2_350, Paytable.Paid(1_000, nine, Direction.Up));
        Assert.Equal(1_679, Paytable.Paid(1_000, nine, Direction.Down));
    }

    [Fact]
    public void Every_value_has_the_factor_of_its_winning_values()
    {
        for (var value = Card.LowestValue; value <= Card.AceValue; value++)
        {
            var card = Card.OfValue(value, 0);
            var above = Card.AceValue - value;
            var below = value - Card.LowestValue;

            Assert.Equal(above == 0 ? 0 : 117_540 / above, Paytable.Factor(card, Direction.Up));
            Assert.Equal(below == 0 ? 0 : 117_540 / below, Paytable.Factor(card, Direction.Down));
            Assert.Equal(12, above + below);
        }
    }

    [Fact]
    public void An_ace_cannot_go_up_and_a_two_cannot_go_down()
    {
        Assert.False(Paytable.CanGuess(Card.OfValue(14, 2), Direction.Up));
        Assert.True(Paytable.CanGuess(Card.OfValue(14, 2), Direction.Down));
        Assert.False(Paytable.CanGuess(Card.OfValue(2, 2), Direction.Down));
        Assert.True(Paytable.CanGuess(Card.OfValue(2, 2), Direction.Up));
        Assert.Equal(0, Paytable.Paid(1_000, Card.OfValue(14, 2), Direction.Up));
    }

    [Fact]
    public void A_guess_that_cannot_lose_pays_less_than_it_holds()
    {
        Assert.Equal(979, Paytable.Paid(1_000, Card.OfValue(14, 0), Direction.Down));
        Assert.Equal(979, Paytable.Paid(1_000, Card.OfValue(2, 0), Direction.Up));
    }

    [Fact]
    public void The_largest_amount_the_game_holds_does_not_overflow()
    {
        Assert.Equal(11_754_000_000_000L, Paytable.Paid(1_000_000_000_000L, Card.OfValue(13, 0), Direction.Up));
    }
}
