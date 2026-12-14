using System.Text.Json.Nodes;
using Games.TaiXiu;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Protocol.Slots;
using Platform.Protocol.TaiXiu;
using static Platform.GameHost.Realtime.SocketConnection;
using Platform.Protocol.TaiXiu.Classic;

namespace Platform.GameHost.Games.TaiXiu.Classic;

/// <summary>
/// Tài Xỉu's requests on the minigame socket — [6,"MiniGame","taixiuPlugin",{cmd,…}] — as the zone table declares them
/// (docs/THIET-KE-P5.md §4.10).
/// </summary>
internal sealed class TaiXiuClassicCommands(
    TaiXiuBetCommand bet,
    TaiXiuSubscribeCommand subscribe,
    TaiXiuUnsubscribeCommand unsubscribe,
    TaiXiuSessionDetailCommand sessionDetail,
    TaiXiuClassicBetHistoryCommand betHistory,
    TaiXiuChatCommand chat,
    TaiXiuClassicJackpotHistoryCommand jackpotHistory,
    TaiXiuNarrator narrator,
    ITaiXiuWire wire,
    TaiXiuOptions options)
{
    /// <summary>
    /// Bets per socket: 10 at once, then one more every half second — the old system allowed 2 a second. A player clicks
    /// chips, then "ĐẶT CƯỢC": far below it. Over it, the bet is answered "too fast" (E8-f), never dropped or closed.
    /// </summary>
    public static readonly RequestBudget Bets = new("taixiu bets", 10, TimeSpan.FromMilliseconds(500));

    /// <summary>
    /// The session detail and the bet history together: 5 at once, then one every 250 ms — per PLAYER, over every socket it
    /// holds on the host: an answer is up to 120 KB and a read of 2,000 rows, and per socket one account asked 16 times
    /// as much (review P5.6, N-7). Each puts up an overlay that blocks the next until its answer, and the statistics
    /// popup's arrows ask for one session a click: four a second is as fast as a person browses them, with five at once
    /// for a quicker run — at one a second a player browsing for ten seconds was over it, and was told "Phiên chưa kết
    /// thúc" of finished sessions (review P5.6, C-12). Over the budget a request is answered empty, never dropped (V14).
    /// </summary>
    public static readonly RequestBudget Queries = new("taixiu queries", 5, TimeSpan.FromMilliseconds(250), PerPlayer: true);

    /// <summary>
    /// Subscriptions (1005) per socket: 3 at once, then one every 2 s. The client sends one after every minigame LogIn and
    /// one when the window first opens (MiniGameNodeController.ts:839, TaiXiuGameView.ts:821-823) — two or three as a page
    /// starts. Each costs a read and a 5 KB frame for a 30-byte request: without a budget one socket asked for ten a second
    /// (review P5.6, N-7). Over it, the request is dropped, never a close: the zone already watches.
    /// </summary>
    public static readonly RequestBudget Subscriptions = new("taixiu subscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>
    /// Chat lines: 2 at once, then one every 3 s (E8-g over it) — per PLAYER, over every socket it holds on the host: a
    /// line is a frame for every zone watching, and per socket one account wrote 16 times as many (review P5.6, N-1).
    /// </summary>
    public static readonly RequestBudget Chat = new("taixiu chat", 2, TimeSpan.FromSeconds(3), PerPlayer: true);

    /// <summary>
    /// Stops watching (1006, generation B): 3 at once, then one every 2 s, as the subscriptions. Over it the zone stops watching all the
    /// same (<see cref="TaiXiuUnsubscribeCommand.Refuse"/>): leaving costs nothing.
    /// </summary>
    public static readonly RequestBudget Unsubscriptions = new("taixiu unsubscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>Sunwin's requests (docs/HOP-DONG-TAI-XIU.md): bet, subscribe, session detail, bet history, chat.</summary>
    public IReadOnlyList<ZoneCommand> Declared =>
    [
        BetDeclared(),
        SubscribeDeclared(),
        SessionDetailDeclared(),
        new ZoneCommand(TaiXiuClassicWire.Zone, TaiXiuClassicWire.Plugin, TaiXiuClassicWire.BetHistory, QueueClass.Ordered, Queries, RequiresLogin: true, betHistory),
        ChatDeclared(),
    ];

    /// <summary>
    /// The generation-B clients' requests (docs/cong/go88/HOP-DONG-TAI-XIU.md §2): Sunwin's but the bet history — they read it over
    /// REST, and never send 1009 (TRH:19-21) — with "stop watching" (1006) when the window closes, the jackpot's history (1013) on the
    /// queries' budget, and the lobby's 10002, which stops the lobby icon (§3.9; the 10001 that starts it is
    /// <see cref="FollowedFromLobby"/>).
    /// </summary>
    public IReadOnlyList<ZoneCommand> DeclaredForGenerationB =>
    [
        BetDeclared(),
        SubscribeDeclared(),
        new ZoneCommand(TaiXiuClassicWire.Zone, TaiXiuClassicWire.Plugin, TaiXiuClassicWire.Unsubscribe, QueueClass.Ordered, Unsubscriptions, RequiresLogin: true, unsubscribe),
        SessionDetailDeclared(),
        ChatDeclared(),
        new ZoneCommand(TaiXiuClassicWire.Zone, TaiXiuClassicWire.Plugin, TaiXiuClassicWire.JackpotHistory, QueueClass.Ordered, Queries, RequiresLogin: true, jackpotHistory),
        new ZoneCommand(
            TaiXiuClassicWire.Zone, SlotWire.LobbyPlugin, SlotWire.LobbyUnsubscribe, QueueClass.Ordered, Unsubscriptions, RequiresLogin: true,
            TaiXiuLobbyUnsubscribeCommand.Instance),
    ];

    /// <summary>
    /// The lobby's 10001 of the generation-B clients (<paramref name="lobby"/>, the jackpots' — <see cref="Slots.SlotLobbySubscribeCommand"/>) as
    /// it is served on their host: its zone's lobby icon follows Tài Xỉu as well (<see cref="TaiXiuLobbySubscribeCommand"/>; 1015 and 1016,
    /// docs/cong/go88/HOP-DONG-TAI-XIU.md §3.9). Its budget, queue and answer stay the jackpots'.
    /// </summary>
    public ZoneCommand FollowedFromLobby(ZoneCommand lobby)
    {
        ArgumentNullException.ThrowIfNull(lobby);
        if (!wire.ShowsLobby)
        {
            throw new InvalidOperationException("This host's Tài Xỉu wire tells its lobby nothing: its 10001 is the jackpots' alone.");
        }

        return lobby with { Handler = new TaiXiuLobbySubscribeCommand(narrator, lobby.Handler) };
    }

    private ZoneCommand BetDeclared() =>
        new(TaiXiuClassicWire.Zone, TaiXiuClassicWire.Plugin, TaiXiuClassicWire.Bet, QueueClass.Ordered, Bets, RequiresLogin: true, bet,
            new ZoneStake(_ => options.GameId, (_, words) => wire.BetRefused(words)));

    private ZoneCommand SubscribeDeclared() =>
        new(TaiXiuClassicWire.Zone, TaiXiuClassicWire.Plugin, TaiXiuClassicWire.Subscribe, QueueClass.Foldable, Subscriptions, RequiresLogin: true, subscribe);

    private ZoneCommand SessionDetailDeclared() =>
        new(TaiXiuClassicWire.Zone, TaiXiuClassicWire.Plugin, TaiXiuClassicWire.SessionDetail, QueueClass.Ordered, Queries, RequiresLogin: true, sessionDetail);

    private ZoneCommand ChatDeclared() =>
        new(TaiXiuClassicWire.Zone, TaiXiuClassicWire.Plugin, TaiXiuClassicWire.Chat, QueueClass.Droppable, Chat, RequiresLogin: true, chat,
            Chat: new ZoneChat(_ => options.GameId, (_, words) => wire.Error(words)));
}
