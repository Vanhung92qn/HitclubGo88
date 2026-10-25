using System.Diagnostics;
using Games.TaiXiu;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// The pace at which the zones are woken for what the narrator tells (P5.6, add-on P-1): a narration that can wait — the
/// totals once a second, a chat line — wakes a large room a few zones at a time; one that cannot — a new round, a close,
/// a refund's notice, a snapshot — wakes every zone at once, the ones waiting their paced turn too.
/// </summary>
public sealed partial class TaiXiuNarratorTests
{
    /// <summary>
    /// The first V16 run on staging: the totals told to 10,000 zones at once queued 10,000 work items in one burst, and what
    /// needed the thread pool in that quarter second — a bet batch's continuations — waited behind them.
    /// </summary>
    [Fact]
    public async Task The_totals_wake_a_large_room_a_few_zones_a_tick_over_many_ticks_not_in_one_burst()
    {
        const int Zones = 2_000;
        await using var room = await PacedRoom.OfAsync(Zones, sid: 70);

        await room.TellTotalsAsync();
        Assert.Equal((0, Zones), (room.Woken(), room.Harness.Pump.Waiting));

        // The ticks made by hand, on a pump clock that stands: every zone is at the start of its 0.9 s, so a tick wakes
        // the floor. 2,000 zones at 64 a tick are 32 ticks — 310 ms at the loop's one tick every 10 ms. (The test held a
        // range of real time here, 150 ms to 2 s: review P5.6 round 2, NC-8.)
        var woken = new List<int>();
        while (room.Harness.Pump.Waiting > 0)
        {
            woken.Add(room.Harness.Pump.WakeDue());
        }

        Assert.Equal([.. Enumerable.Repeat(WakePump.Floor, Zones / WakePump.Floor), Zones % WakePump.Floor], woken);
        foreach (var zone in room.Zones)
        {
            Assert.Equal([Totals5000], await zone.TurnAsync());
        }
    }

    private const string Totals5000 = """[5,{"cmd":1008,"gi":[{"aid":1,"B":{"tB":5000,"tU":1},"S":{"tB":0,"tU":0}}]}]""";

    /// <summary>The pump's ticks, made by hand: nothing before the first, 64 zones at each.</summary>
    [Fact]
    public async Task A_narration_that_can_wait_wakes_a_room_over_the_floor_a_tick_at_a_time()
    {
        await using var room = await PacedRoom.OfAsync(100, sid: 71);

        await room.TellTotalsAsync();
        await Task.Delay(300, Ct);
        Assert.Equal((0, 100), (room.Woken(), room.Harness.Pump.Waiting));

        room.Tick();
        await room.UntilWokenAsync(64);
        await Task.Delay(300, Ct);
        Assert.Equal((64, 36), (room.Woken(), room.Harness.Pump.Waiting));

        room.Tick();
        await room.UntilWokenAsync(100);
        foreach (var zone in room.Zones)
        {
            Assert.Equal([Totals5000], await zone.TurnAsync());
        }
    }

    [Fact]
    public async Task A_chat_line_wakes_a_room_over_the_floor_at_the_pumps_pace_too()
    {
        await using var room = await PacedRoom.OfAsync(100, sid: 77);
        room.Mark();

        room.Chat.Write("writer", "tài");
        await room.UntilToldAsync("chat");
        await Task.Delay(300, Ct);
        Assert.Equal((0, 100), (room.Woken(), room.Harness.Pump.Waiting));

        room.Tick();
        await room.UntilWokenAsync(64);
        Assert.Equal(["""[5,{"cmd":1011,"fu":"writer","mgs":"tài"}]"""], await room.Zones[0].TurnAsync());
    }

    [Fact]
    public async Task A_room_of_64_zones_is_told_at_once_without_the_pump()
    {
        await using var room = await PacedRoom.OfAsync(64, sid: 72);

        await room.TellTotalsAsync();
        await room.UntilWokenAsync(64);

        Assert.Equal(0, room.Harness.Pump.Added);
    }

    /// <summary>
    /// A close while zones still wait their paced turn for the totals: each is woken at once and takes both, the totals
    /// first — never a 1008 after the 1004 (contract §3.2) — and the pump's later tick finds nothing left to wake.
    /// </summary>
    [Fact]
    public async Task A_close_wakes_the_zones_still_waiting_their_paced_turn_and_each_takes_the_totals_then_the_close()
    {
        await using var room = await PacedRoom.OfAsync(100, sid: 73);
        await room.TellTotalsAsync();
        room.Tick();
        await room.UntilWokenAsync(64);
        foreach (var woken in room.Zones.Take(64))
        {
            Assert.Equal([Totals5000], await woken.TurnAsync());
        }

        room.Rounds.Show(Closed(room.Open, new Dice(2, 5, 6), 5_000));

        const string Money = """[5,{"cmd":1004,"gBB":5000}]""";
        const string Dice = """[5,{"cmd":1003,"d1":2,"d2":5,"d3":6}]""";
        foreach (var woken in room.Zones.Take(64))
        {
            Assert.Equal([Money, Dice], await woken.TurnAsync());
        }

        foreach (var waiting in room.Zones.Skip(64))
        {
            Assert.Equal([Totals5000, Money, Dice], await waiting.TurnAsync());
        }

        room.Tick();
        Assert.True(await room.Zones[99].QuietAsync(TimeSpan.FromMilliseconds(300)), "A zone woken for the close was woken again by the pump.");
        Assert.Equal(0, room.Harness.Pump.Waiting);
    }

    [Fact]
    public async Task A_zone_that_leaves_while_it_waits_its_paced_turn_is_not_woken()
    {
        await using var room = await PacedRoom.OfAsync(100, sid: 74);
        await room.TellTotalsAsync();
        room.Tick();
        await room.UntilWokenAsync(64);
        var left = room.Zones[99];
        var wakes = left.Wakes.Count;

        left.Leave();
        room.Tick();
        await room.UntilWokenAsync(99);

        Assert.True(await left.QuietAsync(TimeSpan.FromMilliseconds(300)), "A zone that left was given a turn.");
        Assert.Equal(wakes, left.Wakes.Count);
    }

    [Fact]
    public async Task A_zone_waits_on_the_pump_once_however_many_narrations_wait_for_it()
    {
        await using var room = await PacedRoom.OfAsync(100, sid: 75);
        await room.TellTotalsAsync();
        Assert.Equal(100, room.Harness.Pump.Added);

        // A chat line told while every zone still waits its paced turn: nobody is handed to the pump a second time.
        room.Chat.Write("writer", "tài");
        await room.UntilToldAsync("chat");

        Assert.Equal(100, room.Harness.Pump.Added);
        room.Tick();
        await room.UntilWokenAsync(64);
        Assert.Equal([Totals5000, """[5,{"cmd":1011,"fu":"writer","mgs":"tài"}]"""], await room.Zones[0].TurnAsync());
    }

    /// <summary>The pump's loop is one of the narrator's supervised loops: ended by a fault no path expects, it fails the service.</summary>
    [Fact]
    public async Task The_wake_pumps_loop_ending_fails_the_narrator()
    {
        var room = await PacedRoom.OfAsync(100, sid: 76, pumpOnRealTime: true);
        try
        {
            room.Zones[0].WakeFault = new InvalidDataException("a fault no path expects");
            await room.TellTotalsAsync();

            var running = room.Harness.Narrator.ExecuteTask!;
            await Task.WhenAny(running, Task.Delay(TimeSpan.FromSeconds(10), Ct));
            Assert.True(running.IsFaulted, $"The narrator is {running.Status} although its wake pump's loop ended.");
        }
        finally
        {
            // The harness fails a test whose narrator failed: this one made it fail.
            await Assert.ThrowsAsync<InvalidDataException>(() => room.DisposeAsync().AsTask());
        }
    }

    /// <summary>
    /// A room of zones on a narrator whose wake pump never ticks by itself — its clock stands — so the test makes each tick
    /// (<see cref="Tick"/>): after a narration that can wait, a tick wakes the next 64 zones, in the order they subscribed.
    /// </summary>
    private sealed class PacedRoom : IAsyncDisposable
    {
        private readonly SteppedClock _clock;
        private readonly TaiXiuMetrics _metrics;
        private readonly MeterRecorder _told;
        private int[] _wakes = [];

        private PacedRoom(SteppedClock clock, TaiXiuMetrics metrics, MeterRecorder told)
        {
            _clock = clock;
            _metrics = metrics;
            _told = told;
        }

        public required NarratorHarness Harness { get; init; }

        public required ScriptedRounds Rounds { get; init; }

        public required ScriptedChat Chat { get; init; }

        public required RoundRecord Open { get; init; }

        public List<RecordingZone> Zones { get; } = [];

        /// <param name="pumpOnRealTime">The pump's own loop ticks, every 10 ms of real time: for what only the loop does.</param>
        public static async Task<PacedRoom> OfAsync(int zones, long sid, bool pumpOnRealTime = false)
        {
            var rounds = new ScriptedRounds();
            var open = OpenRound(sid);
            rounds.Show(open);
            var chat = new ScriptedChat();
            var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
            var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
            var told = new MeterRecorder(metrics.Meter);
            // A clock that never moves: the loop's first wait never ends, and every zone is at the start of its 0.9 s — a
            // tick wakes the floor.
            var harness = await NarratorHarness.StartedAsync(rounds, clock, chat, metrics, pumpOnRealTime ? TimeProvider.System : new FakeTimeProvider());
            var room = new PacedRoom(clock, metrics, told) { Harness = harness, Rounds = rounds, Chat = chat, Open = open };
            for (var player = 1; player <= zones; player++)
            {
                room.Zones.Add(await harness.SubscribeAsync(player));
            }

            return room;
        }

        /// <summary>One tick of the pump, as its loop makes one every 10 ms.</summary>
        public void Tick() => Harness.Pump.WakeDue();

        /// <summary>From now, <see cref="Woken"/> counts the zones given a turn.</summary>
        public void Mark() => _wakes = [.. Zones.Select(zone => zone.Wakes.Count)];

        /// <summary>The totals change and are told (a narration that can wait): returns once every zone was offered them.</summary>
        public async Task TellTotalsAsync()
        {
            Mark();
            Rounds.Totals(Open.Id, new SideTotals(5_000, 1, 0, 0));
            _clock.Advance(TimeSpan.FromSeconds(1));
            await UntilToldAsync("totals");
        }

        /// <summary>Waits until the narrator has told a narration of <paramref name="kind"/>: counted once every zone was offered it.</summary>
        public Task UntilToldAsync(string kind) => UntilAsync(() => _told.Sum("taixiu.narrations", kind) >= 1);

        /// <summary>Zones given a turn since the mark (the totals told).</summary>
        public int Woken() => Zones.Where((zone, index) => zone.Wakes.Count > _wakes[index]).Count();

        public Task UntilWokenAsync(int zones) => UntilAsync(() => Woken() >= zones);

        public async ValueTask DisposeAsync()
        {
            try
            {
                await Harness.DisposeAsync();
            }
            finally
            {
                _told.Dispose();
                _metrics.Dispose();
            }
        }

        private static async Task UntilAsync(Func<bool> condition)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            while (!condition())
            {
                await Task.Delay(10, timeout.Token);
            }
        }
    }
}
