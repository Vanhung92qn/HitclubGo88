namespace Games.TrenDuoi.Tests;

public sealed class SessionRulesTests
{
    /// <summary>A pseudo-random source: tests reproduce their runs, money never uses it (src has only the cryptographic one).</summary>
    private sealed class Seeded(int seed) : IRandomSource
    {
#pragma warning disable CA5394 // Only to make a test reproducible.
        private readonly Random _random = new(seed);

        public int NextBelow(int exclusiveMax) => _random.Next(exclusiveMax);
#pragma warning restore CA5394
    }

    [Fact]
    public void Every_current_value_against_every_next_value_in_both_directions()
    {
        var cases = 0;
        for (var current = Card.LowestValue; current <= Card.AceValue; current++)
        {
            for (var next = Card.LowestValue; next <= Card.AceValue; next++)
            {
                foreach (var direction in Enum.GetValues<Direction>())
                {
                    var from = Card.OfValue(current, 1);
                    if (!Paytable.CanGuess(from, direction))
                    {
                        Assert.Throws<ArgumentException>(() => SessionRules.Guess(new SessionState(from, 1_000, 0, false), direction, Card.OfValue(next, 2)));
                        continue;
                    }

                    var outcome = SessionRules.Guess(new SessionState(from, 10_000, 0, false), direction, Card.OfValue(next, 2));
                    cases++;
                    var expected = next == current
                        ? GuessResult.Tied
                        : (next > current) == (direction == Direction.Up) ? GuessResult.Won : GuessResult.Lost;
                    Assert.Equal(expected, outcome.Result);
                    Assert.Equal(next, outcome.Card.Value);
                    Assert.Equal(
                        expected switch
                        {
                            GuessResult.Tied => 10_000,
                            GuessResult.Lost => 0,
                            _ => Paytable.Paid(10_000, from, direction),
                        },
                        outcome.Credit);
                }
            }
        }

        // 13 × 13 × 2, less the 13 next values of "up on an ace" and of "down on a two".
        Assert.Equal((13 * 13 * 2) - 26, cases);
    }

    [Fact]
    public void A_first_ace_counts_as_the_clients_lamps_do()
    {
        Assert.Equal(1, SessionRules.Open(1_000, Card.OfValue(14, 0)).Aces);
        Assert.Equal(0, SessionRules.Open(1_000, Card.OfValue(13, 0)).Aces);
    }

    [Theory]
    [InlineData(999)]
    [InlineData(2_000)]
    [InlineData(0)]
    public void Only_the_clients_chips_open_a_session(long stake) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => SessionRules.Open(stake, Card.OfValue(9, 0)));

    [Fact]
    public void The_third_ace_hits_once()
    {
        var state = new SessionState(Card.OfValue(9, 0), 1_000, 2, false);
        var third = SessionRules.Guess(state, Direction.Up, Card.OfValue(14, 1));
        Assert.True(third.HitJackpot);
        Assert.Equal(3, third.Aces);

        var fourth = SessionRules.Guess(new SessionState(Card.OfValue(9, 0), 1_000, 3, true), Direction.Up, Card.OfValue(14, 1));
        Assert.False(fourth.HitJackpot);
        Assert.Equal(4, fourth.Aces);
    }

    [Fact]
    public void A_tied_ace_counts_and_can_hit()
    {
        var tied = SessionRules.Guess(new SessionState(Card.OfValue(14, 0), 1_000, 2, false), Direction.Down, Card.OfValue(14, 1));

        Assert.Equal(GuessResult.Tied, tied.Result);
        Assert.Equal(1_000, tied.Credit);
        Assert.True(tied.HitJackpot);
    }

    [Fact]
    public void An_ace_that_loses_is_not_collected()
    {
        var lost = SessionRules.Guess(new SessionState(Card.OfValue(9, 0), 1_000, 2, false), Direction.Down, Card.OfValue(14, 1));

        Assert.Equal(GuessResult.Lost, lost.Result);
        Assert.Equal(2, lost.Aces);
        Assert.False(lost.HitJackpot);
        Assert.Equal(0, lost.Credit);
    }

    [Fact]
    public void The_game_guesses_only_what_can_be_guessed()
    {
        var source = new Seeded(1);
        var up = 0;
        var down = 0;
        for (var i = 0; i < 100_000; i++)
        {
            Assert.Equal(Direction.Down, SessionRules.AutoDirection(Card.OfValue(14, i % 4), source));
            Assert.Equal(Direction.Up, SessionRules.AutoDirection(Card.OfValue(2, i % 4), source));
            if (SessionRules.AutoDirection(Card.OfValue(9, i % 4), source) == Direction.Up)
            {
                up++;
            }
            else
            {
                down++;
            }
        }

        // Both, about as often: within 1 % of a coin's 50,000 (more than five standard deviations).
        Assert.InRange(up, 49_000, 51_000);
        Assert.Equal(100_000, up + down);
    }

    [Fact]
    public void The_ceiling_is_what_a_guess_could_pay()
    {
        var nine = Card.OfValue(9, 0);

        Assert.False(SessionRules.AtCeiling(1_000, nine, 2_350));
        Assert.True(SessionRules.AtCeiling(1_000, nine, 2_349));
    }

    [Fact]
    public void A_jackpot_share_is_floored()
    {
        Assert.Equal(10, SessionRules.Contribution(1_000, 100));
        Assert.Equal(5_000, SessionRules.Contribution(500_000, 100));
        Assert.Equal(0, SessionRules.Contribution(1_000, 9));
    }

    /// <summary>
    /// A hundred thousand sessions of each shape: every step's credit is what the table says, nothing is lost or made up on
    /// the way, and what comes back matches the design's table (docs/THIET-KE-TREN-DUOI.md §2).
    /// </summary>
    [Theory]
    [InlineData(1, 0.0)]
    [InlineData(3, 1.0 / 840)]
    [InlineData(6, 1.0 / 243)]
    public void Sessions_return_what_the_design_says(int guesses, double expectedJackpots)
    {
        // Whatever the card and the guess: 1/13 of the time a tie (holds), n/13 a win paying 0.9795 × 12/n.
        var expectedReturn = Math.Pow((1.0 / 13) + (0.9795 * 12 / 13), guesses);
        const int sessions = 100_000;
        var source = new Seeded(guesses);
        long staked = 0;
        long returned = 0;
        var jackpots = 0;
        for (var i = 0; i < sessions; i++)
        {
            var state = SessionRules.Open(1_000, Card.Draw(source));
            staked += state.Credit;
            var over = false;
            for (var guess = 0; guess < guesses && !over; guess++)
            {
                // The guess a player reads the table for: the side with more cards.
                var direction = Paytable.WinningValues(state.Current, Direction.Up) >= Paytable.WinningValues(state.Current, Direction.Down)
                    ? Direction.Up
                    : Direction.Down;
                var before = state.Credit;
                var outcome = SessionRules.Guess(state, direction, Card.Draw(source));
                switch (outcome.Result)
                {
                    case GuessResult.Lost:
                        Assert.Equal(0, outcome.Credit);
                        over = true;
                        break;
                    case GuessResult.Tied:
                        Assert.Equal(before, outcome.Credit);
                        break;
                    default:
                        Assert.Equal(before * Paytable.Factor(state.Current, direction) / Paytable.FactorScale, outcome.Credit);
                        break;
                }

                jackpots += outcome.HitJackpot ? 1 : 0;
                state = new SessionState(outcome.Card, outcome.Credit, outcome.Aces, state.JackpotWon || outcome.HitJackpot);
            }

            returned += state.Credit;
            Assert.InRange(state.Credit, 0, 9_007_199_254_740_991);
        }

        // A long session's return has a long tail: the margin grows with its guesses.
        Assert.InRange((double)returned / staked, expectedReturn - (0.005 * guesses), expectedReturn + (0.005 * guesses));
        Assert.InRange((double)jackpots / sessions, expectedJackpots * 0.7, (expectedJackpots * 1.3) + 0.0001);
    }

    [Fact]
    public void Draws_cover_the_deck_evenly()
    {
        var source = new Seeded(7);
        var counts = new int[Card.Kinds];
        for (var i = 0; i < 520_000; i++)
        {
            counts[Card.Draw(source).Code]++;
        }

        Assert.All(counts, count => Assert.InRange(count, 9_500, 10_500));
    }
}
