namespace Games.TrenDuoi.Tests;

public sealed class AutoLoseTests
{
    private sealed class Counting : IRandomSource
    {
        private int _next;

        public int NextBelow(int exclusiveMax) => _next++ % exclusiveMax;
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(100, 99, true)]
    [InlineData(20, 19, true)]
    [InlineData(20, 20, false)]
    public void Strikes_by_percent_and_roll(int percent, int roll, bool strikes) =>
        Assert.Equal(strikes, AutoLose.Strikes(percent, roll));

    [Fact]
    public void The_card_chosen_always_loses_the_guess()
    {
        var source = new Counting();
        var checkedCards = 0;
        for (var value = Card.LowestValue; value <= Card.AceValue; value++)
        {
            foreach (var direction in Enum.GetValues<Direction>())
            {
                var current = Card.OfValue(value, 0);
                if (!Paytable.CanGuess(current, direction))
                {
                    continue;
                }

                for (var i = 0; i < 200; i++)
                {
                    if (AutoLose.LosingCard(current, direction, source) is not { } card)
                    {
                        Assert.True(value is Card.AceValue or Card.LowestValue);
                        continue;
                    }

                    checkedCards++;
                    var outcome = SessionRules.Guess(new SessionState(current, 1_000, 0, false), direction, card);
                    Assert.Equal(GuessResult.Lost, outcome.Result);
                }
            }
        }

        Assert.True(checkedCards > 3_000);
    }

    [Fact]
    public void A_guess_that_cannot_lose_has_no_losing_card()
    {
        Assert.Null(AutoLose.LosingCard(Card.OfValue(14, 0), Direction.Down, new Counting()));
        Assert.Null(AutoLose.LosingCard(Card.OfValue(2, 0), Direction.Up, new Counting()));
    }
}
