using System.Globalization;
using System.Text.Json.Nodes;
using Games.XiDach;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.XiDach;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.Cc30;
using Platform.Protocol.XiDach.AutoDrawTo21;

namespace Platform.GameHost.Games.XiDach.AutoDrawTo21;

/// <summary>
/// Tells each socket at an AutoDrawTo21 table what it sees there (docs/cong/THIET-KE-XI-DACH-DOI-B.md §3.3): every game host runs one —
/// whichever host took a command and whichever drives, the database is the truth. Every <see cref="Tick"/>, or at once when this host has
/// just written (<see cref="Wake"/>), it reads the counters of the tables its sockets watch; a table whose counter moved, or whose next
/// seeable moment has come (a dealer's step, a phase), is read whole, and each of its sockets is told its own player frame — the whole
/// state, versioned. A socket whose seat the table ended (rounds without a bet, docs/THIET-KE-XI-HOANG-GIA.md §7.4) is sent away. It
/// also keeps its watchers' seats alive, and tells the lines the table's guests say (<see cref="XiDachBotChatter"/>, §19.3). It keeps no
/// chat: the bundle asks for no chat history.
/// </summary>
internal sealed partial class XiDachAutoDrawTo21Narrator : BackgroundService, IXiDachNarrator, IAsyncDisposable
{
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    /// <summary>How often a watched seat is told alive: well within <see cref="XiDachRoundStore.SeatKept"/>.</summary>
    public static readonly TimeSpan TouchEvery = TimeSpan.FromSeconds(10);

    private readonly XiDachRoundStore _store;
    private readonly ILedgerAccounts _ledger;
    private readonly DatabaseWork _database;
    private readonly Cc30Clock _clock;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly XiDachBotChatter? _chatter;
    private readonly LogThrottle _failures;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private readonly Dictionary<long, HashSet<XiDachAutoDrawTo21Watch>> _watches = [];
    private readonly Dictionary<long, long> _seq = [];
    private readonly Dictionary<long, DateTimeOffset> _next = [];
    private readonly SemaphoreSlim _wake = new(0, 1);
    private Task? _loop;
    private Task? _supervised;
    private int _disposed;
    private long _touchDue;

    /// <param name="chatter">The guests' talk (null: they say nothing).</param>
    public XiDachAutoDrawTo21Narrator(
        XiDachRoundStore store,
        ILedgerAccounts ledger,
        DatabaseWork database,
        Cc30Clock clock,
        TimeProvider time,
        ILogger<XiDachAutoDrawTo21Narrator> logger,
        XiDachBotChatter? chatter = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (store.GameId != XiDachVariants.AutoDrawTo21GameId)
        {
            throw new ArgumentException($"AutoDrawTo21's narrator tells the tables of {XiDachVariants.AutoDrawTo21GameId}, not of {store.GameId}.", nameof(store));
        }

        _store = store;
        _ledger = ledger;
        _database = database;
        _clock = clock;
        _time = time;
        _logger = logger;
        _chatter = chatter;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _loop = NarrateAsync(_stop.Token);
        _supervised = BackgroundLoops.SuperviseAsync("Xi Dach AutoDrawTo21's narrator", _stop.Token, _loop);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Tells the tables until the host is disposed: the sockets still open through the drain still play.</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        await _stop.CancelAsync();
        if (_loop is { } loop)
        {
            await loop.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        _stop.Dispose();
        _wake.Dispose();
        Dispose();
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _supervised ?? Task.CompletedTask;

    /// <summary>A socket watches a table from now on; it was sent its first state with the answer that seated it.</summary>
    public void Watch(XiDachAutoDrawTo21Watch watch)
    {
        ArgumentNullException.ThrowIfNull(watch);
        lock (_gate)
        {
            if (!_watches.TryGetValue(watch.TableId, out var watches))
            {
                _watches[watch.TableId] = watches = [];
            }

            watches.Add(watch);
        }
    }

    /// <summary>The socket left the table, was sent away, or ended.</summary>
    public void Unwatch(XiDachAutoDrawTo21Watch watch)
    {
        ArgumentNullException.ThrowIfNull(watch);
        lock (_gate)
        {
            if (_watches.TryGetValue(watch.TableId, out var watches) && watches.Remove(watch) && watches.Count == 0)
            {
                _watches.Remove(watch.TableId);
                _seq.Remove(watch.TableId);
                _next.Remove(watch.TableId);
                _chatter?.Forget(watch.TableId);
            }
        }
    }

    /// <summary>A player's balances moved (<see cref="XiDachAutoDrawTo21Game.Offer"/>): the watches of that player show them from their next frame.</summary>
    public void Offer(PlayerBalances balances)
    {
        lock (_gate)
        {
            foreach (var watch in _watches.Values.SelectMany(watches => watches).Where(watch => watch.PlayerId == balances.PlayerId))
            {
                watch.Wallet = balances.Gold;
            }
        }
    }

    /// <summary>
    /// A chat line of a table — <c>chat-message</c> on its channel, <c>presence-</c> and the table's id ({senderName, content "&lt;id&gt;:::&lt;text&gt;",
    /// groupId, av}; KNS:1141-1162 reads the content alone and splits it at ":::") — under its writer's id and face, queued, encoded once, to every
    /// socket of this host at the table. As the other cc30 games', the chat is this host's: a line reaches the sockets of the host that tells it.
    /// </summary>
    public void Chat(long tableId, long writerId, string writerName, string writerAvatar, string text)
    {
        ArgumentNullException.ThrowIfNull(writerName);
        ArgumentNullException.ThrowIfNull(writerAvatar);
        ArgumentException.ThrowIfNullOrEmpty(text);
        var wireTable = XiDachAutoDrawTo21Wire.TableId(tableId);
        var line = new JsonObject
        {
            ["senderName"] = writerName,
            ["content"] = writerId.ToString(CultureInfo.InvariantCulture) + Cc30Wire.ChatIdSeparator + text,
            ["groupId"] = wireTable,
            ["av"] = writerAvatar,
        };
        XiDachAutoDrawTo21Watch[] watches;
        lock (_gate)
        {
            watches = _watches.TryGetValue(tableId, out var found) ? [.. found] : [];
        }

        var space = Cc30Wire.NamespaceOf(XiDachAutoDrawTo21Wire.TableChannel(wireTable));
        var json = Cc30Envelope.ServerMessageJson(new Cc30ServerMessage(
            Cc30Session.NewId(), Cc30Wire.SendChat, Cc30Wire.Presence, _clock.NowMilliseconds, XiDachAutoDrawTo21Wire.ServiceId, Cc30Session.NewId(), line, Cc30Session.MessageVersion));
        Cc30WireMessage[] group = [.. Cc30Envelope.EncodePlusOne(space, json)];
        foreach (var watch in watches)
        {
            watch.Socket.SendChannel(space, group);
        }
    }

    /// <summary>This host has just committed something at a table: tell it now, not at the next tick. Never waits or throws.</summary>
    public void Wake()
    {
        try
        {
            if (_wake.CurrentCount == 0)
            {
                _wake.Release();
            }
        }
        catch (Exception ex) when (ex is SemaphoreFullException or ObjectDisposedException)
        {
            // Already woken, or the host is ending: the tick tells it.
        }
    }

    private async Task NarrateAsync(CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    await TellAsync(stop);
                }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    if (_failures.TryWrite(out var heldBack))
                    {
                        if (DatabaseWork.IsTransient(ex))
                        {
                            Log.Unavailable(_logger, DatabaseWork.Describe(ex), heldBack);
                        }
                        else
                        {
                            Log.TellFailed(_logger, ex, heldBack);
                        }
                    }
                }

                await WaitForWakeOrTickAsync(stop);
            }
        }
        catch (Exception) when (stop.IsCancellationRequested)
        {
            // The host ends.
        }
    }

    private async Task WaitForWakeOrTickAsync(CancellationToken stop)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var tick = Task.Delay(Tick, _time, linked.Token);
        var woken = _wake.WaitAsync(linked.Token);
        await Task.WhenAny(tick, woken);
        await linked.CancelAsync();
        await Task.WhenAll(tick, woken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>One look at the watched tables: each one moved or due is read whole and told to its sockets.</summary>
    internal async Task TellAsync(CancellationToken stop)
    {
        long[] tables;
        lock (_gate)
        {
            tables = [.. _watches.Keys];
        }

        if (tables.Length == 0)
        {
            return;
        }

        var (seqs, clock) = await _database.BackgroundAsync(token => _store.ReadSeqsAsync(tables, token), stop);
        foreach (var table in tables)
        {
            bool due;
            lock (_gate)
            {
                due = !seqs.TryGetValue(table, out var seq) || !_seq.TryGetValue(table, out var told) || told != seq
                      || (_next.TryGetValue(table, out var next) && next <= clock);
            }

            if (due)
            {
                await TellTableAsync(table, stop);
            }

            // The guests' lines whose moment came (docs/THIET-KE-XI-HOANG-GIA.md §19.3): this host's sockets at the table hear them.
            foreach (var line in _chatter?.Due(table, clock) ?? [])
            {
                Chat(table, line.GuestId, line.Name, Cc30Rest.AvatarOf(line.GuestId), line.Text);
            }
        }

        if (_time.GetTimestamp() >= _touchDue)
        {
            _touchDue = _time.GetTimestamp() + (long)(TouchEvery.TotalSeconds * _time.TimestampFrequency);
            long[] players;
            lock (_gate)
            {
                players = [.. _watches.Values.SelectMany(watches => watches).Select(watch => watch.PlayerId).Distinct()];
            }

            await _database.BackgroundAsync(
                async token =>
                {
                    await _store.TouchSeatsAsync(players, token);
                    return true;
                },
                stop);
        }
    }

    /// <summary>Reads the table and tells every socket watching it its own view; remembers when it should look again.</summary>
    internal async Task TellTableAsync(long tableId, CancellationToken stop)
    {
        var read = await _database.BackgroundAsync(token => _store.ReadTableAsync(tableId, token), stop);
        if (read is null)
        {
            return;
        }

        XiDachAutoDrawTo21Watch[] watches;
        lock (_gate)
        {
            watches = _watches.TryGetValue(tableId, out var found) ? [.. found] : [];
            _seq[tableId] = read.Table.Seq;
            if (read.Round is { } round && XiDachAutoDrawTo21Timeline.Of(round).NextChange(read.Clock) is { } next)
            {
                _next[tableId] = next;
            }
            else
            {
                _next.Remove(tableId);
            }
        }

        var wallets = await WalletsAsync(read, stop);
        foreach (var watch in watches)
        {
            if (watch.Tell(read, read.Clock, wallets) == XiDachAutoDrawTo21Told.SentAway)
            {
                Unwatch(watch);
            }
        }

        // After the frames that show it: a guest speaks only of what the table has seen.
        _chatter?.Saw(read, read.Clock);
    }

    /// <summary>The wallets of every player at a table, as one read saw them (their lines show them); a guest's is its seat's own.</summary>
    internal async Task<IReadOnlyDictionary<long, long>> WalletsAsync(XiDachTableRead read, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(read);
        var players = read.Seats.Select(seat => seat.PlayerId).Concat(read.Round?.Positions.Select(position => position.PlayerId) ?? []).Distinct().ToArray();
        if (players.Length == 0)
        {
            return new Dictionary<long, long>();
        }

        var balances = await _database.BackgroundAsync(token => _ledger.ReadPlayerBalancesAsync(players, token), stop);
        return balances.ToDictionary(balance => balance.PlayerId, balance => balance.Gold);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Xi Dach AutoDrawTo21's narrator could not reach the database: {Reason}; it looks again at the next tick ({HeldBack} held back)")]
        public static partial void Unavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Xi Dach AutoDrawTo21's narrator failed to tell a table; it looks again at the next tick ({HeldBack} held back)")]
        public static partial void TellFailed(ILogger logger, Exception exception, long heldBack);
    }
}

/// <summary>What a watch did with a read.</summary>
internal enum XiDachAutoDrawTo21Told
{
    /// <summary>Nothing new for the socket, or a read older than one told already.</summary>
    Nothing = 0,

    Told = 1,

    /// <summary>The table ended the player's seat: the socket was told it was sent away (0027), and watches no more.</summary>
    SentAway = 2,
}

/// <summary>A frame that carries the player frame and the table frame beside it: a join's answer, a join of a table's, a glt's.</summary>
/// <param name="Build">The whole data from the player frame and the table frame, of one version.</param>
internal sealed record XiDachAutoDrawTo21Wrap(string EventName, Func<JsonObject, JsonObject, JsonNode> Build);

/// <summary>
/// One socket at one AutoDrawTo21 table: who it is, and the state it was last sent — so that every frame is told once, in order. A command's
/// answer (<c>state-update</c> naming it), the narrator's frames (<c>state-updated</c>) and the frames of a join or a glt (the table frame
/// beside: the client draws a table once it holds one of each, KPM:117-172) all go through <see cref="Tell"/>. Each takes its version from
/// the host's one clock as it is queued (<see cref="Cc30Session.SendVersioned"/>): both of the client's counters only take a version above
/// the one they hold (KPM:180-221, L5), and a table frame and a player frame sent together carry the same.
/// </summary>
internal sealed class XiDachAutoDrawTo21Watch
{
    private static readonly IReadOnlyDictionary<long, long> NoWallets = new Dictionary<long, long>();
    private readonly Cc30Session _socket;
    private readonly Lock _sending = new();
    private readonly DateTimeOffset _since;
    private XiDachAutoDrawTo21PlayerState? _last;
    private string? _lastBytes;
    private DateTimeOffset _toldRead;
    private XiDachAutoDrawTo21Viewer _viewer;
    private bool _leaving;
    private bool _gone;

    /// <param name="since">The clock of the read that showed the player seated: a narrator's read from before it shows no seat, and sends nobody away.</param>
    public XiDachAutoDrawTo21Watch(Cc30Session socket, long tableId, XiDachAutoDrawTo21Viewer viewer, DateTimeOffset since)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(viewer);
        _socket = socket;
        _viewer = viewer;
        _since = since;
        _toldRead = since;
        TableId = tableId;
        PlayerId = viewer.PlayerId;
    }

    public long TableId { get; }

    public long PlayerId { get; }

    public Cc30Session Socket => _socket;

    /// <summary>The player as its frames show it: its wallet as last read or offered, its "chống non" setting.</summary>
    public XiDachAutoDrawTo21Viewer Viewer
    {
        get
        {
            lock (_sending)
            {
                return _viewer;
            }
        }

        set
        {
            lock (_sending)
            {
                _viewer = value;
            }
        }
    }

    /// <summary>The player's wallet as last read or offered: what its own line shows.</summary>
    public long Wallet
    {
        get => Viewer.Wallet;
        set
        {
            lock (_sending)
            {
                _viewer = _viewer with { Wallet = value };
            }
        }
    }

    /// <summary>The player asked to leave: a read without its seat is its leave's, never a sending away. Set before the leave is written.</summary>
    public bool Leaving
    {
        set
        {
            lock (_sending)
            {
                _leaving = value;
            }
        }
    }

    /// <summary>The table sent the player away: the socket was told, and this watch tells nothing more.</summary>
    public bool Gone
    {
        get
        {
            lock (_sending)
            {
                return _gone;
            }
        }
    }

    /// <summary>
    /// Tells the socket its view of <paramref name="read"/> at <paramref name="now"/>: a command's answer naming <paramref name="commandId"/>
    /// (always sent), the frame <paramref name="wrap"/> builds (always sent), or the narrator's push — only when it differs from the last
    /// frame, and never from a read older than one told. A push from a read that no longer seats the player, who did not ask to leave,
    /// sends it away: <c>client-leave-table-result</c> — the client goes to its lobby (KNS:1103-1124) — and <c>error-pushed</c> 0027 to say why.
    /// </summary>
    public XiDachAutoDrawTo21Told Tell(XiDachTableRead read, DateTimeOffset now, IReadOnlyDictionary<long, long>? wallets, string? commandId = null, XiDachAutoDrawTo21Wrap? wrap = null)
    {
        ArgumentNullException.ThrowIfNull(read);
        var pushed = commandId is null && wrap is null;
        lock (_sending)
        {
            // A narrator's frame from a read older than one already told — a command's answer read after it and told first — would take the
            // table back: not sent. A command's answer always goes: its command waits for it.
            if (_gone || (pushed && read.Clock < _toldRead))
            {
                return XiDachAutoDrawTo21Told.Nothing;
            }

            if (pushed && read.Clock > _since && read.Seats.All(seat => seat.PlayerId != PlayerId))
            {
                if (_leaving)
                {
                    return XiDachAutoDrawTo21Told.Nothing;
                }

                _gone = true;
                _socket.SendPrivate(XiDachAutoDrawTo21Wire.LeaveTableResult, XiDachAutoDrawTo21Frames.LeaveTable(null), XiDachAutoDrawTo21Wire.ServiceId);
                _socket.SendPrivate(XiDachAutoDrawTo21Wire.Error, XiDachAutoDrawTo21Frames.Error(XiDachAutoDrawTo21Wire.SentAway, null), XiDachAutoDrawTo21Wire.ServiceId);
                return XiDachAutoDrawTo21Told.SentAway;
            }

            var seen = _viewer;
            var state = XiDachAutoDrawTo21View.Build(read, seen, wallets ?? NoWallets, now);
            var bytes = XiDachAutoDrawTo21Frames.Player(state, 0).ToJsonString();
            if (pushed && bytes == _lastBytes)
            {
                return XiDachAutoDrawTo21Told.Nothing;
            }

            var told = state with { Events = XiDachAutoDrawTo21View.Events(_last, state, read, seen) };
            var tableId = state.TableId;
            if (wrap is not null)
            {
                var table = XiDachAutoDrawTo21View.TableOf(read.Table);
                _socket.SendVersioned(wrap.EventName, XiDachAutoDrawTo21Wire.ServiceId, version =>
                    wrap.Build(XiDachAutoDrawTo21Frames.Player(told, version), XiDachAutoDrawTo21Frames.Table(table, told.Lines, told.PlaySession, version)));
            }
            else if (commandId is not null)
            {
                _socket.SendVersioned(XiDachAutoDrawTo21Wire.CommandAnswer, XiDachAutoDrawTo21Wire.ServiceId, version =>
                    XiDachAutoDrawTo21Frames.Answer(tableId, XiDachAutoDrawTo21Frames.Player(told, version), commandId));
            }
            else
            {
                _socket.SendVersioned(XiDachAutoDrawTo21Wire.StateUpdated, XiDachAutoDrawTo21Wire.ServiceId, version =>
                    XiDachAutoDrawTo21Frames.Pushed(tableId, XiDachAutoDrawTo21Frames.Player(told, version)));
            }

            _last = state;
            _lastBytes = bytes;
            _toldRead = read.Clock > _toldRead ? read.Clock : _toldRead;
            return XiDachAutoDrawTo21Told.Told;
        }
    }
}
