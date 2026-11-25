using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Infrastructure.Ledger.Compaction;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>
/// Runs <see cref="LedgerReconciler"/> when the host starts, then every <see cref="ReconciliationOptions.Interval"/>; and, given
/// <paramref name="runs"/>, keeps each run for the admin's page (<see cref="ReconcileRunStore"/>) — after the run, its own loss
/// alone if it cannot be kept. Given <paramref name="statistics"/>, it first adds their table-stack rounds to the days the release
/// before V505 rolled up without them (<see cref="StatisticsSupplementAtStart"/>), so that its first run reads every day whole.
/// </summary>
public sealed partial class ReconciliationService(
    LedgerReconciler reconciler,
    IOptions<ReconciliationOptions> options,
    TimeProvider timeProvider,
    ILogger<ReconciliationService> logger,
    ReconcileRunStore? runs = null,
    StatisticsSupplementAtStart? statistics = null) : BackgroundService
{
    private readonly TimeSpan _interval = ValidatedInterval(options);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_interval, timeProvider);
        try
        {
            // Here, not in a start of its own: nothing but this job's first run waits for it. It never throws but when stopping.
            if (statistics is not null)
            {
                await statistics.RunAsync(stoppingToken).ConfigureAwait(false);
            }

            do
            {
                try
                {
                    var report = await reconciler.RunAsync(stoppingToken).ConfigureAwait(false);
                    await KeepAsync(() => runs!.WriteAsync(report, stoppingToken), stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    // A run that could not happen is not a clean run: say so every time, then try again next period.
                    Log.RunFailed(logger, ex, _interval);
                    await KeepAsync(() => runs!.WriteFailedAsync(ex.GetType().Name, stoppingToken), stoppingToken).ConfigureAwait(false);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }

    // A run kept for the admin's page: nothing of the reconciliation waits on it, and a failure to keep it is one log line.
    private async Task KeepAsync(Func<Task> keep, CancellationToken stoppingToken)
    {
        if (runs is null)
        {
            return;
        }

        try
        {
            await keep().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            Log.RunNotKept(logger, ex);
        }
    }

    private static TimeSpan ValidatedInterval(IOptions<ReconciliationOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Value.Validate();
        return options.Value.Interval;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error,
            Message = "Reconciliation could not run, so the ledger is NOT known to be consistent; next attempt in {Interval}")]
        public static partial void RunFailed(ILogger logger, Exception exception, TimeSpan interval);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Reconciliation: the run could not be kept for the admin's page (report.reconcile_run); the reconciliation is not affected")]
        public static partial void RunNotKept(ILogger logger, Exception exception);
    }
}
