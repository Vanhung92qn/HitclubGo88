using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
using Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TaiXiu;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Tests;

/// <summary>
/// What the narrator's fan-out costs the host around it (P5.6, P-1): the totals told once a second and a few chat lines to
/// 10,000 zones, each with the two loops a socket has — one that takes the zone's turn, one that sends. NOT a CI check: it
/// takes a quarter of a minute and its numbers only mean something on a machine doing nothing else.
/// </summary>
/// <remarks>
/// Knobs: <c>NARRATOR_BENCH=1</c> enables it, <c>NARRATOR_BENCH_ZONES</c> (default 10,000),
/// <c>NARRATOR_BENCH_SECONDS</c> (default 10, after a 2 s warm-up), <c>NARRATOR_BENCH_OUT</c> a file the report is appended
/// to. Reported: bytes allocated per second; the thread pool's queue (its maximum, and the longest stretch it stayed
/// above 1,000 items), sampled on a thread of its own; the delay of a continuation queued to the pool every 5 ms — what a
/// bet's continuation waits behind; and how long the totals took to reach the first and the last zone. A second
/// measurement tells one frame at a time to zones without loops: the bytes the narrator and its watchers allocate for it.
/// A third tells one close of 1,000, 10,000 and 46,000 positions to such zones: what the narrator builds before it tells.
/// </remarks>
public sealed class TaiXiuNarratorBenchmarkTests
{
    private const int QueueThreshold = 1_000;

    private static readonly RoundParameters Classic = new(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(15), 200, 1_000);
    private static readonly TimeSpan WarmUp = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ProbeInterval = TimeSpan.FromMilliseconds(5);
    private static readonly TimeSpan ChatInterval = TimeSpan.FromMilliseconds(250);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Totals_once_a_second_and_four_chat_lines_to_every_zone()
    {
        if (Environment.GetEnvironmentVariable("NARRATOR_BENCH") != "1")
        {
            Assert.Skip("Performance baseline, not a CI check: runs only with NARRATOR_BENCH=1, on a machine doing nothing else.");
        }

        var zoneCount = ReadInt("NARRATOR_BENCH_ZONES", 10_000);
        var duration = TimeSpan.FromSeconds(ReadInt("NARRATOR_BENCH_SECONDS", 10));
        var rounds = new ScriptedRounds();
        var chat = new ScriptedChat();
        var opened = DateTimeOffset.UtcNow;
        rounds.Show(new RoundRecord(10, 1, RoundStatus.Open, Classic, opened, opened + Classic.Betting, null, null, null, null, null));
        await using var harness = await NarratorHarness.StartedAsync(rounds, TimeProvider.System, chat);
        var arrivals = new TotalsArrivals();
        var zones = new List<LoopingZone>(zoneCount);
        try
        {
            for (var player = 1; player <= zoneCount; player++)
            {
                var zone = new LoopingZone(arrivals);
                zones.Add(zone);
                var watcher = harness.Narrator.Watch(player, zone);
                while (await harness.Narrator.SnapshotAsync(watcher, zone.PushCodec, asked: true, Ct) is null)
                {
                    // Before the narrator's first read.
                    await Task.Delay(20, Ct);
                }
            }

            using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            var writing = WriteAsync(rounds, chat, arrivals, stop.Token);
            await Task.Delay(WarmUp, Ct);

            var queue = new QueueSampler();
            var probe = new PoolProbe();
            arrivals.Measure();
            var allocated = GC.GetTotalAllocatedBytes(precise: true);
            var collections = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
            var pause = GC.GetTotalPauseDuration();
            var clock = Stopwatch.StartNew();
            queue.Start();
            probe.Start();
            await Task.Delay(duration, Ct);
            queue.Stop();
            probe.Stop();
            var seconds = clock.Elapsed.TotalSeconds;
            allocated = GC.GetTotalAllocatedBytes(precise: true) - allocated;
            pause = GC.GetTotalPauseDuration() - pause;
            await stop.CancelAsync();
            await writing;

            var report = new StringBuilder()
                .AppendLine(CultureInfo.InvariantCulture, $"narrator fan-out: {zoneCount} zones, {seconds:0.0} s, {Environment.ProcessorCount} processors, server GC {System.Runtime.GCSettings.IsServerGC}")
                .AppendLine(CultureInfo.InvariantCulture, $"  frames delivered: {zones.Sum(zone => zone.Delivered) / seconds:0} per second ({zones.Sum(zone => zone.Turns) / seconds:0} turns per second)")
                .AppendLine(CultureInfo.InvariantCulture, $"  allocated: {allocated / seconds / 1_000_000:0.00} MB per second; collections gen0/1/2: {GC.CollectionCount(0) - collections.Item1}/{GC.CollectionCount(1) - collections.Item2}/{GC.CollectionCount(2) - collections.Item3}; GC pause {pause.TotalMilliseconds:0} ms")
                .AppendLine(CultureInfo.InvariantCulture, $"  thread pool queue: max {queue.Max} items; longest stretch above {QueueThreshold}: {queue.LongestAbove.TotalMilliseconds:0} ms ({queue.Samples} samples)")
                .AppendLine(CultureInfo.InvariantCulture, $"  probe continuation delay: {probe.Describe()}")
                .AppendLine(CultureInfo.InvariantCulture, $"  totals to the zones: {arrivals.Describe()}")
                .ToString();
            TestContext.Current.TestOutputHelper?.WriteLine(report);
            if (Environment.GetEnvironmentVariable("NARRATOR_BENCH_OUT") is { Length: > 0 } path)
            {
                await File.AppendAllTextAsync(path, report + Environment.NewLine, Ct);
            }

            Assert.True(arrivals.Narrations > 0, "No totals reached the zones: nothing was measured.");
        }
        finally
        {
            foreach (var zone in zones)
            {
                zone.Complete();
            }
        }
    }

    /// <summary>
    /// What telling one frame to every zone allocates in the narrator and its watchers alone (review P5.6, N-11): the zones
    /// have no loop — each turn is taken here, one zone after the other, once the frame was told to them all.
    /// </summary>
    [Fact]
    public async Task Bytes_allocated_to_tell_one_frame_to_every_zone()
    {
        if (Environment.GetEnvironmentVariable("NARRATOR_BENCH") != "1")
        {
            Assert.Skip("Performance baseline, not a CI check: runs only with NARRATOR_BENCH=1, on a machine doing nothing else.");
        }

        const int WarmUpNarrations = 5;
        const int Narrations = 40;
        var zoneCount = ReadInt("NARRATOR_BENCH_ZONES", 10_000);
        var rounds = new ScriptedRounds();
        var chat = new ScriptedChat();
        var opened = DateTimeOffset.UtcNow;
        rounds.Show(new RoundRecord(10, 1, RoundStatus.Open, Classic, opened, opened + Classic.Betting, null, null, null, null, null));
        // The clock stands: no totals are read, and what is told is the chat lines written here, one at a time.
        var clock = new SteppedClock(opened + TimeSpan.FromSeconds(1));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        var zones = new List<TurnlessZone>(zoneCount);
        for (var player = 1; player <= zoneCount; player++)
        {
            var zone = new TurnlessZone();
            zones.Add(zone);
            var watcher = harness.Narrator.Watch(player, zone);
            while (await harness.Narrator.SnapshotAsync(watcher, zone.PushCodec, asked: true, Ct) is null)
            {
                await Task.Delay(20, Ct);
            }
        }

        long allocated = 0;
        for (var narration = 0; narration < WarmUpNarrations + Narrations; narration++)
        {
            if (narration == WarmUpNarrations)
            {
                allocated = GC.GetTotalAllocatedBytes(precise: true);
            }

            // A second of the clock for each line: more than a few lines a second are not told live.
            clock.Advance(TimeSpan.FromSeconds(1));
            chat.Write("player", "line " + narration.ToString(CultureInfo.InvariantCulture));
            while (!zones.TrueForAll(zone => zone.Queued))
            {
                await Task.Delay(1, Ct);
            }

            foreach (var zone in zones)
            {
                if ((await zone.TakeAsync()).Length != 1)
                {
                    throw new Xunit.Sdk.XunitException("A zone was not told exactly the one frame.");
                }
            }
        }

        allocated = GC.GetTotalAllocatedBytes(precise: true) - allocated;
        var report = string.Create(
            CultureInfo.InvariantCulture,
            $"narrator, one frame to {zoneCount} zones: {allocated / Narrations / 1_000.0:0.0} KB per narration, {(double)allocated / Narrations / zoneCount:0.0} bytes per zone ({Narrations} narrations)");
        TestContext.Current.TestOutputHelper?.WriteLine(report);
        if (Environment.GetEnvironmentVariable("NARRATOR_BENCH_OUT") is { Length: > 0 } path)
        {
            await File.AppendAllTextAsync(path, report + Environment.NewLine + Environment.NewLine, Ct);
        }
    }

    /// <summary>
    /// What a close costs on the narrator's loop (review P5.6 round 2, NC-5): a round of that many positions told to the
    /// zones watching — every third zone a bettor's, the other positions those of players who watch from nowhere. From the
    /// moment the narrator has the round's positions to the first and to the last zone offered its frames, with the bytes
    /// allocated and the collections meanwhile. The zones have no loop: the narrator's own work, and nothing else.
    /// </summary>
    [Theory]
    [InlineData(1_000)]
    [InlineData(10_000)]
    [InlineData(46_000)]
    public async Task A_close_of_many_positions_told_to_every_zone(int positions)
    {
        if (Environment.GetEnvironmentVariable("NARRATOR_BENCH") != "1")
        {
            Assert.Skip("Performance baseline, not a CI check: runs only with NARRATOR_BENCH=1, on a machine doing nothing else.");
        }

        const int BettorEvery = 3;
        var zoneCount = ReadInt("NARRATOR_BENCH_ZONES", 10_000);
        var rounds = new ScriptedRounds();
        var closesAt = DateTimeOffset.UtcNow;
        var open = new RoundRecord(10, 1, RoundStatus.Open, Classic, closesAt - Classic.Betting, closesAt, null, null, null, null, null);
        rounds.Show(open);
        // The clock stands a second before the close: no totals are read, and the close is on time however long it takes.
        var clock = new SteppedClock(closesAt - TimeSpan.FromSeconds(1));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var zones = new List<TurnlessZone>(zoneCount);
        for (var player = 1; player <= zoneCount; player++)
        {
            var zone = new TurnlessZone();
            zones.Add(zone);
            var watcher = harness.Narrator.Watch(player, zone);
            while (await harness.Narrator.SnapshotAsync(watcher, zone.PushCodec, asked: true, Ct) is null)
            {
                await Task.Delay(20, Ct);
            }
        }

        // The bettors whose zones watch first, then players nobody here watches for.
        var watched = Math.Min(zoneCount / BettorEvery, positions);
        var stored = new PositionRecord[positions];
        for (var position = 0; position < positions; position++)
        {
            long player = position < watched ? (position + 1) * BettorEvery : zoneCount + 1 + position;
            stored[position] = position % 2 == 0
                ? new PositionRecord(player, Side.Tai, 5_000, 0, 9_800, 200)
                : new PositionRecord(player, Side.Xiu, 5_000, 0, 0, 0);
        }

        rounds.Positions(open.Id, stored);
        // A zone that subscribed before the narrator's first read was pushed its snapshot: taken here, so that the turn
        // every zone waits for below is the close's.
        foreach (var zone in zones)
        {
            if (zone.Queued)
            {
                await zone.TakeAsync();
            }
        }

        GC.Collect();
        var allocated = GC.GetTotalAllocatedBytes(precise: true);
        var collections = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
        var pause = GC.GetTotalPauseDuration();
        var reads = rounds.PositionsReads;

        clock.Advance(TimeSpan.FromSeconds(1));
        rounds.Show(open with { Status = RoundStatus.Closed, ClosedAt = closesAt, Dice = new Dice(2, 5, 6), Matched = 5_000L * (positions / 2) });
        while (!zones.TrueForAll(zone => zone.Queued))
        {
            await Task.Delay(1, Ct);
        }

        allocated = GC.GetTotalAllocatedBytes(precise: true) - allocated;
        pause = GC.GetTotalPauseDuration() - pause;
        Assert.Equal(1, rounds.PositionsReads - reads);
        var read = rounds.PositionsReadAt;
        var first = zones.Min(zone => zone.QueuedAt);
        var last = zones.Max(zone => zone.QueuedAt);
        var told = 0;
        foreach (var zone in zones)
        {
            told += (await zone.TakeAsync()).Length;
        }

        if (told != 2 * zoneCount)
        {
            throw new Xunit.Sdk.XunitException($"The zones took {told} frames; a 1004 and a 1003 each are {2 * zoneCount}.");
        }

        var report = string.Create(
            CultureInfo.InvariantCulture,
            $"narrator, a close of {positions} positions to {zoneCount} zones ({watched} of them bettors'): first zone offered {Stopwatch.GetElapsedTime(read, first).TotalMilliseconds:0.0} ms after the positions were read, last {Stopwatch.GetElapsedTime(read, last).TotalMilliseconds:0.0} ms; {allocated / 1_000_000.0:0.0} MB allocated; collections gen0 {GC.CollectionCount(0) - collections.Item1}, gen1 {GC.CollectionCount(1) - collections.Item2}, gen2 {GC.CollectionCount(2) - collections.Item3}; GC pauses {pause.TotalMilliseconds:0.0} ms");
        TestContext.Current.TestOutputHelper?.WriteLine(report);
        if (Environment.GetEnvironmentVariable("NARRATOR_BENCH_OUT") is { Length: > 0 } path)
        {
            await File.AppendAllTextAsync(path, report + Environment.NewLine, Ct);
        }
    }

    /// <summary>The totals changed once a second, a chat line written every 250 ms: what the narrator tells while betting.</summary>
    private static async Task WriteAsync(ScriptedRounds rounds, ScriptedChat chat, TotalsArrivals arrivals, CancellationToken stop)
    {
        var started = Stopwatch.GetTimestamp();
        var lines = 0;
        var changes = 0;
        try
        {
            while (true)
            {
                var elapsed = Stopwatch.GetElapsedTime(started);
                if ((int)elapsed.TotalSeconds >= changes)
                {
                    changes++;
                    // Tài's total names the change: the 1008 that carries it tells this one.
                    arrivals.Changed(1_000L * changes, Stopwatch.GetTimestamp());
                    rounds.Totals(10, new SideTotals(1_000L * changes, changes, 2_000L * changes, changes));
                }

                chat.Write("player" + (lines % 50).ToString(CultureInfo.InvariantCulture), "line " + lines.ToString(CultureInfo.InvariantCulture));
                lines++;
                await Task.Delay(ChatInterval, stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The measurement ended.
        }
    }

    private static int ReadInt(string name, int fallback)
    {
        var text = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(text))
        {
            return fallback;
        }

        // A typo must not silently fall back to the default run.
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= 1
            ? value
            : throw new InvalidOperationException($"{name}='{text}' is not a positive integer.");
    }

    private static string Percentiles(List<double> milliseconds)
    {
        if (milliseconds.Count == 0)
        {
            return "nothing measured";
        }

        milliseconds.Sort();
        double At(double quantile) => milliseconds[Math.Min(milliseconds.Count - 1, (int)(quantile * milliseconds.Count))];
        return string.Create(CultureInfo.InvariantCulture, $"p50 {At(0.50):0.00} ms, p99 {At(0.99):0.00} ms, max {milliseconds[^1]:0.00} ms ({milliseconds.Count} measured)");
    }

    /// <summary>
    /// A minigame zone with the two loops its socket has (SocketSession's work loop, SocketConnection's write loop): a
    /// turn queued for it is taken on the first, and each frame of the turn is handed to the second, which "sends" it.
    /// </summary>
    private sealed class LoopingZone : IZoneWatches
    {
        // The capacities of the socket's own queues (SocketSession.WorkQueueCapacity, SocketConnection.SendQueueCapacity).
        private readonly Channel<IZoneWatch> _work = Channel.CreateBounded<IZoneWatch>(new BoundedChannelOptions(16) { SingleReader = true });
        private readonly Channel<Outgoing> _outbox = Channel.CreateBounded<Outgoing>(new BoundedChannelOptions(256) { SingleReader = true });
        private readonly TotalsArrivals _arrivals;
        private IZoneWatch? _watch;
        private long _delivered;
        private long _turns;

        public LoopingZone(TotalsArrivals arrivals)
        {
            _arrivals = arrivals;
            _ = WorkLoopAsync();
            _ = WriteLoopAsync();
        }

        public WebSocketMessageType PushCodec => WebSocketMessageType.Binary;

        public long Delivered => Volatile.Read(ref _delivered);

        public long Turns => Volatile.Read(ref _turns);

        public void Watch(IZoneWatch watch)
        {
            if (_watch is { } watched && !ReferenceEquals(watched, watch))
            {
                watched.Dispose();
            }

            _watch = watch;
        }

        public void Unwatch(string plugin) => throw new NotSupportedException("Tài Xỉu never leaves a watch.");

        public bool IsWatching(string plugin) => _watch?.Plugin == plugin;

        public IZoneWatch? Watching(string plugin) => IsWatching(plugin) ? _watch : null;

        public bool Waiting(IZoneWatch watch) => _work.Writer.TryWrite(watch);

        public void Complete()
        {
            _watch?.Dispose();
            _work.Writer.TryComplete();
            _outbox.Writer.TryComplete();
        }

        private async Task WorkLoopAsync()
        {
            await foreach (var watch in _work.Reader.ReadAllAsync())
            {
                var frames = await watch.TakeAsync(CancellationToken.None);
                Interlocked.Increment(ref _turns);
                foreach (var frame in frames)
                {
                    _outbox.Writer.TryWrite(frame);
                }

                if (frames.Length > 0)
                {
                    watch.Queued();
                }
            }
        }

        private async Task WriteLoopAsync()
        {
            await foreach (var frame in _outbox.Reader.ReadAllAsync())
            {
                Interlocked.Increment(ref _delivered);
                _arrivals.Arrived(frame);
            }
        }
    }

    /// <summary>A zone without a socket's loops: it only notes that a turn was asked for; the benchmark takes it.</summary>
    private sealed class TurnlessZone : IZoneWatches
    {
        private IZoneWatch? _watch;
        private volatile bool _queued;

        public WebSocketMessageType PushCodec => WebSocketMessageType.Binary;

        public bool Queued => _queued;

        /// <summary>When the turn that waits was asked for (a Stopwatch timestamp).</summary>
        public long QueuedAt { get; private set; }

        public void Watch(IZoneWatch watch) => _watch = watch;

        public void Unwatch(string plugin) => throw new NotSupportedException("Tài Xỉu never leaves a watch.");

        public bool IsWatching(string plugin) => _watch?.Plugin == plugin;

        public IZoneWatch? Watching(string plugin) => IsWatching(plugin) ? _watch : null;

        public bool Waiting(IZoneWatch watch)
        {
            if (!_queued)
            {
                QueuedAt = Stopwatch.GetTimestamp();
            }

            _queued = true;
            return true;
        }

        public ValueTask<Outgoing[]> TakeAsync()
        {
            _queued = false;
            return _watch!.TakeAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// When each change of the totals reached the zones: the 1008 that tells it is one encoded frame shared by every zone,
    /// so its bytes name the narration.
    /// </summary>
    private sealed class TotalsArrivals
    {
        private readonly ConcurrentDictionary<byte[], Narration> _byFrame = new(ReferenceEqualityComparer.Instance);
        private readonly Lock _lock = new();
        private readonly Dictionary<long, long> _changedAt = [];
        private readonly List<Narration> _told = [];
        private volatile bool _measuring;

        public int Narrations
        {
            get
            {
                lock (_lock)
                {
                    return _told.Count;
                }
            }
        }

        public void Measure()
        {
            lock (_lock)
            {
                _byFrame.Clear();
                _changedAt.Clear();
                _told.Clear();
                _measuring = true;
            }
        }

        /// <summary>The totals changed in the store now, Tài's to <paramref name="taiStake"/>: a 1008 will tell it.</summary>
        public void Changed(long taiStake, long timestamp)
        {
            lock (_lock)
            {
                if (_measuring)
                {
                    _changedAt[taiStake] = timestamp;
                }
            }
        }

        public void Arrived(Outgoing frame)
        {
            if (!_measuring || !IsTotals(frame.Bytes))
            {
                return;
            }

            var now = Stopwatch.GetTimestamp();
            if (!_byFrame.TryGetValue(frame.Bytes, out var narration))
            {
                lock (_lock)
                {
                    // The first zone it reached: the change it tells is the one that set the total it carries.
                    if (!_byFrame.TryGetValue(frame.Bytes, out narration))
                    {
                        if (!_changedAt.TryGetValue(TaiStake(frame.Bytes), out var changedAt))
                        {
                            // A change from before the measurement began.
                            return;
                        }

                        narration = new Narration(changedAt, now);
                        _byFrame[frame.Bytes] = narration;
                        _told.Add(narration);
                    }
                }
            }

            narration.Reached(now);
        }

        public string Describe()
        {
            lock (_lock)
            {
                List<double> first = [.. _told.Select(told => Stopwatch.GetElapsedTime(told.ChangedAt, told.First).TotalMilliseconds)];
                List<double> last = [.. _told.Select(told => Stopwatch.GetElapsedTime(told.ChangedAt, told.Last).TotalMilliseconds)];
                List<double> spread = [.. _told.Select(told => Stopwatch.GetElapsedTime(told.First, told.Last).TotalMilliseconds)];
                var zones = _told.Count == 0 ? 0 : _told.Min(told => told.Zones);
                return $"first zone after the change {Percentiles(first)}; last zone after the change {Percentiles(last)}; "
                    + $"first to last zone {Percentiles(spread)}; fewest zones a 1008 reached {zones}";
            }
        }

        /// <summary>One 1008: when the totals it tells changed, and when it reached its first and its last zone.</summary>
        private sealed class Narration(long changedAt, long first)
        {
            private long _last = first;
            private int _zones;

            public long ChangedAt { get; } = changedAt;

            public long First { get; } = first;

            public long Last => Volatile.Read(ref _last);

            public int Zones => Volatile.Read(ref _zones);

            public void Reached(long now)
            {
                Interlocked.Increment(ref _zones);
                long last;
                while ((last = Volatile.Read(ref _last)) < now && Interlocked.CompareExchange(ref _last, now, last) != last)
                {
                    // Another zone's arrival moved it on meanwhile.
                }
            }
        }

        /// <summary>[5,{"cmd":1008,…}] in MessagePack: the bytes of "cmd" followed by 1008 as a uint16 (0xCD 0x03 0xF0).</summary>
        private static bool IsTotals(byte[] bytes)
        {
            ReadOnlySpan<byte> marker = [(byte)'c', (byte)'m', (byte)'d', 0xCD, 0x03, 0xF0];
            return bytes.AsSpan().IndexOf(marker) >= 0;
        }

        /// <summary>Tài's total of a 1008: gi[0].B.tB.</summary>
        private static long TaiStake(byte[] bytes) =>
            System.Text.Json.Nodes.JsonNode.Parse(MessagePack.MessagePackSerializer.ConvertToJson(bytes))![1]!["gi"]![0]!["B"]!["tB"]!.GetValue<long>();
    }

    /// <summary>The thread pool's queue length, read on a thread of its own as often as the machine allows.</summary>
    private sealed class QueueSampler
    {
        private readonly Thread _thread;
        private volatile bool _stop;

        public QueueSampler() => _thread = new Thread(Run) { IsBackground = true, Name = "narrator-bench-queue" };

        public long Max { get; private set; }

        public TimeSpan LongestAbove { get; private set; }

        public long Samples { get; private set; }

        public void Start() => _thread.Start();

        public void Stop()
        {
            _stop = true;
            _thread.Join();
        }

        private void Run()
        {
            long aboveSince = 0;
            while (!_stop)
            {
                var pending = ThreadPool.PendingWorkItemCount;
                var now = Stopwatch.GetTimestamp();
                Samples++;
                Max = Math.Max(Max, pending);
                if (pending > QueueThreshold)
                {
                    if (aboveSince == 0)
                    {
                        aboveSince = now;
                    }

                    var above = Stopwatch.GetElapsedTime(aboveSince, now);
                    if (above > LongestAbove)
                    {
                        LongestAbove = above;
                    }
                }
                else
                {
                    aboveSince = 0;
                }

                Thread.SpinWait(2_000);
            }
        }
    }

    /// <summary>A work item queued to the pool every 5 ms from a thread of its own: how long each waited for a pool thread.</summary>
    private sealed class PoolProbe
    {
        private readonly Thread _thread;
        private readonly List<double> _delays = [];
        private volatile bool _stop;

        public PoolProbe() => _thread = new Thread(Run) { IsBackground = true, Name = "narrator-bench-probe" };

        public void Start() => _thread.Start();

        public void Stop()
        {
            _stop = true;
            _thread.Join();
        }

        public string Describe()
        {
            lock (_delays)
            {
                return Percentiles([.. _delays]);
            }
        }

        private void Run()
        {
            var next = Stopwatch.GetTimestamp();
            var step = (long)(ProbeInterval.TotalSeconds * Stopwatch.Frequency);
            while (!_stop)
            {
                var queued = Stopwatch.GetTimestamp();
                ThreadPool.UnsafeQueueUserWorkItem(
                    static state =>
                    {
                        var delay = Stopwatch.GetElapsedTime(state.Queued).TotalMilliseconds;
                        lock (state.Delays)
                        {
                            state.Delays.Add(delay);
                        }
                    },
                    (Queued: queued, Delays: _delays),
                    preferLocal: false);
                next += step;
                while (Stopwatch.GetTimestamp() < next && !_stop)
                {
                    Thread.SpinWait(200);
                }
            }
        }
    }
}
