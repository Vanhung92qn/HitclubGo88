using Games.Aviator.SunPhung;

namespace Games.Aviator.Tests;

/// <summary>The sky of a flight: drawn from a seed alone, always a sky the client can draw.</summary>
public sealed class FlightScriptTests
{
    [Fact]
    public void Ten_thousand_flights_stay_within_what_the_client_can_draw()
    {
        var source = new Seeded(507);
        for (var flight = 0; flight < 10_000; flight++)
        {
            var events = SunPhungFlightScript.Of(SunPhungFlightScript.DrawSeed(source)).Events;
            Assert.Equal(new SunPhungFlightEvent(0, SunPhungFlightScript.FirstLane, SunPhungFlightScript.FirstLane, SunPhungFlightEventKind.None, 0), events[0]);
            Assert.True(events.Count(e => e.Kind == SunPhungFlightEventKind.Feather) <= SunPhungFlightScript.MostFeathers);
            var lane = SunPhungFlightScript.FirstLane;
            for (var i = 0; i < events.Count; i++)
            {
                var e = events[i];
                Assert.Equal(lane, e.Lane);
                Assert.InRange(e.Lane + e.Shift, 1, 3);
                Assert.InRange(e.EventLane, 1, 3);
                Assert.False(e.Kind is SunPhungFlightEventKind.Crash or SunPhungFlightEventKind.CrashAtFeather, "A script never holds the crash.");
                Assert.True(i == 0 || e.Ms - events[i - 1].Ms >= 1_000, "The bird needs 0.8 s to change lanes.");
                Assert.True(e.Ms < SunPhungRules.Curve.FullFlightMs);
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
    public void One_seed_is_one_sky_on_every_host()
    {
        Assert.Equal(SunPhungFlightScript.Of(123_456_789).Events, SunPhungFlightScript.Of(123_456_789).Events);
        Assert.NotEqual(SunPhungFlightScript.Of(123_456_789).Events, SunPhungFlightScript.Of(123_456_790).Events);
    }

    [Fact]
    public void A_table_joined_in_flight_reads_the_lane_and_the_feathers_of_that_moment()
    {
        var script = SunPhungFlightScript.Of(42);
        Assert.Equal(SunPhungFlightScript.FirstLane, script.LaneAt(0));
        Assert.Equal(0, script.FeathersBy(0));
        foreach (var e in script.Events)
        {
            Assert.Equal(e.Lane + e.Shift, script.LaneAt(e.Ms));
            Assert.Equal(script.Events.Count(x => x.Ms <= e.Ms && x.Kind == SunPhungFlightEventKind.Feather), script.FeathersBy(e.Ms));
        }
    }

    [Fact]
    public void The_crash_is_on_the_birds_lane_and_kills_it()
    {
        for (long seed = 0; seed < 200; seed++)
        {
            var script = SunPhungFlightScript.Of(seed);
            var crash = script.CrashAt(12_345);
            Assert.True(crash.Kind is SunPhungFlightEventKind.Crash or SunPhungFlightEventKind.CrashAtFeather);
            Assert.Equal(script.LaneAt(12_345), crash.Lane);
            Assert.Equal(0, crash.Shift);
        }

        // Both shapes occur: the seed decides, not the point.
        Assert.Equal(2, Enumerable.Range(0, 200).Select(s => SunPhungFlightScript.Of(s).CrashAt(0).Kind).Distinct().Count());
    }

    [Fact]
    public void Between_gives_each_moment_once()
    {
        var script = SunPhungFlightScript.Of(7);
        var told = new List<SunPhungFlightEvent>();
        long at = -1;
        for (long next = 0; next < SunPhungRules.Curve.FullFlightMs; next += 137)
        {
            told.AddRange(script.Between(at, next));
            at = next;
        }

        Assert.Equal(script.Events.Where(e => e.Ms <= told[^1].Ms), told);
    }
}
