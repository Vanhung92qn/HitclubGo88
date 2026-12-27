using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.Core.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Npgsql;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.Dual;
using Platform.Protocol.Live;

namespace Platform.GameHost.Games.Live.GenerationB;

/// <summary>
/// One gen-B Live game's commands on the generation-B Live socket — [6, "MiniGame2", plugin, {cmd, …}], served where the Dual zone is
/// (docs/cong/go88/HOP-DONG-LIVE.md §1-§3, §7): the table (its snapshot), joining and leaving it, a bet, the last round's bets again (where the
/// page sends it), the chat, a tip to the dealer, the jackpot's history and the room's players (where the page asks them). Every one needs
/// the zone logged in. Any other command of the game is undeclared and so ignored, as any request no game serves.
/// </summary>
/// <remarks>
/// 🔴 Declared on the gen-B wire's table of zone requests (ZoneCommands.ForGenerationB) and nowhere else: never an <c>IDualGame</c> of
/// LiveGameCatalog, whose gateway only Sunwin's hosts serve (<see cref="ILiveGenerationBGame"/>).
/// </remarks>
internal sealed class LiveGenerationBCommands<TGame>
    where TGame : class, ILiveGenerationBGame
{
    /// <summary>The largest amount the page can send whole: 2^53 − 1.</summary>
    private const long MostSafe = 9_007_199_254_740_991;

    public LiveGenerationBCommands(
        TGame game,
        LiveGenerationBNarrator<TGame> narrator,
        LiveGenerationBJackpot<TGame> jackpot,
        ILiveBetDesk desk,
        ILivestreamChat chat,
        TimeProvider time,
        ILogger<LiveGenerationBCommands<TGame>> logger)
    {
        ArgumentNullException.ThrowIfNull(game);
        var wire = game.Wire;
        Snapshots = new RequestBudget($"{game.Name} snapshots", 5, TimeSpan.FromSeconds(2));
        Bets = new RequestBudget($"{game.Name} bets", 10, TimeSpan.FromMilliseconds(200), PerPlayer: true);
        Words = new RequestBudget($"{game.Name} words", 3, TimeSpan.FromSeconds(2), PerPlayer: true);
        Tips = new RequestBudget($"{game.Name} tips", 3, TimeSpan.FromSeconds(2), PerPlayer: true);
        Boards = new RequestBudget($"{game.Name} boards", 5, TimeSpan.FromSeconds(1));

        // A person the admin banned from the game is refused before the handler (gate G1), in the page's error (3000, with its words).
        var stake = new ZoneStake(_ => game.GameId, (_, words) => wire.Refusal(LiveGenerationBWire.Refused, words));
        var bets = new BetPlacing(game, narrator, desk, time);
        List<ZoneCommand> declared =
        [
            Command(game, wire.SubscribeCommand, QueueClass.Foldable, Snapshots, new SubscribeCommand(narrator)),
            Command(game, wire.JoinRoomCommand, QueueClass.Ordered, budget: null, new JoinCommand(narrator)),
            Command(game, wire.LeaveRoomCommand, QueueClass.Ordered, budget: null, new LeaveCommand(game)),
            Command(game, wire.UnsubscribeCommand, QueueClass.Ordered, budget: null, new LeaveCommand(game)),
            Command(game, wire.BetCommand, QueueClass.Ordered, Bets, new BetCommand(bets), stake),
            // Droppable: nothing waits for a chat line, and one lost under load leaves nothing hanging.
            Command(game, wire.ChatCommand, QueueClass.Droppable, Words, new ChatCommand(game, chat)),
            Command(game, wire.TipCommand, QueueClass.Ordered, Tips, new TipCommand(game, narrator, desk), stake),
            Command(game, wire.JackpotHistoryCommand, QueueClass.Droppable, Boards, new JackpotHistoryCommand(narrator, jackpot, logger)),
        ];

        if (wire.RebetCommand is { } rebet)
        {
            // The same budget as a chip: one rebet is one request, as one chip is.
            declared.Add(Command(game, rebet, QueueClass.Ordered, Bets, new RebetCommand(bets), stake));
        }

        if (wire.PlayerListCommand is { } players)
        {
            declared.Add(Command(game, players, QueueClass.Droppable, Boards, new PlayerListCommand(game, narrator)));
        }

        Declared = declared;
        LobbyFollower = narrator;
    }

    /// <summary>
    /// Snapshots per socket: 5 at once, then one every 2 s. The pages ask once the game opens, once a maintenance ends and once they regain
    /// their focus (G T099/TXLiveRequestHandle.ts:29-37; T774/XDLiveWSRequestHandler.ts:34-42); over it the table comes all the same, at the
    /// zone's next turn.
    /// </summary>
    public RequestBudget Snapshots { get; }

    /// <summary>
    /// Bets per PLAYER, over every socket it holds on the host: each chip's sum is a bet (G T099/TXLiveController.ts:477-512), a rebet one
    /// request (T774/XDLiveController.ts:1135-1161).
    /// </summary>
    public RequestBudget Bets { get; }

    /// <summary>Chat lines, per player: the room's own rule (LivestreamChat.LineBudget), so the zone's queue never holds more than the room takes.</summary>
    public RequestBudget Words { get; }

    /// <summary>
    /// Tips, per PLAYER: each click of a gift is one tip (T640/ItemTipDealer.ts:78-79 → TabTipDealerControler.ts:82-84), the page waits for
    /// nothing between two; 3 at once, then one every 2 s, as Tài Xỉu Live's on Sunwin.
    /// </summary>
    public RequestBudget Tips { get; }

    /// <summary>The jackpot's history and the room's players: the pages ask at most every 500 ms (G T099/TXLiveController.ts:1416-1420).</summary>
    public RequestBudget Boards { get; }

    public IReadOnlyList<ZoneCommand> Declared { get; }

    /// <summary>
    /// The game's icon in the lobby of the MINIGAME socket (10003 / 10004, docs/cong/go88/HOP-DONG-LIVE.md §4): one of the followers of the
    /// lobby's 10001 and 10002, which the host declares (ZoneCommands.ForGenerationB) — the narrator, which tells it.
    /// </summary>
    public ILobbyFollower LobbyFollower { get; }

    private static ZoneCommand Command(TGame game, long cmd, QueueClass queue, RequestBudget? budget, IZoneCommandHandler handler, ZoneStake? stake = null) =>
        new(DualWire.Zone, game.Wire.Plugin, cmd, queue, budget, RequiresLogin: true, handler, stake);

    private static Closing? RefuseWith(TGame game, ZoneRequest request, long code, string words) => request.Reply(game.Wire.Refusal(code, words));

    /// <summary>
    /// SUBSCRIBLE — the table (G T099/TXLiveController.ts:842-905; T774/XDLiveController.ts:677-721), read now, of what was told; the zone
    /// watches the game from now on, through the watcher it has if it joined. Under maintenance, the maintenance snapshot. A table that cannot be
    /// read yet comes with a later turn of the zone.
    /// </summary>
    private sealed class SubscribeCommand(LiveGenerationBNarrator<TGame> narrator) : IZoneCommandHandler, IZoneCommandRefusal
    {
        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            var session = request.Session!;
            var table = await narrator.WatcherOf(session.PlayerId, session.DisplayName, request.Watches!).AnswerAsync(request.Codec, cancellationToken);
            return table.Length == 0 ? null : request.Connection.Enqueue(table);
        }

        /// <summary>Over the budget: the table all the same, at the zone's next turn. Not logged in: nothing — it asks again once it is.</summary>
        public Closing? Refuse(ZoneRequest request, Unserved why)
        {
            if (why != Unserved.OverBudget)
            {
                return null;
            }

            if (request.Watches!.IsWatching(narrator.Plugin))
            {
                narrator.Refresh(request.Watches);
            }
            else
            {
                narrator.RetryTable(narrator.Watch(request.Session!.PlayerId, request.Session.DisplayName, request.Watches));
            }

            return null;
        }
    }

    /// <summary>JOIN_ROOM <c>{iM: true}</c>, sent before the first snapshot (G T099/TXLiveController.ts:328-330): the zone watches the game. No answer.</summary>
    private sealed class JoinCommand(LiveGenerationBNarrator<TGame> narrator) : IZoneCommandHandler
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            narrator.WatcherOf(request.Session!.PlayerId, request.Session.DisplayName, request.Watches!);
            return Task.FromResult<Closing?>(null);
        }
    }

    /// <summary>LEAVE_ROOM and UNSUBSCRIBLE — the game closed (TXLR:38-43, 85-91; XDLWS:43-48, 80-86): the zone stops watching. No answer.</summary>
    private sealed class LeaveCommand(TGame game) : IZoneCommandHandler
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            request.Watches!.Unwatch(game.Wire.Plugin);
            return Task.FromResult<Closing?>(null);
        }
    }

    /// <summary>ADD_BETTING <c>{b, sid, aid: 1, eid}</c> (TXLR:44-53; XDLWS:24-33): one sum on one gate (<see cref="BetPlacing"/>).</summary>
    private sealed class BetCommand(BetPlacing bets) : IZoneCommandHandler, IZoneCommandRefusal
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            if (!FrameValues.TryInteger(request.Body["b"], out var amount) || amount is < 1 or > MostSafe
                || !FrameValues.TryInteger(request.Body["eid"], out var eid) || bets.Game.GateOf(eid) is not { } gate
                || !FrameValues.TryInteger(request.Body["sid"], out var sid))
            {
                // A request a right client cannot send: refused, silently.
                return Task.FromResult(bets.Silent(request));
            }

            return bets.PlaceAsync(request, sid, [new LiveBetLine(gate, amount)], cancellationToken);
        }

        public Closing? Refuse(ZoneRequest request, Unserved why) => bets.Refuse(request, why);
    }

    /// <summary>
    /// REBET <c>{b: [{eid, v}], sid}</c> (XDLWS:59-66; T774/XDLiveController.ts:1135-1161): the last round's bets again, or twice them — one
    /// request, taken whole or not at all (<see cref="BetPlacing"/>), answered as a bet (the page has no handler of its own for it). Each
    /// <c>v</c> in [1, 2^53 − 1], each <c>eid</c> a gate of the game and once only, their sum within 2^53 − 1 (checked): anything else is a
    /// request a right client cannot send — the page sends one line per gate it held —, refused silently with nothing sent to the core (the lead
    /// of the portals, 2026-12-14: the core would merge two lines of one gate, so a line twice is refused here).
    /// </summary>
    private sealed class RebetCommand(BetPlacing bets) : IZoneCommandHandler, IZoneCommandRefusal
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            if (!FrameValues.TryInteger(request.Body["sid"], out var sid) || LinesOf(bets.Game, request.Body["b"]) is not { } lines)
            {
                return Task.FromResult(bets.Silent(request));
            }

            return bets.PlaceAsync(request, sid, lines, cancellationToken);
        }

        public Closing? Refuse(ZoneRequest request, Unserved why) => bets.Refuse(request, why);

        /// <summary>The request's lines, or null for any the page cannot send.</summary>
        internal static List<LiveBetLine>? LinesOf(ILiveGenerationBGame game, JsonNode? node)
        {
            if (node is not JsonArray { Count: > 0 } items || items.Count > game.Gates.Count)
            {
                return null;
            }

            var lines = new List<LiveBetLine>(items.Count);
            long total = 0;
            foreach (var item in items)
            {
                if (item is not JsonObject line
                    || !FrameValues.TryInteger(line["eid"], out var eid) || game.GateOf(eid) is not { } gate
                    || !FrameValues.TryInteger(line["v"], out var amount) || amount is < 1 or > MostSafe
                    || lines.Exists(taken => taken.Gate == gate))
                {
                    return null;
                }

                try
                {
                    total = checked(total + amount);
                }
                catch (OverflowException)
                {
                    return null;
                }

                if (total > MostSafe)
                {
                    return null;
                }

                lines.Add(new LiveBetLine(gate, amount));
            }

            return lines;
        }
    }

    /// <summary>
    /// A bet's way to the core's desk, a chip's or a rebet's: answered after the COMMIT with the player's own on its gates (the bet frame);
    /// refused with cmd 1 and nothing sent to the core when the game's switch is closed (the lead's question 6), when the bet is late by the
    /// server's clock or names another round than the one taking bets (3001, silent: the page's countdown says it). A bet nobody knows the fate of
    /// is not answered now: the narrator reads the database and tells the zone what it holds. The player's gold comes with the lobby's push
    /// (cmd 317) after the ledger moved it.
    /// </summary>
    private sealed class BetPlacing(TGame game, LiveGenerationBNarrator<TGame> narrator, ILiveBetDesk desk, TimeProvider time)
    {
        public TGame Game => game;

        public Closing? Silent(ZoneRequest request) => RefuseWith(game, request, LiveGenerationBWire.BettingClosed, "");

        public async Task<Closing?> PlaceAsync(ZoneRequest request, long sid, IReadOnlyList<LiveBetLine> lines, CancellationToken cancellationToken)
        {
            // 🔴 The game's switch, the ONLY gate of it on a bet: the core's batch does not read it. Closed, or never read on this host: nothing sent.
            if (!narrator.Open)
            {
                return RefuseWith(game, request, LiveGenerationBWire.Maintenance, game.MaintenanceWords);
            }

            // Late by the server's clock, or a chip of another round than the one taking bets (the last one's, sent as it closed): nothing sent.
            if (desk.TableOf(game.GameId) is not { } view
                || !LiveGenerationBNarration.TakesBets(view.Table, time.GetUtcNow())
                || LiveGenerationBNarration.RoundOf(view.Table)!.SessionId != sid)
            {
                return RefuseWith(game, request, LiveGenerationBWire.BettingClosed, LiveGenerationBWords.BettingClosed);
            }

            var session = request.Session!;
            var answer = await desk.BetAsync(game.GameId, session.PlayerId, session.LoginId, lines, cancellationToken);
            if (answer.Banned is { } banned)
            {
                // Banned from this game by the admin (part B2, gate G5): its words, nothing sent.
                return RefuseWith(game, request, LiveGenerationBWire.Refused, banned);
            }

            if (answer.NoRound)
            {
                return RefuseWith(game, request, LiveGenerationBWire.BettingClosed, LiveGenerationBWords.BettingClosed);
            }

            if (answer.Placement.Answer is { } taken)
            {
                if (taken.Fate is LiveBetFate.Taken or LiveBetFate.AlreadyTaken)
                {
                    return request.Reply(game.Wire.Bet(LiveGenerationBNarration.HeldOf(
                        game, taken.Stakes, desk.TableOf(game.GameId) is { } shown ? narrator.Shown(shown.Table) : null)));
                }

                var (code, words) = game.Refusal(taken.Refusal ?? LiveBetRefusal.RoundClosed);
                return RefuseWith(game, request, code, words);
            }

            if (answer.Placement.MayBeTaken)
            {
                // Never "refused", never sent again: the database says what it holds (HUONG-DAN-VIET-GAME-LIVE.md §2.4).
                narrator.Owe(request.Watches, answer.RoundId!.Value);
                return null;
            }

            return RefuseWith(game, request, LiveGenerationBWire.Refused, LiveGenerationBWords.Busy);
        }

        /// <summary>Too fast over the budget; busy when the zone is not logged in.</summary>
        public Closing? Refuse(ZoneRequest request, Unserved why) =>
            RefuseWith(game, request, LiveGenerationBWire.Refused, why == Unserved.OverBudget ? LiveGenerationBWords.TooFast : LiveGenerationBWords.Busy);
    }

    /// <summary>
    /// CHAT <c>{mgs}</c> (TXLR:57-63; XDLWS:52-58): said in the game's room (the core's: kept, told to the room on every host, its writer's zone
    /// too — the page shows a line only when it comes back). Only from a zone that watches the game. Too many lines, and the writer's chat box
    /// says so in red; a line the room does not keep for its rules is dropped without a word.
    /// </summary>
    private sealed class ChatCommand(TGame game, ILivestreamChat chat) : IZoneCommandHandler, IZoneCommandRefusal
    {
        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            if (!request.Watches!.IsWatching(game.Wire.Plugin) || !FrameValues.TryText(request.Body["mgs"], out var written))
            {
                return null;
            }

            return await chat.SayAsync(game.GameId, request.Session!, written, cancellationToken) switch
            {
                LivestreamChatRefusal.TooFast => RedLine(request, LiveGenerationBWords.ChatSpam),
                LivestreamChatRefusal.Unavailable => RedLine(request, LiveGenerationBWords.Busy),
                // A chat ban (part B3): the red line, in the writer's box only, with the owner's words.
                LivestreamChatRefusal.Banned => RedLine(request, chat.BannedWords(game.GameId, request.Session!.PlayerId) ?? IdentityMessages.ChatBanned),
                // Kept (the room tells it), or a line the page's own box cannot send.
                _ => null,
            };
        }

        /// <summary>Too many lines: a red line, in the writer's box only.</summary>
        public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? RedLine(request, LiveGenerationBWords.ChatSpam) : null;

        private Closing? RedLine(ZoneRequest request, string words) =>
            request.Reply(game.Wire.Chat(new LiveGenerationBChatLine(null, words, null, LiveGenerationBWire.SystemLine)));
    }

    /// <summary>
    /// TIP_DEALER <c>{eIds: [{eId, q: 1}], sid, aid, dN, dI}</c> (TXLR:114-127; XDLWS:101-114): one gift of the tab, its price in real coins
    /// from the player's main account to the house, at the core's desk (live-core-3: one ledger transaction, its tip line in it). The gift is
    /// the request's alone — one item, a gift the tab shows (<see cref="LiveGenerationBGifts"/>), <c>q</c> 1 —, anything else a request a right
    /// client cannot send, refused with nothing sent; the dealer is the table's (the core's): the page's <c>sid</c>, <c>dN</c> and <c>dI</c> are
    /// not read, and a tip is taken whatever the round's phase (the lead of the portals, 2026-12-15).
    /// </summary>
    /// <remarks>
    /// The page reads no answer to it (G T099/TXLiveController.ts:1069-1070; T774/XDLiveController.ts:776-777). Taken: nothing here — the room's
    /// tip line (<see cref="LiveGenerationBWire.TipLine"/>) tells it to every zone watching, the tipper's too, and the gold comes with the
    /// lobby's push (cmd 317) once the ledger moved it. Refused: cmd 1, <see cref="LiveGenerationBWire.Refused"/>, with its words. 🔴 A tip
    /// nobody knows the fate of is answered with nothing — never "refused", never sent again: the balance and the room tell what it was.
    /// </remarks>
    private sealed class TipCommand(TGame game, LiveGenerationBNarrator<TGame> narrator, ILiveBetDesk desk) : IZoneCommandHandler, IZoneCommandRefusal
    {
        /// <summary>The page's own words for a balance below the gift (T640/TabTipDealerControler.ts:21), when the server finds it so.</summary>
        internal const string NotEnoughMoney = "Bạn không đủ tiền để tip";

        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            if (GiftOf(request.Body["eIds"]) is not { } gift)
            {
                return null;
            }

            // The game's switch, read here as on a bet: closed, or never read on this host, nothing sent (the store reads it again in its
            // transaction).
            if (!narrator.Open)
            {
                return RefuseWith(game, request, LiveGenerationBWire.Refused, game.MaintenanceWords);
            }

            var answer = await desk.TipAsync(game.GameId, request.Session!, gift.Price, cancellationToken);
            if (answer.Banned is { } banned)
            {
                return RefuseWith(game, request, LiveGenerationBWire.Refused, banned);
            }

            return answer.Fate switch
            {
                LiveTipFate.Refused => answer.Refusal switch
                {
                    LiveTipRefusal.InsufficientFunds => RefuseWith(game, request, LiveGenerationBWire.Refused, NotEnoughMoney),
                    LiveTipRefusal.SessionEnded => RefuseWith(game, request, LiveGenerationBWire.Refused, LiveGenerationBWords.SessionEnded),
                    LiveTipRefusal.GameClosed => RefuseWith(game, request, LiveGenerationBWire.Refused, game.MaintenanceWords),
                    // Malformed: an amount no gift has, which the catalog never gives.
                    _ => null,
                },
                LiveTipFate.Busy => RefuseWith(game, request, LiveGenerationBWire.Refused, LiveGenerationBWords.Busy),
                // Taken: the room's line and the lobby's push tell it. Unknown: nothing, as above.
                _ => null,
            };
        }

        /// <summary>Too fast over the budget; busy when the zone is not logged in.</summary>
        public Closing? Refuse(ZoneRequest request, Unserved why) =>
            RefuseWith(game, request, LiveGenerationBWire.Refused, why == Unserved.OverBudget ? LiveGenerationBWords.TooFast : LiveGenerationBWords.Busy);

        /// <summary>The gift of <c>eIds</c>: one item, <c>{eId, q: 1}</c>, a gift of the tab; null for anything else.</summary>
        internal static LiveGenerationBGift? GiftOf(JsonNode? node) =>
            node is JsonArray { Count: 1 } items
            && items[0] is JsonObject item
            && FrameValues.TryInteger(item["eId"], out var id)
            && FrameValues.TryInteger(item["q"], out var quantity) && quantity == 1
                ? LiveGenerationBGifts.ById(id)
                : null;
    }

    /// <summary>
    /// FETCH_JACKPOT_HISTORY (TXLR:72-77; XDLWS:67-72): the newest pops, but one of a round whose result is not told yet; none, the page says
    /// it has none. Always answered — with none over the budget or when they cannot be read: the page asks again when it is opened again.
    /// </summary>
    private sealed class JackpotHistoryCommand(LiveGenerationBNarrator<TGame> narrator, LiveGenerationBJackpot<TGame> jackpot, ILogger logger)
        : IZoneCommandHandler, IZoneCommandRefusal
    {
        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            IReadOnlyList<LiveGenerationBPop> pops = [];
            try
            {
                pops = await jackpot.HistoryAsync(narrator.UntoldSession, cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested && DatabaseWork.IsTransient(ex))
            {
                LiveGenerationBLog.JackpotUnread(logger, null, narrator.Game.Name, "history", DatabaseWork.Describe(ex), 0);
            }

            return request.Reply(narrator.Game.Wire.JackpotHistory(pops));
        }

        public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(narrator.Game.Wire.JackpotHistory([])) : null;
    }

    /// <summary>
    /// GET_LIST_PLAYERS (XDLWS:95-100; T774/XDLiveController.ts:772-775, 1784): the players watching the game on this host, each once — the
    /// page says there is nobody else when it gets one. Over the budget, nothing: the page asks again when its list is opened again.
    /// </summary>
    private sealed class PlayerListCommand(TGame game, LiveGenerationBNarrator<TGame> narrator) : IZoneCommandHandler
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(game.Wire.Players(narrator.Players()) is { } frame ? request.Reply(frame) : null);
    }
}

/// <summary>
/// What a gen-B Live game runs on a host of the gen-B wire (registered from the dialect's services, SocketDialects.AddSimmsJson): its chat
/// room, its narrator (a hosted service the host starts and stops), its virtual table with its guests' chat, its jackpot, and its commands. Never through LiveGameCatalog (<see cref="ILiveGenerationBGame"/>).
/// </summary>
internal static class LiveGenerationBHosting
{
    /// <summary>
    /// The rooms' rules: the pages' input box, 40 characters (T097/ChatController.ts:67; T774/ChatXDLiveController.ts:63, told again in the
    /// snapshot's <c>mLC</c>); no balance to chat — the pages ask none (their sendChat checks only that the line is not empty) —; no longest word.
    /// </summary>
    public static readonly LivestreamChatRules ChatRules = new(LeastBalance: 0, MostLength: LiveGenerationBWire.MostChatLength);

    public static IServiceCollection AddLiveGenerationB<TGame>(this IServiceCollection services)
        where TGame : class, ILiveGenerationBGame, new()
    {
        // The switch's reads: the host's store, as every game that reads its switch registers it (the first registration stands).
        services.TryAddSingleton<IGameSwitches, GameSwitchStore>();
        services.AddCrowdTimeline();
        services.TryAddSingleton(provider => new JackpotStore(provider.GetRequiredService<NpgsqlDataSource>()));
        services.TryAddSingleton<LiveSourceJackpotStore>();
        // The crowd's names, read once for every game of this wire whose virtual table is on.
        services.AddHostedService<LiveGenerationBCrowd>();
        var game = new TGame();
        return services
            .AddSingleton(game)
            // The game's room of the core's chat (live-core-3): its players' lines kept and told on every host of this wire.
            .AddSingleton(new LivestreamChatRoom(game.GameId, C5RoomId: null, ChatRules))
            .AddSingleton<LiveGenerationBGuests<TGame>>()
            .AddSingleton<ILiveGenerationBGuestTable>(provider => provider.GetRequiredService<LiveGenerationBGuests<TGame>>())
            .AddHostedService<LiveGenerationBGuestChatter<TGame>>()
            .AddSingleton<LiveGenerationBJackpot<TGame>>()
            // What the round driver decides the game's jackpot with (LiveRoundDrivers).
            .AddSingleton<ILivePortalJackpot>(provider => provider.GetRequiredService<LiveGenerationBJackpot<TGame>>())
            .AddSingleton<LiveGenerationBNarrator<TGame>>()
            .AddSingleton<ILiveGenerationBLobbyRow>(provider => provider.GetRequiredService<LiveGenerationBNarrator<TGame>>())
            // A type of its own per game: the host starts each narrator (hosted services are told apart by their type).
            .AddHostedService(provider => provider.GetRequiredService<LiveGenerationBNarrator<TGame>>())
            .AddSingleton<LiveGenerationBCommands<TGame>>();
    }
}
