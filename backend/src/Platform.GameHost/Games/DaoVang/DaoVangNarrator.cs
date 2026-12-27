using System.Collections.Concurrent;
using System.Text.Json.Nodes;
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

    /// <summary>How many players this host has in the game: a player on two sockets is one of them.</summary>
    public int Watching => _watches.IsEmpty ? 0 : _watches.Values.Select(watch => watch.PlayerId).Distinct().Count();

    /// <summary>A frame for every zone in the game: the list of who has just taken money, and how many are playing.</summary>
    public void Tell(JsonArray frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        foreach (var watch in _watches.Values)
        {
            watch.Offer(frame);
        }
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

/// <summary>
/// The virtual people's own turn: every tick it tells the zones in the game what the guests have just taken (1504) and, less often, how many
/// are playing (1304) — display only (docs/cong/go88/HOP-DONG-DAO-VANG.md §9). Nothing while nobody is in the game, and nothing at all while
/// the virtual people are off.
/// </summary>
internal sealed partial class DaoVangFeeder(
    DaoVangNarrator narrator,
    DaoVangVirtualFeed feed,
    DaoVangTimings timings,
    TimeProvider time,
    ILogger<DaoVangFeeder> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!feed.Enabled)
        {
            return;
        }

        var sinceOnline = TimeSpan.Zero;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(timings.FeedTurn, time, stoppingToken).ConfigureAwait(false);
                sinceOnline += timings.FeedTurn;
                var watching = narrator.Watching;
                if (watching == 0)
                {
                    // Nobody to tell. The turns are still drawn, so the list a zone finds when it arrives covers the minutes before it.
                    feed.SinceLastTold();
                    continue;
                }

                if (feed.SinceLastTold() is { Count: > 0 } played)
                {
                    narrator.Tell(DaoVangFrames.Playing([.. played.Select(play => new DaoVangPlayed(play.PlayerId, play.Name, play.Stake, play.Paid, play.Factor))]));
                }

                if (sinceOnline >= timings.OnlineEvery && feed.Online(watching) is { } online)
                {
                    sinceOnline = TimeSpan.Zero;
                    narrator.Tell(DaoVangFrames.Online(online));
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Display only: a turn that failed tells nobody and the next one carries on. No money, no row.
                LogFeedFailed(logger, ex.GetType().Name, ex.Message);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Đào Vàng's virtual people stopped this turn: {Kind}: {Reason}")]
    private static partial void LogFeedFailed(ILogger logger, string kind, string reason);
}

/// <summary>How often a host looks.</summary>
internal sealed record DaoVangTimings
{
    /// <summary>How often the sweep looks for sessions past their deadline. The deadline is half an hour: seconds are plenty.</summary>
    public TimeSpan SweepTurn { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How often the guests' turns go out (1504): often enough that the list fills as a person watches, rarely enough to batch them.</summary>
    public TimeSpan FeedTurn { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>How often the count of players goes out (1304). It moves by a unit or two a minute: this is plenty.</summary>
    public TimeSpan OnlineEvery { get; init; } = TimeSpan.FromSeconds(15);
}
