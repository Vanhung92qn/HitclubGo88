using System.Globalization;
using System.Text.Json.Nodes;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Poker;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.Cc30;
using Platform.Protocol.Poker.Aof;

namespace Platform.GameHost.Games.Poker.Aof;

/// <summary>
/// Tells each socket at a Poker AOF table what it sees there (docs/THIET-KE-POKER-AOF.md §3, §7.5): every game host runs one — the
/// database is the truth, whichever host took a command and whichever drives. Every <see cref="Tick"/>, or at once when this host has just
/// written (<see cref="Wake"/>), it reads the counters of the tables its sockets watch; a table whose counter moved, or whose next phase has
/// come, is read whole, and each of its sockets is told what happened since its last frame, frame by frame. It also keeps its watchers'
/// sittings alive, tells the lobby's sockets the groups' numbers (<c>lu</c>), and carries the tables' chat.
/// </summary>
internal sealed partial class PokerAofNarrator : BackgroundService, IAsyncDisposable
{
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    /// <summary>How often a watched sitting is told alive: well within <see cref="PokerTableStore.SeatKept"/>.</summary>
    public static readonly TimeSpan TouchEvery = TimeSpan.FromSeconds(10);

    /// <summary>How often the lobby's numbers are looked at for <c>lu</c>.</summary>
    public static readonly TimeSpan LobbyEvery = TimeSpan.FromSeconds(1);

    /// <summary>Chat lines a table keeps for a <c>get-chat-history</c>.</summary>
    public const int ChatKept = 40;

    private readonly PokerTableStore _store;
    private readonly DatabaseWork _database;
    private readonly Cc30Clock _clock;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly LogThrottle _failures;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private readonly Dictionary<long, HashSet<PokerAofWatch>> _watches = [];
    private readonly HashSet<Cc30Session> _lobby = [];
    private readonly Dictionary<long, long> _seq = [];
    private readonly Dictionary<long, DateTimeOffset> _next = [];
    private readonly Dictionary<long, Queue<JsonObject>> _chat = [];
    private readonly SemaphoreSlim _wake = new(0, 1);
    private Task? _loop;
    private Task? _supervised;
    private int _disposed;
    private long _touchDue;
    private long _lobbyDue;
    private string? _lastRoom;

    public PokerAofNarrator(PokerTableStore store, DatabaseWork database, Cc30Clock clock, TimeProvider time, ILogger<PokerAofNarrator> logger)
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
        _supervised = BackgroundLoops.SuperviseAsync("Poker AOF's narrator", _stop.Token, _loop);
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

    /// <summary>A socket watches a table from now on; it was sent its whole state with the answer that brought it there.</summary>
    public void Watch(PokerAofWatch watch)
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

    /// <summary>The socket left the table, or ended.</summary>
    public void Unwatch(PokerAofWatch watch)
    {
        ArgumentNullException.ThrowIfNull(watch);
        lock (_gate)
        {
            if (_watches.TryGetValue(watch.TableId, out var watches) && watches.Remove(watch) && watches.Count == 0)
            {
                _watches.Remove(watch.TableId);
                _seq.Remove(watch.TableId);
                _next.Remove(watch.TableId);
            }
        }
    }

    /// <summary>A socket in the lobby (told <c>lu</c>), or gone from it.</summary>
    public void InLobby(Cc30Session socket, bool there)
    {
        ArgumentNullException.ThrowIfNull(socket);
        lock (_gate)
        {
            if (there)
            {
                _lobby.Add(socket);
            }
            else
            {
                _lobby.Remove(socket);
            }
        }
    }

    /// <summary>
    /// A chat line of a table — <c>chat-message</c> on its channel ({senderName, content "&lt;id&gt;:::&lt;text&gt;", groupId, av}, as the
    /// other cc30 games'; GameWriter7985.ts:565-584) — kept for the next <c>get-chat-history</c>, and queued, encoded once, to every socket of
    /// this host at the table.
    /// </summary>
    public void Chat(long tableId, long writerId, string writerName, string text)
    {
        ArgumentNullException.ThrowIfNull(writerName);
        ArgumentException.ThrowIfNullOrEmpty(text);
        var wireTable = PokerAofWire.TableId(tableId);
        var line = new JsonObject
        {
            ["senderName"] = writerName,
            ["content"] = PokerAofView.Eid(writerId) + Cc30Wire.ChatIdSeparator + text,
            ["groupId"] = wireTable,
            ["av"] = PokerAofView.Avatar(writerId),
        };
        PokerAofWatch[] watches;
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

        var space = Cc30Wire.NamespaceOf(PokerAofWire.TableChannel(wireTable));
        var json = Cc30Envelope.ServerMessageJson(new Cc30ServerMessage(
            Cc30Session.NewId(), Cc30Wire.SendChat, Cc30Wire.Presence, _clock.NowMilliseconds, PokerAofWire.ServiceId, Cc30Session.NewId(), line, Cc30Session.MessageVersion));
        Cc30WireMessage[] group = [.. Cc30Envelope.EncodePlusOne(space, json)];
        foreach (var watch in watches)
        {
            watch.Socket.SendChannel(space, group);
        }
    }

    /// <summary>The lines a table keeps, oldest first, each a copy.</summary>
    public JsonArray ChatHistory(long tableId)
    {
        lock (_gate)
        {
            return _chat.TryGetValue(tableId, out var kept) ? [.. kept.Select(line => line.DeepClone())] : [];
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

        if (tables.Length > 0)
        {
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
            }
        }

        await TouchAsync(stop);
        await TellLobbyAsync(stop);
    }

    /// <summary>Reads the table and tells every socket watching it what it has not seen; remembers when it should look again.</summary>
    internal async Task TellTableAsync(long tableId, CancellationToken stop)
    {
        var read = await _database.BackgroundAsync(token => _store.ReadTableSnapshotAsync(tableId, token), stop);
        if (read is null)
        {
            return;
        }

        PokerAofWatch[] watches;
        lock (_gate)
        {
            watches = _watches.TryGetValue(tableId, out var found) ? [.. found] : [];
            _seq[tableId] = read.Table.Seq;
            if (NextChange(read) is { } next)
            {
                _next[tableId] = next;
            }
            else
            {
                _next.Remove(tableId);
            }
        }

        foreach (var watch in watches)
        {
            if (watch.Tell(read) is { } gone)
            {
                await TellGoneAsync(watch, gone, stop);
            }
        }
    }

    /// <summary>The next moment the view of the table changes by the clock alone: a phase's start.</summary>
    internal static DateTimeOffset? NextChange(PokerTableRead read)
    {
        if (read.Hand is not { } hand)
        {
            return null;
        }

        DateTimeOffset?[] moments = [hand.DealtAt, hand.ActingFrom, hand.TurnEndsAt, hand.ResultAt, hand.FinishAt, hand.ConfirmAt, hand.EndsAt];
        return moments.Where(at => at is { } m && m > read.Clock).Min();
    }

    // The viewer's sitting ended without its asking (THIET-KE §4.3): the client's dialog for why — out of money for a top-up (0045), sat
    // out too long (0019).
    private async Task TellGoneAsync(PokerAofWatch watch, long seatId, CancellationToken stop)
    {
        var why = await _database.BackgroundAsync(token => _store.ReadLeftWhyAsync(seatId, token), stop);
        var code = why switch
        {
            PokerLeft.ShortForTopUp => PokerAofWire.Errors.ShortForTopUp,
            PokerLeft.SatOutTooLong or PokerLeft.Unwatched => PokerAofWire.Errors.KickedForWaiting,
            _ => null,
        };
        if (code is not null)
        {
            watch.Socket.SendPrivate(Cc30Wire.Error, PokerAofSession.ErrorFrame(code, null), PokerAofWire.ServiceId);
        }
    }

    private async Task TouchAsync(CancellationToken stop)
    {
        if (_time.GetTimestamp() < _touchDue)
        {
            return;
        }

        _touchDue = _time.GetTimestamp() + (long)(TouchEvery.TotalSeconds * _time.TimestampFrequency);
        long[] players;
        lock (_gate)
        {
            players = [.. _watches.Values.SelectMany(watches => watches).Select(watch => watch.PlayerId).Distinct()];
        }

        await _database.BackgroundAsync(
            async token =>
            {
                await _store.TouchAsync(players, token);
                return true;
            },
            stop);
    }

    // lu on the lobby's channel to the sockets in the lobby, when the groups' numbers moved (docs/HOP-DONG-POKER-AOF.md §5.2).
    private async Task TellLobbyAsync(CancellationToken stop)
    {
        Cc30Session[] lobby;
        lock (_gate)
        {
            lobby = [.. _lobby];
        }

        if (lobby.Length == 0 || _time.GetTimestamp() < _lobbyDue)
        {
            return;
        }

        _lobbyDue = _time.GetTimestamp() + (long)(LobbyEvery.TotalSeconds * _time.TimestampFrequency);
        var room = await RoomAsync(stop);
        if (room == _lastRoom)
        {
            return;
        }

        _lastRoom = room;
        var space = Cc30Wire.NamespaceOf(PokerAofWire.LobbyChannel);
        var json = Cc30Envelope.ServerMessageJson(new Cc30ServerMessage(
            Cc30Session.NewId(), PokerAofWire.RoomUpdate, Cc30Wire.Presence, _clock.NowMilliseconds, PokerAofWire.ServiceId, Cc30Session.NewId(),
            new JsonObject { ["tg"] = room, [PokerAofWire.ServiceId] = new JsonObject { ["data"] = new JsonObject { ["tg"] = room } } },
            Cc30Session.MessageVersion));
        Cc30WireMessage[] group = [.. Cc30Envelope.EncodePlusOne(space, json)];
        foreach (var socket in lobby)
        {
            socket.SendChannel(space, group);
        }
    }

    /// <summary>
    /// The lobby's groups (<c>tg</c>, LobbyWriter7985 <c>_parseGroupData</c>): groupId:capacity:SB:BB:minAmount:totalPlayers:isHot — the
    /// busiest group is hot.
    /// </summary>
    internal async Task<string> RoomAsync(CancellationToken stop)
    {
        var levels = await _database.BackgroundAsync(token => _store.ReadLevelsAsync(token), stop);
        var seated = await _database.BackgroundAsync(token => _store.ReadSeatedByGroupAsync(token), stop);
        var busiest = seated.Count == 0 ? default : seated.MaxBy(pair => pair.Value).Key;
        return string.Join(',', levels.OrderBy(l => l.Capacity).ThenBy(l => l.Level).Select(level =>
        {
            var players = seated.GetValueOrDefault((level.Level, level.Capacity));
            var hot = players > 0 && (level.Level, level.Capacity) == busiest ? "1" : "0";
            return string.Join(':',
                PokerAofWire.GroupId(level.Capacity, level.Level),
                level.Capacity.ToString(CultureInfo.InvariantCulture),
                level.SmallBlind.ToString(CultureInfo.InvariantCulture),
                level.BigBlind.ToString(CultureInfo.InvariantCulture),
                level.MinAmount.ToString(CultureInfo.InvariantCulture),
                players.ToString(CultureInfo.InvariantCulture),
                hot);
        }));
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Poker AOF's narrator could not reach the database: {Reason}; it looks again at the next tick ({HeldBack} held back)")]
        public static partial void Unavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Poker AOF's narrator failed to tell a table; it looks again at the next tick ({HeldBack} held back)")]
        public static partial void TellFailed(ILogger logger, Exception exception, long heldBack);
    }
}

/// <summary>
/// One socket at one Poker AOF table: who it is, and what it was last told — so that every frame is told once, in order (THIET-KE §7.5).
/// A command's answer and the narrator's frames go through <see cref="Tell"/> alike.
/// </summary>
internal sealed class PokerAofWatch(Cc30Session socket, long tableId, PokerAofViewer viewer)
{
    private readonly Lock _sending = new();
    private PokerAofSeen? _last;
    private DateTimeOffset _toldRead = DateTimeOffset.MinValue;
    private long? _seatId;

    public long TableId { get; } = tableId;

    public long PlayerId { get; } = viewer.PlayerId;

    public Cc30Session Socket => socket;

    /// <summary>
    /// The whole state, as <paramref name="eventName"/> wrapping the player's and the table's parts (<c>jt</c>, <c>qjt</c>, <c>msp</c>,
    /// <c>jg</c>): what the client builds the table from (GameWriter7985.ts:251-377).
    /// </summary>
    public void TellWhole(PokerTableRead read, string eventName, Func<JsonObject, JsonObject, JsonNode> wrap)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(wrap);
        lock (_sending)
        {
            var now = PokerAofView.Build(read, viewer);
            socket.SendVersioned(eventName, PokerAofWire.ServiceId, version => wrap(PokerAofFrames.Player(read.Table, now, version), PokerAofFrames.Table(read.Table, now)));
            Remember(read, now);
        }
    }

    /// <summary>
    /// Tells the socket what happened at the table since its last frame. A command's answer (<paramref name="answer"/>) is the frame about
    /// its own player of its kind, named as the client waits for it and naming the command — or, when nothing of it is new (the command
    /// sent again), a plain frame naming it. The sitting this viewer had and lost, when it lost it without asking: its id.
    /// </summary>
    public long? Tell(PokerTableRead read, (string Event, string? CommandId, PokerAofTold Told)? answer = null)
    {
        ArgumentNullException.ThrowIfNull(read);
        lock (_sending)
        {
            // A narrator's frame from a read older than one already told would take the table back: not sent.
            if (answer is null && read.Clock < _toldRead)
            {
                return null;
            }

            var now = PokerAofView.Build(read, viewer);
            var deltas = _last is null ? [] : PokerAofFrames.Between(_last, now);
            var answering = -1;
            if (answer is { } asked)
            {
                for (var i = 0; i < deltas.Length && answering < 0; i++)
                {
                    if (deltas[i].Told == asked.Told && (deltas[i].PlayerId is null || deltas[i].PlayerId == PlayerId))
                    {
                        answering = i;
                    }
                }

                if (answering < 0)
                {
                    deltas = deltas.Add(PokerAofFrames.Plain(now));
                    answering = deltas.Length - 1;
                }
            }

            for (var i = 0; i < deltas.Length; i++)
            {
                var delta = deltas[i];
                var named = i == answering ? answer!.Value : default;
                socket.SendVersioned(i == answering ? named.Event : delta.Event, PokerAofWire.ServiceId, version =>
                {
                    var frame = delta.Build(version);
                    if (i == answering)
                    {
                        frame["cId"] = named.CommandId ?? string.Empty;
                        frame["commandId"] = named.CommandId ?? string.Empty;
                    }

                    return frame;
                });
            }

            var lost = _last?.Me is not null && now.Me is null && answer is null ? _seatId : null;
            Remember(read, now);
            return lost;
        }
    }

    private void Remember(PokerTableRead read, PokerAofSeen now)
    {
        _last = now;
        _toldRead = read.Clock > _toldRead ? read.Clock : _toldRead;
        if (read.Seats.FirstOrDefault(s => s.PlayerId == PlayerId) is { } seat)
        {
            _seatId = seat.Id;
        }
    }
}
