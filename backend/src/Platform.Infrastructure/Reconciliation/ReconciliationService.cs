using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Infrastructure.Ledger.Compaction;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>
/// Runs <see cref="LedgerReconciler"/> <see cref="ReconciliationOptions.FirstRunDelay"/> after the host starts, then again each
/// time <see cref="ReconciliationOptions.Interval"/> has passed since the run before ENDED; and, given <paramref name="runs"/>,
/// keeps each run for the admin's page (<see cref="ReconcileRunStore"/>) — after the run, its own loss alone if it cannot be
/// kept. Given <paramref name="statistics"/>, it first adds their table-stack rounds to the days the release before V505 rolled
/// up without them (<see cref="StatisticsSupplementAtStart"/>), so that its first run reads every day whole.
/// </summary>
public sealed partial class ReconciliationService(
    LedgerReconciler reconciler,
    IOptions<ReconciliationOptions> options,
    TimeProvider timeProvider,
    ILogger<ReconciliationService> logger,
    ReconcileRunStore? runs = null,
    StatisticsSupplementAtStart? statistics = null) : BackgroundService
{
    private readonly ReconciliationOptions _options = Validated(options);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // A deploy's probe reads the games' status right after the rollout: the job, the supplement with it, waits first.
            if (_options.FirstRunDelay > TimeSpan.Zero)
            {
                await Task.Delay(_options.FirstRunDelay, timeProvider, stoppingToken).ConfigureAwait(false);
            }

            // Here, not in a start of its own: nothing but this job's first run waits for it. It never throws but when stopping.
            if (statistics is not null)
            {
                await statistics.RunAsync(stoppingToken).ConfigureAwait(false);
            }

            while (true)
            {
                try
                {
                    var report = await reconciler.RunAsync(stoppingToken).ConfigureAwait(false);
                    await KeepAsync(() => runs!.WriteAsync(report, stoppingToken), stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    // A run that could not happen is not a clean run: say so every time, then try again after the pause.
                    Log.RunFailed(logger, ex, _options.Interval);
                    await KeepAsync(() => runs!.WriteFailedAsync(ex.GetType().Name, stoppingToken), stoppingToken).ConfigureAwait(false);
                }

                // The pause starts when the run has ended, not when it began: a PeriodicTimer here (until 2026-12-14) counted
                // from the start, so a run longer than the interval — 250–450 s against 300 on production — was followed by
                // the next at once, and a run was always open on the database.
                await Task.Delay(_options.Interval, timeProvider, stoppingToken).ConfigureAwait(false);
            }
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

    private static ReconciliationOptions Validated(IOptions<ReconciliationOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Value.Validate();
        return options.Value;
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
