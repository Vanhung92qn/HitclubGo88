using System.Text.Json.Nodes;
using Games.CoUp;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.CoUp;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.Cc30;
using Platform.Protocol.CoUp;

namespace Platform.GameHost.Games.CoUp;

/// <summary>
/// Tells each socket at a Cờ Úp table what it sees there (docs/THIET-KE-CO-UP.md §8.5): every game host runs one — whichever host took a
/// command and whichever drives, the database is the truth. Every <see cref="Tick"/>, or at once when this host has just written
/// (<see cref="Wake"/>), it reads the counters of the tables its sockets watch; a table whose counter moved is read whole, its frame goes
/// to the table's channel and each socket is told its own state and what happened since (a move, an offer, an answer, the result).
/// Playing tables get <c>sync-time</c>; sockets in the lobby get the lobby's rows when they change. A socket whose seat ended is told why
/// and sent back to the lobby. It never reads a round's arrangement — the store does not hand it out.
/// </summary>
internal sealed partial class CoUpNarrator : BackgroundService, IAsyncDisposable
{
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);
    public static readonly TimeSpan SyncEvery = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan LobbyEvery = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan TouchEvery = TimeSpan.FromSeconds(10);
    public const int ChatKept = 40;

    private readonly CoUpStore _store;
    private readonly DatabaseWork _database;
    private readonly Cc30Clock _clock;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly LogThrottle _failures;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private readonly Dictionary<long, HashSet<CoUpWatch>> _watches = [];
    private readonly Dictionary<long, long> _seq = [];
    private readonly Dictionary<long, CoUpTableRead> _reads = [];
    private readonly Dictionary<long, Queue<JsonObject>> _chat = [];
    private readonly HashSet<Cc30Session> _lobby = [];
    private readonly SemaphoreSlim _wake = new(0, 1);
    private string? _lobbyRows;
    private Task? _loop;
    private Task? _supervised;
    private int _disposed;
    private long _syncDue;
    private long _lobbyDue;
    private long _touchDue;

    public CoUpNarrator(CoUpStore store, DatabaseWork database, Cc30Clock clock, TimeProvider time, ILogger<CoUpNarrator> logger)
    {
        _store = store;
        _database = database;
        _clock = clock;
        _time = time;
        _logger = logger;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _loop = NarrateAsync(_stop.Token);
        _supervised = BackgroundLoops.SuperviseAsync("Co Up's narrator", _stop.Token, _loop);
        return base.StartAsync(cancellationToken);
    }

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

    public void Watch(CoUpWatch watch)
    {
        ArgumentNullException.ThrowIfNull(watch);
        lock (_gate)
        {
            _lobby.Remove(watch.Socket);
            if (!_watches.TryGetValue(watch.TableId, out var watches))
            {
                _watches[watch.TableId] = watches = [];
            }

            watches.Add(watch);
        }
    }

    public void Unwatch(CoUpWatch watch)
    {
        ArgumentNullException.ThrowIfNull(watch);
        lock (_gate)
        {
            if (_watches.TryGetValue(watch.TableId, out var watches) && watches.Remove(watch) && watches.Count == 0)
            {
                _watches.Remove(watch.TableId);
                _seq.Remove(watch.TableId);
                _reads.Remove(watch.TableId);
            }
        }
    }

    /// <summary>A socket in the lobby: told the rows when they change (it sits nowhere).</summary>
    public void InLobby(Cc30Session socket, bool inLobby)
    {
        lock (_gate)
        {
            if (inLobby)
            {
                _lobby.Add(socket);
            }
            else
            {
                _lobby.Remove(socket);
            }
        }
    }

    /// <summary>This host has just committed something: tell it now, not at the next tick. Never waits or throws.</summary>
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

    /// <summary>A seated player's chat line, to the sockets of this host at the table (as the other cc30 games', this host's chat).</summary>
    public void Chat(long tableId, long writerId, string writerName, string text)
    {
        var wireTable = CoUpWire.TableId(tableId);
        var line = new JsonObject
        {
            ["senderName"] = writerName,
            ["content"] = writerId.ToString(System.Globalization.CultureInfo.InvariantCulture) + Cc30Wire.ChatIdSeparator + text,
            ["groupId"] = wireTable,
            ["av"] = Cc30Rest.AvatarOf(writerId),
        };
        CoUpWatch[] watches;
        lock (_gate)
        {
            if (!_chat.TryGetValue(tableId, out var kept))
            {
                _chat[tableId] = kept = new Queue<JsonObject>(ChatKept);
            }

            if (kept.Count == ChatKept)
            {
                kept.Dequeue();
            }

            kept.Enqueue(line);
            watches = _watches.TryGetValue(tableId, out var found) ? [.. found] : [];
        }

        Publish(watches.Select(w => w.Socket), CoUpWire.TableChannel(wireTable), Cc30Wire.SendChat, line);
    }

    public JsonArray ChatHistory(long tableId)
    {
        lock (_gate)
        {
            return _chat.TryGetValue(tableId, out var kept) ? [.. kept.Select(line => line.DeepClone())] : [];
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

                using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop);
                var tick = Task.Delay(Tick, _time, linked.Token);
                var woken = _wake.WaitAsync(linked.Token);
                await Task.WhenAny(tick, woken);
                await linked.CancelAsync();
                await Task.WhenAll(tick, woken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
        catch (Exception) when (stop.IsCancellationRequested)
        {
            // The host ends.
        }
    }

    /// <summary>One look: the watched tables that moved, the clocks of the playing ones, the lobby, the seats kept alive.</summary>
    internal async Task TellAsync(CancellationToken stop)
    {
        long[] tables;
        lock (_gate)
        {
            tables = [.. _watches.Keys];
        }

        if (tables.Length > 0)
        {
            var seqs = await _database.BackgroundAsync(token => _store.ReadSeqsAsync(tables, token), stop);
            foreach (var table in tables)
            {
                bool due;
                lock (_gate)
                {
                    due = !seqs.TryGetValue(table, out var seq) || !_seq.TryGetValue(table, out var told) || told != seq;
                }

                if (due)
                {
                    await TellTableAsync(table, stop);
                }
            }
        }

        var now = _time.GetTimestamp();
        if (now >= _syncDue)
        {
            _syncDue = now + (long)(SyncEvery.TotalSeconds * _time.TimestampFrequency);
            SyncClocks();
        }

        if (now >= _lobbyDue)
        {
            _lobbyDue = now + (long)(LobbyEvery.TotalSeconds * _time.TimestampFrequency);
            await TellLobbyAsync(stop);
        }

        if (now >= _touchDue)
        {
            _touchDue = now + (long)(TouchEvery.TotalSeconds * _time.TimestampFrequency);
            long[] players;
            lock (_gate)
            {
                players = [.. _watches.Values.SelectMany(w => w).Select(w => w.PlayerId).Distinct()];
            }

            await _database.BackgroundAsync(
                async token =>
                {
                    await _store.TouchAsync(players, token);
                    return true;
                },
                stop);
        }
    }

    /// <summary>The table read whole: its frame to its channel, then each socket its own; a socket no longer seated is told why.</summary>
    internal async Task TellTableAsync(long tableId, CancellationToken stop)
    {
        var read = await _database.BackgroundAsync(token => _store.ReadTableAsync(tableId, token), stop);
        if (read is null)
        {
            return;
        }

        _clock.Observe(read.Clock);
        CoUpWatch[] watches;
        lock (_gate)
        {
            watches = _watches.TryGetValue(tableId, out var found) ? [.. found] : [];
            _seq[tableId] = read.Table.Seq;
            _reads[tableId] = read;
        }

        var wireTable = CoUpWire.TableId(tableId);
        Publish(watches.Where(w => read.Seats.Any(s => s.PlayerId == w.PlayerId)).Select(w => w.Socket), CoUpWire.TableChannel(wireTable),
            CoUpWire.StateUpdated, CoUpFrames.TableUpdate(wireTable, CoUpView.Table(read)));

        foreach (var watch in watches)
        {
            if (read.Seats.Any(s => s.PlayerId == watch.PlayerId))
            {
                watch.Tell(read);
                continue;
            }

            // The seat ended (sent away, or gone to another table): the client is told why and goes back to the lobby.
            Unwatch(watch);
            var seat = await _database.BackgroundAsync(token => _store.ReadSeatOfAsync(watch.PlayerId, token), stop);
            if (seat.TableId is null)
            {
                if (seat.LeftTableId == tableId && Notice(seat.LeftReason) is { } code)
                {
                    watch.Socket.SendPrivate(CoUpWire.Error, CoUpFrames.Error(code, null), CoUpWire.ServiceId);
                }

                watch.Socket.SendPrivate(CoUpWire.LeaveTableResult, CoUpFrames.LeaveTable(null), CoUpWire.ServiceId);
                InLobby(watch.Socket, true);
            }
        }
    }

    /// <summary>The words a seat's end shows (docs/HOP-DONG-CO-UP.md §6.11): none when the player asked or said no.</summary>
    public static string? Notice(CoUpLeave? reason) => reason switch
    {
        CoUpLeave.WaitedTooLong => CoUpWire.WaitedTooLong,
        CoUpLeave.NotReady => CoUpWire.NotReady,
        CoUpLeave.NotConfirmed => CoUpWire.NotConfirmed,
        CoUpLeave.NoMoneyToStart => CoUpWire.NotEnoughToStart,
        CoUpLeave.NoMoneyToReplay => CoUpWire.NotEnoughToReplay,
        CoUpLeave.Absent => CoUpWire.Absent,
        // Banned from the game by the admin (part B2): the game's own "maintenance", the client back in the lobby.
        CoUpLeave.Banned => CoUpWire.Maintain,
        _ => null,
    };

    /// <summary><c>sync-time</c> to every playing table this host watches: the board's version and the bank of the side to move.</summary>
    private void SyncClocks()
    {
        List<(CoUpTableRead Read, Cc30Session[] Sockets)> playing = [];
        lock (_gate)
        {
            foreach (var (table, read) in _reads)
            {
                if (read.Table.Phase == CoUpPhase.Playing && CoUpView.Shown(read) is { Status: CoUpRoundStatus.Playing }
                    && _watches.TryGetValue(table, out var watches))
                {
                    playing.Add((read, [.. watches.Select(w => w.Socket)]));
                }
            }
        }

        var now = DateTimeOffset.FromUnixTimeMilliseconds(_clock.NowMilliseconds);
        foreach (var (read, sockets) in playing)
        {
            var round = CoUpView.Shown(read)!;
            var wireTable = CoUpWire.TableId(read.Table.Id);
            Publish(sockets, CoUpWire.TableChannel(wireTable), CoUpWire.SyncTime, CoUpFrames.SyncTime(wireTable, round.Ply + 1, CoUpView.ActiveClock(round, now)));
        }
    }

    /// <summary>The lobby's rows to the sockets in it, when they changed (as the lobby's <c>state-updated</c>).</summary>
    private async Task TellLobbyAsync(CancellationToken stop)
    {
        Cc30Session[] sockets;
        lock (_gate)
        {
            sockets = [.. _lobby];
        }

        if (sockets.Length == 0)
        {
            return;
        }

        var groups = await _database.BackgroundAsync(token => _store.ReadGroupsAsync(token), stop);
        var rows = CoUpLobby.Rows(groups);
        var text = string.Join(',', rows.Select(r => r.Text()));
        if (text == _lobbyRows)
        {
            return;
        }

        _lobbyRows = text;
        foreach (var socket in sockets)
        {
            // The room carries the player's own setting: one frame per socket, on the lobby's channel.
            var room = CoUpFrames.Room(rows, autoReady: true);
            room.Remove("sard");
            Publish([socket], CoUpWire.LobbyChannel, CoUpWire.StateUpdated, CoUpFrames.LobbyUpdate(room));
        }
    }

    /// <summary>A frame on a channel, encoded once, queued to the sockets that opened its namespace.</summary>
    private void Publish(IEnumerable<Cc30Session> sockets, string channel, string eventName, JsonObject data)
    {
        var space = Cc30Wire.NamespaceOf(channel);
        var json = Cc30Envelope.ServerMessageJson(new Cc30ServerMessage(
            Cc30Session.NewId(), eventName, Cc30Wire.Presence, _clock.NowMilliseconds, CoUpWire.ServiceId, Cc30Session.NewId(), data, Cc30Session.MessageVersion));
        Cc30WireMessage[] group = [.. Cc30Envelope.EncodePlusOne(space, json)];
        foreach (var socket in sockets)
        {
            socket.SendChannel(space, group);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Co Up's narrator could not reach the database: {Reason}; it looks again at the next tick ({HeldBack} held back)")]
        public static partial void Unavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Co Up's narrator failed to tell a table; it looks again at the next tick ({HeldBack} held back)")]
        public static partial void TellFailed(ILogger logger, Exception exception, long heldBack);
    }
}

/// <summary>The lobby's rows (docs/THIET-KE-CO-UP.md §8.1): one per group, the stake and the clock, how many wait and sit.</summary>
internal static class CoUpLobby
{
    public static IReadOnlyList<CoUpRow> Rows(IReadOnlyList<CoUpGroupCount> groups) =>
    [
        .. groups.Select(g => new CoUpRow(
            CoUpWire.GroupId(g.Group.Stake, g.Group.Minutes),
            g.Group.Stake,
            g.Group.Entry,
            g.Group.Minutes * 60,
            (int)(global::Games.CoUp.ClockRules.ForMinutes(g.Group.Minutes).TurnMs / 1000),
            Math.Min(g.Waiting, 1),
            g.Players)),
    ];
}

/// <summary>
/// One socket at one Cờ Úp table: the player, and what it was last told — so that each move, offer, answer and result is told once, in
/// order. A command's answer and the narrator's frames go through <see cref="Tell"/> alike.
/// </summary>
internal sealed class CoUpWatch(Cc30Session socket, long tableId, long playerId, bool autoReady)
{
    private readonly Lock _sending = new();
    private long _toldRound = -1;
    private int _toldPly = -1;
    private DateTimeOffset? _toldOffer;
    private DateTimeOffset? _toldAnswer;
    private long _toldResult = -1;
    private string? _lastBytes;
    private DateTimeOffset _toldRead = DateTimeOffset.MinValue;

    public long TableId { get; } = tableId;

    public long PlayerId { get; } = playerId;

    public Cc30Session Socket => socket;

    public bool AutoReady { get; set; } = autoReady;

    /// <summary>
    /// Tells the socket what is new at the table: each event its own frame, the first one naming <paramref name="commandId"/>; nothing
    /// new — the state when it changed, or always when it answers a command. A narrator's read older than one told is not sent.
    /// </summary>
    public void Tell(CoUpTableRead read, string? commandId = null, JsonObject? refusal = null)
    {
        ArgumentNullException.ThrowIfNull(read);
        lock (_sending)
        {
            if (commandId is null && read.Clock < _toldRead)
            {
                return;
            }

            var events = new List<JsonObject>();
            if (refusal is not null)
            {
                events.Add(refusal);
            }

            if (CoUpView.Shown(read) is { } round)
            {
                if (round.Id != _toldRound)
                {
                    // A round seen for the first time: its board came whole with the table; only what follows is told.
                    _toldRound = round.Id;
                    _toldPly = round.Ply;
                    _toldOffer = round.OfferAt;
                    _toldAnswer = round.OfferAnswerAt;
                }

                if (round.Ply > _toldPly && round.Moves.Count > 0)
                {
                    events.Add(CoUpView.Moved(read, round, round.Moves[^1], PlayerId));
                    _toldPly = round.Ply;
                }

                var side = round.SideOf(PlayerId);
                if (round.OfferBy is { } offerer && offerer != PlayerId && round.OfferAt != _toldOffer)
                {
                    events.Add(CoUpView.Offered(read, offerer));
                    _toldOffer = round.OfferAt;
                }

                if (side is { } mine && round.Offered(mine) && round.OfferBy is null && round.OfferAnswerAt is { } answered && answered != _toldAnswer)
                {
                    events.Add(CoUpView.Answered(read, PlayerId, round.PlayerOf(mine.Other()), round.OfferAnswer == 1));
                    _toldAnswer = answered;
                }

                if (round.Status == CoUpRoundStatus.Settled && read.Table.Phase is CoUpPhase.Result or CoUpPhase.Finished && _toldResult != round.Id)
                {
                    events.Add(CoUpView.Result(read, round, PlayerId));
                    _toldResult = round.Id;
                }
            }

            var bytes = CoUpView.Player(read, PlayerId, AutoReady, null).ToJsonString();
            if (events.Count == 0 && commandId is null && bytes == _lastBytes)
            {
                return;
            }

            if (events.Count == 0)
            {
                events.Add(null!);
            }

            var first = true;
            foreach (var happened in events)
            {
                var command = first ? commandId : null;
                first = false;
                socket.SendVersioned(CoUpWire.StateUpdated, CoUpWire.ServiceId, version =>
                {
                    var state = CoUpView.Player(read, PlayerId, AutoReady, happened?.DeepClone().AsObject());
                    state["version"] = version;
                    return CoUpFrames.PlayerUpdate(CoUpFrames.Command(state, command));
                });
            }

            _lastBytes = bytes;
            _toldRead = read.Clock > _toldRead ? read.Clock : _toldRead;
        }
    }

    /// <summary>
    /// The player's state put in a join or a resume frame (<c>client-join-table-result</c>, <c>client-join-game-result</c>,
    /// <c>multi-state-pushed</c>): what the trays hold, the result while one shows, a pending offer to it — all told from now on.
    /// </summary>
    public void TellWhole(CoUpTableRead read, Func<JsonObject, JsonObject, JsonNode> wrap, string eventName)
    {
        ArgumentNullException.ThrowIfNull(read);
        lock (_sending)
        {
            JsonObject? events = null;
            var table = CoUpView.Table(read);
            if (CoUpView.Shown(read) is { } round)
            {
                _toldRound = round.Id;
                _toldPly = round.Ply;
                _toldOffer = round.OfferAt;
                _toldAnswer = round.OfferAnswerAt;
                events = round.Status == CoUpRoundStatus.Settled && read.Table.Phase is CoUpPhase.Result or CoUpPhase.Finished
                    ? CoUpView.Result(read, round, PlayerId)
                    : new JsonObject();
                if (events["ce"] is null)
                {
                    CoUpView.AddCaptures(events, round, PlayerId);
                }

                _toldResult = round.Status == CoUpRoundStatus.Settled ? round.Id : _toldResult;
                if (round.OfferBy is { } offerer && offerer != PlayerId && table["cmd"]?["data"] is JsonObject setup)
                {
                    setup["oh"] = CoUpView.Line(read, offerer).Name;
                }
            }

            socket.SendVersioned(eventName, CoUpWire.ServiceId, version =>
            {
                var state = CoUpView.Player(read, PlayerId, AutoReady, events?.DeepClone().AsObject());
                state["version"] = version;
                return wrap(state, table);
            });
            _lastBytes = CoUpView.Player(read, PlayerId, AutoReady, null).ToJsonString();
            _toldRead = read.Clock > _toldRead ? read.Clock : _toldRead;
        }
    }
}
