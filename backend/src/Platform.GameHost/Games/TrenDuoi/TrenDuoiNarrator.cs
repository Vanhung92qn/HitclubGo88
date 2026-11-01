using System.Collections.Concurrent;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Protocol.TrenDuoi;

namespace Platform.GameHost.Games.TrenDuoi;

/// <summary>
/// What this host tells the zones playing Trên Dưới on its own initiative. It holds nothing true: every turn it reads where
/// the sessions of its zones stand and tells each zone what moved without it — so the game's guess at the deadline reaches
/// its player whichever host made it, and nothing here survives or needs to survive a restart. A turn also tells the jars,
/// when they changed. No bus, no NOTIFY (docs/THIET-KE-TREN-DUOI.md §3): one read a second, and none without a zone.
/// </summary>
internal sealed partial class TrenDuoiNarrator(
    TrenDuoiSessionStore sessions,
    DatabaseWork database,
    TrenDuoiTimings timings,
    TimeProvider time,
    ILogger<TrenDuoiNarrator> logger) : BackgroundService
{
    private readonly ConcurrentDictionary<Guid, TrenDuoiWatch> _watches = new();

    private IReadOnlyList<TrenDuoiPool> _pools = [];
    private IReadOnlyList<TrenDuoiPool> _toldPools = [];
    private long _nextJarAt;

    /// <summary>The jackpots as last read: a request's answer uses them when a read of its own fails. Empty before the first read.</summary>
    public IReadOnlyList<TrenDuoiPool> LastPools => Volatile.Read(ref _pools);

    public TrenDuoiWatch Watch(IZoneWatches zone, long playerId)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (zone.Watching(TrenDuoiWire.Plugin) is TrenDuoiWatch watching && watching.PlayerId == playerId)
        {
            return watching;
        }

        var watch = new TrenDuoiWatch(this, zone, playerId, time);
        _watches[watch.Token] = watch;
        zone.Watch(watch);
        return watch;
    }

    public void Forget(TrenDuoiWatch watch) => _watches.TryRemove(watch.Token, out _);

    public void Remember(IReadOnlyList<TrenDuoiPool> pools) => Volatile.Write(ref _pools, pools);

    /// <summary>
    /// The game as a zone is told it: the five jackpots, and its open session — which it holds from now on. Throws when the
    /// database fails and no jackpot was ever read: <c>Js</c> must hold them all the first time (TrenDuoiGameView.ts:486-513).
    /// </summary>
    public async Task<System.Text.Json.Nodes.JsonArray> InfoAsync(TrenDuoiWatch watch, CancellationToken cancellationToken)
    {
        var view = await database.BoundedAsync(ct => sessions.ClaimAsync(watch.PlayerId, watch.Token, ct), cancellationToken).ConfigureAwait(false);
        IReadOnlyList<TrenDuoiPool> pools;
        try
        {
            pools = await database.BoundedAsync(ct => sessions.ReadPoolsAsync(ct), cancellationToken).ConfigureAwait(false);
            Remember(pools);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested && LastPools.Count > 0)
        {
            pools = LastPools;
        }

        if (view is null)
        {
            watch.ToldNone();
            return TrenDuoiFrames.Info(pools.Select(pool => (pool.Stake, pool.Amount)), null);
        }

        watch.Told(view.SessionId, view.Step, false);
        return TrenDuoiFrames.Info(
            pools.Select(pool => (pool.Stake, pool.Amount)),
            new TrenDuoiShown(view.Cards, view.SessionId, view.Credit, view.Stake, view.Up, view.Down, view.RemainingMilliseconds));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(timings.NarratorTurn, time, stoppingToken).ConfigureAwait(false);
                if (!_watches.IsEmpty)
                {
                    await TurnAsync(stoppingToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Nothing was told, and the next turn compares again. Whatever it was, it stays here: a loop that throws stops the
                // host, every game of it (as the other narrators).
                LogTurnFailed(logger, ex.GetType().Name, DatabaseWork.Describe(ex));
            }
        }
    }

    private async Task TurnAsync(CancellationToken cancellationToken)
    {
        var tokens = _watches.Keys.ToArray();
        var positions = await database.BackgroundAsync(ct => sessions.ReadPositionsAsync(tokens, timings.EndedTold, ct), cancellationToken).ConfigureAwait(false);
        foreach (var position in positions)
        {
            if (_watches.TryGetValue(position.Watch, out var watch))
            {
                var frames = watch.Catch(position);
                if (frames.Count > 0)
                {
                    watch.Offer([.. frames]);
                }
            }
        }

        foreach (var watch in _watches.Values)
        {
            if (watch.TakeOwedInfo())
            {
                // As a request's answer: nothing else tells the zone while it is read. What cannot be read stays owed.
                watch.Begin();
                try
                {
                    watch.Offer(await InfoAsync(watch, cancellationToken).ConfigureAwait(false));
                }
                catch
                {
                    watch.OweInfo();
                    throw;
                }
                finally
                {
                    watch.Done();
                }
            }
        }

        var now = time.GetTimestamp();
        if (_nextJarAt == 0)
        {
            // The zones were told the jars with their game: the first look at them is a whole turn later, against what they were told.
            _toldPools = LastPools;
            _nextJarAt = now + (long)(timings.JarTurn.TotalSeconds * time.TimestampFrequency);
        }
        else if (now >= _nextJarAt)
        {
            _nextJarAt = now + (long)(timings.JarTurn.TotalSeconds * time.TimestampFrequency);
            var pools = await database.BackgroundAsync(ct => sessions.ReadPoolsAsync(ct), cancellationToken).ConfigureAwait(false);
            // Against what was last TOLD to all: a zone's own 1500 reads newer jars for that zone alone.
            var changed = !pools.SequenceEqual(_toldPools);
            _toldPools = pools;
            Remember(pools);
            if (changed)
            {
                var jar = TrenDuoiFrames.Jar(pools.Select(pool => (pool.Stake, pool.Amount)));
                foreach (var watch in _watches.Values)
                {
                    watch.Offer((System.Text.Json.Nodes.JsonArray)jar.DeepClone());
                }
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Trên Dưới's narrator stopped this turn: {Kind}: {Reason}")]
    private static partial void LogTurnFailed(ILogger logger, string kind, string reason);
}

/// <summary>
/// The game's move when a session's time ran out, on every host: a session past its deadline, whoever gets it first — the
/// store's conditional update decides, the other host finds it gone (docs/THIET-KE-TREN-DUOI.md §3). A database that fails moves
/// nothing: the money stays in the escrow and reconciliation names a session left too long (CLAUDE.md rule 16).
/// </summary>
internal sealed partial class TrenDuoiSweeper(
    TrenDuoiSessionStore sessions,
    DatabaseWork database,
    TrenDuoiTimings timings,
    TimeProvider time,
    ILogger<TrenDuoiSweeper> logger) : BackgroundService
{
    private const int Batch = 50;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(timings.SweepTurn, time, stoppingToken).ConfigureAwait(false);
                var due = await database.BackgroundAsync(ct => sessions.ReadDueAsync(Batch, ct), stoppingToken).ConfigureAwait(false);
                foreach (var session in due)
                {
                    await database.BackgroundAsync(ct => sessions.TimeOutAsync(session, ct), stoppingToken).ConfigureAwait(false);
                }

                await database.BackgroundAsync(ct => sessions.ApplyJackpotOrdersAsync(ct), stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Never a guess on a guess: the row says where it stands, and the next turn reads it. "Unknown" outcomes end here too,
                // kept out of a loop: the next turn's read finds what they did (CLAUDE.md rule 10).
                LogSweepFailed(logger, ex.GetType().Name, DatabaseWork.Describe(ex));
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Trên Dưới's sweep stopped this turn: {Kind}: {Reason}")]
    private static partial void LogSweepFailed(ILogger logger, string kind, string reason);
}

/// <summary>How often a host looks.</summary>
internal sealed record TrenDuoiTimings
{
    /// <summary>How often the zones' sessions are compared with what they were told.</summary>
    public TimeSpan NarratorTurn { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>How often the jars are read and, when changed, told (1504).</summary>
    public TimeSpan JarTurn { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How often a sweep looks for sessions past their deadline.</summary>
    public TimeSpan SweepTurn { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>An ended session is compared for this long: its last step is told even if the turn after it was missed.</summary>
    public TimeSpan EndedTold { get; init; } = TimeSpan.FromSeconds(30);
}
