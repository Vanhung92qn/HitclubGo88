namespace Platform.Infrastructure.Diagnostics;

/// <summary>
/// Durations in log-linear buckets, lock-free for thousands of sockets recording at once. Each bucket is 2 % wider than
/// the one below it, from 10 µs up to about 76 s (longer lands in the last bucket), so a percentile read back is at most
/// 2 % above the true value; the maximum is kept exactly and caps every percentile. Used by the load generator and by the
/// game host's metrics line alike.
/// </summary>
public sealed class LatencyHistogram
{
    private const double Growth = 1.02;
    private const double FirstUpperMicroseconds = 10;
    private const int BucketCount = 800;

    private static readonly double LogGrowth = Math.Log(Growth);

    private readonly long[] _buckets = new long[BucketCount];
    private long _count;
    private long _maxTicks;

    public long Count => Interlocked.Read(ref _count);

    public TimeSpan? Max => Count == 0 ? null : TimeSpan.FromTicks(Interlocked.Read(ref _maxTicks));

    public void Record(TimeSpan duration)
    {
        var ticks = Math.Max(duration.Ticks, 0);
        var microseconds = ticks / (double)TimeSpan.TicksPerMicrosecond;
        var bucket = microseconds <= FirstUpperMicroseconds
            ? 0
            : Math.Min(BucketCount - 1, (int)Math.Ceiling(Math.Log(microseconds / FirstUpperMicroseconds) / LogGrowth));
        Interlocked.Increment(ref _buckets[bucket]);
        Interlocked.Increment(ref _count);

        long seen;
        while (ticks > (seen = Interlocked.Read(ref _maxTicks)) && Interlocked.CompareExchange(ref _maxTicks, ticks, seen) != seen)
        {
        }
    }

    /// <summary>The smallest duration that at least <paramref name="quantile"/> of the samples do not exceed; null when empty.</summary>
    public TimeSpan? Percentile(double quantile)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(quantile, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quantile, 1);

        var total = Count;
        if (total == 0)
        {
            return null;
        }

        var rank = (long)Math.Ceiling(quantile * total);
        long cumulative = 0;
        for (var bucket = 0; bucket < BucketCount; bucket++)
        {
            cumulative += Interlocked.Read(ref _buckets[bucket]);
            if (cumulative >= rank)
            {
                // The last bucket has no upper bound: everything beyond ~76 s lands there.
                var upper = bucket == BucketCount - 1
                    ? long.MaxValue
                    : (long)(FirstUpperMicroseconds * Math.Pow(Growth, bucket) * TimeSpan.TicksPerMicrosecond);
                return TimeSpan.FromTicks(Math.Min(upper, Interlocked.Read(ref _maxTicks)));
            }
        }

        return Max;
    }
}
