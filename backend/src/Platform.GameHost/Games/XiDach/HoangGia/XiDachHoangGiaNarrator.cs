using System.Text.Json.Nodes;
using Games.XiDach;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.XiDach;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.Cc30;
using Platform.Protocol.XiDach.HoangGia;

namespace Platform.GameHost.Games.XiDach.HoangGia;

/// <summary>
/// Tells each socket at a Xì Dách table what it sees there (docs/THIET-KE-XI-HOANG-GIA.md §3): every game host runs one — whichever host took
/// a command and whichever drives, the database is the truth. Every <see cref="Tick"/>, or at once when this host has just written
/// (<see cref="Wake"/>), it reads the counters of the tables its sockets watch; a table whose counter moved, or whose next seeable moment has
/// come (a dealer's step, a phase), is read whole, and each of its sockets is told its own view — the whole state, versioned, with what
/// changed since its last frame. It also keeps its watchers' seats alive.
/// </summary>
internal sealed partial class XiDachHoangGiaNarrator : BackgroundService, IXiDachNarrator, IAsyncDisposable
{
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    /// <summary>How often a watched seat is told alive: well within <see cref="XiDachRoundStore.SeatKept"/>.</summary>
    public static readonly TimeSpan TouchEvery = TimeSpan.FromSeconds(10);

    /// <summary>Chat lines a table keeps for a <c>get-chat-history</c> (more where the bot settings show a joining client more).</summary>
    public const int ChatKept = 40;

    private readonly XiDachRoundStore _store;
    private readonly XiDachBotChatter? _chatter;
    private readonly ILedgerAccounts _ledger;
    private readonly DatabaseWork _database;
    private readonly Cc30Clock _clock;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly LogThrottle _failures;
    private readonly CancellationTokenSource _stop = new();
    private readonly CancellationToken _stopping;
    private readonly Lock _gate = new();
    private readonly Dictionary<long, HashSet<XiDachHoangGiaWatch>> _watches = [];
    private readonly Dictionary<long, long> _seq = [];
    private readonly Dictionary<long, DateTimeOffset> _next = [];
    private readonly Dictionary<long, Cc30ChatKept> _chat = [];
    private readonly BotChatTails? _tails;
    private readonly IBotKnobs? _knobs;
    private readonly SemaphoreSlim _wake = new(0, 1);
    private Task? _loop;
    private Task? _supervised;
    private int _disposed;
    private long _touchDue;

    /// <param name="tails">The rooms' tails: each table's chat kept across a deploy (null: in memory alone).</param>
    /// <param name="knobs">The bot settings: how many lines a joining client gets (null: every line kept).</param>
    public XiDachHoangGiaNarrator(
        XiDachRoundStore store,
        XiDachBotChatter chatter,
        ILedgerAccounts ledger,
        DatabaseWork database,
        Cc30Clock clock,
        TimeProvider time,
        ILogger<XiDachHoangGiaNarrator> logger,
        BotChatTails? tails = null,
        IBotKnobs? knobs = null)
    {
        _store = store;
        _stopping = _stop.Token;
        _tails = tails;
        _knobs = knobs;
        _chatter = chatter;
        _ledger = ledger;
        _database = database;
        _clock = clock;
        _time = time;
        _logger = logger;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _loop = NarrateAsync(_stop.Token);
        _supervised = BackgroundLoops.SuperviseAsync("Xi Dach's narrator", _stop.Token, _loop);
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

    /// <summary>
    /// A socket watches a table from now on; it was sent its first state with the answer that seated it. The table's chat from before this
    /// host started is read back the first time (<see cref="Cc30ChatKept.RestoreAsync"/>): its guests talk once it is in.
    /// </summary>
    public void Watch(XiDachHoangGiaWatch watch)
    {
        ArgumentNullException.ThrowIfNull(watch);
        Cc30ChatKept chat;
        lock (_gate)
        {
            if (!_watches.TryGetValue(watch.TableId, out var watches))
            {
                _watches[watch.TableId] = watches = [];
            }

            watches.Add(watch);
            chat = ChatOf(watch.TableId);
        }

        _ = chat.RestoreAsync(_stopping);
    }

    /// <summary>The socket left the table, or ended.</summary>
    public void Unwatch(XiDachHoangGiaWatch watch)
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

    /// <summary>A player's balances moved (<see cref="XiDachHoangGiaGame.Offer"/>): the watches of that player show them from their next frame.</summary>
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
    /// A chat line of a public table - <c>chat-message</c> on its channel ({senderName, content "&lt;id&gt;:::&lt;text&gt;", groupId, av}, as the other
    /// cc30 games'; PUB:869-891) - under its writer's id: kept for the next <c>get-chat-history</c>, and queued, encoded once, to every socket of
    /// this host at the table. Like theirs, the chat is this host's: a line reaches the sockets of the host that tells it.
    /// </summary>
    public void Chat(long tableId, long writerId, string writerName, string text)
    {
        ArgumentNullException.ThrowIfNull(writerName);
        ArgumentException.ThrowIfNullOrEmpty(text);
        var wireTable = XiDachHoangGiaWire.TableId(tableId);
        var line = new JsonObject
        {
            ["senderName"] = writerName,
            ["content"] = writerId.ToString(System.Globalization.CultureInfo.InvariantCulture) + Cc30Wire.ChatIdSeparator + text,
            ["groupId"] = wireTable,
            ["av"] = Cc30Rest.AvatarOf(writerId),
        };
        XiDachHoangGiaWatch[] watches;
        Cc30ChatKept kept;
        lock (_gate)
        {
            kept = ChatOf(tableId);
            watches = _watches.TryGetValue(tableId, out var found) ? [.. found] : [];
        }

        kept.Add(line);

        var space = Cc30Wire.NamespaceOf(XiDachHoangGiaWire.TableChannel(wireTable));
        var json = Cc30Envelope.ServerMessageJson(new Cc30ServerMessage(
            Cc30Session.NewId(), Cc30Wire.SendChat, Cc30Wire.Presence, _clock.NowMilliseconds, XiDachHoangGiaWire.ServiceId, Cc30Session.NewId(), line, Cc30Session.MessageVersion));
        Cc30WireMessage[] group = [.. Cc30Envelope.EncodePlusOne(space, json)];
        foreach (var watch in watches)
        {
            watch.Socket.SendChannel(space, group);
        }
    }

    /// <summary>The lines a joining client gets of a table, oldest first, each a copy (<see cref="Cc30ChatKept.History"/>).</summary>
    public JsonArray ChatHistory(long tableId)
    {
        Cc30ChatKept? kept;
        lock (_gate)
        {
            kept = _chat.GetValueOrDefault(tableId);
        }

        return kept?.History() ?? [];
    }

    /// <summary>
    /// <see cref="ChatHistory"/> once the table's chat from before this host started is back (<see cref="Watch"/> began reading it): a client
    /// that joins just after a deploy gets the lines it would have got before.
    /// </summary>
    public async Task<JsonArray> ChatHistoryAsync(long tableId, CancellationToken cancellationToken)
    {
        Cc30ChatKept chat;
        lock (_gate)
        {
            chat = ChatOf(tableId);
        }

        await chat.RestoreAsync(_stopping).WaitAsync(cancellationToken).ConfigureAwait(false);
        return chat.History();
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

            // The guests' lines whose moment came (docs/THIET-KE-XI-HOANG-GIA.md §19.3): this host's sockets at the table hear them — once
            // the table's chat from before this host started is back, so theirs come after it.
            if (RestoredChat(table))
            {
                foreach (var line in _chatter?.Due(table, clock) ?? [])
                {
                    Chat(table, line.GuestId, line.Name, line.Text);
                }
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

        XiDachHoangGiaWatch[] watches;
        lock (_gate)
        {
            watches = _watches.TryGetValue(tableId, out var found) ? [.. found] : [];
            _seq[tableId] = read.Table.Seq;
            if (read.Round is { } round && XiDachHoangGiaTimeline.Of(round).NextChange(read.Clock) is { } next)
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
            watch.Tell(read, read.Clock, wallets);
        }

        _chatter?.Saw(read, read.Clock);
    }

    // Under _gate: the table's chat, kept from its first line or watcher on — its room in the tails is the table's id.
    private Cc30ChatKept ChatOf(long tableId)
    {
        if (!_chat.TryGetValue(tableId, out var chat))
        {
            _chat[tableId] = chat = new Cc30ChatKept(
                XiDachVariants.HoangGiaGameId, tableId.ToString(System.Globalization.CultureInfo.InvariantCulture), ChatKept, _clock, _tails, _knobs);
        }

        return chat;
    }

    private bool RestoredChat(long tableId)
    {
        lock (_gate)
        {
            return _chat.TryGetValue(tableId, out var chat) && chat.Restored;
        }
    }

    /// <summary>The wallets of everyone at a public table, as one read saw them (their lines show them); none for a solo table.</summary>
    internal async Task<IReadOnlyDictionary<long, long>> WalletsAsync(XiDachTableRead read, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (read.Table.Solo)
        {
            return new Dictionary<long, long>();
        }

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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Xi Dach's narrator could not reach the database: {Reason}; it looks again at the next tick ({HeldBack} held back)")]
        public static partial void Unavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Xi Dach's narrator failed to tell a table; it looks again at the next tick ({HeldBack} held back)")]
        public static partial void TellFailed(ILogger logger, Exception exception, long heldBack);
    }
}

/// <summary>
/// One socket at one Xì Dách table: who it is, and the state it was last sent — so that every frame is told once, in order, with what changed
/// since the one before (<c>le</c>). A command's answer and the narrator's frames go through <see cref="Tell"/> alike; a solo table's state
/// or a public table's, by the table read.
/// </summary>
internal sealed class XiDachHoangGiaWatch(Cc30Session socket, long tableId, XiDachHoangGiaViewer viewer)
{
    private static readonly IReadOnlyDictionary<long, long> NoWallets = new Dictionary<long, long>();
    private readonly Lock _sending = new();
    private object? _last;
    private string? _lastBytes;
    private DateTimeOffset _toldRead = DateTimeOffset.MinValue;
    private XiDachHoangGiaViewer _viewer = viewer;

    public long TableId { get; } = tableId;

    public long PlayerId { get; } = viewer.PlayerId;

    public Cc30Session Socket => socket;

    /// <summary>The player as its frames show it: its wallet as last read or offered, its "chống non" setting.</summary>
    public XiDachHoangGiaViewer Viewer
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

    /// <summary>
    /// Tells the socket its view of <paramref name="read"/> at <paramref name="now"/>: as <paramref name="eventName"/> naming
    /// <paramref name="commandId"/> when it answers a command (always sent), otherwise only when it differs from the last frame.
    /// </summary>
    public void Tell(XiDachTableRead read, DateTimeOffset now, IReadOnlyDictionary<long, long>? wallets = null, string eventName = XiDachHoangGiaWire.StateUpdated, string? commandId = null) =>
        Tell(read, now, wallets, eventName, commandId, wrap: null);

    /// <summary>
    /// As <see cref="Tell(XiDachTableRead, DateTimeOffset, IReadOnlyDictionary{long, long}?, string, string?)"/>, the state put inside
    /// <paramref name="wrap"/>'s frame — a <c>jtr</c> or an <c>mst</c> carries the player's state beside the table — and always sent.
    /// </summary>
    public void Tell(
        XiDachTableRead read,
        DateTimeOffset now,
        IReadOnlyDictionary<long, long>? wallets,
        string eventName,
        string? commandId,
        Func<JsonObject, XiDachHoangGiaPhase, JsonNode>? wrap)
    {
        ArgumentNullException.ThrowIfNull(read);
        lock (_sending)
        {
            // A narrator's frame from a read older than one already told — a command's answer read after it and told first — would take the
            // table back: not sent (review 2026-11-06, L3). A command's answer always goes: its command waits for it.
            if (commandId is null && wrap is null && read.Clock < _toldRead)
            {
                return;
            }

            var seen = _viewer;
            object state;
            string bytes;
            JsonObject? events;
            XiDachHoangGiaPhase phase;
            Func<long, JsonObject> frame;
            if (read.Table.Solo)
            {
                var solo = XiDachHoangGiaSoloView.Build(read, seen, now);
                state = solo;
                bytes = XiDachHoangGiaFrames.SoloState(solo, null).ToJsonString();
                events = XiDachHoangGiaSoloEvents.Between(_last as XiDachHoangGiaSoloState, solo, read, seen, now);
                phase = PhaseOf(solo.Phase, solo.PhaseStarts, solo.PhaseEnds);
                frame = version => XiDachHoangGiaFrames.SoloState(solo with { Version = version, Events = events?.DeepClone().AsObject() }, wrap is null ? commandId : null);
            }
            else
            {
                var table = XiDachHoangGiaPublicView.Build(read, seen, wallets ?? NoWallets, now);
                state = table;
                bytes = XiDachHoangGiaFrames.PublicState(table, null).ToJsonString();
                events = XiDachHoangGiaPublicView.Events(_last as XiDachHoangGiaPublicState, table, read, seen, now);
                phase = PhaseOf(table.Phase, table.PhaseStarts, table.PhaseEnds);
                frame = version => XiDachHoangGiaFrames.PublicState(table with { Version = version, Events = events?.DeepClone().AsObject() }, wrap is null ? commandId : null);
            }

            if (commandId is null && wrap is null && bytes == _lastBytes)
            {
                return;
            }

            socket.SendVersioned(eventName, XiDachHoangGiaWire.ServiceId, version => wrap is null ? frame(version) : wrap(frame(version), phase));
            _last = state;
            _lastBytes = bytes;
            _toldRead = read.Clock > _toldRead ? read.Clock : _toldRead;
        }
    }

    private static XiDachHoangGiaPhase PhaseOf(int number, long starts, long ends) =>
        new(number, DateTimeOffset.FromUnixTimeMilliseconds(starts), DateTimeOffset.FromUnixTimeMilliseconds(ends));
}
