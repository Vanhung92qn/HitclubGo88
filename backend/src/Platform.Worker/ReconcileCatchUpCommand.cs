using Platform.Infrastructure.Persistence;
using Platform.Infrastructure.Reconciliation;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll reconcile-catch-up</c>: the operator's catch-up (step M5c, <see cref="CatchUpReconciliation"/>) — one run
/// of <see cref="LedgerReconciler"/> with the worker's configuration and database role, allowed
/// <see cref="LedgerReconciler.CatchUpLimit"/> for the whole run and each statement, then kept in report.reconcile_run, so that the round
/// checks' windows move when the periodic runs cannot read them in their 2 minutes a statement. By a person, from docs/VAN-HANH.md. Prints
/// as <c>reconcile</c> does (<see cref="ReconcileCommand"/>, which keeps no row) and exits 0 clean, 1 not clean, 2 could not run, 3 ran
/// but not known kept.
/// </summary>
internal static class ReconcileCatchUpCommand
{
    public const string Name = "reconcile-catch-up";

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
                .AddLedgerCatchUp(configuration)
                .BuildServiceProvider();
            // The run's limit is the reconciler's own (CatchUpReconciliation): nothing else gives it up.
            return await CatchUpReconciliation.RunAsync(
                services.GetRequiredService<LedgerReconciler>(), services.GetRequiredService<ReconcileRunStore>(), TimeProvider.System,
                Console.Out, Console.Error, CancellationToken.None);
        }
        catch (InvalidOperationException ex)
        {
            // No connection string, or a reconciliation setting out of range: not a worker's container.
            Console.WriteLine(OneShotReconciliation.CouldNotRunLine(ex));
            return OneShotReconciliation.CouldNotRun;
        }
    }
}
