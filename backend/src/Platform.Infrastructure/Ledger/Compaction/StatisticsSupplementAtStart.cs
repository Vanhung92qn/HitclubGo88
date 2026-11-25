using Microsoft.Extensions.Logging;
using Npgsql;

namespace Platform.Infrastructure.Ledger.Compaction;

/// <summary>
/// The statistics supplemented when the worker starts (<see cref="StatisticsSupplement.RunAsync"/>): the days the release before this
/// one rolled up without their table-stack rounds, up to the deploy that replaced it. The reconciliation's periodic job
/// (ReconciliationService) runs it before its first run — that run reads every day supplemented — and nothing else waits for it: not
/// the host's start, not its health, not another service. A failure is logged, never thrown: the worker serves on, the reconciliation
/// names the days left (RolledUpDayHasItsTableStacks), and the next compaction run tries again before anything else.
/// </summary>
public sealed partial class StatisticsSupplementAtStart(NpgsqlDataSource dataSource, ILogger<StatisticsSupplementAtStart> logger)
{
    /// <summary>Who supplements, as each day's mark says.</summary>
    public const string By = "worker start";

    /// <summary>The longest the reconciliation's first run waits for it: a day takes well under a second, a month of them a few.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromMinutes(2);

    /// <summary>Supplements every rolled-up day still without its mark; returns once done, given up (logged) or stopped.</summary>
    /// <exception cref="OperationCanceledException">Only when <paramref name="cancellationToken"/> stops it.</exception>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(Patience);
        try
        {
            var days = await StatisticsSupplement.RunAsync(dataSource, By, logger, patience.Token).ConfigureAwait(false);
            Log.Done(logger, days.Count);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            Log.Failed(logger, ex, Patience);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Statistics: {Days} rolled-up days had their table-stack rounds added at the worker's start")]
        public static partial void Done(ILogger logger, int days);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "Statistics: the table-stack rounds could not be added to the rolled-up days at the worker's start (or not within {Patience}); the reconciliation names the days left, the next compaction run tries again")]
        public static partial void Failed(ILogger logger, Exception exception, TimeSpan patience);
    }
}
