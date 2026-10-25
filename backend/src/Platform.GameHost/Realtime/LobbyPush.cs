using System.Threading.Channels;
using Platform.Core.Cluster;
using Platform.Infrastructure.Lobby;

namespace Platform.GameHost.Realtime;

/// <summary>
/// The lobby's pushes from the cluster bus (docs/THIET-KE-P4.md §4.6):
/// <list type="bullet">
/// <item><b>player.balance</b> — offered to each lobby of that player on this process, every tab; each shows it as cmd 310
///   only if it is newer than what that lobby shows (<see cref="LobbyMember"/>).</item>
/// <item><b>lobby.ticker</b> — the <see cref="TickerBoard"/> set, and every lobby sent cmd 104 again, each with its own bell
///   and news mark.</item>
/// <item><b>player.inbox</b> — a player's bell and news mark (docs/HOP-DONG-TAI-KHOAN-SANH.md §3.4), offered to each lobby of
///   that player on this process; a cmd 104 where they change. <b>lobby.news</b> — every lobby's news mark lights.</item>
/// <item><b>After a LogIn</b> — the lobby's bell and news mark, read after its reply (<see cref="BadgeQueue"/>): up to
///   <see cref="BadgeBatch"/> lobbies a query, on the database gate's background lane; a second cmd 104 where they show
///   something.</item>
/// <item><b>(Re)connection</b> — events sent while the listener was away are lost: every lobby's balances and badges are read
///   again (1,000 players a query, on the background lane, on a loop of its own: the bus never waits on it) and offered;
///   those unchanged show nothing. A database that fails skips the round: each lobby's next cmd 310 reads its balances anyway,
///   and its badges come with the next LogIn, inbox read or mail event. A lobby whose offer throws stops no other.</item>
/// </list>
/// The resync and the reads after LogIns share that loop and lane, turn by turn: neither waits behind the other's backlog.
/// The loop ending while the host runs fails the host, as every loop of it does (BackgroundLoops). The bus makes it fast,
/// never right (§4.4): a lobby's balances are right because every LogIn and every cmd 310 reads the ledger.
/// </summary>
internal sealed partial class LobbyPush(
    LobbyDirectory lobbies,
    TickerBoard ticker,
    DatabaseWork database,
    ILobbyBadges badges,
    BadgeQueue badgeAsks,
    IClusterBus bus,
    RealtimeMetrics metrics,
    TimeProvider time,
    ILogger<LobbyPush> logger) : BackgroundService, IClusterSubscriber
{
    /// <summary>Players whose balances, then badges, one query of a resync reads.</summary>
    public const int ResyncBatch = 1_000;

    /// <summary>Lobbies whose badges one read after LogIns reads at most: their players, in one statement.</summary>
    public const int BadgeBatch = 1_000;

    // Capacity 1, dropped when full: a resync already asked for reads everything a later ask would.
    private readonly Channel<bool> _resyncNow = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly LogThrottle _badgesUnreadLine = new(time, TimeSpan.FromMinutes(1));
    private IDisposable? _subscription;

    /// <summary>Subscribed HERE, before the host serves: since .NET 10 ExecuteAsync starts later, on the thread pool.</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _subscription = bus.Subscribe(this);
        return base.StartAsync(cancellationToken);
    }

    public override void Dispose()
    {
        _subscription?.Dispose();
        base.Dispose();
    }

    public Task OnEventAsync(ClusterEvent clusterEvent, CancellationToken cancellationToken)
    {
        switch (clusterEvent)
        {
            case PlayerBalancesChanged changed:
                metrics.BusEvent("player.balance");
                lobbies.Offer(changed.Balances);
                break;

            case LobbyTickerChanged changed:
                metrics.BusEvent("lobby.ticker");
                // The board first: a lobby logging in meanwhile either reads the new lines or is told after joining.
                ticker.Set(changed.Lines);
                lobbies.TickerChanged();
                break;

            case PlayerInboxChanged inbox:
                metrics.BusEvent("player.inbox");
                lobbies.OfferInbox(inbox.PlayerId, new InboxBadge(inbox.UnreadMail, inbox.NewNews));
                break;

            case LobbyNewsPublished:
                metrics.BusEvent("lobby.news");
                lobbies.NewsPublished();
                break;
        }

        return Task.CompletedTask;
    }

    public Task OnResyncedAsync(CancellationToken cancellationToken)
    {
        _resyncNow.Writer.TryWrite(true);
        return Task.CompletedTask;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // Turn by turn on the background lane: a resync, then a batch of badges, whichever waits — neither waits behind
            // the other's backlog (a whole house logging in after a colour switch asks 25 batches). One waiter on each queue
            // at most, kept from turn to turn: a new one at every idle turn would pile up on the queue that stays quiet.
            Task<bool>? resyncWaits = null;
            Task<bool>? badgesWait = null;
            var resyncTurn = true;
            while (true)
            {
                if (resyncTurn && _resyncNow.Reader.TryRead(out _))
                {
                    await ResyncAsync(stoppingToken);
                }
                else if (badgeAsks.TryTake(BadgeBatch, out var asks))
                {
                    await ReadBadgesAsync(asks, stoppingToken);
                }
                else if (_resyncNow.Reader.TryRead(out _))
                {
                    await ResyncAsync(stoppingToken);
                }
                else
                {
                    resyncWaits ??= _resyncNow.Reader.WaitToReadAsync(stoppingToken).AsTask();
                    badgesWait ??= badgeAsks.WaitToTakeAsync(stoppingToken).AsTask();
                    var woke = await Task.WhenAny(resyncWaits, badgesWait);
                    stoppingToken.ThrowIfCancellationRequested();
                    if (!await woke)
                    {
                        // That queue was completed: nothing comes on it again, and a wait on it answers so at once, every
                        // turn — a loop spinning. Nothing completes them; if anything ever does, the loop ends and fails the
                        // host, as every loop of the host that ends while it runs (BackgroundLoops).
                        throw new InvalidOperationException("A loop of the lobby's pushes ended while it was running: a queue it waits on was completed.");
                    }

                    resyncWaits = resyncWaits.IsCompleted ? null : resyncWaits;
                    badgesWait = badgesWait.IsCompleted ? null : badgesWait;
                }

                resyncTurn = !resyncTurn;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping.
        }
    }

    /// <summary>
    /// The badges of lobbies that asked after their LogIn, read in one statement on the background lane and offered: a lobby
    /// takes them unless a badge event reached it since it asked (that event is newer). A database that fails drops the
    /// batch, a line a minute at most: each lobby's badges come with its player's next mail event, inbox read or LogIn.
    /// </summary>
    internal async Task ReadBadgesAsync(IReadOnlyList<BadgeAsk> asks, CancellationToken cancellationToken)
    {
        long[] players = [.. asks.Select(ask => ask.Member.PlayerId).Distinct()];
        IReadOnlyDictionary<long, InboxBadge> read;
        try
        {
            read = await database.BackgroundAsync(token => badges.ReadAsync(players, token), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            if (_badgesUnreadLine.TryWrite(out var heldBack))
            {
                if (DatabaseWork.IsTransient(ex))
                {
                    Log.BadgesUnavailable(logger, asks.Count, heldBack, DatabaseWork.Describe(ex));
                }
                else
                {
                    Log.BadgesFailed(logger, asks.Count, heldBack, ex);
                }
            }

            return;
        }

        List<Exception>? offerFaults = null;
        OfferBadges(asks, read, ref offerFaults);
        if (offerFaults is not null)
        {
            Log.BadgeOffersFailed(logger, offerFaults.Count, new AggregateException(offerFaults));
        }
    }

    /// <summary>
    /// Every lobby's balances and badges read again and offered. Returns quietly on a database failure (one line). Every
    /// player is offered whatever a lobby's offer threw — its socket's line, written on this loop — and the faults are told on
    /// a line of their own once the round ends, however it ends: they shared the read's catch, and one lobby that threw ended
    /// the round, every player after it unoffered, told as balances not read, the round unmeasured (review P4.6 round 10);
    /// told only after a round that went to its end or met the database, those of a round the host's stop cut short were
    /// never told (round 11).
    /// </summary>
    internal async Task ResyncAsync(CancellationToken cancellationToken)
    {
        var started = time.GetTimestamp();
        var players = 0;
        List<Exception>? offerFaults = null;
        try
        {
            try
            {
                foreach (var batch in lobbies.PlayerIds().Chunk(ResyncBatch))
                {
                    // Taken before the badges are read: an event that comes after is newer than the read, and wins.
                    var asks = lobbies.BadgeAsks(batch);
                    var read = await database.BackgroundBalancesAsync(batch, cancellationToken);
                    foreach (var balances in read)
                    {
                        try
                        {
                            lobbies.Offer(balances);
                        }
                        catch (Exception ex)
                        {
                            (offerFaults ??= []).Add(ex);
                        }
                    }

                    var badgesRead = await database.BackgroundAsync(token => badges.ReadAsync(batch, token), cancellationToken);
                    OfferBadges(asks, badgesRead, ref offerFaults);
                    players += read.Count;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                if (DatabaseWork.IsTransient(ex))
                {
                    Log.ResyncUnavailable(logger, DatabaseWork.Describe(ex));
                }
                else
                {
                    Log.ResyncFailed(logger, ex);
                }

                return;
            }

            var took = time.GetElapsedTime(started);
            metrics.LobbiesResynced(took);
            Log.Resynced(logger, players, took.TotalMilliseconds);
        }
        finally
        {
            if (offerFaults is not null)
            {
                Log.ResyncOffersFailed(logger, offerFaults.Count, new AggregateException(offerFaults));
            }
        }
    }

    /// <summary>Each ask's lobby offered its player's badges as read; a lobby whose offer throws stops no other.</summary>
    private static void OfferBadges(IEnumerable<BadgeAsk> asks, IReadOnlyDictionary<long, InboxBadge> read, ref List<Exception>? offerFaults)
    {
        foreach (var ask in asks)
        {
            if (!read.TryGetValue(ask.Member.PlayerId, out var badge))
            {
                continue;
            }

            try
            {
                ask.Member.OfferBadgeRead(badge, ask.EventsAtAsk);
            }
            catch (Exception ex)
            {
                (offerFaults ??= []).Add(ex);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Lobby balances not read again after the bus reconnected: the database is unavailable ({Failure}); each lobby's next cmd 310 reads them")]
        public static partial void ResyncUnavailable(ILogger logger, string failure);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "Lobby balances not read again after the bus reconnected, for a reason other than the database being unavailable")]
        public static partial void ResyncFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Lobby balances read again after the bus reconnected: {Players} player(s) in {Milliseconds} ms")]
        public static partial void Resynced(ILogger logger, int players, double milliseconds);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "Offering the lobby balances read again after the bus reconnected failed {Failed} time(s); the other offers went on")]
        public static partial void ResyncOffersFailed(ILogger logger, int failed, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "The badges of {Lobbies} lobby(ies) after their LogIn were not read: the database is unavailable ({Failure}; {HeldBack} more such lines held back); each comes with its player's next mail event, inbox read or LogIn")]
        public static partial void BadgesUnavailable(ILogger logger, int lobbies, long heldBack, string failure);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "The badges of {Lobbies} lobby(ies) after their LogIn were not read, for a reason other than the database being unavailable ({HeldBack} more such lines held back)")]
        public static partial void BadgesFailed(ILogger logger, int lobbies, long heldBack, Exception exception);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "Offering the badges read after LogIns failed {Failed} time(s); the other offers went on")]
        public static partial void BadgeOffersFailed(ILogger logger, int failed, Exception exception);
    }
}
