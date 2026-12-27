using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Infrastructure.Games.LoDe;
using Platform.Protocol.Slots;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.LoDe.Classic;

/// <summary>
/// Lô Đề's (302) chat on the generation-B clients' MINIGAME socket (docs/cong/go88/HOP-DONG-LO-DE.md §9): the plugin
/// <c>"lodeChatPlugin"</c> of zone <c>"MiniGame"</c> (T590/LodeChatHandler.ts:19-55) and its commands, each needing the zone logged in.
/// <list type="bullet">
/// <item>1105, sent as the scene opens, as it takes focus again and as its minigame socket logs in again (LCH:20-26; LC:412, 1349, 1386):
/// the zone listens from now on, and is answered the room's newest <see cref="HistoryLines"/> — its lines and its tickets, by time, oldest
/// first, as <c>cH</c> (LC:1263; T590/ChatLodeController.ts:124-176). 1106, sent as the scene is destroyed (LCH:50-54; LC:1405): it
/// stops.</item>
/// <item>1111 <c>{mgs}</c> (LCH:30-36; CLC:67), from a zone that listens: said in the room — kept, and told to everyone listening on every
/// host as 1111, its writer too (LC:1253-1255, which draws the writer's own line yellow).</item>
/// <item>1112: a ticket somebody bought, drawn in the scene's ticket column (LC:1266-1305). The page has a function to send one
/// (<c>sendRequestDatCuoc</c>) that nothing calls, so this is the host's alone: told after each sale's COMMIT
/// (<see cref="Tell"/>), never before (CLAUDE.md rule 19), and for the crowd's tickets (<see cref="TellCrowd"/>).</item>
/// </list>
/// The room is the game's own of the core's live chat (<see cref="LoDeClassicHosting"/>), with its rules: the page's input box takes 40
/// characters (subgames/lode/Lode/Lode.fire:30940), and the host's least balance to chat is the client's <c>minGoldToChat</c>, 20,000
/// (T606/GameConfigManager.ts:261-262) — the Lô Đề page has none of its own.
/// </summary>
/// <remarks>
/// One listener of the room for the host, while some zone listens. Each line and each ticket is encoded once, then offered to every zone
/// that listens, under one gate: every zone is told them in the same order.
/// </remarks>
internal sealed partial class LoDeClassicChat : ILivestreamChatListener
{
    /// <summary>The plugin the page names its chat by (LCH:21).</summary>
    public const string Plugin = "lodeChatPlugin";

    /// <summary>The chat's history, and the page listening from then on (LCH:22).</summary>
    public const long Subscribe = 1105;

    /// <summary>The page no longer listens (LCH:51).</summary>
    public const long Unsubscribe = 1106;

    /// <summary>A line said (LCH:32); every line told comes as one.</summary>
    public const long Chat = 1111;

    /// <summary>A ticket somebody bought (LC:1266): the host's after each sale's COMMIT.</summary>
    public const long Ticket = 1112;

    /// <summary>The host's error frame, <c>Global_Message.ERROR_MESSAGE</c>: a popup of its <c>mgs</c>.</summary>
    public const long ErrorMessage = 1;

    /// <summary>What the page keeps of a history: its last 30 (CLC:110-113).</summary>
    public const int HistoryLines = 30;

    /// <summary>
    /// The room's least balance in the host's own words: <c>minGoldToChat = 2e4</c> written into <c>minGoldToChatText</c>
    /// (T606/GameConfigManager.ts:261-262, 921), thousands with a comma (T639/StringUtil.ts:81-100).
    /// </summary>
    public const string NotEnoughMoneyWords = "Số dư của bạn phải trên 20,000 để có thể chat";

    /// <summary>The game whose room this is.</summary>
    public const short Game = LoDeClassicOptions.GameId;

    /// <summary>The room's rules: the host's least balance (20,000), the input box's 40 characters.</summary>
    public static LivestreamChatRules Rules { get; } = new(LeastBalance: 20_000, MostLength: 40);

    private readonly ILivestreamChat _chat;
    private readonly LoDeHistoryStore _history;
    private readonly DatabaseWork _database;
    private readonly ILogger<LoDeClassicChat> _logger;
    private readonly Lock _gate = new();

    // Under _gate.
    private readonly HashSet<LoDeClassicChatWatch> _watches = [];

    // The crowd's tickets are in no table: this host keeps its newest, so a page that opens the chat again still sees them.
    private readonly Queue<LoDeChatTicket> _crowd = new();
    private IDisposable? _listening;
    private long _stamp;

    public LoDeClassicChat(ILivestreamChat chat, LoDeHistoryStore history, DatabaseWork database, ILogger<LoDeClassicChat> logger)
    {
        _chat = chat;
        _history = history;
        _database = database;
        _logger = logger;
        Declared =
        [
            Command(Subscribe, QueueClass.Foldable, Subscriptions, new SubscribeCommand(this)),
            Command(Unsubscribe, QueueClass.Ordered, budget: null, new UnsubscribeCommand()),
            // Droppable: nothing waits for a chat line, and one lost under load leaves nothing hanging.
            Command(Chat, QueueClass.Droppable, Lines, new SayCommand(chat)),
        ];
    }

    /// <summary>The chat opened, per socket: 5 at once, then one every 2 s. Over it, dropped: the page asks again when it opens again.</summary>
    public static RequestBudget Subscriptions { get; } = new("lode 302 chat subscriptions", 5, TimeSpan.FromSeconds(2));

    /// <summary>Lines, per player: the room's own rule (LivestreamChat.LineBudget), so the zone's queue never holds more than the room takes.</summary>
    public static RequestBudget Lines { get; } = new("lode 302 chat lines", 3, TimeSpan.FromSeconds(2), PerPlayer: true);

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
    /// A line of the room, kept or told: stamped above the last one — the page drops a line of the stamp it last read (LC:1254-1259) —,
    /// encoded once per frame type, offered to every zone listening here. On the chat's turn (its pump): never waits. A tip, or a line
    /// without words or a name, is not a line here.
    /// </summary>
    public void Heard(LivestreamChatLine line)
    {
        if (!LoDeClassicChatFrames.Said(line))
        {
            return;
        }

        lock (_gate)
        {
            _stamp = Math.Max(line.At.ToUnixTimeMilliseconds(), _stamp + 1);
            Offer(LoDeClassicChatFrames.Told(line, _stamp), line, ticket: null);
        }
    }

    /// <summary>
    /// A ticket the ledger took — after its COMMIT, never before (CLAUDE.md rule 19): told to every zone listening here. Never throws and
    /// never waits: the sale's answer comes after it. Its row is in the table, so the history reads it there.
    /// </summary>
    public void Tell(LoDeChatTicket ticket) => Push(ticket, kept: false);

    /// <summary>
    /// A ticket of the crowd's (<see cref="LoDeClassicBotChatter"/>): told like a sale's, and kept by this host — it is in no table — so a
    /// page that opens the chat again still reads it.
    /// </summary>
    public void TellCrowd(LoDeChatTicket ticket) => Push(ticket, kept: true);

    /// <summary>A line of the crowd's in this room, as the core chat keeps and tells it (<see cref="ILivestreamChat.Tell"/>).</summary>
    public void Say(string name, string text) => _chat.Tell(Game, name, text);

    /// <summary>Work loop, 1105: the zone listens from now on; the room is listened to while some zone does.</summary>
    internal LoDeClassicChatWatch Join(IZoneWatches zone)
    {
        var watch = new LoDeClassicChatWatch(this, zone);
        lock (_gate)
        {
            _watches.Add(watch);
            _listening ??= _chat.Listen(Game, this);
        }

        zone.Watch(watch);
        return watch;
    }

    /// <summary>A zone stopped listening (1106, its LogOut, its socket's end): the last one stops the room's listening on this host.</summary>
    internal void Leave(LoDeClassicChatWatch watch)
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
    /// The room's newest lines and tickets, by time, oldest first, the newest <see cref="HistoryLines"/>: the sales' tickets from the table and
    /// the crowd's from this host. Tickets the database could not give are none (a history, not money: the page reads it again when it opens
    /// again); the lines are the core chat's, which does the same.
    /// </summary>
    internal async Task<(IReadOnlyList<LivestreamChatLine> Lines, IReadOnlyList<LoDeChatTicket> Tickets)> HistoryAsync(
        CancellationToken cancellationToken)
    {
        var lines = (await _chat.RecentAsync(Game, cancellationToken)).Where(LoDeClassicChatFrames.Said).ToList();
        IReadOnlyList<LoDeChatTicket> tickets;
        try
        {
            tickets = await _database.BoundedAsync(ct => _history.ReadChatTicketsAsync(Game, HistoryLines, ct), cancellationToken);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            Log.TicketsUnread(_logger, DatabaseWork.Describe(ex));
            tickets = [];
        }

        LoDeChatTicket[] crowd;
        lock (_gate)
        {
            crowd = [.. _crowd];
        }

        return (lines, crowd.Length == 0 ? tickets : [.. tickets.Concat(crowd).OrderBy(ticket => ticket.PlacedAt).TakeLast(HistoryLines)]);
    }

    private void Push(LoDeChatTicket ticket, bool kept)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        try
        {
            var frame = LoDeClassicChatFrames.Ticket(ticket);
            lock (_gate)
            {
                if (kept)
                {
                    _crowd.Enqueue(ticket);
                    while (_crowd.Count > HistoryLines)
                    {
                        _crowd.Dequeue();
                    }
                }

                Offer(frame, line: null, ticket);
            }
        }
        catch (Exception ex)
        {
            // A ticket untold is a chat line lost, never the sale: the page that opens the chat again reads it in the history.
            Log.TicketUntold(_logger, ticket.PlayerName, ex);
        }
    }

    // Under _gate.
    private void Offer(JsonArray frame, LivestreamChatLine? line, LoDeChatTicket? ticket)
    {
        Outgoing[]? binary = null;
        Outgoing[]? text = null;
        foreach (var watch in _watches)
        {
            var frames = watch.Codec == WebSocketMessageType.Binary
                ? binary ??= Encode(WebSocketMessageType.Binary, frame)
                : text ??= Encode(WebSocketMessageType.Text, frame);
            watch.Offer(line, ticket, frames);
        }
    }

    private static ZoneCommand Command(long cmd, QueueClass queue, RequestBudget? budget, IZoneCommandHandler handler) =>
        new(SlotWire.Zone, Plugin, cmd, queue, budget, RequiresLogin: true, handler);

    /// <summary>
    /// 1105: the zone listens (a zone that listens already keeps its watch), then is answered the room's history. A line or ticket told while
    /// it was read, and in it, is not told again; any other waits for the zone's next turn, after the answer.
    /// </summary>
    private sealed class SubscribeCommand(LoDeClassicChat owner) : IZoneCommandHandler
    {
        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            var zone = request.Watches!;
            var watch = zone.Watching(Plugin) as LoDeClassicChatWatch ?? owner.Join(zone);
            var (lines, tickets) = await owner.HistoryAsync(cancellationToken);
            watch.Told(lines, tickets);
            return request.Reply(LoDeClassicChatFrames.Box(lines, tickets));
        }
    }

    /// <summary>1106: the zone stops listening. Nothing is answered — the page reads 1111, 1105 and 1112 and nothing else (LC:1251-1269).</summary>
    private sealed class UnsubscribeCommand : IZoneCommandHandler
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            request.Watches!.Unwatch(Plugin);
            return Task.FromResult<Closing?>(null);
        }
    }

    /// <summary>
    /// 1111 <c>{mgs}</c>, from a zone that listens: said in the room. Refused: too fast, a balance under the room's least, the admin's chat ban
    /// (<see cref="ILivestreamChat.BannedWords"/>) or the database out of reach — each told in a popup. A line the page's own box cannot
    /// send (empty, longer than it takes) is dropped without a word.
    /// </summary>
    private sealed class SayCommand(ILivestreamChat chat) : IZoneCommandHandler, IZoneCommandRefusal
    {
        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            if (!request.Watches!.IsWatching(Plugin) || !FrameValues.TryText(request.Body["mgs"], out var written))
            {
                return null;
            }

            return await chat.SayAsync(Game, request.Session!, written, cancellationToken) switch
            {
                LivestreamChatRefusal.TooFast => Refused(request, LiveGenerationBWords.ChatSpam),
                LivestreamChatRefusal.InsufficientBalance => Refused(request, NotEnoughMoneyWords),
                LivestreamChatRefusal.Banned => Refused(request, chat.BannedWords(Game, request.Session!.PlayerId) ?? IdentityMessages.ChatBanned),
                LivestreamChatRefusal.Unavailable => Refused(request, LiveGenerationBWords.Busy),
                // Kept (the room tells it), or a line the page's own box cannot send.
                _ => null,
            };
        }

        /// <summary>Too many lines: said in a popup. Not logged in: nothing.</summary>
        public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? Refused(request, LiveGenerationBWords.ChatSpam) : null;

        private static Closing? Refused(ZoneRequest request, string words) => request.Reply(LoDeClassicChatFrames.Refused(Chat, words));
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề 302: the chat's tickets could not be read ({Reason}); the history shows its lines only")]
        public static partial void TicketsUnread(ILogger logger, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "Lô Đề 302: {Player}'s ticket could not be told in the chat; the sale stands")]
        public static partial void TicketUntold(ILogger logger, string player, Exception exception);
    }
}

/// <summary>
/// The frames of Lô Đề's chat on the generation-B MINIGAME socket (<see cref="LoDeClassicChat"/>): <c>[5, {cmd, …}]</c>, the socket handing
/// the body to the page by its <c>cmd</c> (LC:1251-1269). Every name as the page reads it (docs/cong/go88/HOP-DONG-LO-DE.md §9). Pure.
/// </summary>
internal static class LoDeClassicChatFrames
{
    /// <summary>
    /// The answer to 1105: <c>cH</c>, the room's newest lines and tickets by time, oldest first, at most
    /// <see cref="LoDeClassicChat.HistoryLines"/>. A line <c>{fu, mgs, iB: 0}</c>; a ticket <c>{fu, mgs, iB: 1}</c>, its <c>mgs</c> the JSON
    /// TEXT of the ticket, which the page parses (CLC:160-163).
    /// </summary>
    public static JsonArray Box(IEnumerable<LivestreamChatLine> lines, IEnumerable<LoDeChatTicket> tickets)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(tickets);
        var told = lines.Where(Said).Select(line => (line.At, Node: Line(line)))
            .Concat(tickets.Select(ticket => (At: ticket.PlacedAt, Node: TicketLine(ticket))))
            .OrderBy(entry => entry.At)
            .TakeLast(LoDeClassicChat.HistoryLines)
            .Select(entry => (JsonNode?)entry.Node);
        return Frame(new JsonObject { ["cmd"] = LoDeClassicChat.Subscribe, ["cH"] = new JsonArray([.. told]) });
    }

    /// <summary>One new line of the room as every zone listening is told it: <c>{fu, mgs, c: 0, tst}</c> (LC:1253-1255).</summary>
    public static JsonArray Told(LivestreamChatLine line, long stamp)
    {
        ArgumentNullException.ThrowIfNull(line);
        return Frame(new JsonObject { ["cmd"] = LoDeClassicChat.Chat, ["fu"] = line.SenderName, ["mgs"] = line.Text, ["c"] = 0, ["tst"] = stamp });
    }

    /// <summary>A ticket as every zone listening is told it: <c>{fu, mgs: {money, dai, type, number}}</c> (LC:1266-1267).</summary>
    public static JsonArray Ticket(LoDeChatTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        return Frame(new JsonObject { ["cmd"] = LoDeClassicChat.Ticket, ["mgs"] = TicketBody(ticket), ["fu"] = ticket.PlayerName });
    }

    /// <summary>A line refused, in the host's error frame: a popup of <c>mgs</c>; <c>c</c> the command refused.</summary>
    public static JsonArray Refused(long command, string words) =>
        Frame(new JsonObject { ["cmd"] = LoDeClassicChat.ErrorMessage, ["c"] = command, ["mgs"] = words });

    /// <summary>Whether a line is one the page shows: words and a name (a tip, or a line without them, is not).</summary>
    public static bool Said(LivestreamChatLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Kind != LivestreamChatKind.Tip && !string.IsNullOrEmpty(line.Text) && !string.IsNullOrEmpty(line.SenderName);
    }

    /// <summary>
    /// A ticket's body as the page reads it (LC:1270-1305): <c>money</c> the coins with a comma between thousands — the page cuts the last
    /// three characters off and writes "K" after what is left, so 18,000 coins read "18K" —, <c>dai</c> the station's name, which the page
    /// puts in brackets itself, <c>type</c> the sub-mode's name, which it follows with a colon, and <c>number</c> the numbers written.
    /// </summary>
    public static JsonObject TicketBody(LoDeChatTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        return new JsonObject
        {
            ["money"] = ticket.Cost.ToString("#,0", CultureInfo.InvariantCulture),
            ["dai"] = ticket.StationName,
            ["type"] = ticket.CategoryName,
            ["number"] = new JsonArray([.. ticket.Numbers.Select(number => (JsonNode?)JsonValue.Create(number))]),
        };
    }

    private static JsonObject Line(LivestreamChatLine line) => new() { ["fu"] = line.SenderName, ["mgs"] = line.Text, ["iB"] = 0 };

    private static JsonObject TicketLine(LoDeChatTicket ticket) =>
        new() { ["fu"] = ticket.PlayerName, ["mgs"] = TicketBody(ticket).ToJsonString(), ["iB"] = 1 };

    private static JsonArray Frame(JsonObject body) => [JsonValue.Create(5L), body];
}
