using Platform.Infrastructure.Persistence;
using Platform.Infrastructure.Reconciliation;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll reconcile</c>: one run of <see cref="LedgerReconciler"/> with the worker's own
/// configuration and database role, on demand — deploy/scripts/load.sh runs it in the worker's container (docker exec) once
/// a load run has ended, instead of waiting for the periodic job's next turn. Prints one line on stdout (clean, or NOT clean
/// with its counts, as the job's log lines say), each violation on stderr — no log line, no credential — and exits 0 when
/// clean, 1 when not, 2 when it could not run (<see cref="OneShotReconciliation"/>).
/// </summary>
internal static class ReconcileCommand
{
    public const string Name = "reconcile";

    /// <summary>Every check scans its tables in full: minutes at most, on a database a load run filled.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(5);

    public static async Task<int> RunAsync(string[] args)
    {
        if (args is not [Name])
        {
            await Console.Error.WriteLineAsync($"usage: {Name}");
            return OneShotReconciliation.CouldNotRun;
        }

        try
        {
            var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
            // No logging provider: stdout carries the answer alone. The periodic job registered beside the reconciler never
            // starts: nothing here runs hosted services.
            await using var services = new ServiceCollection()
                .AddLogging()
                .AddSingleton(TimeProvider.System)
                .AddPlatformDatabase(configuration)
                .AddLedgerReconciliation(configuration)
                .BuildServiceProvider();
            using var patience = new CancellationTokenSource(Patience);
            return await OneShotReconciliation.RunAsync(
                services.GetRequiredService<LedgerReconciler>(), Console.Out, Console.Error, patience.Token);
        }
        catch (InvalidOperationException ex)
        {
            // No connection string, or a reconciliation setting out of range: not a worker's container.
            Console.WriteLine(OneShotReconciliation.CouldNotRunLine(ex));
            return OneShotReconciliation.CouldNotRun;
        }
    }
}
