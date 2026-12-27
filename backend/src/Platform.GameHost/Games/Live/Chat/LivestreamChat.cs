using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Live.Chat;

namespace Platform.GameHost.Games.Live.Chat;

/// <summary>The rules of a room's player lines: its page's own — the pages check them before they send, the server checks them again.</summary>
/// <param name="LeastBalance">The main balance a player needs to chat: family A 20 000, family B more than 50 000 (C5SBL_ChatController.ts:151-154)…</param>
/// <param name="MostLength">The longest line, the page's input box (100, 60, 128, 150…): at most <see cref="LivestreamChatStore.MostText"/>.</param>
/// <param name="MostWordLength">The longest word, for a page that drops a line with a longer one (family A: 8, C5BCLChatController.ts:111, 233).</param>
internal sealed record LivestreamChatRules(long LeastBalance, int MostLength, int? MostWordLength = null);

/// <summary>A live game's chat room, registered by its lane in its LiveGameCatalog line: one a game.</summary>
/// <param name="C5RoomId">
/// The <c>room_id</c> a C5 page opens its chat socket with (<c>bau_cua_77784</c>…: C5BCLConfig.ts:29, 65-67), or null for a Sunwin page,
/// whose lane carries the chat on its game socket (1958, 1959).
/// </param>
internal sealed record LivestreamChatRoom(short GameId, string? C5RoomId, LivestreamChatRules Rules);

/// <summary>Why a player's line was not kept: nothing was written.</summary>
internal enum LivestreamChatRefusal
{
    /// <summary>Nothing to show once trimmed (family C sends ""), or a line the pages cannot show on one line (a control character…).</summary>
    Empty = 1,

    TooLong = 2,

    /// <summary>A word longer than the room allows: the page would drop the line from every chat box.</summary>
    LongWord = 3,

    /// <summary>More lines than the budget: three, then one every two seconds, a player.</summary>
    TooFast = 4,

    InsufficientBalance = 5,

    /// <summary>The database was out of reach: the line is not told — a chat line is never worth a guess.</summary>
    Unavailable = 6,

    /// <summary>The game has no room on this host.</summary>
    NoRoom = 7,

    /// <summary>
    /// The admin closed the person's chat, everywhere or in this game (part B3 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md, §5) — or the host
    /// cannot say it did not (its read of the bans failing past 10 s): the words to tell are <see cref="ILivestreamChat.BannedWords"/>.
    /// </summary>
    Banned = 8,
}

/// <summary>Who is told a room's new lines: a C5 chat socket, a Sunwin lane's watcher. Called on the pump's turn: it must not block or throw.</summary>
internal interface ILivestreamChatListener
{
    void Heard(LivestreamChatLine line);
}

/// <summary>
/// The live games' own chat on this host (docs/THIET-KE-LIVE.md §6.6; the owner, 2026-11-13 — not the upstream's): a room a game, its
/// players' lines and its tips kept (V386) so that every host tells one room, its bots' lines from each host's memory.
/// </summary>
internal interface ILivestreamChat
{
    LivestreamChatRoom? RoomOf(short gameId);

    /// <summary>The room a C5 page names in its chat socket's URL, if a lane registered it; none, the socket stays mute.</summary>
    LivestreamChatRoom? RoomOfC5(string roomId);

    /// <summary>
    /// A player's line: checked by the room's rules, kept, and told to everyone the room's listeners on every host — its sender too: no
    /// page shows its own line before the server tells it (C5BCLChatController.ts:234, XDLiveStreamChatController.ts onChatBtnClick).
    /// </summary>
    Task<LivestreamChatRefusal?> SayAsync(short gameId, Session session, string? written, CancellationToken cancellationToken);

    /// <summary>
    /// The words a <see cref="LivestreamChatRefusal.Banned"/> line is refused with, where the page has a frame to tell them (§8: the chat
    /// closed, until a time or for good; busy) — null when the chat is open again by now. A test double bans nobody.
    /// </summary>
    string? BannedWords(short gameId, long playerId) => null;

    /// <summary>A line of the host's own — a lane's bot — told to this host's listeners of the room now, and kept in its memory only.</summary>
    void Tell(short gameId, string senderName, string text);

    /// <summary>
    /// A virtual tip of a lane's bot (the owner, 2026-11-16): a <see cref="LivestreamChatKind.Tip"/> line told to this host's listeners and
    /// kept in its memory only — shown on the chat as a tip frame, with NO ledger move and NO <c>game.live_tip</c> row. The real tips
    /// (<c>LiveTipStore</c>, AK 74 / RK 33) are untouched. <paramref name="dealer"/> is the dealer the tip names — the narrator's current table
    /// (owner 2026-11-17: the line reads "&lt;User&gt; đã tip &lt;dealer&gt;"): kept on the line so the tip frame shows it, not a fallback; null or
    /// blank leaves the narrator to fill it as before. The real chat tells it; a test double inherits this no-op.
    /// </summary>
    void TellTip(short gameId, string name, long amount, string? dealer = null) { }

    /// <summary>
    /// The room's own word (<see cref="LivestreamChatKind.Notice"/>), nobody's: told to this host's listeners and kept in its memory only, as a
    /// bot's line. The real chat tells it; a test double inherits this no-op.
    /// </summary>
    void TellNotice(short gameId, string text) { }

    /// <summary>The room's newest lines, oldest first: what a page that comes is told (its history).</summary>
    Task<IReadOnlyList<LivestreamChatLine>> RecentAsync(short gameId, CancellationToken cancellationToken);

    IDisposable Listen(short gameId, ILivestreamChatListener listener);

    /// <summary>
    /// Whether the room has a listener on this host now — for a C5 room, a page's chat socket: what a lane's bots ask when the bot
    /// settings say not to talk to nobody (docs/THIET-KE-QUAN-LY-BOT.md §7.2, <c>talk_unwatched</c>). A test double hears always.
    /// </summary>
    bool IsHeard(short gameId) => true;

    /// <summary>A line was kept on this host (a player's, a tip's): read the new lines now. Any thread, after the COMMIT; never throws, never waits.</summary>
    void Wake();
}

/// <inheritdoc cref="ILivestreamChat" />
internal sealed partial class LivestreamChat : BackgroundService, ILivestreamChat
{
    /// <summary>The lines a page that comes is told.</summary>
    public const int HistoryLines = 50;

    /// <summary>Ids the pump keeps looking under: a line is visible when it commits, not in the order of the ids (as Tài Xỉu's LiveChat).</summary>
    public const int LateCommits = 128;

    public const int PageSize = 500;

    /// <summary>How often the room's new lines are read when nothing on this host wakes the pump: what a line of another host waits at most.</summary>
    public static readonly TimeSpan Sweep = TimeSpan.FromMilliseconds(500);

    /// <summary>A line read this long after it was said (a host that was down, a transaction held) is history, not told live.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(60);

    /// <summary>A player's lines: three, then one every two seconds, across every socket of theirs.</summary>
    public static readonly RequestBudget LineBudget = new("live-chat", 3, TimeSpan.FromSeconds(2), PerPlayer: true);

    /// <summary>The room a game's bot lines are kept under across a deploy (BotChatTails): one a game, as the host's memory of them.</summary>
    public const string TailRoom = "";

    /// <summary>The most the host's start waits to read its rooms' bot lines back: past it, they start empty.</summary>
    public static readonly TimeSpan ReadBackMost = TimeSpan.FromSeconds(5);

    private readonly FrozenDictionary<short, LivestreamChatRoom> _byGame;
    private readonly FrozenDictionary<string, LivestreamChatRoom> _byC5Room;
    private readonly LivestreamChatStore _store;
    private readonly DatabaseWork _database;
    private readonly ILedgerAccounts _ledger;
    private readonly PlayerBudgets _budgets;
    private readonly TimeProvider _time;
    private readonly ILogger<LivestreamChat> _logger;
    private readonly BotChatTails? _tails;
    private readonly IBotKnobs? _knobs;
    private readonly Lock _gate = new();
    private readonly Dictionary<short, ImmutableArray<ILivestreamChatListener>> _listeners = [];
    private readonly Dictionary<short, Queue<LivestreamChatLine>> _told = [];
    // The admin's chat bans as the host reads them (part B3): null bans nobody (a bare test host).
    private readonly PlayerRestrictions? _restrictions;
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly TaskCompletionSource<long> _begun = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long _after;
    private long[] _seen = [];

    public LivestreamChat(
        IEnumerable<LivestreamChatRoom> rooms,
        LivestreamChatStore store,
        DatabaseWork database,
        ILedgerAccounts ledger,
        PlayerBudgets budgets,
        TimeProvider time,
        ILogger<LivestreamChat> logger,
        BotChatTails? tails = null,
        IBotKnobs? knobs = null,
        PlayerRestrictions? restrictions = null)
    {
        _restrictions = restrictions;
        var all = rooms.ToList();
        foreach (var room in all)
        {
            if (room.Rules.LeastBalance < 0 || room.Rules.MostLength is < 1 or > LivestreamChatStore.MostText || room.Rules.MostWordLength is < 1)
            {
                throw new InvalidOperationException($"The live chat room of game {room.GameId} has rules no line can keep.");
            }
        }

        if (all.GroupBy(room => room.GameId).FirstOrDefault(game => game.Count() > 1) is { } twice)
        {
            throw new InvalidOperationException($"Two live chat rooms for game {twice.Key}.");
        }

        if (all.Where(room => room.C5RoomId is not null).GroupBy(room => room.C5RoomId!).FirstOrDefault(id => id.Count() > 1) is { } named)
        {
            throw new InvalidOperationException($"Two live chat rooms answer to the C5 room id {named.Key}.");
        }

        _byGame = all.ToFrozenDictionary(room => room.GameId);
        _byC5Room = all.Where(room => room.C5RoomId is not null).ToFrozenDictionary(room => room.C5RoomId!, StringComparer.Ordinal);
        _store = store;
        _database = database;
        _ledger = ledger;
        _budgets = budgets;
        _time = time;
        _logger = logger;
        _tails = tails;
        _knobs = knobs;

        // Each game's bot lines (_told) are kept across a deploy (docs/THIET-KE-QUAN-LY-BOT.md §7.2): the tails write them every 30 s and
        // StartAsync reads them back at the next start. Only _told: a player's line is already in game.live_chat.
        foreach (var gameId in _byGame.Keys)
        {
            tails?.Track(gameId, TailRoom, () => TailOf(gameId));
        }
    }

    public LivestreamChatRoom? RoomOf(short gameId) => _byGame.GetValueOrDefault(gameId);

    /// <inheritdoc />
    public string? BannedWords(short gameId, long playerId) => _restrictions?.ChatRefusal(playerId, gameId);

    public LivestreamChatRoom? RoomOfC5(string roomId) => _byC5Room.GetValueOrDefault(roomId);

    public async Task<LivestreamChatRefusal?> SayAsync(short gameId, Session session, string? written, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (RoomOf(gameId) is not { } room)
        {
            return LivestreamChatRefusal.NoRoom;
        }

        // The admin's chat ban (part B3, gate C1): before any rule, any budget and the balance's read; nothing written, nothing told.
        if (_restrictions?.ChatRefusal(session.PlayerId, gameId) is not null)
        {
            return LivestreamChatRefusal.Banned;
        }

        // As every chat of the host: trimmed, a tab a space, nothing a chat box cannot show on one line (TaiXiuChatCommand.Line).
        if (written is null || TaiXiuChatCommand.Line(written.Trim()) is not { Length: > 0 } line)
        {
            return LivestreamChatRefusal.Empty;
        }

        if (line.Length > room.Rules.MostLength)
        {
            return LivestreamChatRefusal.TooLong;
        }

        if (room.Rules.MostWordLength is { } longest && line.Split(' ').Any(word => word.Length > longest))
        {
            return LivestreamChatRefusal.LongWord;
        }

        // Before the balance's read: a flood costs the database nothing.
        if (!_budgets.TryTake(LineBudget, session.PlayerId))
        {
            return LivestreamChatRefusal.TooFast;
        }

        try
        {
            var balances = await _database.BoundedAsync(ct => _ledger.ReadPlayerBalancesAsync([session.PlayerId], ct), cancellationToken).ConfigureAwait(false);
            if (balances.Count != 1 || balances[0].Gold < room.Rules.LeastBalance)
            {
                return LivestreamChatRefusal.InsufficientBalance;
            }

            await _database.BoundedAsync(ct => _store.SayAsync(gameId, session.PlayerId, NameOf(session.DisplayName), line, ct), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            Log.LineDropped(_logger, gameId, session.PlayerId, DatabaseWork.Describe(ex));
            return LivestreamChatRefusal.Unavailable;
        }

        Wake();
        return null;
    }

    public void Tell(short gameId, string senderName, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(senderName);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (RoomOf(gameId) is null)
        {
            return;
        }

        Keep(new LivestreamChatLine(null, gameId, LivestreamChatKind.Told, senderName, text, null, null, _time.GetUtcNow()));
    }

    public void TellTip(short gameId, string name, long amount, string? dealer = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        if (RoomOf(gameId) is null)
        {
            return;
        }

        // A tip line of the host's own: told and kept in memory, never written (Id null), no money (not LiveTipStore). The dealer it names
        // is kept on the line (owner 2026-11-17) so the tip frame shows it; null or blank leaves the narrator to fill it as before.
        Keep(new LivestreamChatLine(null, gameId, LivestreamChatKind.Tip, name, null, amount, string.IsNullOrWhiteSpace(dealer) ? null : dealer, _time.GetUtcNow()));
    }

    public void TellNotice(short gameId, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (RoomOf(gameId) is null)
        {
            return;
        }

        Keep(new LivestreamChatLine(null, gameId, LivestreamChatKind.Notice, "", text, null, null, _time.GetUtcNow()));
    }

    /// <summary>Keeps a host-told line in this game's memory (bounded to the history) and tells it to this host's listeners now.</summary>
    private void Keep(LivestreamChatLine line)
    {
        lock (_gate)
        {
            if (!_told.TryGetValue(line.GameId, out var told))
            {
                _told[line.GameId] = told = new Queue<LivestreamChatLine>(HistoryLines + 1);
            }

            // Its origin (host, process, running number), so the room's kept tail holds it once whichever hosts write it (§7.2). Never
            // the Id: that is the database's, the pump's cursor (Advance) — null for a line of the host's own.
            line = line with { Origin = _tails?.NextOrigin() };
            told.Enqueue(line);
            if (told.Count > HistoryLines)
            {
                told.Dequeue();
            }
        }

        Tell(line);
    }

    public async Task<IReadOnlyList<LivestreamChatLine>> RecentAsync(short gameId, CancellationToken cancellationToken)
    {
        IReadOnlyList<LivestreamChatLine> kept;
        try
        {
            kept = await _database.BoundedAsync(ct => _store.ReadRecentAsync(gameId, HistoryLines, ct), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            // The history could not be read: the page is told what this host's memory holds; its next opening reads it again.
            Log.HistoryNotRead(_logger, gameId, DatabaseWork.Describe(ex));
            kept = [];
        }

        LivestreamChatLine[] told;
        lock (_gate)
        {
            told = _told.TryGetValue(gameId, out var queue) ? [.. queue] : [];
        }

        IReadOnlyList<LivestreamChatLine> recent = told.Length == 0 ? kept : [.. kept.Concat(told).OrderBy(line => line.At).TakeLast(HistoryLines)];

        // The bot settings' history_lines when the host has them (docs/THIET-KE-QUAN-LY-BOT.md §7.2): fewer lines for a page that comes,
        // never more than the room holds.
        return _knobs?.Now(gameId)?.HistoryLines is { } lines && lines < recent.Count ? [.. recent.TakeLast(Math.Max(0, (int)lines))] : recent;
    }

    /// <summary>
    /// Reads each room's bot lines back from before this host began (BotChatTails: the last hour) into its memory, then starts the pump.
    /// The host starts its hosted services one by one, and this one is registered before the lanes' chatters and narrators (LiveHosting)
    /// and before the server takes a socket: no bot says a line and no listener comes before the old lines are in. Bounded by
    /// <see cref="ReadBackMost"/>: a slow database never holds the host — the rooms start empty.
    /// </summary>
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_tails is { On: true } tails && _byGame.Count > 0)
        {
            using var bound = new CancellationTokenSource(ReadBackMost, _time);
            using var reading = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, bound.Token);
            try
            {
                var rooms = await Task.WhenAll(_byGame.Keys.Select(async gameId =>
                    (GameId: gameId, Lines: await tails.ReadBackAsync(gameId, TailRoom, reading.Token).ConfigureAwait(false)))).ConfigureAwait(false);
                foreach (var room in rooms)
                {
                    Preload(room.GameId, room.Lines);
                }
            }
            catch (OperationCanceledException) when (bound.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                Log.TailsNotReadBack(_logger, ReadBackMost.TotalSeconds);
            }
        }

        await base.StartAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Puts a room's bot lines kept from before this host began into its memory (docs/THIET-KE-QUAN-LY-BOT.md §7.2): each at its OWN time
    /// and under its own origin — not through Tell/TellTip, which stamp now and tell — oldest first, the newest <see cref="HistoryLines"/>
    /// kept, a line already held not twice. Told to nobody: they are the room's history, what RecentAsync gives a page that comes.
    /// </summary>
    internal void Preload(short gameId, IReadOnlyList<ChatTailLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (RoomOf(gameId) is null || lines.Count == 0)
        {
            return;
        }

        var read = lines.Select(line => LineOf(gameId, line)).OfType<LivestreamChatLine>().ToList();
        lock (_gate)
        {
            LivestreamChatLine[] held = _told.TryGetValue(gameId, out var queue) ? [.. queue] : [];
            var origins = held.Select(line => line.Origin).OfType<string>().ToHashSet(StringComparer.Ordinal);
            var all = read.Where(line => origins.Add(line.Origin!)).Concat(held).OrderBy(line => line.At).TakeLast(HistoryLines);
            _told[gameId] = new Queue<LivestreamChatLine>(all);
        }
    }

    // A room's bot lines as its tail keeps them: what RecentAsync needs to make each again, at its time, under its origin.
    private List<ChatTailLine> TailOf(short gameId)
    {
        LivestreamChatLine[] told;
        lock (_gate)
        {
            told = _told.TryGetValue(gameId, out var queue) ? [.. queue] : [];
        }

        var lines = new List<ChatTailLine>(told.Length);
        foreach (var line in told)
        {
            if (line.Origin is not { } origin)
            {
                continue;
            }

            var body = new JsonObject { ["k"] = (short)line.Kind, ["n"] = line.SenderName };
            if (line.Text is { } text)
            {
                body["m"] = text;
            }

            if (line.TipAmount is { } amount)
            {
                body["a"] = amount;
            }

            if (line.DealerName is { } dealer)
            {
                body["d"] = dealer;
            }

            lines.Add(new ChatTailLine(origin, line.At, body));
        }

        return lines;
    }

    // A kept line made again: a bot's line or a virtual tip, with its sender (and words, or amount); anything else is left out.
    private static LivestreamChatLine? LineOf(short gameId, ChatTailLine line)
    {
        try
        {
            var kind = (LivestreamChatKind)(line.Body["k"]?.GetValue<short>() ?? 0);
            var name = line.Body["n"]?.GetValue<string>();
            var text = line.Body["m"]?.GetValue<string>();
            var amount = line.Body["a"]?.GetValue<long>();
            var dealer = line.Body["d"]?.GetValue<string>();
            var whole = kind switch
            {
                LivestreamChatKind.Told => !string.IsNullOrWhiteSpace(text) && !string.IsNullOrWhiteSpace(name),
                LivestreamChatKind.Tip => amount > 0 && !string.IsNullOrWhiteSpace(name),
                LivestreamChatKind.Notice => !string.IsNullOrWhiteSpace(text) && name is not null,
                _ => false,
            };
            return whole
                ? new LivestreamChatLine(null, gameId, kind, name!, text, amount, dealer, line.At) { Origin = line.Origin }
                : null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    public IDisposable Listen(short gameId, ILivestreamChatListener listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        lock (_gate)
        {
            _listeners[gameId] = _listeners.GetValueOrDefault(gameId, []).Add(listener);
        }

        return new Listening(this, gameId, listener);
    }

    public void Wake() => _wake.Writer.TryWrite(true);

    public bool IsHeard(short gameId)
    {
        lock (_gate)
        {
            return _listeners.TryGetValue(gameId, out var listeners) && !listeners.IsEmpty;
        }
    }

    /// <summary>The id this host reads on from, once it read it: a line said before is the rooms' history, not told live here.</summary>
    internal Task<long> Begun => _begun.Task;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_byGame.Count == 0)
        {
            // No room on this host: no line to read.
            return;
        }

        // Where this host reads on from: what came before it is the rooms' history.
        while (true)
        {
            try
            {
                _after = await _store.NewestIdAsync(stoppingToken).ConfigureAwait(false);
                _begun.TrySetResult(_after);
                break;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                Log.ReadFailed(_logger, ex);
                await Task.Delay(Sweep, _time, stoppingToken).ConfigureAwait(false);
            }
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            await WaitAsync(stoppingToken).ConfigureAwait(false);
            if (!AnyListener())
            {
                continue;
            }

            try
            {
                await ReadNewAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                // Read again at the next turn, from where it stood.
                Log.ReadFailed(_logger, ex);
            }
        }
    }

    /// <summary>The new lines of every room, page by page, each told to its room's listeners while it is live.</summary>
    private async Task ReadNewAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            var read = await _store.ReadAfterAsync(_after, _seen, PageSize, cancellationToken).ConfigureAwait(false);
            foreach (var line in read.Lines)
            {
                if (read.SeenAt - line.At <= StaleAfter)
                {
                    Tell(line);
                }
            }

            Advance(read.Lines);
            if (read.Lines.Count < PageSize)
            {
                return;
            }
        }
    }

    /// <summary>Every id read is remembered while it is among the newest <see cref="LateCommits"/> read; nothing is looked for below the oldest.</summary>
    private void Advance(IReadOnlyList<LivestreamChatLine> lines)
    {
        if (lines.Count == 0)
        {
            return;
        }

        long[] seen = [.. _seen.Concat(lines.Select(line => line.Id!.Value)).Order()];
        if (seen.Length > LateCommits)
        {
            _after = Math.Max(_after, seen[^(LateCommits + 1)]);
            seen = seen[^LateCommits..];
        }

        _seen = seen;
    }

    private async Task WaitAsync(CancellationToken stoppingToken)
    {
        using var turn = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var swept = Task.Delay(Sweep, _time, turn.Token);
        var woken = _wake.Reader.WaitToReadAsync(turn.Token).AsTask();
        await Task.WhenAny(swept, woken).ConfigureAwait(false);
        await turn.CancelAsync().ConfigureAwait(false);
        while (_wake.Reader.TryRead(out _))
        {
            // One read answers every wake so far.
        }

        stoppingToken.ThrowIfCancellationRequested();
    }

    private bool AnyListener()
    {
        lock (_gate)
        {
            return _listeners.Values.Any(listeners => !listeners.IsEmpty);
        }
    }

    private void Tell(LivestreamChatLine line)
    {
        ImmutableArray<ILivestreamChatListener> listeners;
        lock (_gate)
        {
            listeners = _listeners.GetValueOrDefault(line.GameId, []);
        }

        foreach (var listener in listeners)
        {
            try
            {
                listener.Heard(line);
            }
            catch (Exception ex)
            {
                Log.ListenerFailed(_logger, ex, line.GameId);
            }
        }
    }

    private void StopListening(short gameId, ILivestreamChatListener listener)
    {
        lock (_gate)
        {
            if (_listeners.TryGetValue(gameId, out var listeners))
            {
                _listeners[gameId] = listeners.Remove(listener);
            }
        }
    }

    /// <summary>The name as kept (V386: at most 100), never half a pair.</summary>
    private static string NameOf(string displayName) =>
        displayName.Length <= 100 ? displayName : displayName[..(char.IsHighSurrogate(displayName[99]) ? 99 : 100)];

    private sealed class Listening(LivestreamChat chat, short gameId, ILivestreamChatListener listener) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                chat.StopListening(gameId, listener);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Live game {GameId}: a chat line of player {PlayerId} was dropped, the database out of reach ({Reason})")]
        public static partial void LineDropped(ILogger logger, short gameId, long playerId, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live game {GameId}: the chat's history could not be read ({Reason}); the host's own lines told")]
        public static partial void HistoryNotRead(ILogger logger, short gameId, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "The live chat's new lines could not be read; read again at the next turn")]
        public static partial void ReadFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "Live game {GameId}: a listener of the chat failed on a line")]
        public static partial void ListenerFailed(ILogger logger, Exception exception, short gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "The live rooms' bot lines were not read back within {Seconds} s; the rooms start empty")]
        public static partial void TailsNotReadBack(ILogger logger, double seconds);
    }
}
