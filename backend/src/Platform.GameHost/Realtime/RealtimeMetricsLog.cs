using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Cluster;
using Platform.Infrastructure.Diagnostics;

namespace Platform.GameHost.Realtime;

/// <summary>
/// Every <see cref="RealtimeOptions.MetricsLogInterval"/>, one log line with the gateway's numbers since the last one: the
/// meters of <see cref="RealtimeMetrics"/> read in process (a <see cref="MeterListener"/> on that very meter) with this
/// host's cluster bus's (<see cref="PostgresClusterBus.MeterName"/>, made by the same meter factory), and the runtime's own
/// (garbage-collection pauses, heap, thread pool, CPU). Until a collector exists (P7) this is how numbers
/// leave the host; the staging stack's load runs read it (deploy/scripts/load.sh). A measurement costs a dictionary lookup
/// and an atomic add.
/// </summary>
internal sealed partial class RealtimeMetricsLog(
    RealtimeOptions options,
    RealtimeMetrics metrics,
    DatabaseGate gate,
    TimeProvider time,
    ILogger<RealtimeMetricsLog> logger) : BackgroundService
{
    private readonly Tally _tally = new();
    private MeterListener? _listener;
    private PeriodicTimer? _timer;
    private RuntimeSample _before;

    /// <summary>
    /// Listening and the clock start HERE, before the host serves its first socket: since .NET 10 ExecuteAsync runs on
    /// the thread pool, as a task of its own, and may start after the first measurements — lost — and after a clock moved
    /// meanwhile, its interval then missed.
    /// </summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        if (options.MetricsLogInterval is { } interval)
        {
            _listener = new MeterListener();
            _listener.InstrumentPublished = (instrument, subscriber) =>
            {
                if (ReferenceEquals(instrument.Meter, metrics.Meter) || IsThisHosts(instrument.Meter, TaiXiuMetrics.MeterName))
                {
                    subscriber.EnableMeasurementEvents(instrument, _tally);
                }
                else if (IsThisHosts(instrument.Meter, PostgresClusterBus.MeterName))
                {
                    subscriber.EnableMeasurementEvents(instrument, _tally);
                    // Printed at 0 too: a check that the bus read every payload must tell "none unreadable" from "no bus
                    // number in the line" — a counter left out at 0 made both look alike (review P4.6 round 3).
                    _tally.AlwaysPrint(instrument);
                }
            };
            _listener.SetMeasurementEventCallback<long>(static (instrument, value, tags, state) =>
            {
                if (instrument is Histogram<long>)
                {
                    ((Tally)state!).Depth(instrument, value);
                }
                else
                {
                    ((Tally)state!).Add(instrument, value, tags);
                }
            });
            _listener.SetMeasurementEventCallback<double>(static (instrument, value, tags, state) => ((Tally)state!).Record(instrument, value, tags));
            _listener.Start();
            _timer = new PeriodicTimer(interval, time);
            _before = RuntimeSample.Take(time);
        }

        return base.StartAsync(cancellationToken);
    }

    /// <summary>
    /// A meter of this host — its cluster bus's, its games' (<see cref="TaiXiuMetrics"/>): that name, and the same meter
    /// factory (its scope). Another host in this process — tests run several — has its own factory, and its numbers stay out
    /// of this line.
    /// </summary>
    private bool IsThisHosts(Meter meter, string name) => meter.Name == name && ReferenceEquals(meter.Scope, metrics.Meter.Scope);

    public override void Dispose()
    {
        _listener?.Dispose();
        _timer?.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_timer is null)
        {
            return;
        }

        try
        {
            while (await _timer.WaitForNextTickAsync(stoppingToken))
            {
                var now = RuntimeSample.Take(time);
                // Drained at every tick, the line written or not: each line covers its own interval — the time that
                // really passed since the line before, not the nominal interval: a tick a busy host delivers late must
                // not inflate the rates.
                var snapshot = _tally.Drain(time.GetElapsedTime(_before.At, now.At), _before, now, gate.InUse);
                Log.Snapshot(logger, snapshot);
                _before = now;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping.
        }
    }

    /// <summary>
    /// What the runtime itself counts, sampled at each line, and when. The heap and the promoted bytes are as the last
    /// collection left them (0 before the first one). Allocated bytes tell a collection driven by the allocation rate from
    /// one driven by survival (docs/THIET-KE-P4.md §12.1); the heap count is the runtime's own report, which DATAS moves.
    /// </summary>
    private readonly record struct RuntimeSample(
        long At,
        TimeSpan GcPause,
        int Gen0,
        int Gen1,
        int Gen2,
        long HeapBytes,
        long PromotedBytes,
        long AllocatedBytes,
        long HeapCount,
        long WorkingSet,
        long ThreadPoolCompleted,
        TimeSpan Cpu)
    {
        public static RuntimeSample Take(TimeProvider time)
        {
            var last = GC.GetGCMemoryInfo(GCKind.Any);
            return new(
                time.GetTimestamp(),
                GC.GetTotalPauseDuration(),
                GC.CollectionCount(0),
                GC.CollectionCount(1),
                GC.CollectionCount(2),
                last.HeapSizeBytes,
                last.PromotedBytes,
                GC.GetTotalAllocatedBytes(precise: false),
                GC.GetConfigurationVariables().TryGetValue("HeapCount", out var heaps) ? Convert.ToInt64(heaps, CultureInfo.InvariantCulture) : 0,
                Environment.WorkingSet,
                ThreadPool.CompletedWorkItemCount,
                Environment.CpuUsage.TotalTime);
        }
    }

    /// <summary>
    /// By instrument and tag values ("realtime.closes|1008 no login"): sums — counters since the last line, up-down
    /// counters since the start — and durations, one histogram each since the last line.
    /// </summary>
    private sealed class Tally
    {
        private readonly ConcurrentDictionary<(Instrument Instrument, string? Tag), StrongBox<long>> _sums = new();
        private ConcurrentDictionary<(Instrument Instrument, string? Tag), LatencyHistogram> _durations = new();
        private ConcurrentDictionary<Instrument, DepthHistogram> _depths = new();

        // Counters printed at 0 too, by their untagged key — unless they count by tag, where that key means nothing.
        private readonly ConcurrentDictionary<Instrument, byte> _alwaysPrinted = new();

        public void AlwaysPrint(Instrument instrument)
        {
            _alwaysPrinted.TryAdd(instrument, 0);
            _sums.GetOrAdd((instrument, null), static _ => new StrongBox<long>());
        }

        public void Add(Instrument instrument, long value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            var sum = _sums.GetOrAdd((instrument, TagOf(tags)), static _ => new StrongBox<long>());
            Interlocked.Add(ref sum.Value, value);
        }

        public void Record(Instrument instrument, double milliseconds, ReadOnlySpan<KeyValuePair<string, object?>> tags) =>
            _durations.GetOrAdd((instrument, TagOf(tags)), static _ => new LatencyHistogram()).Record(TimeSpan.FromMilliseconds(milliseconds));

        public void Depth(Instrument instrument, long value) => _depths.GetOrAdd(instrument, static _ => new DepthHistogram()).Record(value);

        public string Drain(TimeSpan elapsed, RuntimeSample before, RuntimeSample now, int gateInUse)
        {
            var durations = Interlocked.Exchange(ref _durations, new ConcurrentDictionary<(Instrument, string?), LatencyHistogram>());
            var depths = Interlocked.Exchange(ref _depths, new ConcurrentDictionary<Instrument, DepthHistogram>());
            var counts = new SortedDictionary<string, long>(StringComparer.Ordinal);
            var tagged = _sums.Keys.Where(key => key.Tag is not null).Select(key => key.Instrument).ToHashSet();
            foreach (var ((instrument, tag), sum) in _sums)
            {
                var value = instrument is UpDownCounter<long> ? Volatile.Read(ref sum.Value) : Interlocked.Exchange(ref sum.Value, 0);
                if (value != 0 || instrument is UpDownCounter<long> || (tag is null && _alwaysPrinted.ContainsKey(instrument) && !tagged.Contains(instrument)))
                {
                    counts[Key(instrument, tag)] = value;
                }
            }

            var timings = new SortedDictionary<string, object>(StringComparer.Ordinal);
            foreach (var ((instrument, tag), histogram) in durations)
            {
                timings[Key(instrument, tag)] = new
                {
                    count = histogram.Count,
                    p50 = Ms(histogram.Percentile(0.5)),
                    p99 = Ms(histogram.Percentile(0.99)),
                    max = Ms(histogram.Max),
                };
            }

            var sizes = new SortedDictionary<string, object>(StringComparer.Ordinal);
            foreach (var (instrument, histogram) in depths)
            {
                sizes[instrument.Name] = new { count = histogram.Count, p50 = histogram.Percentile(0.5), p99 = histogram.Percentile(0.99), max = histogram.Max };
            }

            var seconds = elapsed.TotalSeconds;
            return JsonSerializer.Serialize(new
            {
                seconds = Math.Round(seconds, 3),
                counts,
                timings,
                sizes,
                gateInUse,
                gc = new
                {
                    pauseMs = Math.Round((now.GcPause - before.GcPause).TotalMilliseconds, 1),
                    gen0 = now.Gen0 - before.Gen0,
                    gen1 = now.Gen1 - before.Gen1,
                    gen2 = now.Gen2 - before.Gen2,
                    heapAfterGcMb = Math.Round(now.HeapBytes / 1048576.0, 1),
                    promotedLastMb = Math.Round(now.PromotedBytes / 1048576.0, 1),
                    allocatedMb = Math.Round((now.AllocatedBytes - before.AllocatedBytes) / 1048576.0, 1),
                    heaps = now.HeapCount,
                },
                threadPoolItems = now.ThreadPoolCompleted - before.ThreadPoolCompleted,
                threadPoolQueue = ThreadPool.PendingWorkItemCount,
                threads = ThreadPool.ThreadCount,
                // Of one core, as docker stats counts it.
                cpuPercent = seconds > 0 ? Math.Round(100 * (now.Cpu - before.Cpu).TotalSeconds / seconds, 1) : 0,
                workingSetMb = Math.Round(now.WorkingSet / 1048576.0, 1),
            });
        }

        private static double? Ms(TimeSpan? value) => value is { } v ? Math.Round(v.TotalMilliseconds, 3) : null;

        private static string Key(Instrument instrument, string? tag) => tag is null ? instrument.Name : instrument.Name + "|" + tag;

        /// <summary>
        /// One tag: its value, no allocation (a ping's frame type). More: joined, a small allocation — closes, LogIns and
        /// lobby pushes, each far rarer than frames.
        /// </summary>
        private static string? TagOf(ReadOnlySpan<KeyValuePair<string, object?>> tags) => tags.Length switch
        {
            0 => null,
            1 => tags[0].Value as string,
            _ => string.Join(' ', tags.ToArray().Select(t => t.Value)),
        };
    }

    /// <summary>
    /// Small whole numbers counted exactly: a send queue holds at most 256 frames. Larger values share the last slot; the
    /// maximum is kept exactly and stands for them.
    /// </summary>
    private sealed class DepthHistogram
    {
        private const int Slots = 1024;

        private readonly long[] _counts = new long[Slots];
        private long _count;
        private long _max;

        public long Count => Interlocked.Read(ref _count);

        public long Max => Interlocked.Read(ref _max);

        public void Record(long value)
        {
            Interlocked.Increment(ref _counts[Math.Clamp(value, 0, Slots - 1)]);
            Interlocked.Increment(ref _count);
            long seen;
            while (value > (seen = Interlocked.Read(ref _max)) && Interlocked.CompareExchange(ref _max, value, seen) != seen)
            {
            }
        }

        /// <summary>The smallest value that at least <paramref name="quantile"/> of the samples do not exceed.</summary>
        public long Percentile(double quantile)
        {
            var rank = (long)Math.Ceiling(quantile * Count);
            long cumulative = 0;
            for (var slot = 0; slot < Slots - 1; slot++)
            {
                cumulative += Interlocked.Read(ref _counts[slot]);
                if (cumulative >= rank)
                {
                    return slot;
                }
            }

            return Max;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Realtime metrics {Snapshot}")]
        public static partial void Snapshot(ILogger logger, string snapshot);
    }
}
