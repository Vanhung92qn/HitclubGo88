using Games.Plinko;

namespace Games.Plinko.Tests;

/// <summary>One spin: what it costs, what its balls pay, when the bar earns a wheel, and what the levers do.</summary>
public sealed class PlinkoSpinTests
{
    [Fact]
    public void A_spin_bets_its_level_on_every_ball()
    {
        // The tutorial's first card (tutorialStep1.png): "Chọn Số Bi và Tiền Cược cho 1 Bi".
        Assert.Equal(6_000, PlinkoGame.TotalBet(100, 60));
        Assert.Equal(100_000, PlinkoGame.TotalBet(10_000, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlinkoGame.TotalBet(200, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlinkoGame.TotalBet(100, 20));
    }

    [Fact]
    public void A_spin_pays_the_bins_its_balls_fell_in()
    {
        var spin = PlinkoRules.Spin(new FixedRandom(0), 1_000, 10, new SpinLevers([0, 1, 2, 3, 4, 5, 6, 7, 1, 1], 0));
        Assert.Equal(OutcomeSource.Forced, spin.Source);
        Assert.Equal<long[]>([0, 200, 500, 2_000, 6_000, 25_000, 150_000, 1_000_000, 200, 200], [.. spin.Falls.Select(fall => fall.Pay)]);
        Assert.Equal(1_184_100, spin.BallsPaid);
        Assert.Equal(10_000, spin.TotalBet);
    }

    [Fact]
    public void An_order_that_does_not_fit_the_spin_is_refused()
    {
        // Nothing is drawn from a half-matching order: the operator meant another spin (CLAUDE.md rule 16).
        Assert.Throws<ArgumentException>(() => PlinkoRules.Spin(new FixedRandom(0), 1_000, 10, new SpinLevers([0, 1, 2], 0)));
        Assert.Throws<ArgumentException>(() => PlinkoRules.Spin(new FixedRandom(0), 1_000, 10, new SpinLevers([.. Enumerable.Repeat(9, 10)], 0)));
    }

    [Fact]
    public void The_bar_earns_the_wheel_only_once_enough_balls_land_in_the_middle()
    {
        var short_ = LuckyWheel.BarThreshold(10) - 1;
        var oneShort = PlinkoRules.Spin(new FixedRandom(0), 1_000, 10, new SpinLevers(Middle(short_, 10), 0));
        Assert.Null(oneShort.Wheel);
        Assert.Equal(0, oneShort.WheelPay);

        var enough = PlinkoRules.Spin(new FixedRandom(0), 1_000, 10, new SpinLevers(Middle(short_ + 1, 10), 0));
        Assert.NotNull(enough.Wheel);
    }

    [Fact]
    public void Only_the_bonus_slice_opens_the_mini_game()
    {
        // The main wheel's last slice is BONUS, so a roll on its weight alone lands there.
        var weights = LuckyWheel.MainGame.Sum(slice => slice.Weight);
        var onBonus = new ScriptedSource([.. Enumerable.Repeat(0, 10), weights - 1, .. Enumerable.Repeat(0, 200)]);
        var spin = PlinkoRules.Spin(onBonus, 1_000, 10, new SpinLevers(Middle(10, 10), 0));
        Assert.Equal(LuckyWheel.BonusBp, spin.Wheel!.Value.PayBp);
        Assert.Equal(0, spin.WheelPay);
        Assert.NotNull(spin.MiniGame);
    }

    [Fact]
    public void An_auto_lost_spin_gives_back_less_than_it_cost_and_takes_no_wheel()
    {
        // Every spin auto-lost: its balls come only from the middle bin and the 0.2x pair, and no bar earns a wheel.
        var random = new SeededSource(3);
        long bet = 0;
        long paid = 0;
        for (var spin = 0; spin < 20_000; spin++)
        {
            var played = PlinkoRules.Spin(random, 1_000, 30, new SpinLevers(null, PayRates.Scale));
            Assert.Equal(OutcomeSource.AutoLost, played.Source);
            Assert.Null(played.Wheel);
            Assert.Null(played.MiniGame);
            Assert.All(played.Falls, fall => Assert.InRange(fall.Step, 0, 1));
            Assert.True(played.Paid < played.TotalBet, "An auto-lost spin gave back what it cost or more.");
            bet += played.TotalBet;
            paid += played.Paid;
        }

        // Only the 0.2x pair pays, and it takes 62 % of these balls: about 12 % back.
        Assert.InRange(paid / (double)bet, 0.11, 0.13);
    }

    [Fact]
    public void A_spin_without_the_lever_is_drawn()
    {
        var spin = PlinkoRules.Spin(new SeededSource(5), 1_000, 30, SpinLevers.None);
        Assert.Equal(OutcomeSource.Drawn, spin.Source);
        Assert.Equal(30, spin.Falls.Count);
    }

    [Fact]
    public void Every_ball_carries_a_multiplier_the_subscribe_frame_listed()
    {
        // 🔴 A bn outside aBn makes the client drop the ball without counting it, and the round never ends
        // (PlinkoCommon.ts:229-263 returns null, PlinkoController.ts:488 skips it).
        var random = new SeededSource(9);
        for (var spin = 0; spin < 5_000; spin++)
        {
            var played = PlinkoRules.Spin(random, 500, 30, SpinLevers.None);
            Assert.All(played.Falls, fall => Assert.Contains(Board.MultiplierOf(fall.Step), Board.Multipliers));
        }
    }

    [Fact]
    public void A_try_at_the_meter_wins_as_often_as_the_meter_shows()
    {
        // faqThuVanMay.png: the chance is the percentage itself.
        var random = new SeededSource(13);
        var won = 0;
        const int Tries = 200_000;
        var at = Meter.Total / 4;
        for (var attempt = 0; attempt < Tries; attempt++)
        {
            won += Meter.Try(random, at) ? 1 : 0;
        }

        Assert.InRange(won / (double)Tries, 0.245, 0.255);
        Assert.False(Meter.CanTry((Meter.Total / 100) - 1));
        Assert.True(Meter.CanTry(Meter.Total / 100));
        Assert.Equal(Meter.Total, Meter.Add(Meter.Total - 1, 10_000));
    }

    private static int[] Middle(int middle, int balls) => [.. Enumerable.Repeat(Board.Middle, middle), .. Enumerable.Repeat(1, balls - middle)];
}
