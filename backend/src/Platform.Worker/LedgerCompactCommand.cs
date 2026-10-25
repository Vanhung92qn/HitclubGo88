using Platform.Core.Time;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Persistence;
using Platform.Infrastructure.Reconciliation;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll ledger-compact --by &lt;name&gt; [--dry-run]</c>: one ledger compaction
/// (<see cref="CompactionCommand"/>, docs/THIET-KE-P7B.md §8) with the worker's own configuration and database role, run
/// once in its container (docker exec) by a person — or, for the drill, by a container of the worker's image joined to a
/// restored copy (docs/VAN-HANH.md). Prints one JSON line on stdout — no log line, no credential — and exits 0 done (or
/// planned), 1 done but the books do not reconcile after it, 3 refused (nothing changed), 4 could not run.
/// </summary>
internal static class LedgerCompactCommand
{
    public const string Name = "ledger-compact";

    /// <summary>A first run on a large database rolls up and compacts weeks at once: hours, not minutes.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromHours(6);

    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
            var timeZoneId = configuration["BusinessCalendar:TimeZoneId"] ?? BusinessCalendar.DefaultTimeZoneId;
            // No logging provider: stdout carries the answer alone. Nothing here runs the hosted services registered beside.
            await using var services = new ServiceCollection()
                .AddLogging()
                .AddSingleton(TimeProvider.System)
                .AddSingleton(BusinessCalendar.FromTimeZoneId(timeZoneId))
                .AddPlatformDatabase(configuration)
                .AddLedgerReconciliation(configuration)
                .AddLedgerCompaction(configuration)
                .BuildServiceProvider();
            using var patience = new CancellationTokenSource(Patience);
            return await CompactionCommand.RunAsync(
                services.GetRequiredService<LedgerCompactor>(), args[1..], Console.Out, Console.Error, patience.Token);
        }
        catch (InvalidOperationException ex)
        {
            // No connection string, no time zone data, a setting out of range: not a worker's container.
            await Console.Error.WriteLineAsync($"{Name} could not run: {ex.Message}");
            return CompactionCommand.CouldNotRun;
        }
    }
}
