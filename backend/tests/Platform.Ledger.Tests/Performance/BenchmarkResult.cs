using System.Diagnostics;
using System.Globalization;

namespace Platform.Ledger.Tests.Performance;

/// <summary>One measured scenario: committed postings, wall time, latency percentiles, where the server waited.</summary>
/// <param name="Notify">The outbox wake-up loop ran ("on", as in a host) or not ("off": no NOTIFY at all; risk P4-R2).</param>
/// <param name="Notifications">NOTIFYs a listener on the outbox channel received during the measured window.</param>
/// <param name="LedgerWarnings">Warnings and errors logged by the ledger (deadlock retries, relay wake-up failures).</param>
internal sealed record BenchmarkResult(
    string Scenario,
    string Notify,
    long Notifications,
    int Workers,
    long Committed,
    long Failures,
    int LedgerWarnings,
    TimeSpan Wall,
    double P50Milliseconds,
    double P95Milliseconds,
    double P99Milliseconds,
    double MaxMilliseconds,
    string TopWaits)
{
    public const string Header =
        "| scenario | notify | NOTIFYs | workers | committed | tx/s | p50 ms | p95 ms | p99 ms | max ms | ledger warnings | failures | server waits (share of busy-backend samples) |\n"
        + "|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|";

    public double PerSecond => Committed / Wall.TotalSeconds;

    public static BenchmarkResult From(
        string scenario,
        string notify,
        long notifications,
        int workers,
        IReadOnlyCollection<long> latencyTicks,
        long failures,
        int ledgerWarnings,
        TimeSpan wall,
        string topWaits)
    {
        var sorted = latencyTicks.Order().ToArray();
        return new BenchmarkResult(
            scenario,
            notify,
            notifications,
            workers,
            sorted.Length - failures,
            failures,
            ledgerWarnings,
            wall,
            Percentile(sorted, 0.50),
            Percentile(sorted, 0.95),
            Percentile(sorted, 0.99),
            sorted.Length == 0 ? 0 : Milliseconds(sorted[^1]),
            topWaits);
    }

    public string ToRow() => string.Create(
        CultureInfo.InvariantCulture,
        $"| {Scenario} | {Notify} | {Notifications} | {Workers} | {Committed} | {PerSecond:0} | {P50Milliseconds:0.00} | {P95Milliseconds:0.00} | {P99Milliseconds:0.00} | {MaxMilliseconds:0.0} | {LedgerWarnings} | {Failures} | {TopWaits} |");

    /// <summary>Nearest-rank percentile.</summary>
    private static double Percentile(long[] sorted, double fraction) =>
        sorted.Length == 0 ? 0 : Milliseconds(sorted[Math.Max(0, (int)Math.Ceiling(fraction * sorted.Length) - 1)]);

    private static double Milliseconds(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
}
