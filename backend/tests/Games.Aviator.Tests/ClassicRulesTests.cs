using Games.Aviator.Classic;

namespace Games.Aviator.Tests;

/// <summary>Classic's rules (the gen-B clients' plain plane): its curve is the client's own to ×2,000, its schedule, ordinary rounds held at ×900, its jackpot.</summary>
public sealed class ClassicRulesTests
{
    /// <summary>
    /// The rate is floor(100 · calHeSo(ms)), the client's own function (Go88's T651/AviatorController.ts:645-647) run in Node over every
    /// millisecond of the flight. The points inside the flight are where that value sits just under a whole number, the nearest one in
    /// each tenth of the flight that has one: a speed off by one ten-millionth (0.0600001) crosses it. Then the flight's start, 10 s,
    /// and the last millisecond before the cap and the cap.
    /// </summary>
    [Theory]
    [InlineData(0, 100)]
    [InlineData(8_143, 162)]
    [InlineData(10_000, 182)]
    [InlineData(20_494, 341)]
    [InlineData(25_398, 458)]
    [InlineData(33_358, 739)]
    [InlineData(45_289, 1_513)]
    [InlineData(52_779, 2_372)]
    [InlineData(59_189, 3_485)]
    [InlineData(66_716, 5_475)]
    [InlineData(70_212, 6_753)]
    [InlineData(76_752, 9_999)]
    [InlineData(76_753, 10_000)]
    // Past ×100, where Sun Phung's cap would stop it (contract §15 question 3): ×900, ×1,000, the jackpot's floor, the cap.
    [InlineData(113_373, 89_998)]
    [InlineData(113_374, 90_004)]
    [InlineData(115_129, 99_998)]
    [InlineData(115_130, 100_004)]
    [InlineData(118_130, 119_727)]
    [InlineData(126_681, 199_991)]
    [InlineData(126_682, 200_000)]
    public void The_rate_is_the_gen_b_clients_calHeSo_rounded_down(long ms, int rate) => Assert.Equal(rate, ClassicRules.Curve.AtMs(ms));

    [Fact]
    public void It_reaches_its_cap_of_two_thousand_at_126_682_ms_and_finds_the_first_moment_of_every_rate()
    {
        Assert.Equal(RateCurve.Ceiling, ClassicRules.Curve.Cap);
        Assert.Equal(126_682, ClassicRules.Curve.FullFlightMs);
        Assert.Equal(200_000, ClassicRules.Curve.AtMs(10_000_000));
        for (var rate = RateCurve.Least; rate <= ClassicRules.Curve.Cap; rate++)
        {
            var ms = ClassicRules.Curve.MsOf(rate);
            Assert.True(ClassicRules.Curve.AtMs(ms) >= rate, $"{rate}: reached late at {ms}");
            Assert.True(ms == 0 || ClassicRules.Curve.AtMs(ms - 1) < rate, $"{rate}: reached before {ms}");
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => ClassicRules.Curve.MsOf(RateCurve.Ceiling + 1));
    }

    /// <summary>The lead's question 5 (contract §3): betting 8 s, take-off 1 s, 1 s from the crash to the end, 3 s of rest; 4 s more after a pop.</summary>
    [Fact]
    public void Its_schedule_is_the_leads()
    {
        var schedule = ClassicRules.Version.Schedule;
        Assert.Equal(
            (TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)),
            (schedule.Betting, schedule.TakeOff, schedule.CrashToEnd, schedule.Rest));
        Assert.Equal(TimeSpan.FromSeconds(4), ClassicRules.Version.Jackpot!.Rest);
    }

    /// <summary>
    /// An ordinary round flies at most ×900 (the lead's question 2 (i)): a draw above crashes there, one below as drawn. ×900 run on for the
    /// client's second without a frame (×1.0618) stays under ×1,000, where the client lights the jackpot.
    /// </summary>
    [Theory]
    [InlineData(100, 100)]
    [InlineData(89_999, 89_999)]
    [InlineData(90_000, 90_000)]
    [InlineData(90_001, 90_000)]
    [InlineData(200_000, 90_000)]
    public void An_ordinary_round_is_held_at_nine_hundred(int drawn, int crash)
    {
        Assert.Equal(crash, ClassicRules.Version.OrdinaryCrash(drawn));
        Assert.True(ClassicRules.OrdinaryCeiling * Math.Exp(0.06) < ClassicJackpotFlight.JackpotRate);
    }

    /// <summary>
    /// A popping round crashes at what was drawn — never held at ×900 — or at the floor, ×1,197.27: the rate 3 s after the plane reaches
    /// ×1,000 (115,130 ms, contract §15 question 3), whatever its seed. Its open bets lose (the lead's question 4).
    /// </summary>
    [Theory]
    [InlineData(100, 119_727)]
    [InlineData(90_000, 119_727)]
    [InlineData(119_727, 119_727)]
    [InlineData(119_728, 119_728)]
    [InlineData(200_000, 200_000)]
    public void A_popping_round_crashes_past_the_floor_and_its_open_bets_lose(int drawn, int crash)
    {
        Assert.Equal(115_130, ClassicRules.Curve.MsOf(ClassicJackpotFlight.JackpotRate));
        Assert.Equal(119_727, ClassicJackpotFlight.CrashFloor);
        var rule = ClassicRules.Version.Jackpot!;
        Assert.Equal(crash, rule.Crash(drawn, 42));
        Assert.Equal(crash, rule.Crash(drawn, -7));
        Assert.False(rule.OpenBetsWinAtCrash);
    }

    [Fact]
    public void Its_version_is_its_curve_its_schedule_its_ceiling_and_its_jackpot()
    {
        Assert.Same(ClassicRules.Curve, ClassicRules.Version.Curve);
        Assert.Same(ClassicRules.Schedule, ClassicRules.Version.Schedule);
        Assert.Equal(90_000, ClassicRules.Version.OrdinaryCeiling);
        Assert.NotNull(ClassicRules.Version.Jackpot);
        Assert.Same(ClassicRules.Version, AviatorVersions.Of(AviatorVersions.ClassicGameId));
    }

    /// <summary>The admin sets a Classic crash no higher than an ordinary round flies (the lead's (c), 2026-12-16): ×900.</summary>
    [Theory]
    [InlineData(99, false)]
    [InlineData(100, true)]
    [InlineData(90_000, true)]
    [InlineData(90_001, false)]
    [InlineData(200_000, false)]
    public void The_admin_sets_a_classic_crash_up_to_nine_hundred(int rate, bool allowed) =>
        Assert.Equal(allowed, CrashLevers.IsCrashRate(rate, ClassicRules.Version));

    /// <summary>A draw under Classic's cap reaches ×2,000 at the far end, as the jackpot's crash may: never above.</summary>
    [Fact]
    public void A_draw_under_its_cap_reaches_two_thousand_and_no_more()
    {
        Assert.Equal(RateCurve.Ceiling, CrashPoint.FromDraw(CrashPoint.Draws - 1, CrashPoint.DefaultEdgeBp, ClassicRules.Curve.Cap));
        Assert.Equal(Caps.SunPhung, CrashPoint.FromDraw(CrashPoint.Draws - 1, CrashPoint.DefaultEdgeBp, Caps.SunPhung));
        Assert.Throws<ArgumentOutOfRangeException>(() => CrashPoint.FromDraw(0, CrashPoint.DefaultEdgeBp, RateCurve.Ceiling + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => CrashPoint.FromDraw(0, CrashPoint.DefaultEdgeBp, RateCurve.Least));
    }

    /// <summary>
    /// The chance a Classic round reaches m is still (1 − edge) / m up to ×900 once held there (the lead's question 2 (i): RTP 97 % for every
    /// target up to ×900), and the share held is 0.97 / 900 = 0.1078 %: the first draw at ×900, found over all 2^52.
    /// </summary>
    [Theory]
    [InlineData(200)]
    [InlineData(10_000)]
    [InlineData(90_000)]
    public void The_odds_up_to_nine_hundred_are_the_familys(int target)
    {
        var (below, above) = (-1L, CrashPoint.Draws - 1);
        while (above - below > 1)
        {
            var middle = below + ((above - below) / 2);
            if (ClassicRules.Version.OrdinaryCrash(CrashPoint.FromDraw(middle, CrashPoint.DefaultEdgeBp, ClassicRules.Curve.Cap)) >= target)
            {
                above = middle;
            }
            else
            {
                below = middle;
            }
        }

        var chance = (double)(CrashPoint.Draws - above) / CrashPoint.Draws;
        Assert.Equal(0.97 / (target / 100.0), chance, 1e-9);
    }
}
