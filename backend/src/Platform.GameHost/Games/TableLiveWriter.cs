using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.Games;

/// <summary>
/// The admin's live view of this host's tables (docs/THIET-KE-ADMIN-GAME-BAI.md §7). Every <see cref="Period"/>: which of the
/// host's tables the admin's page watches now (game.card_table_watch, asked again by the page every few seconds); for each,
/// the round in play there and its record so far — asked of the table on its own loop (<see cref="TableHost.RecordAsync"/>) —
/// written into game.card_table_live; and the rows of this host's tables it did not write now deleted, with those of tables
/// no longer open. Nobody watching costs one small read a period, and no row with a card in it is left behind for long.
/// The view's loss alone if anything fails: nothing of a round or its money goes through here. Not of the frame's core (Tables/):
/// a host's service beside the tables, as the card bots' director is.
/// </summary>
internal sealed partial class TableLiveWriter(TableHost host, CardTableLiveStore store, TimeProvider time, ILogger<TableLiveWriter> logger) : BackgroundService
{
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(1);

    // Every this many periods the rows of tables no longer open are swept even when this host wrote nothing.
    private const int SweepEvery = 30;

    private int _wrote;
    private int _passes;

    /// <summary>One pass; how many tables' records it wrote.</summary>
    public async Task<int> PassAsync(CancellationToken cancellationToken)
    {
        var tables = host.Look().Select(look => look.TableId).ToArray();
        var watched = await store.WatchedAsync(tables, cancellationToken).ConfigureAwait(false);
        var written = new List<long>(watched.Count);
        foreach (var tableId in watched)
        {
            if (await host.RecordAsync(tableId, cancellationToken).ConfigureAwait(false) is { } live)
            {
                await store.WriteAsync(tableId, live.RoundId, live.Record.Format, live.Record.Bytes, cancellationToken).ConfigureAwait(false);
                written.Add(tableId);
            }
        }

        // What was written before and not now (a watch that ended, a round that ended), and what an earlier process left.
        if (_wrote > 0 || written.Count > 0 || ++_passes % SweepEvery == 0)
        {
            await store.ClearAsync(tables, [.. written], cancellationToken).ConfigureAwait(false);
        }

        _wrote = written.Count;
        return written.Count;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Period, time);
        var failures = 0;
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await PassAsync(stoppingToken).ConfigureAwait(false);
                    failures = 0;
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    // Said once, then every minute while it lasts: a database away for a while is one line, not sixty.
                    if (failures++ % 60 == 0)
                    {
                        Log.Failed(logger, ex, failures);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "The admin's live view of the card tables could not be written ({Failures} pass(es) in a row); the next pass in a second")]
        public static partial void Failed(ILogger logger, Exception exception, int failures);
    }
}
