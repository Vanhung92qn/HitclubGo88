using Games.TrenDuoi;
using Platform.Core.Time;
using Platform.GameHost.Games.Slots.Bots;
using Platform.GameHost.Games.TrenDuoi.Bots;

namespace Platform.GameHost.Tests.TrenDuoi;

/// <summary>
/// The owner's numbers for Trên Dưới's bots (docs/THIET-KE-TREN-DUOI.md §16): each jackpot grows 3% of its seed a day by the share
/// its sessions give it; a bot never guesses what the card does not allow, never stops before its first guess, and aims at one to
/// six guesses and 1.5 to 4 times its stake.
/// </summary>
public sealed class TrenDuoiBotPlanTests
{
    private static readonly long PeakSeconds = SlotBotPlan.PeakSecondsADay(BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).TimeZone);

    [Theory]
    [InlineData(1_000, 20_000)]
    [InlineData(10_000, 200_000)]
    [InlineData(50_000, 1_000_000)]
    [InlineData(100_000, 2_000_000)]
    [InlineData(500_000, 10_000_000)]
    public void Each_jackpot_grows_three_percent_of_its_seed_a_day(long stake, long seed)
    {
        var pool = TrenDuoiBotPlan.For(stake, seed, 100, PeakSeconds);

        // Some 60 sessions a day, every quarter of an hour or so at the peak; together they put 3% of the seed in.
        var sessions = PeakSeconds / pool.PeakEvery.TotalSeconds;
        Assert.InRange(sessions, 59.9, 60.1);
        Assert.InRange(sessions * SessionRules.Contribution(stake, 100), seed * 0.0299, seed * 0.0301);
        Assert.InRange(pool.PeakEvery, TimeSpan.FromMinutes(14), TimeSpan.FromMinutes(17));
    }

    [Fact]
    public void A_stake_whose_session_puts_nothing_in_its_jackpot_or_that_would_need_a_session_every_few_seconds_is_refused()
    {
        Assert.Throws<InvalidOperationException>(() => TrenDuoiBotPlan.For(1_000, 20_000, 0, PeakSeconds));
        Assert.Throws<InvalidOperationException>(() => TrenDuoiBotPlan.For(1_000, 20_000_000_000, 100, PeakSeconds));
        Assert.Throws<ArgumentException>(() => TrenDuoiBotPlan.For(2_000, 20_000, 100, PeakSeconds));
    }

    [Fact]
    public void A_bot_never_guesses_what_the_card_does_not_allow_and_mostly_the_side_more_values_win()
    {
        var random = new Seeded(11);
        for (var code = 0; code < Card.Kinds; code++)
        {
            var card = new Card(code);
            var favoured = 0;
            for (var i = 0; i < 200; i++)
            {
                var direction = TrenDuoiBotPlan.Choose(card, random);
                Assert.True(Paytable.CanGuess(card, direction));
                favoured += Paytable.WinningValues(card, direction) >= Paytable.WinningValues(card, direction == Direction.Up ? Direction.Down : Direction.Up) ? 1 : 0;
            }

            Assert.True(favoured >= 140, $"{card}: {favoured} of 200 on the side more values win");
        }
    }

    [Fact]
    public void Goals_are_one_to_six_guesses_and_one_and_a_half_to_four_stakes_and_a_bot_never_stops_before_its_first_guess()
    {
        var random = new Seeded(5);
        for (var i = 0; i < 2_000; i++)
        {
            var goal = TrenDuoiBotPlan.Goal(10_000, random);
            Assert.InRange(goal.MostGuesses, 1, 6);
            Assert.InRange(goal.StopAt, 15_000, 40_000);
            Assert.False(TrenDuoiBotPlan.Stops(0, long.MaxValue, goal));
            Assert.True(TrenDuoiBotPlan.Stops(goal.MostGuesses, 0, goal));
            Assert.True(TrenDuoiBotPlan.Stops(1, goal.StopAt, goal));
        }
    }

    private sealed class Seeded(int seed) : IRandomSource
    {
        private readonly Random _random = new(seed);

        public int NextBelow(int exclusiveMax) => _random.Next(exclusiveMax);
    }
}
