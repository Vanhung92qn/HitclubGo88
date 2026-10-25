using System.Globalization;
using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Performance;

/// <summary>
/// Samples <c>pg_stat_activity</c> of the benchmark database while it runs: for each busy client backend, what it is
/// waiting on (a lock, WAL flush, the client...) or "CPU" when it waits on nothing. Explains a throughput number
/// with evidence instead of a guess.
/// </summary>
internal static class WaitEventSampler
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(50);

    public static async Task<Dictionary<string, long>> SampleUntilAsync(TestDatabase db, CancellationToken stop)
    {
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        await using var connection = await db.Admin.OpenConnectionAsync(CancellationToken.None);
        while (!stop.IsCancellationRequested)
        {
            await using (var command = new NpgsqlCommand(
                """
                SELECT CASE WHEN state = 'idle in transaction' THEN 'Client:waiting for the client inside a transaction'
                            ELSE coalesce(wait_event_type || ':' || wait_event, 'CPU') END,
                       count(*)
                  FROM pg_stat_activity
                 WHERE datname = current_database()
                   AND backend_type = 'client backend'
                   AND state <> 'idle'
                   AND pid <> pg_backend_pid()
                 GROUP BY 1
                """,
                connection))
            await using (var reader = await command.ExecuteReaderAsync(CancellationToken.None))
            {
                while (await reader.ReadAsync(CancellationToken.None))
                {
                    counts[reader.GetString(0)] = counts.GetValueOrDefault(reader.GetString(0)) + reader.GetInt64(1);
                }
            }

            try
            {
                await Task.Delay(Interval, stop);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        return counts;
    }

    public static string Top(Dictionary<string, long> counts, int take)
    {
        var total = counts.Values.Sum();
        return total == 0
            ? "no samples"
            : string.Join(
                ", ",
                counts.OrderByDescending(c => c.Value)
                    .Take(take)
                    .Select(c => string.Create(CultureInfo.InvariantCulture, $"{c.Key} {100.0 * c.Value / total:0}%")));
    }
}
