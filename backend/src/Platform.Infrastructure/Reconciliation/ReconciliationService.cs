using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>Runs <see cref="LedgerReconciler"/> when the host starts, then every <see cref="ReconciliationOptions.Interval"/>.</summary>
public sealed partial class ReconciliationService(
    LedgerReconciler reconciler,
    IOptions<ReconciliationOptions> options,
    TimeProvider timeProvider,
    ILogger<ReconciliationService> logger) : BackgroundService
{
    private readonly TimeSpan _interval = ValidatedInterval(options);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_interval, timeProvider);
        try
        {
            do
            {
                try
                {
                    await reconciler.RunAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    // A run that could not happen is not a clean run: say so every time, then try again next period.
                    Log.RunFailed(logger, ex, _interval);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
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
    }
}
