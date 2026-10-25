using Games.TaiXiu;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// The crowd's plan of a round and its leaning (P7c §5, §5.1): the settings' numbers at the hour, chunks inside the betting
/// window with each side's LAST one 1–2 s before the close (the rule the balancing relies on), money and names adding up to
/// the plan exactly, and a leaning that only ever goes to the lighter side, a share of the lean at a time, quiet at the end.
/// </summary>
public sealed class CrowdPlanTests
{
    private static readonly TimeSpan Betting = TimeSpan.FromSeconds(50);

    private static CrowdSettings Settings(
        int peakBettors = 2_500, long peakStake = 1_000_000_000, short jitter = 8, int chunkMs = 2_500, long counterStepMax = 500_000_000,
        short counterPercent = 40, int quietMs = 3_000, short[]? hours = null) =>
        new(100, true, peakBettors, peakStake, hours ?? [.. Enumerable.Repeat((short)100, 24)], jitter, chunkMs, 10_000_000, 5_000_000_000,
            counterStepMax, counterPercent, quietMs, DateTimeOffset.UnixEpoch, "test");

    [Fact]
    public void Each_sides_last_chunk_lands_one_to_two_seconds_before_the_close_and_every_chunk_inside_the_window()
    {
        var random = new Random(20261014);
        for (var round = 0; round < 500; round++)
        {
            var plan = CrowdPlan.ForRound(Settings(chunkMs: 500 + random.Next(9_500)), random.Next(24), Betting, faceBots: random.Next(2) == 0, random);

            foreach (var side in (Side[])[Side.Tai, Side.Xiu])
            {
                var slots = plan.Slots.Where(s => s.Side == side).ToList();
                Assert.InRange(slots[^1].At, Betting - CrowdPlan.LastChunkEarliest, Betting - CrowdPlan.LastChunkLatest);
                Assert.All(slots, s => Assert.InRange(s.At, TimeSpan.Zero, slots[^1].At));
            }

            Assert.Equal(plan.Slots.OrderBy(s => s.At), plan.Slots); // in time order
        }
    }

    [Fact]
    public void A_sides_chunks_add_up_to_its_planned_names_and_stake_and_grow_towards_the_close()
    {
        var random = new Random(7);
        var growing = 0;
        const int Rounds = 400;
        for (var round = 0; round < Rounds; round++)
        {
            var plan = CrowdPlan.ForRound(Settings(), 21, Betting, faceBots: true, random);

            // Peak hour, ± 8 %: the room's 2,500 names less the face bots' 5 %, both sides together; 1 billion a side.
            Assert.InRange(plan.TaiBettors + plan.XiuBettors, 2_185, 2_565);
            Assert.InRange(plan.TaiBettors, (int)(0.41 * (plan.TaiBettors + plan.XiuBettors)), (int)(0.59 * (plan.TaiBettors + plan.XiuBettors)));
            foreach (var side in (Side[])[Side.Tai, Side.Xiu])
            {
                var slots = plan.Slots.Where(s => s.Side == side).ToList();
                Assert.Equal(side == Side.Tai ? plan.TaiBettors : plan.XiuBettors, slots.Sum(s => s.Newcomers));
                Assert.InRange(slots.Sum(s => s.BaseAmount), 920_000_000, 1_080_000_000);
                Assert.InRange(slots.Count, 15, 25); // one every 2.5 s ± 20 % over 50 s
                var half = slots.Count / 2;
                if (slots.Skip(half).Sum(s => s.BaseAmount) > slots.Take(half).Sum(s => s.BaseAmount))
                {
                    growing++;
                }
            }
        }

        // Later chunks carry more, as a real room fills towards the close — nearly always.
        Assert.True(growing > 2 * Rounds * 0.9, $"{growing} of {2 * Rounds}");
    }

    [Fact]
    public void An_hour_at_zero_percent_shows_nobody_and_bets_nothing()
    {
        var hours = Enumerable.Repeat((short)100, 24).ToArray();
        hours[5] = 0;

        var plan = CrowdPlan.ForRound(Settings(hours: hours), 5, Betting, faceBots: false, new Random(1));

        Assert.Equal(0, plan.TaiBettors + plan.XiuBettors);
        Assert.All(plan.Slots, s => Assert.Equal((0L, 0), (s.BaseAmount, s.Newcomers)));
    }

    [Fact]
    public void Spread_hands_out_exactly_the_total()
    {
        var random = new Random(3);
        for (var i = 0; i < 1_000; i++)
        {
            var weights = Enumerable.Range(0, 1 + random.Next(30)).Select(_ => random.NextDouble() + 0.01).ToArray();
            var total = random.NextInt64(0, 5_000_000_000);

            var parts = CrowdPlan.Spread(total, weights);

            Assert.Equal(total, parts.Sum());
            Assert.All(parts, part => Assert.True(part >= 0));
        }
    }

    [Theory]
    // Tài heavier by 1 billion: Xỉu leans 40 % of it (noise 1), Tài nothing.
    [InlineData(2_000_000_000, 1_000_000_000, Side.Xiu, 10_000, 1.0, 400_000_000)]
    [InlineData(2_000_000_000, 1_000_000_000, Side.Tai, 10_000, 1.0, 0)]
    // Never more than the step...
    [InlineData(5_000_000_000, 0, Side.Xiu, 10_000, 1.3, 500_000_000)]
    // ...nor than the lean itself, whatever the share and noise.
    [InlineData(100_000, 0, Side.Xiu, 10_000, 1.3, 52_000)]
    // Quiet in the last 3 s: a pile thrown in at the end is refunded by the balancing, never matched at once.
    [InlineData(1_000_000_000, 0, Side.Xiu, 3_000, 1.0, 0)]
    [InlineData(1_000_000_000, 0, Side.Xiu, 2_999, 1.0, 0)]
    [InlineData(1_000_000_000, 0, Side.Xiu, 3_001, 1.0, 400_000_000)]
    // An even room: no lean, no leaning.
    [InlineData(700_000, 700_000, Side.Tai, 10_000, 1.0, 0)]
    [InlineData(700_000, 700_000, Side.Xiu, 10_000, 1.0, 0)]
    public void The_crowd_leans_only_to_the_lighter_side_a_share_at_a_time_and_never_at_the_end(
        long tai, long xiu, Side side, int untilCloseMs, double noise, long expected)
    {
        Assert.Equal(expected, CrowdPlan.Counter(tai, xiu, side, TimeSpan.FromMilliseconds(untilCloseMs), Settings(), noise));
    }

    [Fact]
    public void A_full_share_with_the_most_noise_closes_the_lean_and_never_crosses_it()
    {
        Assert.Equal(1_000_000, CrowdPlan.Counter(0, 1_000_000, Side.Tai, TimeSpan.FromSeconds(10), Settings(counterPercent: 100), 1.3));
    }

    /// <summary>
    /// The leaning rule over any room and any settings the database allows (the lead's unit test of the pump; docs/THIET-KE-BOT-
    /// CHUNG.md §3.2): a chunk leans only on the lighter side, never in the last <c>counter_quiet_ms</c>, and there closes
    /// <c>counter_percent</c> × noise of the lean, to the coin — never more than the lean, never more than <c>counter_step_max</c>.
    /// </summary>
    [Fact]
    public void The_crowd_leans_by_its_rule_whatever_the_room_and_the_settings()
    {
        var random = new Random(20261016);
        var leaned = 0;
        var cut = 0;
        for (var i = 0; i < 200_000; i++)
        {
            var settings = Settings(
                counterStepMax: random.NextInt64(0, 2_000_000_000), counterPercent: (short)random.Next(101), quietMs: random.Next(10_001));
            var tai = random.NextInt64(0, 10_000_000_000);
            var xiu = random.Next(10) == 0 ? tai : random.NextInt64(0, 10_000_000_000);
            var side = random.Next(2) == 0 ? Side.Tai : Side.Xiu;
            var untilClose = TimeSpan.FromMilliseconds(random.Next(50_001));
            var noise = CrowdPlan.CounterNoiseLow + (random.NextDouble() * (CrowdPlan.CounterNoiseHigh - CrowdPlan.CounterNoiseLow));

            var counter = CrowdPlan.Counter(tai, xiu, side, untilClose, settings, noise);

            var lean = Math.Abs(tai - xiu);
            if (lean == 0 || side != (tai > xiu ? Side.Xiu : Side.Tai) || untilClose <= TimeSpan.FromMilliseconds(settings.CounterQuietMs))
            {
                Assert.Equal(0, counter);
                continue;
            }

            var share = lean * (settings.CounterPercent / 100.0) * noise;
            Assert.True(counter <= lean && counter <= settings.CounterStepMax && counter <= share, $"{counter} of a lean of {lean} (share {share}, step {settings.CounterStepMax})");
            Assert.True(counter >= Math.Min(Math.Min(share, lean), settings.CounterStepMax) - 1, $"{counter} of a lean of {lean} (share {share}, step {settings.CounterStepMax})");
            leaned += counter > 0 ? 1 : 0;
            cut += counter == settings.CounterStepMax || counter == lean ? 1 : 0;
        }

        // The sweep saw the rule at work, cuts at the lean or the step included — not only its zeros.
        Assert.True(leaned > 40_000 && cut > 5_000, $"{leaned} leaned, {cut} cut");
    }

    [Theory]
    // The production settings since 2026-10-16 (70 %, quiet 1.5 s, step 500 M). Tài heavier by 400 M: Xỉu closes 70 % of it...
    [InlineData(1_400_000_000, 1_000_000_000, Side.Xiu, 5_100, 1.0, 280_000_000)]
    // ...never more than the step, whatever the noise...
    [InlineData(2_000_000_000, 0, Side.Xiu, 5_100, 1.3, 500_000_000)]
    // ...nothing on the heavier side, and nothing in the last 1.5 s.
    [InlineData(1_400_000_000, 1_000_000_000, Side.Tai, 5_100, 1.0, 0)]
    [InlineData(1_400_000_000, 1_000_000_000, Side.Xiu, 1_500, 1.0, 0)]
    [InlineData(1_400_000_000, 1_000_000_000, Side.Xiu, 1_501, 1.0, 280_000_000)]
    public void At_the_production_settings_the_crowd_closes_seventy_percent_of_the_lean_until_the_last_second_and_a_half(
        long tai, long xiu, Side side, int untilCloseMs, double noise, long expected)
    {
        var production = Settings(counterStepMax: 500_000_000, counterPercent: 70, quietMs: 1_500);
        Assert.Equal(expected, CrowdPlan.Counter(tai, xiu, side, TimeSpan.FromMilliseconds(untilCloseMs), production, noise));
    }

    /// <summary>
    /// One <c>peak_bettors</c> is the room's: while the face bots run they take their 5 % of its names and the crowd the rest;
    /// with them off (<c>TaiXiu:Bots:Enabled</c> false) the crowd takes every name (docs/THIET-KE-BOT-CHUNG.md §3.2 step 4) —
    /// and only the names change: the money and its times are the same plan.
    /// </summary>
    [Theory]
    [InlineData(21, 2_500)] // the peak hour: the room's 2,500 names
    [InlineData(5, 700)]    // 5 h: 28 % of the peak
    public void With_the_face_bots_off_the_crowd_takes_every_name_of_the_room(int hour, int room)
    {
        var hours = Enumerable.Repeat((short)100, 24).ToArray();
        hours[5] = 28;
        var settings = Settings(jitter: 0, hours: hours);

        var off = CrowdPlan.ForRound(settings, hour, Betting, faceBots: false, new Random(3));
        var on = CrowdPlan.ForRound(settings, hour, Betting, faceBots: true, new Random(3));

        Assert.Equal(room, off.TaiBettors + off.XiuBettors);
        Assert.Equal(room - CrowdPlan.FaceBettors(settings, hour, new Random(3)), on.TaiBettors + on.XiuBettors);
        Assert.Equal(room * (100 - CrowdPlan.FaceSharePercent) / 100, on.TaiBettors + on.XiuBettors);
        Assert.Equal(off.Slots.Select(s => (s.Side, s.At, s.BaseAmount)), on.Slots.Select(s => (s.Side, s.At, s.BaseAmount)));
        Assert.Equal(off.TaiBettors + off.XiuBettors, off.Slots.Sum(s => s.Newcomers));
    }
}
