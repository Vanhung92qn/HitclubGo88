using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// The pace of the narrator's wake pump (P5.6, add-on P-1), tick by tick on a clock the test moves. The numbers are the
/// decision's, written out: every zone woken within 0.9 s, a tick every 10 ms, 64 zones a tick at the least.
/// </summary>
public sealed class WakePumpTests
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(10);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void What_waits_is_woken_evenly_over_nine_tenths_of_a_second()
    {
        var clock = new FakeTimeProvider();
        var pump = new WakePump(clock);
        var zones = Add(pump, 9_000);

        var perTick = new List<int>();
        for (var tick = 0; tick < 90; tick++)
        {
            clock.Advance(Tick);
            perTick.Add(pump.WakeDue());
        }

        // 9,000 zones over the 90 ticks of 0.9 s: 100 a tick, none left.
        Assert.All(perTick, woken => Assert.Equal(100, woken));
        Assert.Equal(0, pump.Waiting);
        Assert.All(zones, zone => Assert.Equal(1, zone.Woken));
    }

    [Fact]
    public void A_tick_wakes_64_zones_at_the_least_so_a_few_zones_do_not_wait()
    {
        var clock = new FakeTimeProvider();
        var pump = new WakePump(clock);
        Add(pump, 2_000);

        var perTick = new List<int>();
        while (pump.Waiting > 0)
        {
            clock.Advance(Tick);
            perTick.Add(pump.WakeDue());
        }

        // 2,000 ÷ 90 would be 23 a tick: the floor wakes 64, and the room is done in 32 ticks.
        Assert.Equal([.. Enumerable.Repeat(64, 31), 16], perTick);
    }

    [Fact]
    public void A_narration_told_while_another_is_still_being_woken_adds_its_own_pace_and_zones_keep_their_order()
    {
        var clock = new FakeTimeProvider();
        var pump = new WakePump(clock);
        var order = new List<int>();
        var first = Add(pump, 9_000, order);
        for (var tick = 0; tick < 45; tick++)
        {
            clock.Advance(Tick);
            pump.WakeDue();
        }

        // Half the first narration's zones were woken (100 a tick); a second narration hands those over again — as a room
        // of 9,000 would 0.45 s after the first: the zones still waiting wait once.
        Assert.Equal(4_500, pump.Waiting);
        Add(pump, 4_500, order, firstId: 9_000, narration: 2);
        var perTick = new List<int>();
        while (pump.Waiting > 0)
        {
            clock.Advance(Tick);
            perTick.Add(pump.WakeDue());
        }

        // The first's 100 a tick and the second's 50 (4,500 over 90 ticks) together while the first's time lasts — 45 ticks —
        // then the second's alone, at the floor: 64 a tick. Never the two in one burst.
        Assert.Equal([.. Enumerable.Repeat(150, 45), .. Enumerable.Repeat(64, 35), 10], perTick);
        Assert.Equal(Enumerable.Range(0, 13_500), order);
        Assert.All(first, zone => Assert.Equal(1, zone.Woken));
    }

    [Fact]
    public void A_tick_wakes_the_floor_across_narrations_when_the_oldest_has_fewer_zones_left()
    {
        var clock = new FakeTimeProvider();
        var pump = new WakePump(clock);
        Add(pump, 10);
        Add(pump, 100, firstId: 10, narration: 2);

        clock.Advance(Tick);
        Assert.Equal(64, pump.WakeDue());
        clock.Advance(Tick);
        Assert.Equal(46, pump.WakeDue());
        Assert.Equal(0, pump.Waiting);
    }

    [Fact]
    public void A_pump_that_fell_behind_wakes_what_waits_over_a_tenth_of_a_second_not_in_one_tick()
    {
        var clock = new FakeTimeProvider();
        var pump = new WakePump(clock);
        Add(pump, 9_000);

        // The process paused for two seconds: every zone is past its time.
        clock.Advance(TimeSpan.FromSeconds(2));
        var perTick = new List<int>();
        while (pump.Waiting > 0)
        {
            clock.Advance(Tick);
            perTick.Add(pump.WakeDue());
        }

        // A tenth of what waits at each tick — 900, 810, 729 … — down to the narration's own pace of 100.
        Assert.Equal([900, 810, 729], perTick.Take(3));
        Assert.Equal(900, perTick.Max());
        Assert.True(perTick.Count <= 40, $"The backlog took {perTick.Count} ticks.");
    }

    [Fact]
    public async Task The_loop_wakes_what_waits_then_sleeps_until_a_zone_waits_again()
    {
        var pump = new WakePump(TimeProvider.System);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var running = pump.RunAsync(stop.Token);

        var zones = Add(pump, 200);
        await UntilAsync(() => zones.TrueForAll(zone => zone.Woken == 1));
        var later = Add(pump, 5, narration: 2);
        await UntilAsync(() => later.TrueForAll(zone => zone.Woken == 1));

        Assert.Equal(205, pump.Added);
        await stop.CancelAsync();
        await running;
    }

    /// <summary>Zones handed to the pump together, as one narration's.</summary>
    private static List<CountingZone> Add(WakePump pump, int count, List<int>? order = null, int firstId = 0, long narration = 1)
    {
        var zones = new List<CountingZone>(count);
        for (var i = 0; i < count; i++)
        {
            var zone = new CountingZone(firstId + i, order);
            zones.Add(zone);
            pump.Add(zone, narration);
        }

        return zones;
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        while (!condition())
        {
            await Task.Delay(5, timeout.Token);
        }
    }

    /// <summary>A zone that counts its wakes, and notes its place among the others'.</summary>
    private sealed class CountingZone(int id, List<int>? order) : IPacedWake
    {
        private int _woken;

        public int Woken => Volatile.Read(ref _woken);

        public void WakePaced()
        {
            Interlocked.Increment(ref _woken);
            order?.Add(id);
        }
    }
}
