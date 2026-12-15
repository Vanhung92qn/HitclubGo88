using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Protocol.Slots;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.Volta.Classic;

/// <summary>
/// Volta 313's chat on the generation-B clients' MINIGAME socket (W9, docs/cong/THIET-KE-VOLTA-DOI-B.md §2, §7 V5; the Volta bundle's code is
/// the same line for line on Go88 and Hitclub, lines below are Go88's): the plugin <c>"voltaChatPlugin"</c> of zone <c>"MiniGame"</c>
/// (T125/VoltaPlugin.ts:31-79) and its four commands (T752/VoDefine.ts:34-38), each needing the zone logged in.
/// <list type="bullet">
/// <item>1805, sent each time the page's chat box opens (subgames/vo/scripts/T755/VoChatController.ts:112-115): the zone listens to the room
/// from now on, and is answered the room's newest lines (<c>cH</c>, VCC:404-409). 1806, sent as the box closes (VCC:116-117): it stops. No
/// answer to it.</item>
/// <item>1811 / 1812 <c>{mgs}</c> (VCC:510; VoltaPlugin.ts:45-56), from a zone that listens: said in the room — kept, and told to everyone
/// listening on every host, its writer too: the page shows its own line only when it comes back (VCC:510-513, 412-414). A refusal the page
/// has words for is told in the host's error frame, a popup (<c>cmd: 1</c>, MiniGameNode.ts:943-967); a line the page's own box cannot send
/// is dropped without a word.</item>
/// </list>
/// The room is the version's own of the core's live chat (<see cref="VoltaClassicHosting"/>, room "volta"), with its rules. Every line told
/// carries a stamp (<c>tst</c>, ms) above the last one this host told: the page drops a line whose stamp is the one before it (VCC:440-445).
/// </summary>
/// <remarks>
/// One listener of the room for the host, while some zone listens: a bot asks whether the room is heard
/// (<see cref="ILivestreamChat.IsHeard"/>). Each line is stamped and encoded once, then offered to every zone that listens.
/// </remarks>
internal sealed class VoltaClassicSimmsJsonChat : ILivestreamChatListener
{
    /// <summary>The plugin the page names its chat by (T125/VoltaPlugin.ts:33).</summary>
    public const string Plugin = "voltaChatPlugin";

    /// <summary>CHAT (T752/VoDefine.ts:35): a line said; every line told comes as one.</summary>
    public const long Chat = 1811;

    /// <summary>CHAT_WITH_PARAM (T752/VoDefine.ts:36): the page reads it as a line (VCC:412-414); none of its code sends one.</summary>
    public const long ChatWithParam = 1812;

    /// <summary>SUBSCRIBE_CHAT (T752/VoDefine.ts:37).</summary>
    public const long Subscribe = 1805;

    /// <summary>UNSUBSCRIBE_CHAT (T752/VoDefine.ts:38).</summary>
    public const long Unsubscribe = 1806;

    /// <summary>The host's error frame, <c>Global_Message.ERROR_MESSAGE</c> (T642/MessageCardGameHandler.ts:207-208): a popup of its <c>mgs</c>.</summary>
    public const long ErrorMessage = 1;

    /// <summary>
    /// The room's least balance in the host's own words: <c>minGoldToChat = 2e4</c> written into <c>minGoldToChatText</c> with
    /// <c>formatMoneyNumberWithColom</c> (T606/GameConfigManager.ts:262-263, 918), which writes thousands with a comma (T639/StringUtil.ts:81-100).
    /// The Volta page has no words of its own for it.
    /// </summary>
    public const string NotEnoughMoneyWords = "Số dư của bạn phải trên 20,000 để có thể chat";

    /// <summary>The game whose room this is.</summary>
    public const short Game = global::Games.Volta.Classic.VoltaClassicRules.Id;

    private readonly ILivestreamChat _chat;
    private readonly Lock _gate = new();

    // Under _gate.
    private readonly HashSet<VoltaClassicSimmsJsonChatWatch> _watches = [];
    private IDisposable? _listening;
    private long _stamp;

    public VoltaClassicSimmsJsonChat(ILivestreamChat chat)
    {
        _chat = chat;
        Declared =
        [
            Command(Subscribe, QueueClass.Foldable, Subscriptions, new SubscribeCommand(this)),
            Command(Unsubscribe, QueueClass.Ordered, budget: null, new UnsubscribeCommand()),
            // Droppable: nothing waits for a chat line, and one lost under load leaves nothing hanging.
            Command(Chat, QueueClass.Droppable, Lines, new SayCommand(chat, Chat)),
            Command(ChatWithParam, QueueClass.Droppable, Lines, new SayCommand(chat, ChatWithParam)),
        ];
    }

    /// <summary>The chat box opened, per socket: 5 at once, then one every 2 s. Over it, dropped: the box asks again when it opens again.</summary>
    public static RequestBudget Subscriptions { get; } = new("volta chat subscriptions", 5, TimeSpan.FromSeconds(2));

    /// <summary>Lines, per player: the room's own rule (LivestreamChat.LineBudget), so the zone's queue never holds more than the room takes.</summary>
    public static RequestBudget Lines { get; } = new("volta chat lines", 3, TimeSpan.FromSeconds(2), PerPlayer: true);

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
    /// On the chat's turn (its pump, or a bot's line): never waits. A tip, or a line without words or a name, is not a line here.
    /// </summary>
    public void Heard(LivestreamChatLine line)
    {
        if (!VoltaClassicSimmsJsonChatFrames.Said(line))
        {
            return;
        }

        // Under the gate: two lines told at once reach every zone in their stamps' order.
        lock (_gate)
        {
            _stamp = Math.Max(line.At.ToUnixTimeMilliseconds(), _stamp + 1);
            var frame = VoltaClassicSimmsJsonChatFrames.Told(line, _stamp);
            Outgoing[]? binary = null;
            Outgoing[]? text = null;
            foreach (var watch in _watches)
            {
                var frames = watch.Codec == WebSocketMessageType.Binary
                    ? binary ??= Encode(WebSocketMessageType.Binary, frame)
                    : text ??= Encode(WebSocketMessageType.Text, frame);
                watch.Offer(line, frames);
            }
        }
    }

    /// <summary>Work loop, 1805: the zone listens from now on; the room is listened to while some zone does.</summary>
    internal VoltaClassicSimmsJsonChatWatch Join(IZoneWatches zone)
    {
        var watch = new VoltaClassicSimmsJsonChatWatch(this, zone);
        lock (_gate)
        {
            _watches.Add(watch);
            _listening ??= _chat.Listen(Game, this);
        }

        zone.Watch(watch);
        return watch;
    }

    /// <summary>A zone stopped listening (1806, its LogOut, its socket's end): the last one stops the room's listening on this host.</summary>
    internal void Leave(VoltaClassicSimmsJsonChatWatch watch)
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

    private static ZoneCommand Command(long cmd, QueueClass queue, RequestBudget? budget, IZoneCommandHandler handler) =>
        new(SlotWire.Zone, Plugin, cmd, queue, budget, RequiresLogin: true, handler);

    /// <summary>
    /// SUBSCRIBE_CHAT: the zone listens (a zone that listens already keeps its watch), then is answered the room's newest lines. A line heard
    /// while they were read, and among them, is not told again; any other waits for the zone's next turn, after the answer.
    /// </summary>
    private sealed class SubscribeCommand(VoltaClassicSimmsJsonChat owner) : IZoneCommandHandler
    {
        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            var zone = request.Watches!;
            var watch = zone.Watching(Plugin) as VoltaClassicSimmsJsonChatWatch ?? owner.Join(zone);

            // A history the database could not give is what this host's memory holds (the core's chat): never an error.
            var history = await owner._chat.RecentAsync(Game, cancellationToken);
            watch.Told(history);
            return request.Reply(VoltaClassicSimmsJsonChatFrames.Box(history));
        }
    }

    /// <summary>UNSUBSCRIBE_CHAT: the zone stops listening. No answer.</summary>
    private sealed class UnsubscribeCommand : IZoneCommandHandler
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            request.Watches!.Unwatch(Plugin);
            return Task.FromResult<Closing?>(null);
        }
    }

    /// <summary>
    /// CHAT / CHAT_WITH_PARAM <c>{mgs}</c>, from a zone that listens: said in the room. Refused: too fast, a balance under the room's least, the
    /// admin's chat ban (<see cref="ILivestreamChat.BannedWords"/>, the same read as the zones' chat gate) or the database out of reach — each
    /// told in a popup. A line the page's own box cannot send (empty, longer than it takes) is dropped without a word.
    /// </summary>
    private sealed class SayCommand(ILivestreamChat chat, long command) : IZoneCommandHandler, IZoneCommandRefusal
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

        private Closing? Refused(ZoneRequest request, string words) => request.Reply(VoltaClassicSimmsJsonChatFrames.Refused(command, words));
    }
}

/// <summary>
/// The frames of Volta 313's chat on the generation-B MINIGAME socket (<see cref="VoltaClassicSimmsJsonChat"/>): <c>[5, {cmd, …}]</c>, the
/// socket handing the body to the page by its <c>cmd</c> (T642/WSMiniGamesHandle.ts:142-151; MiniGameNode.ts:894-896; T125/VoltaPlugin.ts:23-27).
/// A line is <c>{fu, mgs, c: 0, tst}</c>: <c>fu</c> the name the page marks as its own when it is its <c>cust_login</c> (VCC:582-584),
/// <c>c == 0</c> a player's line (VCC:449-462), <c>tst</c> ms. Pure.
/// </summary>
internal static class VoltaClassicSimmsJsonChatFrames
{
    /// <summary>The answer to 1805: the room's newest lines, oldest first, each stamped with its time (the page sorts them by it, VCC:572-574).</summary>
    public static JsonArray Box(IEnumerable<LivestreamChatLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var told = new JsonArray();
        foreach (var line in lines)
        {
            if (Said(line))
            {
                told.Add(Line(line, line.At.ToUnixTimeMilliseconds()));
            }
        }

        return Frame(new JsonObject { ["cmd"] = VoltaClassicSimmsJsonChat.Subscribe, ["cH"] = told });
    }

    /// <summary>One new line of the room as every zone listening is told it, its writer's too.</summary>
    public static JsonArray Told(LivestreamChatLine line, long stamp)
    {
        var body = Line(line, stamp);
        body["cmd"] = VoltaClassicSimmsJsonChat.Chat;
        return Frame(body);
    }

    /// <summary>A line refused, in the host's error frame: a popup of <c>mgs</c>; <c>c</c> the command refused (MiniGameNode.ts:943-967).</summary>
    public static JsonArray Refused(long command, string words) =>
        Frame(new JsonObject { ["cmd"] = VoltaClassicSimmsJsonChat.ErrorMessage, ["c"] = command, ["mgs"] = words });

    /// <summary>Whether a line is one the page shows: words and a name (a tip, or a line without them, is not — as on Sunwin's page).</summary>
    public static bool Said(LivestreamChatLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Kind != LivestreamChatKind.Tip && !string.IsNullOrEmpty(line.Text) && !string.IsNullOrEmpty(line.SenderName);
    }

    private static JsonObject Line(LivestreamChatLine line, long stamp) =>
        new() { ["fu"] = line.SenderName, ["mgs"] = line.Text, ["c"] = 0, ["tst"] = stamp };

    private static JsonArray Frame(JsonObject body) => [JsonValue.Create(5L), body];
}
