using Games.Aviator.SunPhung;

namespace Games.Aviator.Tests;

/// <summary>The sky and the crash of a round that pops the jackpot (docs/THIET-KE-AVIATOR.md §17, J4–J6).</summary>
public sealed class JackpotFlightTests
{
    [Fact]
    public void Ten_thousand_popping_skies_show_five_feathers_among_their_first_seven_moments_and_no_more()
    {
        var source = new Seeded(506);
        for (var flight = 0; flight < 10_000; flight++)
        {
            var events = SunPhungFlightScript.Of(RoundSeed.Draw(source), jackpot: true).Events;
            var feathers = events.Select((e, index) => (e, index)).Where(x => x.e.Kind == SunPhungFlightEventKind.Feather).ToList();
            Assert.Equal(SunPhungFlightScript.JackpotFeathers, feathers.Count);
            Assert.All(feathers, x => Assert.InRange(x.index, 1, SunPhungFlightScript.JackpotMoments));
            Assert.True(feathers[^1].e.Ms <= SunPhungFlightScript.JackpotMoments * 2_500L);

            // Still a sky the client can draw, as every other.
            var lane = SunPhungFlightScript.FirstLane;
            for (var i = 0; i < events.Count; i++)
            {
                var e = events[i];
                Assert.Equal(lane, e.Lane);
                Assert.InRange(e.Lane + e.Shift, 1, 3);
                Assert.InRange(e.EventLane, 1, 3);
                Assert.False(e.Kind is SunPhungFlightEventKind.Crash or SunPhungFlightEventKind.CrashAtFeather);
                Assert.True(i == 0 || e.Ms - events[i - 1].Ms >= 1_000);
                if (e.Kind == SunPhungFlightEventKind.Feather)
                {
                    Assert.Equal(e.Lane + e.Shift, e.EventLane);
                }
                else if (i > 0)
                {
                    Assert.NotEqual(0, e.Shift);
                }

                lane = e.Lane + e.Shift;
            }
        }
    }

    [Fact]
    public void A_sky_that_does_not_pop_never_reaches_a_fifth_feather()
    {
        var source = new Seeded(605);
        for (var flight = 0; flight < 10_000; flight++)
        {
            Assert.Null(SunPhungFlightScript.Of(RoundSeed.Draw(source)).FifthFeatherMs);
        }
    }

    [Fact]
    public void The_sky_of_a_round_that_does_not_pop_is_the_one_it_always_was()
    {
        // A digest of a thousand skies as they were before the jackpot (moment, lanes, kind, shift): the jackpot adds a sky, it moves
        // none of those the rounds already flew.
        var digest = 14_695_981_039_346_656_037UL;
        for (long seed = 0; seed < 1_000; seed++)
        {
            foreach (var e in SunPhungFlightScript.Of(seed * 7_919).Events)
            {
                foreach (var part in new[] { e.Ms, e.Lane, e.EventLane, (long)e.Kind, e.Shift })
                {
                    digest = (digest ^ (ulong)part) * 1_099_511_628_211UL;
                }
            }
        }

        Assert.Equal(PreJackpotDigest, digest);
    }

    [Fact]
    public void The_floor_lets_the_jackpot_play_out_with_the_bird_alive()
    {
        var source = new Seeded(17);
        for (var flight = 0; flight < 10_000; flight++)
        {
            var script = SunPhungFlightScript.Of(RoundSeed.Draw(source), jackpot: true);
            var fifth = script.FifthFeatherMs!.Value;
            var floor = SunPhungJackpotFlight.CrashFloor(script);
            Assert.True(SunPhungRules.Curve.MsOf(floor) > fifth + SunPhungJackpotFlight.LeadMs, "The crash comes after the fifth feather and its lead.");
            Assert.True(SunPhungRules.Curve.AtMs(fifth + SunPhungJackpotFlight.LeadMs) < floor);

            var drawn = CrashPoint.Draw(source, CrashPoint.DefaultEdgeBp, Caps.SunPhung);
            var crash = SunPhungJackpotFlight.Crash(drawn, script);
            Assert.Equal(Math.Max(drawn, floor), crash);
            Assert.InRange(crash, RateCurve.Least, Caps.SunPhung);
        }
    }

    [Fact]
    public void A_sky_with_fewer_than_five_feathers_has_no_floor()
    {
        var script = Enumerable.Range(0, 1_000).Select(seed => SunPhungFlightScript.Of(seed)).First(s => s.FifthFeatherMs is null);
        Assert.Throws<ArgumentException>(() => SunPhungJackpotFlight.CrashFloor(script));
    }

    [Fact]
    public void A_popping_round_loses_no_bet()
    {
        OpenBet[] open =
        [
            new(1, 10, 1_000, null),     // no automatic rate: wins at the crash.
            new(2, 10, 5_001, 150),      // its rate reached: paid it, as any round.
            new(3, 20, 20_000, 250),     // on the crash point: paid its own rate.
            new(4, 30, 7_001, 251),      // above it: wins at the crash, 17,502.5 rounded down.
        ];

        var outcome = RoundRules.Crash(open, 250, SunPhungRules.Version, jackpot: true);

        Assert.Equal([250, 150, 250, 250], outcome.Bets.Select(b => b.Rate));
        Assert.Equal([2_500L, 7_501L, 50_000L, 17_502L], outcome.Bets.Select(b => b.Returned));
        Assert.Equal([true, false, false, true], outcome.Bets.Select(b => b.Jackpot));
        Assert.Equal(33_002, outcome.Escrow);
        Assert.Equal(77_503, outcome.Returned);
        Assert.Equal(outcome.Escrow - outcome.Returned, outcome.HouseNet);

        // The same bets in a round that does not pop: the two above lose, nothing else changes.
        var plain = RoundRules.Crash(open, 250, SunPhungRules.Version);
        Assert.Equal([null, 150, 250, null], plain.Bets.Select(b => b.Rate));
        Assert.All(plain.Bets, b => Assert.False(b.Jackpot));
    }

    // SunPhungFlightScript.Of before the jackpot, over the seeds above.
    private const ulong PreJackpotDigest = 10_290_770_418_490_541_456UL;
}
