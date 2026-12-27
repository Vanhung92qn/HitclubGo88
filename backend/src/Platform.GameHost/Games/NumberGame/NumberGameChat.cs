using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.NumberGame;
using Platform.Core.Identity;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.NumberGame;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Protocol.Slots;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.NumberGame;

/// <summary>
/// Number Game 609's chat on the generation-B clients' MINIGAME socket (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §6): the plugin
/// <c>"numberGameChatPlugin"</c> of zone <c>"MiniGame"</c> (NCH:21-51), with 1305 (listen, answered the room's box), 1306 (stop) and 1312
/// (the page's own ticket, read by nobody — the host tells its own after each bet's COMMIT).
/// 🔴 1311, the line said, is NOT declared here: Lô Đề Siêu Tốc MD5 (2303) shares this very plugin and declared it first
/// (<c>Games/LoDe/Md5/LoDeMd5Chat.cs</c>). That one handler sends the line to whichever room the login has OPEN — 2303's or this one's.
/// The room is this game's own of the core's live chat, with its rules: the least balance to chat is the client's
/// <c>minGoldToChat</c>, 20,000 (T606/GameConfigManager.ts).
/// </summary>
/// <remarks>
/// One listener of the room for the host, while some zone listens. Each line and each ticket is encoded once, then offered to every zone
/// that listens, under one gate: every zone is told them in the same order.
/// </remarks>
internal sealed partial class NumberGameChat : ILivestreamChatListener, ISharedChatPluginRoom
{
    /// <summary>The plugin the page names its chat by (NCH:21) — the SAME one Lô Đề Siêu Tốc MD5 uses.</summary>
    public const string Plugin = "numberGameChatPlugin";

    /// <summary>The chat's history, and the page listening from then on (NCH:21-26).</summary>
    public const long Subscribe = 1305;

    /// <summary>The page no longer listens (NCH:33-37).</summary>
    public const long Unsubscribe = 1306;

    /// <summary>A line said (NCH:38-44): declared by Lô Đề Siêu Tốc MD5, which splits it by the page the login has open.</summary>
    public const long Chat = 1311;

    /// <summary>A ticket: the page's own after its bet (NCH:45-51), never told again; the host's after each bet's COMMIT (NGC:657-658).</summary>
    public const long Ticket = 1312;

    /// <summary>The host's error frame, <c>Global_Message.ERROR_MESSAGE</c>: a popup of its <c>mgs</c>.</summary>
    public const long ErrorMessage = 1;

    /// <summary>What the page keeps of a history: its ticket board holds 8 (NGC:687), its chat box more; the box is sent whole.</summary>
    public const int HistoryLines = 14;

    /// <summary>The room's least balance in the host's own words (T606/GameConfigManager.ts): thousands with a comma.</summary>
    public const string NotEnoughMoneyWords = "Số dư của bạn phải trên 20,000 để có thể chat";

    /// <summary>The game whose room this is.</summary>
    public const short Game = NumberGameGame.GameId;

    /// <summary>The room's rules: the host's least balance (20,000), and the input box's characters.</summary>
    public static LivestreamChatRules Rules { get; } = new(LeastBalance: 20_000, MostLength: 40);

    private readonly ILivestreamChat _chat;
    private readonly NumberGameHistoryStore _history;
    private readonly DatabaseWork _database;
    private readonly ILogger<NumberGameChat> _logger;
    private readonly Lock _gate = new();

    // Under _gate.
    private readonly HashSet<NumberGameChatWatch> _watches = [];
    private IDisposable? _listening;
    private long _stamp;

    public NumberGameChat(
        ILivestreamChat chat, NumberGameHistoryStore history, DatabaseWork database, ILogger<NumberGameChat> logger)
    {
        _chat = chat;
        _history = history;
        _database = database;
        _logger = logger;
        Declared =
        [
            Command(Subscribe, QueueClass.Foldable, Subscriptions, new SubscribeCommand(this)),
            Command(Unsubscribe, QueueClass.Ordered, budget: null, new UnsubscribeCommand()),
            Command(Ticket, QueueClass.Droppable, PageTickets, new PageTicketCommand()),
        ];
    }

    /// <summary>The chat opened, per socket: 5 at once, then one every 2 s. Over it, dropped: the page asks again when it opens again.</summary>
    public static RequestBudget Subscriptions { get; } = new("number game 609 chat subscriptions", 5, TimeSpan.FromSeconds(2));

    /// <summary>The page's own 1312, one per bet it placed: read by nobody, its budget only keeps a flood out of the zone's queue.</summary>
    public static RequestBudget PageTickets { get; } = new("number game 609 chat page tickets", 10, TimeSpan.FromSeconds(1), PerPlayer: true);

    public IReadOnlyList<ZoneCommand> Declared { get; }

    /// <inheritdoc />
    string ISharedChatPluginRoom.Plugin => Plugin;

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
        if (!NumberGameChatFrames.Said(line))
        {
            return;
        }

        lock (_gate)
        {
            _stamp = Math.Max(line.At.ToUnixTimeMilliseconds(), _stamp + 1);
            Offer(NumberGameChatFrames.Told(line, _stamp), line, betId: null);
        }
    }

    /// <summary>
    /// A bet the ledger took — after its COMMIT, never before (CLAUDE.md rule 19) —: its ticket, told to every zone listening here. Never
    /// throws and never waits: the bet's answer comes after it.
    /// </summary>
    public void Tell(NumberGameTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        try
        {
            var frame = NumberGameChatFrames.Ticket(ticket);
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
    /// A guest's ticket (<see cref="NumberGameGuests"/>): the same frame as a player's, told to every zone listening here and kept
    /// NOWHERE — there is no bet, no row, no escrow and no ledger entry behind it, so no history ever shows it again. Its bet id is 0:
    /// nothing of the game owns it.
    /// </summary>
    public void TellGuest(string name, short tableId, string gateLabel, long amount, DateTimeOffset at) =>
        Tell(new NumberGameTicket(BetId: 0, name, tableId, gateLabel, amount, at));

    /// <summary>
    /// Work loop: whether the line of this zone is this room's — the zone listens through a watch of this room, which 1305 of a page
    /// of THIS game put there, in place of whatever the plugin was watched with before (a 2303 page's watch). The player looking at
    /// another page of the plugin owns nothing here.
    /// </summary>
    public bool Owns(IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return zone.Watching(Plugin) is NumberGameChatWatch;
    }

    /// <summary>
    /// 1311 from a page of this game, which Lô Đề Siêu Tốc MD5 declares and hands here (<see cref="ISharedChatPluginRoom"/>,
    /// contract §6): said in this room by its own rules — kept, and told to everyone listening on every host, its writer too.
    /// Refused: too fast, a balance under the room's least, the admin's chat ban, or the database out of reach — each its words for a
    /// popup. A line the page's own box cannot send (empty, longer than it takes) is dropped without a word.
    /// </summary>
    public async Task<string?> SayAsync(Session session, string written, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        return await _chat.SayAsync(Game, session, written, cancellationToken) switch
        {
            LivestreamChatRefusal.TooFast => LiveGenerationBWords.ChatSpam,
            LivestreamChatRefusal.InsufficientBalance => NotEnoughMoneyWords,
            LivestreamChatRefusal.Banned => _chat.BannedWords(Game, session.PlayerId) ?? IdentityMessages.ChatBanned,
            LivestreamChatRefusal.Unavailable => LiveGenerationBWords.Busy,
            // Kept (the room tells it), or a line the page's own box cannot send.
            _ => null,
        };
    }

    /// <inheritdoc />
    JsonArray ISharedChatPluginRoom.Refused(string words) => NumberGameChatFrames.Refused(Chat, words);

    /// <summary>Work loop, 1305: the zone listens from now on; the room is listened to while some zone does.</summary>
    internal NumberGameChatWatch Join(IZoneWatches zone)
    {
        var watch = new NumberGameChatWatch(this, zone);
        lock (_gate)
        {
            _watches.Add(watch);
            _listening ??= _chat.Listen(Game, this);
        }

        zone.Watch(watch);
        return watch;
    }

    /// <summary>A zone stopped listening (1306, its LogOut, its socket's end): the last one stops the room's listening on this host.</summary>
    internal void Leave(NumberGameChatWatch watch)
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
    /// The room's newest lines and tickets, by time, oldest first, the newest <see cref="HistoryLines"/>. Tickets the database could not
    /// give are none (a history, not money: the page reads it again when it opens again).
    /// </summary>
    internal async Task<(IReadOnlyList<LivestreamChatLine> Lines, IReadOnlyList<NumberGameTicket> Tickets)> HistoryAsync(
        CancellationToken cancellationToken)
    {
        var lines = (await _chat.RecentAsync(Game, cancellationToken)).Where(NumberGameChatFrames.Said).ToList();
        IReadOnlyList<NumberGameTicket> tickets;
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
    /// 1305: the zone listens (a zone that listens already keeps its watch), then is answered the room's history. A line or ticket told
    /// while it was read, and in it, is not told again; any other waits for the zone's next turn, after the answer.
    /// </summary>
    private sealed class SubscribeCommand(NumberGameChat owner) : IZoneCommandHandler
    {
        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            var zone = request.Watches!;
            var watch = zone.Watching(Plugin) as NumberGameChatWatch ?? owner.Join(zone);
            var (lines, tickets) = await owner.HistoryAsync(cancellationToken);
            watch.Told(lines, tickets);
            return request.Reply(NumberGameChatFrames.Box(lines, tickets));
        }
    }

    /// <summary>1306: the zone stops listening, answered its own command.</summary>
    private sealed class UnsubscribeCommand : IZoneCommandHandler
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            request.Watches!.Unwatch(Plugin);
            return Task.FromResult(request.Reply(NumberGameChatFrames.Left()));
        }
    }

    /// <summary>The page's own 1312: its money is the page's to write, so nobody is told it — the host tells its own after the COMMIT.</summary>
    private sealed class PageTicketCommand : IZoneCommandHandler
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) => Task.FromResult<Closing?>(null);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Number game 609: the chat's tickets could not be read ({Reason}); the history shows its lines only")]
        public static partial void TicketsUnread(ILogger logger, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "Number game 609: the ticket of bet {BetId} could not be told; its bet stands")]
        public static partial void TicketUntold(ILogger logger, long betId, Exception exception);
    }
}

/// <summary>
/// The frames of Number Game 609's chat on the generation-B MINIGAME socket (<see cref="NumberGameChat"/>): <c>[5, {cmd, …}]</c>, the
/// socket handing the body to the page by its <c>cmd</c> (NGC:645-691). Every name as the page reads it (contract §6). Pure.
/// </summary>
internal static class NumberGameChatFrames
{
    /// <summary>
    /// The answer to 1305: <c>bH</c>, the room's newest lines and tickets by time, at most <see cref="NumberGameChat.HistoryLines"/>.
    /// A line <c>{fu, mgs, iB: 0}</c>; a ticket <c>{fu, mgs, iB: 1}</c>, its <c>mgs</c> the JSON TEXT of <c>{money, dai, type}</c>
    /// (CNC:93-100).
    /// <para>
    /// The newest are chosen by time; what is kept is then put TICKETS FIRST, LINES LAST, each kind oldest first. The client reads only
    /// the last few of <c>bH</c> into its chat box (ticket 04 of round 4, 2026-12-27), so a busy board would otherwise leave the box
    /// empty; the order BETWEEN the two kinds is read by neither client (each goes by <c>iB</c> to a board of its own).
    /// </para>
    /// </summary>
    public static JsonArray Box(IEnumerable<LivestreamChatLine> lines, IEnumerable<NumberGameTicket> tickets)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(tickets);
        var told = lines.Where(Said).Select(line => (line.At, IsLine: true, Node: (JsonObject)Line(line)))
            .Concat(tickets.Select(ticket => (At: ticket.PlacedAt, IsLine: false, Node: TicketLine(ticket))))
            .OrderBy(entry => entry.At)
            .TakeLast(NumberGameChat.HistoryLines)
            .OrderBy(entry => entry.IsLine)
            .Select(entry => (JsonNode?)entry.Node);
        return Frame(new JsonObject { ["cmd"] = NumberGameChat.Subscribe, ["bH"] = new JsonArray([.. told]) });
    }

    /// <summary>One new line of the room as every zone listening is told it: <c>{fu, mgs, c: 0, tst}</c>, as Lô Đề's.</summary>
    public static JsonArray Told(LivestreamChatLine line, long stamp)
    {
        ArgumentNullException.ThrowIfNull(line);
        return Frame(new JsonObject
        {
            ["cmd"] = NumberGameChat.Chat, ["fu"] = line.SenderName, ["mgs"] = line.Text, ["c"] = 0, ["tst"] = stamp,
        });
    }

    /// <summary>A bet's ticket as every zone listening is told it: <c>{mgs: {money, dai, type}, fu}</c> (NGC:657-658, 665-691).</summary>
    public static JsonArray Ticket(NumberGameTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        return Frame(new JsonObject { ["cmd"] = NumberGameChat.Ticket, ["mgs"] = TicketBody(ticket), ["fu"] = ticket.PlayerName });
    }

    /// <summary>The answer to 1306 (NGC:660-661).</summary>
    public static JsonArray Left() => Frame(new JsonObject { ["cmd"] = NumberGameChat.Unsubscribe });

    /// <summary>A line refused, in the host's error frame: a popup of <c>mgs</c>; <c>c</c> the command refused.</summary>
    public static JsonArray Refused(long command, string words) =>
        Frame(new JsonObject { ["cmd"] = NumberGameChat.ErrorMessage, ["c"] = command, ["mgs"] = words });

    /// <summary>Whether a line is one the page shows: words and a name (a tip, or a line without them, is not).</summary>
    public static bool Said(LivestreamChatLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Kind != LivestreamChatKind.Tip && !string.IsNullOrEmpty(line.Text) && !string.IsNullOrEmpty(line.SenderName);
    }

    /// <summary>
    /// A ticket's body, as the page writes its own (NGC:358): <c>money</c> the COINS with a comma between thousands (the page takes the
    /// commas out and writes them again, NGC:669); <c>dai</c> the table's name as the page spells it, in brackets; <c>type</c> the gate's
    /// label the client itself wrote beside the bet — never one of ours, so the two always read alike.
    /// </summary>
    public static JsonObject TicketBody(NumberGameTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        return new JsonObject
        {
            ["money"] = ticket.Amount.ToString("#,0", CultureInfo.InvariantCulture),
            ["dai"] = "(" + NumberGameTable.ById(ticket.TableId).ClientName + ")",
            ["type"] = ticket.GateLabel,
        };
    }

    private static JsonObject Line(LivestreamChatLine line) => new() { ["fu"] = line.SenderName, ["mgs"] = line.Text, ["iB"] = 0 };

    private static JsonObject TicketLine(NumberGameTicket ticket) =>
        new() { ["fu"] = ticket.PlayerName, ["mgs"] = TicketBody(ticket).ToJsonString(), ["iB"] = 1 };

    private static JsonArray Frame(JsonObject body) => [JsonValue.Create(5L), body];
}
