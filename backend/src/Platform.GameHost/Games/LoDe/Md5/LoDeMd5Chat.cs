using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Protocol.Slots;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.LoDe.Md5;

/// <summary>
/// Siêu Tốc MD5's (2303) chat on the generation-B clients' MINIGAME socket (docs/cong/go88/HOP-DONG-LO-DE.md §9): the plugin
/// <c>"numberGameChatPlugin"</c> of zone <c>"MiniGame"</c> (T591/LodeSTChatHandler.ts:21-51). The page sends one command of it, 1311
/// <c>{mgs}</c> (:30-36), and reads two frames: 1311, a line (T591/LodeSTController.ts:1324-1335), and 1305, the box filled anew
/// (:1336-1340). It never asks to listen — the client has a function for it that nothing calls —, so the host listens in its place:
/// <list type="bullet">
/// <item>The minigame zones of a login listen while the login has a Siêu Tốc page open here (<see cref="Open"/>: its 2303 socket, which
/// both of the client's sockets reach on one host), and stop as its last one closes.</item>
/// <item>A page opened, or its minigame zone logged in again, is told the room's newest <see cref="HistoryLines"/> as one 1305 — it replaces
/// what the box holds (T591/ChatLodeSTController.ts, <c>loadChatHistory</c>) —, then each new line as 1311.</item>
/// <item>1311 from a login with a page open: said in the room — kept, and told to everyone listening on every host, its writer too.</item>
/// <item>🔴 The plugin is SHARED: the client's Number Game (609) names it too (T644/NumberGameController.ts:330, 358), and a zone command
/// is declared once. 1311 is declared here — this game was here first —, and a line whose zone has another room's page of the plugin open
/// is that room's to take (<see cref="ISharedChatPluginRoom"/>, docs/cong/go88/HOP-DONG-NUMBER-GAME.md §6). From a login with no page of
/// the plugin open at all it is nothing said.</item>
/// </list>
/// The room is the game's own of the core's live chat, its rules the page's box (40 characters: subgames/lodest/LodeST/LodeST.fire:31212)
/// and the host's least balance to chat, 20,000 (T606/GameConfigManager.ts:261-262), as Keno's.
/// </summary>
/// <remarks>
/// One listener of the room for the host, while some zone listens. Each line is encoded once a frame type, then offered to every zone under
/// one gate: every zone is told them in the same order.
/// </remarks>
internal sealed class LoDeMd5Chat : ILivestreamChatListener, IMiniGameFollower
{
    /// <summary>The plugin the page names its chat by (LodeSTChatHandler.ts:32); the client's Number Game names its own by it too.</summary>
    public const string Plugin = "numberGameChatPlugin";

    /// <summary>The box filled anew, <c>cH</c> (LodeSTController.ts:1336-1340).</summary>
    public const long History = 1305;

    /// <summary>A line said (LodeSTChatHandler.ts:32), and every line told.</summary>
    public const long Chat = 1311;

    /// <summary>The host's error frame: a popup of its <c>mgs</c>, <c>c</c> the command refused (T589/MiniGameNode.ts:943-967).</summary>
    public const long ErrorMessage = 1;

    /// <summary>What the page asks of a history: <c>loadChatHistory(cH, 30, true)</c> (LodeSTController.ts:1338).</summary>
    public const int HistoryLines = 30;

    /// <summary>The room's least balance in the host's own words (T606/GameConfigManager.ts:261-262, <c>minGoldToChatText</c>).</summary>
    public const string NotEnoughMoneyWords = "Số dư của bạn phải trên 20,000 để có thể chat";

    /// <summary>The game whose room this is.</summary>
    public const short Game = LoDeMd5Options.GameId;

    /// <summary>The room's rules: the host's least balance (20,000), the input box's 40 characters.</summary>
    public static LivestreamChatRules Rules { get; } = new(LeastBalance: 20_000, MostLength: 40);

    private readonly ILivestreamChat _chat;
    private readonly SocketRegistry _sockets;
    private readonly ISharedChatPluginRoom[] _shared;
    private readonly Lock _gate = new();

    // Under _gate: the pages open by login, the zones listening.
    private readonly Dictionary<long, int> _pages = [];
    private readonly HashSet<LoDeMd5ChatWatch> _watches = [];
    private IDisposable? _listening;
    private long _stamp;

    /// <param name="shared">
    /// The rooms of other games that share this plugin and so could not declare its 1311 (Number Game 609): a line of a zone that has one
    /// of their pages open is theirs. Empty on a portal that serves none of them.
    /// </param>
    public LoDeMd5Chat(ILivestreamChat chat, SocketRegistry sockets, IEnumerable<ISharedChatPluginRoom>? shared = null)
    {
        _chat = chat;
        _sockets = sockets;
        _shared = [.. (shared ?? []).Where(room => room.Plugin == Plugin)];
        // Droppable: nothing waits for a chat line, and one lost under load leaves nothing hanging.
        Declared = [new ZoneCommand(SlotWire.Zone, Plugin, Chat, QueueClass.Droppable, Lines, RequiresLogin: true, new SayCommand(this))];
    }

    /// <summary>Lines, per player: the room's own rule (LivestreamChat.LineBudget), so the zone's queue never holds more than the room takes.</summary>
    public static RequestBudget Lines { get; } = new("lode 2303 chat lines", 3, TimeSpan.FromSeconds(2), PerPlayer: true);

    public IReadOnlyList<ZoneCommand> Declared { get; }

    /// <summary>The zones listening on this host.</summary>
    public int Listening
    {
        get
        {
            lock (_gate)
            {
                return _watches.Count;
            }
        }
    }

    /// <summary>
    /// A Siêu Tốc page of <paramref name="loginId"/> is open until the returned handle is disposed: the login's minigame zones listen from now
    /// on, and are told the room's history — again, if another page of it was open. Any thread.
    /// </summary>
    public IDisposable Open(long loginId)
    {
        // Before the zones are asked for: one that logs in meanwhile sees the page (Reached), and is registered first.
        lock (_gate)
        {
            _pages[loginId] = _pages.GetValueOrDefault(loginId) + 1;
        }

        _sockets.FollowMiniGame(loginId);
        return new Page(this, loginId);
    }

    /// <inheritdoc />
    public void Reached(Session session, IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(zone);
        if (zone.Watching(Plugin) is LoDeMd5ChatWatch { Ended: false } watch)
        {
            // Another page of the login: a box of its own to fill.
            watch.Refresh();
            return;
        }

        LoDeMd5ChatWatch joined;
        lock (_gate)
        {
            if (!_pages.ContainsKey(session.LoginId))
            {
                return;
            }

            joined = new LoDeMd5ChatWatch(this, zone, session.LoginId);
            _watches.Add(joined);
            _listening ??= _chat.Listen(Game, this);
        }

        // In place of one that ended with the login's last page.
        zone.Watch(joined);
        joined.Refresh();
    }

    /// <summary>
    /// A line of the room, kept or told: stamped above the last one — the page drops a line of the stamp it last read
    /// (LodeSTController.ts:1326) —, encoded once per frame type, offered to every zone listening here. On the chat's turn (its pump): never
    /// waits.
    /// </summary>
    public void Heard(LivestreamChatLine line)
    {
        if (!LoDeMd5ChatFrames.Said(line))
        {
            return;
        }

        lock (_gate)
        {
            _stamp = Math.Max(line.At.ToUnixTimeMilliseconds(), _stamp + 1);
            var frame = LoDeMd5ChatFrames.Told(line, _stamp);
            Outgoing[]? binary = null;
            Outgoing[]? text = null;
            foreach (var watch in _watches)
            {
                watch.Offer(line, watch.Codec == WebSocketMessageType.Binary
                    ? binary ??= Encode(WebSocketMessageType.Binary, frame)
                    : text ??= Encode(WebSocketMessageType.Text, frame));
            }
        }
    }

    /// <summary>The room's newest lines, oldest first, at most <see cref="HistoryLines"/>: the core chat's, which waits for no slow database.</summary>
    internal async Task<IReadOnlyList<LivestreamChatLine>> HistoryAsync(CancellationToken cancellationToken) =>
        [.. (await _chat.RecentAsync(Game, cancellationToken)).Where(LoDeMd5ChatFrames.Said).TakeLast(HistoryLines)];

    /// <summary>A zone stopped listening (its login's last page closed, its LogOut, its socket's end): the last one stops the room's listening here.</summary>
    internal void Leave(LoDeMd5ChatWatch watch)
    {
        lock (_gate)
        {
            if (_watches.Remove(watch) && _watches.Count == 0)
            {
                _listening?.Dispose();
                _listening = null;
            }
        }
    }

    /// <summary>
    /// Work loop: the room of another game of this plugin whose page the zone has open — null when the zone has none of theirs. The newest
    /// page open is the one found: opening one replaces what the zone watched of the plugin.
    /// </summary>
    private ISharedChatPluginRoom? Shared(IZoneWatches? zone)
    {
        if (zone is null)
        {
            return null;
        }

        foreach (var room in _shared)
        {
            if (room.Owns(zone))
            {
                return room;
            }
        }

        return null;
    }

    private bool HasPage(long loginId)
    {
        lock (_gate)
        {
            return _pages.ContainsKey(loginId);
        }
    }

    private void Close(long loginId)
    {
        LoDeMd5ChatWatch[] left;
        lock (_gate)
        {
            if (_pages[loginId] > 1)
            {
                _pages[loginId]--;
                return;
            }

            _pages.Remove(loginId);
            left = [.. _watches.Where(watch => watch.LoginId == loginId)];
        }

        foreach (var watch in left)
        {
            watch.Dispose();
        }
    }

    /// <summary>A page open, once closed.</summary>
    private sealed class Page(LoDeMd5Chat owner, long loginId) : IDisposable
    {
        private int _closed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _closed, 1) == 0)
            {
                owner.Close(loginId);
            }
        }
    }

    /// <summary>
    /// 1311 <c>{mgs}</c>, from a login with a page open: said in the room. Refused: too fast, a balance under the room's least, the admin's
    /// chat ban (<see cref="ILivestreamChat.BannedWords"/>) or the database out of reach — each told in a popup. A line the page's own box
    /// cannot send (empty, longer than it takes) is dropped without a word.
    /// </summary>
    private sealed class SayCommand(LoDeMd5Chat owner) : IZoneCommandHandler, IZoneCommandRefusal
    {
        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            var session = request.Session!;
            if (!FrameValues.TryText(request.Body["mgs"], out var written))
            {
                return null;
            }

            // The plugin is shared: a zone with another game's page of it open says its line in THAT room, by that room's rules, and is
            // told its refusal in that room's own frame (contract of Number Game 609, §6).
            if (owner.Shared(request.Watches) is { } room)
            {
                return await room.SayAsync(session, written, cancellationToken) is { } refused ? request.Reply(room.Refused(refused)) : null;
            }

            if (!owner.HasPage(session.LoginId))
            {
                return null;
            }

            if (request.Watches!.Watching(Plugin) is not LoDeMd5ChatWatch { Ended: false })
            {
                // The page's opening found this socket's queue full: it listens from its own line on.
                owner.Reached(session, request.Watches);
            }

            return await owner._chat.SayAsync(Game, session, written, cancellationToken) switch
            {
                LivestreamChatRefusal.TooFast => Refused(request, LiveGenerationBWords.ChatSpam),
                LivestreamChatRefusal.InsufficientBalance => Refused(request, NotEnoughMoneyWords),
                LivestreamChatRefusal.Banned => Refused(request, owner._chat.BannedWords(Game, session.PlayerId) ?? IdentityMessages.ChatBanned),
                LivestreamChatRefusal.Unavailable => Refused(request, LiveGenerationBWords.Busy),
                // Kept (the room tells it), or a line the page's own box cannot send.
                _ => null,
            };
        }

        /// <summary>
        /// Too many lines: said in a popup — to a page of this game's, and to one of a room that shares the plugin (the budget is the
        /// plugin's command, so it counts the lines of both). Not logged in, or no page of the plugin open: nothing.
        /// </summary>
        public Closing? Refuse(ZoneRequest request, Unserved why) =>
            why == Unserved.OverBudget && (owner.HasPage(request.Session!.LoginId) || owner.Shared(request.Watches) is not null)
                ? Refused(request, LiveGenerationBWords.ChatSpam)
                : null;

        private static Closing? Refused(ZoneRequest request, string words) => request.Reply(LoDeMd5ChatFrames.Refused(Chat, words));
    }
}

/// <summary>
/// A MINIGAME zone listening to Siêu Tốc MD5's chat (<see cref="LoDeMd5Chat"/>), from its login's first page to its last, its LogOut or its
/// socket's end (the watch disposed either way): the room's history when a page asks for one by opening, then its new lines, wait here in the
/// order told until the socket's work loop takes them in the zone's turn. A chat, not a table: nothing replaces what waits. Past
/// <see cref="MaxWaiting"/> the oldest waiting is dropped — the box keeps its newest 30.
/// </summary>
internal sealed class LoDeMd5ChatWatch : IZoneWatch
{
    /// <summary>Lines a zone may have waiting.</summary>
    public const int MaxWaiting = 32;

    private readonly LoDeMd5Chat _owner;
    private readonly IZoneWatches _zone;
    private readonly Lock _gate = new();

    // Under _gate.
    private readonly List<(LivestreamChatLine Line, Outgoing[] Frames)> _waiting = [];
    private bool _stale;
    private bool _disposed;

    // 1 while a turn of the work loop is queued for the zone.
    private int _queued;

    public LoDeMd5ChatWatch(LoDeMd5Chat owner, IZoneWatches zone, long loginId)
    {
        _owner = owner;
        _zone = zone;
        LoginId = loginId;
        Codec = zone.PushCodec;
    }

    public string Plugin => LoDeMd5Chat.Plugin;

    /// <summary>The login whose pages it listens for.</summary>
    public long LoginId { get; }

    /// <summary>The frame type the zone logged in with: everything told to it is encoded in it.</summary>
    public WebSocketMessageType Codec { get; }

    /// <summary>Whether it listens no more: the zone may still hold it, until it listens again.</summary>
    public bool Ended
    {
        get
        {
            lock (_gate)
            {
                return _disposed;
            }
        }
    }

    /// <summary>The zone's box is empty, or old: the room's history goes first in its next turn.</summary>
    public void Refresh()
    {
        lock (_gate)
        {
            _stale = true;
        }

        AskTurn();
    }

    /// <summary>The chat: a line of the room, encoded for the zone, waits for its turn.</summary>
    public void Offer(LivestreamChatLine line, Outgoing[] frames)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (_waiting.Count >= MaxWaiting)
            {
                _waiting.RemoveAt(0);
            }

            _waiting.Add((line, frames));
        }

        AskTurn();
    }

    public async ValueTask<Outgoing[]> TakeAsync(CancellationToken cancellationToken)
    {
        // Before anything is taken: what is told from now on queues another turn.
        Volatile.Write(ref _queued, 0);
        bool stale;
        lock (_gate)
        {
            if (_disposed || (!_stale && _waiting.Count == 0))
            {
                return [];
            }

            (stale, _stale) = (_stale, false);
        }

        var history = stale ? await _owner.HistoryAsync(cancellationToken) : null;
        lock (_gate)
        {
            if (_disposed)
            {
                return [];
            }

            // A line told while the history was read, and in it, is not told again.
            var told = _waiting.Where(waiting => history?.Contains(waiting.Line) != true).SelectMany(waiting => waiting.Frames);
            Outgoing[] frames = history is null ? [.. told] : [.. Encode(Codec, LoDeMd5ChatFrames.Box(history)), .. told];
            _waiting.Clear();
            return frames;
        }
    }

    public void Queued()
    {
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _waiting.Clear();
        }

        _owner.Leave(this);
    }

    private void AskTurn()
    {
        if (Interlocked.Exchange(ref _queued, 1) == 0 && !_zone.Waiting(this))
        {
            // The socket's queue is full, or it is closing: what waits goes with the next one's turn.
            Volatile.Write(ref _queued, 0);
        }
    }
}

/// <summary>
/// The frames of Siêu Tốc MD5's chat on the generation-B MINIGAME socket (<see cref="LoDeMd5Chat"/>): <c>[5, {cmd, …}]</c>, every name as the
/// page reads it (docs/cong/go88/HOP-DONG-LO-DE.md §9). Pure.
/// </summary>
internal static class LoDeMd5ChatFrames
{
    /// <summary>1305: <c>cH</c>, the room's lines oldest first, each <c>{fu, mgs, iB: 0}</c> — an entry whose <c>iB</c> is not 0 is not drawn.</summary>
    public static JsonArray Box(IEnumerable<LivestreamChatLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var told = lines.Select(line => (JsonNode?)new JsonObject { ["fu"] = line.SenderName, ["mgs"] = line.Text, ["iB"] = 0 });
        return Frame(new JsonObject { ["cmd"] = LoDeMd5Chat.History, ["cH"] = new JsonArray([.. told]) });
    }

    /// <summary>One new line: <c>{fu, mgs, c: 0, tst}</c> — <c>c</c> 0 is a person's, any other a red line of the house's (LodeSTController.ts:1327-1334).</summary>
    public static JsonArray Told(LivestreamChatLine line, long stamp)
    {
        ArgumentNullException.ThrowIfNull(line);
        return Frame(new JsonObject { ["cmd"] = LoDeMd5Chat.Chat, ["fu"] = line.SenderName, ["mgs"] = line.Text, ["c"] = 0, ["tst"] = stamp });
    }

    /// <summary>A line refused, in the host's error frame: a popup of <c>mgs</c>; <c>c</c> the command refused.</summary>
    public static JsonArray Refused(long command, string words) =>
        Frame(new JsonObject { ["cmd"] = LoDeMd5Chat.ErrorMessage, ["c"] = command, ["mgs"] = words });

    /// <summary>Whether a line is one the page shows: words and a name (a tip, or a line without them, is not).</summary>
    public static bool Said(LivestreamChatLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Kind != LivestreamChatKind.Tip && !string.IsNullOrEmpty(line.Text) && !string.IsNullOrEmpty(line.SenderName);
    }

    private static JsonArray Frame(JsonObject body) => [JsonValue.Create(5L), body];
}
