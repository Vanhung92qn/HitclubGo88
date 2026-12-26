using System.Collections.Concurrent;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.DaoVang;
using Platform.Protocol.DaoVang;

namespace Platform.GameHost.Games.DaoVang;

/// <summary>
/// The zones playing Đào Vàng on this host, and the one thing the host tells them unasked: that the clock ran out and the game
/// took the money (docs/cong/go88/HOP-DONG-DAO-VANG.md §4). It holds no board and nothing that must survive a restart — a
/// session is its row — so a host that comes back reads the sessions and goes on.
/// </summary>
internal sealed class DaoVangNarrator
{
    private readonly ConcurrentDictionary<Guid, DaoVangWatch> _watches = new();

    /// <summary>The zone's watch, made at its first 1502 and kept until its socket goes.</summary>
    public DaoVangWatch Watch(IZoneWatches zone, long playerId)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (zone.Watching(DaoVangWire.Plugin) is DaoVangWatch watching && watching.PlayerId == playerId)
        {
            return watching;
        }

        var watch = new DaoVangWatch(this, zone, playerId);
        _watches[watch.Token] = watch;
        zone.Watch(watch);
        return watch;
    }

    public void Forget(DaoVangWatch watch)
    {
        ArgumentNullException.ThrowIfNull(watch);
        _watches.TryRemove(watch.Token, out _);
    }

    /// <summary>
    /// The player's sockets are told their session ended: the same 1501 their own NHẬN would have been answered with, plus
    /// <c>aco</c>, which makes the client say the money was taken for it (MineSweeperController.ts:641-643). A player not
    /// watching here is told by the <c>lss[0]</c> of the next 1502, wherever it lands.
    /// </summary>
    public void Took(DaoVangTaken taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        if (_watches.IsEmpty)
        {
            return;
        }

        var move = taken.Move;
        var frame = DaoVangFrames.Ended(new DaoVangEndShown(move.SessionId, move.Opened, move.Bombs ?? [], move.Paid, AutoTaken: true));
        foreach (var watch in _watches.Values)
        {
            if (watch.PlayerId == taken.PlayerId)
            {
                watch.Offer(frame);
            }
        }
    }
}

/// <summary>
/// The sweep: every turn it takes the money of the sessions whose clock has run out, on whichever host gets there first — the
/// row's conditional UPDATE decides, so a NHẬN arriving at the same moment wins and the sweep writes nothing (CLAUDE.md rule
/// 18). It runs whether or not anyone is watching: a session left open holds its player's stake in escrow.
/// </summary>
internal sealed partial class DaoVangSweeper(
    DaoVangSessionStore sessions,
    DaoVangNarrator narrator,
    DatabaseWork database,
    DaoVangTimings timings,
    TimeProvider time,
    ILogger<DaoVangSweeper> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(timings.SweepTurn, time, stoppingToken).ConfigureAwait(false);
                var due = await database.BackgroundAsync(sessions.ReadDueAsync, stoppingToken).ConfigureAwait(false);
                foreach (var session in due)
                {
                    if (await database.BackgroundAsync(ct => sessions.TakeDueAsync(session, ct), stoppingToken).ConfigureAwait(false) is { } taken)
                    {
                        narrator.Took(taken);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Never a guess on a guess: the row says where a session stands and the next turn reads it. An outcome that came
                // back unknown ends here too, out of a loop: the next turn finds what it did (CLAUDE.md rule 10).
                LogSweepFailed(logger, ex.GetType().Name, DatabaseWork.Describe(ex));
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Đào Vàng's sweep stopped this turn: {Kind}: {Reason}")]
    private static partial void LogSweepFailed(ILogger logger, string kind, string reason);
}

/// <summary>How often a host looks.</summary>
internal sealed record DaoVangTimings
{
    /// <summary>How often the sweep looks for sessions past their deadline. The deadline is half an hour: seconds are plenty.</summary>
    public TimeSpan SweepTurn { get; init; } = TimeSpan.FromSeconds(5);
}
