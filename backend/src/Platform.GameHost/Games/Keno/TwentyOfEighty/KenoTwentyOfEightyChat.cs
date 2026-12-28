using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.Keno.TwentyOfEighty;
using Platform.Core.Identity;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Keno.TwentyOfEighty;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Protocol.Slots;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.Keno.TwentyOfEighty;

/// <summary>
/// Keno 2415's chat on the generation-B clients' MINIGAME socket (docs/cong/go88/HOP-DONG-KENO.md §6; lines below are Go88's, Hitclub's KC
/// one line earlier): the plugin <c>"kenoChatPlugin"</c> of zone <c>"MiniGame"</c> (T126/KenoChatHandler.ts:19-49) and its four commands,
/// each needing the zone logged in.
/// <list type="bullet">
/// <item>1205, sent as the page opens and as its minigame socket logs in again (KCH:19-24; KC:269, 916): the zone listens from now on, and
/// is answered the room's newest <see cref="HistoryLines"/> — its lines and its tickets, by time, oldest first, as <c>bH</c> (KC:698-701;
/// CKC:82-109). 1206, sent as the page closes (KCH:31-35; KC:1081): it stops, answered its own command (KC:705-706).</item>
/// <item>1211 <c>{mgs}</c> (KCH:36-42; CKC:53-62), from a zone that listens: said in the room — kept, and told to everyone listening on every
/// host as 1211, its writer too. The page shows it since its patch K5 (2026-12-26); before that it saw the lines when it opened again.</item>
/// <item>1212: the page sends one after each bet with the words of its own toast (KC:455-460) — never told again: its money is the page's to
/// write. The host tells its own after each bet's COMMIT (<see cref="Tell"/>), to every zone listening here, and its guests' tickets
/// (<see cref="TellGuest"/>), which are told and nothing else.</item>
/// </list>
/// The room is the game's own of the core's live chat (<see cref="KenoTwentyOfEightyHosting"/>), with its rules: the page's input box takes
/// 40 characters (subgames/keno/Keno/Keno.fire:8818), and the host's least balance to chat is the client's <c>minGoldToChat</c>, 20,000
/// (T606/GameConfigManager.ts:261-262) — the Keno page has none of its own.
/// </summary>
/// <remarks>
/// One listener of the room for the host, while some zone listens. Each line and each ticket is encoded once, then offered to every zone
/// that listens, under one gate: every zone is told them in the same order.
/// </remarks>
internal sealed partial class KenoTwentyOfEightyChat : ILivestreamChatListener
{
    /// <summary>The plugin the page names its chat by (KCH:21).</summary>
    public const string Plugin = "kenoChatPlugin";

    /// <summary>The chat's history, and the page listening from then on (KCH:21).</summary>
    public const long Subscribe = 1205;

    /// <summary>The page no longer listens (KCH:33).</summary>
    public const long Unsubscribe = 1206;

    /// <summary>A line said (KCH:38); every line told comes as one.</summary>
    public const long Chat = 1211;

    /// <summary>A ticket: the page's own after its bet (KCH:45), never told again; the host's after each bet's COMMIT (KC:702-704).</summary>
    public const long Ticket = 1212;

    /// <summary>The host's error frame, <c>Global_Message.ERROR_MESSAGE</c> (T642/MessageCardGameHandler.ts:207-208): a popup of its <c>mgs</c>.</summary>
    public const long ErrorMessage = 1;

    /// <summary>What the page keeps of a history: its last 14 (CKC:84-86).</summary>
    public const int HistoryLines = 14;

    /// <summary>
    /// The room's least balance in the host's own words: <c>minGoldToChat = 2e4</c> written into <c>minGoldToChatText</c> with
    /// <c>formatMoneyNumberWithColom</c> (T606/GameConfigManager.ts:261-262, 921), thousands with a comma (T639/StringUtil.ts:81-100).
    /// </summary>
    public const string NotEnoughMoneyWords = "Số dư của bạn phải trên 20,000 để có thể chat";

    /// <summary>The game whose room this is.</summary>
    public const short Game = TwentyOfEightyGame.GameId;

    /// <summary>The room's rules: the host's least balance (20,000), the input box's 40 characters (Keno.fire:8818).</summary>
    public static LivestreamChatRules Rules { get; } = new(LeastBalance: 20_000, MostLength: 40);

    private readonly ILivestreamChat _chat;
    private readonly KenoTwentyOfEightyHistoryStore _history;
    private readonly DatabaseWork _database;
    private readonly ILogger<KenoTwentyOfEightyChat> _logger;
    private readonly Lock _gate = new();

    // Under _gate.
    private readonly HashSet<KenoTwentyOfEightyChatWatch> _watches = [];
    private IDisposable? _listening;
    private long _stamp;

    public KenoTwentyOfEightyChat(
        ILivestreamChat chat, KenoTwentyOfEightyHistoryStore history, DatabaseWork database, ILogger<KenoTwentyOfEightyChat> logger)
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
            Command(Ticket, QueueClass.Droppable, PageTickets, new PageTicketCommand()),
        ];
    }

    /// <summary>The chat opened, per socket: 5 at once, then one every 2 s. Over it, dropped: the page asks again when it opens again.</summary>
    public static RequestBudget Subscriptions { get; } = new("keno 2415 chat subscriptions", 5, TimeSpan.FromSeconds(2));

    /// <summary>Lines, per player: the room's own rule (LivestreamChat.LineBudget), so the zone's queue never holds more than the room takes.</summary>
    public static RequestBudget Lines { get; } = new("keno 2415 chat lines", 3, TimeSpan.FromSeconds(2), PerPlayer: true);

    /// <summary>The page's own 1212, one per bet it placed: read by nobody, its budget only keeps a flood out of the zone's queue.</summary>
    public static RequestBudget PageTickets { get; } = new("keno 2415 chat page tickets", 10, TimeSpan.FromSeconds(1), PerPlayer: true);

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
    /// A line of the room, kept or told: stamped above the last one, encoded once per frame type, offered to every zone listening here.
    /// On the chat's turn (its pump): never waits. A tip, or a line without words or a name, is not a line here.
    /// </summary>
    public void Heard(LivestreamChatLine line)
    {
        if (!KenoTwentyOfEightyChatFrames.Said(line))
        {
            return;
        }

        lock (_gate)
        {
            _stamp = Math.Max(line.At.ToUnixTimeMilliseconds(), _stamp + 1);
            Offer(KenoTwentyOfEightyChatFrames.Told(line, _stamp), line, betId: null);
        }
    }

    /// <summary>
    /// A bet the ledger took — after its COMMIT, never before (CLAUDE.md rule 19) —: its ticket, told to every zone listening here. Never
    /// throws and never waits: the bet's answer comes after it.
    /// </summary>
    public void Tell(KenoTwentyOfEightyTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        try
        {
            var frame = KenoTwentyOfEightyChatFrames.Ticket(ticket);
            lock (_gate)
            {
                Offer(frame, line: null, ticket.BetId);
            }
        }
        catch (Exception ex)
        {
            // A ticket untold is a chat line lost, never the bet: the page that opens the chat again reads it in the history.
            Log.TicketUntold(_logger, ticket.BetId, ex);
        }
    }

    /// <summary>
    /// A guest's ticket (<see cref="KenoTwentyOfEightyGuests"/>): the same frame as a player's, told to every zone listening here and kept
    /// NOWHERE — there is no bet, no row, no escrow and no ledger entry behind it, so no history ever shows it. Its bet id is 0: nothing of
    /// the game owns it.
    /// </summary>
    public void TellGuest(string name, TwentyOfEightyBetType type, long amount, DateTimeOffset at) =>
        Tell(new KenoTwentyOfEightyTicket(BetId: 0, name, type, amount, at));

    /// <summary>Work loop, 1205: the zone listens from now on; the room is listened to while some zone does.</summary>
    internal KenoTwentyOfEightyChatWatch Join(IZoneWatches zone)
    {
        var watch = new KenoTwentyOfEightyChatWatch(this, zone);
        lock (_gate)
        {
            _watches.Add(watch);
            _listening ??= _chat.Listen(Game, this);
        }

        zone.Watch(watch);
        return watch;
    }

    /// <summary>A zone stopped listening (1206, its LogOut, its socket's end): the last one stops the room's listening on this host.</summary>
    internal void Leave(KenoTwentyOfEightyChatWatch watch)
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
    /// The room's newest lines and tickets, by time, oldest first, the newest <see cref="HistoryLines"/>. Tickets the database could not give
    /// are none (a history, not money: the page reads it again when it opens again); the lines are the core chat's, which does the same.
    /// </summary>
    internal async Task<(IReadOnlyList<LivestreamChatLine> Lines, IReadOnlyList<KenoTwentyOfEightyTicket> Tickets)> HistoryAsync(
        CancellationToken cancellationToken)
    {
        var lines = (await _chat.RecentAsync(Game, cancellationToken)).Where(KenoTwentyOfEightyChatFrames.Said).ToList();
        IReadOnlyList<KenoTwentyOfEightyTicket> tickets;
        try
        {
            tickets = await _database.BoundedAsync(ct => _history.ReadRecentTicketsAsync(HistoryLines, ct), cancellationToken);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            Log.TicketsUnread(_logger, DatabaseWork.Describe(ex));
            tickets = [];
        }

        return (lines, tickets);
    }

    // Under _gate.
    private void Offer(JsonArray frame, LivestreamChatLine? line, long? betId)
    {
        Outgoing[]? binary = null;
        Outgoing[]? text = null;
        foreach (var watch in _watches)
        {
            var frames = watch.Codec == WebSocketMessageType.Binary
                ? binary ??= Encode(WebSocketMessageType.Binary, frame)
                : text ??= Encode(WebSocketMessageType.Text, frame);
            watch.Offer(line, betId, frames);
        }
    }

    private static ZoneCommand Command(long cmd, QueueClass queue, RequestBudget? budget, IZoneCommandHandler handler) =>
        new(SlotWire.Zone, Plugin, cmd, queue, budget, RequiresLogin: true, handler);

    /// <summary>
    /// 1205: the zone listens (a zone that listens already keeps its watch), then is answered the room's history. A line or ticket told while
    /// it was read, and in it, is not told again; any other waits for the zone's next turn, after the answer.
    /// </summary>
    private sealed class SubscribeCommand(KenoTwentyOfEightyChat owner) : IZoneCommandHandler
    {
        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            var zone = request.Watches!;
            var watch = zone.Watching(Plugin) as KenoTwentyOfEightyChatWatch ?? owner.Join(zone);
            var (lines, tickets) = await owner.HistoryAsync(cancellationToken);
            watch.Told(lines, tickets);
            return request.Reply(KenoTwentyOfEightyChatFrames.Box(lines, tickets));
        }
    }

    /// <summary>1206: the zone stops listening, answered its own command.</summary>
    private sealed class UnsubscribeCommand : IZoneCommandHandler
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            request.Watches!.Unwatch(Plugin);
            return Task.FromResult(request.Reply(KenoTwentyOfEightyChatFrames.Left()));
        }
    }

    /// <summary>
    /// 1211 <c>{mgs}</c>, from a zone that listens: said in the room. Refused: too fast, a balance under the room's least, the admin's chat ban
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

        private static Closing? Refused(ZoneRequest request, string words) => request.Reply(KenoTwentyOfEightyChatFrames.Refused(Chat, words));
    }

    /// <summary>The page's own 1212: its money is the page's to write, so nobody is told it — the host tells its own after the COMMIT.</summary>
    private sealed class PageTicketCommand : IZoneCommandHandler
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) => Task.FromResult<Closing?>(null);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Keno 2415: the chat's tickets could not be read ({Reason}); the history shows its lines only")]
        public static partial void TicketsUnread(ILogger logger, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "Keno 2415: the ticket of bet {BetId} could not be told; its bet stands")]
        public static partial void TicketUntold(ILogger logger, long betId, Exception exception);
    }
}

/// <summary>
/// The frames of Keno 2415's chat on the generation-B MINIGAME socket (<see cref="KenoTwentyOfEightyChat"/>): <c>[5, {cmd, …}]</c>, the socket
/// handing the body to the page by its <c>cmd</c> (KC:693-708). Every name as the page reads it (docs/cong/go88/HOP-DONG-KENO.md §6). Pure.
/// </summary>
internal static class KenoTwentyOfEightyChatFrames
{
    /// <summary>
    /// The answer to 1205: <c>bH</c>, the room's newest lines and tickets by time, oldest first, at most <see cref="KenoTwentyOfEightyChat.HistoryLines"/>.
    /// A line <c>{fu, mgs, iB: 0}</c>; a ticket <c>{fu, mgs, iB: 1}</c>, its <c>mgs</c> the JSON TEXT of <c>{money, dai, type}</c> (CKC:98-106).
    /// </summary>
    public static JsonArray Box(IEnumerable<LivestreamChatLine> lines, IEnumerable<KenoTwentyOfEightyTicket> tickets)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(tickets);
        var told = lines.Where(Said).Select(line => (line.At, Node: (JsonObject)Line(line)))
            .Concat(tickets.Select(ticket => (At: ticket.PlacedAt, Node: TicketLine(ticket))))
            .OrderBy(entry => entry.At)
            .TakeLast(KenoTwentyOfEightyChat.HistoryLines)
            .Select(entry => (JsonNode?)entry.Node);
        return Frame(new JsonObject { ["cmd"] = KenoTwentyOfEightyChat.Subscribe, ["bH"] = new JsonArray([.. told]) });
    }

    /// <summary>One new line of the room as every zone listening is told it: <c>{fu, mgs, c: 0, tst}</c>, as Lô Đề's 1111 (LodeController.ts:1246-1255).</summary>
    public static JsonArray Told(LivestreamChatLine line, long stamp)
    {
        ArgumentNullException.ThrowIfNull(line);
        return Frame(new JsonObject
        {
            ["cmd"] = KenoTwentyOfEightyChat.Chat, ["fu"] = line.SenderName, ["mgs"] = line.Text, ["c"] = 0, ["tst"] = stamp,
        });
    }

    /// <summary>A bet's ticket as every zone listening is told it: <c>{mgs: {money, dai, type}, fu}</c> (KC:702-704, 710-732).</summary>
    public static JsonArray Ticket(KenoTwentyOfEightyTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        return Frame(new JsonObject { ["cmd"] = KenoTwentyOfEightyChat.Ticket, ["mgs"] = TicketBody(ticket), ["fu"] = ticket.PlayerName });
    }

    /// <summary>The answer to 1206 (KC:705-706).</summary>
    public static JsonArray Left() => Frame(new JsonObject { ["cmd"] = KenoTwentyOfEightyChat.Unsubscribe });

    /// <summary>A line refused, in the host's error frame: a popup of <c>mgs</c>; <c>c</c> the command refused (T589/MiniGameNode.ts:894-967).</summary>
    public static JsonArray Refused(long command, string words) =>
        Frame(new JsonObject { ["cmd"] = KenoTwentyOfEightyChat.ErrorMessage, ["c"] = command, ["mgs"] = words });

    /// <summary>Whether a line is one the page shows: words and a name (a tip, or a line without them, is not).</summary>
    public static bool Said(LivestreamChatLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Kind != LivestreamChatKind.Tip && !string.IsNullOrEmpty(line.Text) && !string.IsNullOrEmpty(line.SenderName);
    }

    /// <summary>
    /// A ticket's body, as the page writes its own (KC:455-459): <c>money</c> the coins with a comma between thousands, as
    /// <c>formatMoneyNumberWithColom(1e3 × K)</c> (the page takes out the commas, KC:713); <c>dai</c> the table's name in brackets (PDK:270);
    /// <c>type</c> the gate's name as <c>getTypeName</c> writes it (KC:823-886).
    /// </summary>
    public static JsonObject TicketBody(KenoTwentyOfEightyTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        return new JsonObject
        {
            ["money"] = ticket.Amount.ToString("#,0", CultureInfo.InvariantCulture),
            ["dai"] = "(" + TwentyOfEightyGame.TableName + ")",
            ["type"] = GateName(ticket.Type),
        };
    }

    /// <summary>
    /// The gate's name in the chat, <c>getTypeName(bet_type)</c> (KC:823-886) spelled as it is — "Hoà", "Thuỷ", "Hoả" — and with its second
    /// argument left out, as the bet's call does (KC:458): "Tài Lẻ", not "  Tài  Lẻ".
    /// </summary>
    public static string GateName(TwentyOfEightyBetType type) => type switch
    {
        TwentyOfEightyBetType.Big => "Tài",
        TwentyOfEightyBetType.Small => "Xỉu",
        TwentyOfEightyBetType.Even => "Chẵn",
        TwentyOfEightyBetType.Odd => "Lẻ",
        TwentyOfEightyBetType.Dragon => "Rồng",
        TwentyOfEightyBetType.DragonTigerTie => "Hoà",
        TwentyOfEightyBetType.Tiger => "Hổ",
        TwentyOfEightyBetType.Up => "Trên",
        TwentyOfEightyBetType.UpDownTie => "Giữa",
        TwentyOfEightyBetType.Down => "Dưới",
        TwentyOfEightyBetType.BigOdd => "Tài Lẻ",
        TwentyOfEightyBetType.BigEven => "Tài Chẵn",
        TwentyOfEightyBetType.SmallOdd => "Xỉu Lẻ",
        TwentyOfEightyBetType.SmallEven => "Xỉu Chẵn",
        TwentyOfEightyBetType.Gold => "Kim",
        TwentyOfEightyBetType.Wood => "Mộc",
        TwentyOfEightyBetType.Water => "Thuỷ",
        TwentyOfEightyBetType.Fire => "Hoả",
        TwentyOfEightyBetType.Earth => "Thổ",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Not a gate of Keno 2415."),
    };

    private static JsonObject Line(LivestreamChatLine line) => new() { ["fu"] = line.SenderName, ["mgs"] = line.Text, ["iB"] = 0 };

    private static JsonObject TicketLine(KenoTwentyOfEightyTicket ticket) =>
        new() { ["fu"] = ticket.PlayerName, ["mgs"] = TicketBody(ticket).ToJsonString(), ["iB"] = 1 };

    private static JsonArray Frame(JsonObject body) => [JsonValue.Create(5L), body];
}
