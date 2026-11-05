using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Slots;

namespace Platform.GameHost.Games.Slots;

/// <summary>
/// X2 left without a pick, paid out (docs/THIET-KE-SLOT-LON.md Q11): a player who closed the X2 window with its X, or went away,
/// gets the credit in the wallet after <see cref="Idle"/>. On every host, whoever gets a gamble first: the store collects on
/// the condition the gamble still plays at the step it read, so the other host finds it gone. A database that fails moves
/// nothing: the money stays in the escrow, and the next turn reads where it stands (CLAUDE.md rule 16).
/// </summary>
internal sealed partial class SlotGambleSweeper(SlotGambleStore gambles, DatabaseWork database, TimeProvider time, ILogger<SlotGambleSweeper> logger) : BackgroundService
{
    /// <summary>A gamble left this long without a pick is paid out.</summary>
    public static readonly TimeSpan Idle = TimeSpan.FromMinutes(2);

    /// <summary>How often a host looks.</summary>
    public static readonly TimeSpan Turn = TimeSpan.FromSeconds(30);

    private const int Batch = 50;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Turn, time, stoppingToken).ConfigureAwait(false);
                await database.BackgroundAsync(ct => gambles.CollectIdleAsync(Idle, Batch, ct), stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is LedgerOutcomeUnknownException or LedgerUnavailableException || DatabaseWork.IsTransient(ex))
            {
                // The database out of reach, or a collect whose outcome is not known: the next turn reads the row and asks again
                // with the same key (CLAUDE.md rule 10). Never an Error: it is not the code's fault.
                LogSweepPaused(logger, ex.GetType().Name, DatabaseWork.Describe(ex));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Whatever it was, it stays here: a loop that throws stops the host, every game of it.
                LogSweepFailed(logger, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The X2 sweep stopped this turn: {Kind}: {Reason}")]
    private static partial void LogSweepPaused(ILogger logger, string kind, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "The X2 sweep stopped this turn on an error nobody expected.")]
    private static partial void LogSweepFailed(ILogger logger, Exception exception);
}
