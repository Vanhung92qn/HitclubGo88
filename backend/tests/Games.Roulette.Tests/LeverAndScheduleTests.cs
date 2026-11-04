namespace Games.Roulette.Tests;

/// <summary>The admin's auto-lose lever, the fair spin and the round's schedule.</summary>
public sealed class LeverAndScheduleTests
{
    private static PlacedBet Bet(long id, int gate, long amount) => new(id, 7, gate, amount);

    [Fact]
    public void With_no_bets_every_number_is_as_good_as_another() =>
        Assert.Equal(Enumerable.Range(0, Wheel.Pockets), AutoLose.Worst([]));

    [Fact]
    public void A_bet_on_red_makes_every_number_that_is_not_red_the_worst_for_the_player()
    {
        var worst = AutoLose.Worst([Bet(1, 155, 10_000)]);
        Assert.Equal(19, worst.Count);
        Assert.All(worst, number => Assert.NotEqual(PocketColor.Red, Wheel.ColorOf(number)));
    }

    [Fact]
    public void The_worst_is_what_a_scan_with_the_rules_says_when_every_number_is_backed()
    {
        var bets = Enumerable.Range(0, Wheel.Pockets)
            .Select(number => Bet(number + 1, Gates.StraightOf(number), (number + 1) * 1_000L))
            .ToList();
        // Number 0 is backed least, so it pays least.
        Assert.Equal([0], AutoLose.Worst(bets));
        var nets = Enumerable.Range(0, Wheel.Pockets).Select(number => RoundRules.Settle(bets, number).HouseNet).ToList();
        Assert.Equal(nets.Max(), nets[0]);
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(-1, 0, false)]
    [InlineData(100, 99, true)]
    [InlineData(30, 29, true)]
    [InlineData(30, 30, false)]
    public void The_percentage_strikes_below_it(int percent, int roll, bool strikes) =>
        Assert.Equal(strikes, AutoLose.Strikes(percent, roll));

    [Fact]
    public void A_spin_asks_the_source_for_one_of_37()
    {
        Assert.Equal(36, Wheel.Spin(new ScriptedSource(36)));
        Assert.Equal(0, Wheel.Spin(new ScriptedSource(0)));
    }

    [Fact]
    public void The_cryptographic_source_lands_on_every_pocket_about_as_often()
    {
        var source = new CryptoRandomSource();
        var counts = new int[Wheel.Pockets];
        const int Spins = 370_000;
        for (var i = 0; i < Spins; i++)
        {
            counts[Wheel.Spin(source)]++;
        }

        // Chi-square with 36 degrees of freedom: above 90 has a probability under 1 in a million.
        var expected = Spins / (double)Wheel.Pockets;
        var chiSquare = counts.Sum(count => (count - expected) * (count - expected) / expected);
        Assert.True(chiSquare < 90, $"chi-square {chiSquare}");
    }

    [Fact]
    public void The_approved_round_lasts_72_seconds_in_four_phases()
    {
        var opens = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
        var times = RoundSchedule.Approved.TimesFrom(opens);
        Assert.Equal(opens.AddSeconds(5), times.Betting);
        Assert.Equal(opens.AddSeconds(40), times.Closes);
        Assert.Equal(opens.AddSeconds(43), times.Settles);
        Assert.Equal(opens.AddSeconds(72), times.Ends);

        Assert.Equal(new PhaseWindow(RoulettePhase.Start, opens, times.Betting), times.PhaseAt(opens));
        Assert.Equal(RoulettePhase.Betting, times.PhaseAt(times.Betting).Phase);
        Assert.Equal(RoulettePhase.EndBetting, times.PhaseAt(times.Closes).Phase);
        Assert.Equal(new PhaseWindow(RoulettePhase.Finish, times.Settles, times.Ends), times.PhaseAt(times.Settles));
        Assert.Equal(RoulettePhase.Finish, times.PhaseAt(times.Ends.AddSeconds(5)).Phase);
    }

    [Fact]
    public void The_client_is_never_told_a_phase_it_has_no_state_for() =>
        Assert.DoesNotContain(3, Enum.GetValues<RoulettePhase>().Select(phase => (int)phase));

    [Fact]
    public void The_finish_lasts_the_clients_longest_show_without_the_wealth_god()
    {
        // TIME_FINISH (Config3959.ts:191-214): ball 15 + the winner's pause 3 + zoom 0.25 + stamp 1.5 + fade 0.25 + chips 1 + 1
        // + toast 4 + hide 2 = 28 s; FinishState3959.ts:127 runs it whole only from 25.75 s up.
        Assert.True(RoundSchedule.Approved.Finish >= TimeSpan.FromSeconds(28));
    }

    /// <summary>A popped round's gold lies on its number alone.</summary>
    [Fact]
    public void The_wealth_god_of_a_popped_round_is_on_its_number()
    {
        Assert.Equal([17], WealthGod.Numbers(17, popped: true, new CryptoRandomSource()));
    }

    /// <summary>For show, on about a tenth of the rounds: one to three distinct numbers, never the one the ball lands on, or the jackpot would be seen to pop.</summary>
    [Fact]
    public void The_wealth_god_for_show_comes_to_a_tenth_of_the_rounds_and_never_lays_its_gold_on_the_ball()
    {
        var random = new CryptoRandomSource();
        var came = 0;
        const int Rounds = 20_000;
        for (var i = 0; i < Rounds; i++)
        {
            var number = i % Wheel.Pockets;
            var numbers = WealthGod.Numbers(number, popped: false, random);
            if (numbers.Count == 0)
            {
                continue;
            }

            came++;
            Assert.InRange(numbers.Count, 1, WealthGod.MostNumbers);
            Assert.DoesNotContain(number, numbers);
            Assert.Equal(numbers.Count, numbers.Distinct().Count());
            Assert.All(numbers, drawn => Assert.True(Wheel.IsNumber(drawn)));
        }

        Assert.InRange(came, Rounds / 10 * 0.85, Rounds / 10 * 1.15);
    }
}
