using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Core.Identity;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.Dual;
using Platform.Protocol.Live;
using Platform.Protocol.TaiXiu.LiveBigSmall;

namespace Platform.GameHost.Games.TaiXiu.LiveBigSmall;

/// <summary>
/// Tài Xỉu Live's gen-B version (gid 2305) on the generation-B Live socket — [6, "MiniGame2", "taixiu_live_gateway_plugin", {cmd, …}],
/// served where the Dual zone is (docs/cong/go88/HOP-DONG-LIVE.md §1-§2, §7): the table (15000), joining and leaving it (15012, 15013,
/// 15001), a bet (15002), the chat (15008) and the jackpot's history (15011, empty before step L5). Every one needs the zone logged in.
/// Any other command of the game (15009, 15010, 15015-15018) is undeclared and so ignored, as any request no game serves.
/// </summary>
/// <remarks>
/// 🔴 Declared on the gen-B wire's table of zone requests (ZoneCommands.ForGenerationB) and nowhere else: never an <c>IDualGame</c> of
/// LiveGameCatalog, whose gateway only Sunwin's hosts serve (the lead of the portals, 2026-12-14; <see cref="TaiXiuLiveBigSmallNarrator"/>).
/// </remarks>
internal sealed class TaiXiuLiveBigSmallCommands(TaiXiuLiveBigSmallNarrator narrator, ILiveBetDesk desk, ILivestreamChat chat, TimeProvider time)
{
    /// <summary>
    /// Snapshots per socket: 5 at once, then one every 2 s. The page asks once the game opens, once a maintenance ends and once it regains its
    /// focus (TXLR:29-37 = T099/TXLiveRequestHandle.ts); over it the table comes all the same, at the zone's next turn.
    /// </summary>
    public static readonly RequestBudget Snapshots = new("taixiu-live-genb snapshots", 5, TimeSpan.FromSeconds(2));

    /// <summary>Bets per PLAYER, over every socket it holds on the host: each chip's sum is a 15002 (G T099/TXLiveController.ts:477-512).</summary>
    public static readonly RequestBudget Bets = new("taixiu-live-genb bets", 10, TimeSpan.FromMilliseconds(200), PerPlayer: true);

    /// <summary>Chat lines, per player: the room's own rule (LivestreamChat.LineBudget), so the zone's queue never holds more than the room takes.</summary>
    public static readonly RequestBudget Words = new("taixiu-live-genb words", 3, TimeSpan.FromSeconds(2), PerPlayer: true);

    /// <summary>The jackpot's history: the page asks at most every 500 ms (G T099/TXLiveController.ts:1416-1420).</summary>
    public static readonly RequestBudget Boards = new("taixiu-live-genb boards", 5, TimeSpan.FromSeconds(1));

    private const short GameId = TaiXiuLiveBigSmallNarrator.GameId;

    /// <summary>The largest amount the page can send whole: 2^53 − 1.</summary>
    private const long MostSafe = 9_007_199_254_740_991;

    public IReadOnlyList<ZoneCommand> Declared { get; } =
    [
        Command(TaiXiuLiveBigSmallWire.Subscribe, QueueClass.Foldable, Snapshots, new SubscribeCommand(narrator)),
        Command(TaiXiuLiveBigSmallWire.JoinRoom, QueueClass.Ordered, budget: null, new JoinCommand(narrator)),
        Command(TaiXiuLiveBigSmallWire.LeaveRoom, QueueClass.Ordered, budget: null, new LeaveCommand()),
        Command(TaiXiuLiveBigSmallWire.Unsubscribe, QueueClass.Ordered, budget: null, new LeaveCommand()),
        // A person the admin banned from the game is refused before the handler (gate G1), in the page's error (3000, with its words).
        Command(TaiXiuLiveBigSmallWire.Bet, QueueClass.Ordered, Bets, new BetCommand(narrator, desk, time),
            new ZoneStake(_ => GameId, (_, words) => TaiXiuLiveBigSmallFrames.Error(TaiXiuLiveBigSmallWire.Refused, words))),
        // Droppable: nothing waits for a chat line, and one lost under load leaves nothing hanging.
        Command(TaiXiuLiveBigSmallWire.Chat, QueueClass.Droppable, Words, new ChatCommand(chat)),
        Command(TaiXiuLiveBigSmallWire.JackpotHistory, QueueClass.Droppable, Boards, new JackpotHistoryCommand()),
    ];

    private static ZoneCommand Command(long cmd, QueueClass queue, RequestBudget? budget, IZoneCommandHandler handler, ZoneStake? stake = null) =>
        new(DualWire.Zone, TaiXiuLiveBigSmallWire.Plugin, cmd, queue, budget, RequiresLogin: true, handler, stake);

    private static Closing? RefuseWith(ZoneRequest request, long code, string words) => request.Reply(TaiXiuLiveBigSmallFrames.Error(code, words));

    /// <summary>
    /// SUBSCRIBLE 15000 — the table (G T099/TXLiveController.ts:842-905), read now, of what was told; the zone watches the game from now on,
    /// through the watcher it has if it joined (15012). Under maintenance, the maintenance snapshot. A table that cannot be read yet comes with
    /// a later turn of the zone.
    /// </summary>
    private sealed class SubscribeCommand(TaiXiuLiveBigSmallNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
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

            if (request.Watches!.IsWatching(TaiXiuLiveBigSmallWire.Plugin))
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

    /// <summary>JOIN_ROOM 15012 <c>{iM: true}</c>, sent before the first 15000 (G T099/TXLiveController.ts:328-330): the zone watches the game. No answer.</summary>
    private sealed class JoinCommand(TaiXiuLiveBigSmallNarrator narrator) : IZoneCommandHandler
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            narrator.WatcherOf(request.Session!.PlayerId, request.Session.DisplayName, request.Watches!);
            return Task.FromResult<Closing?>(null);
        }
    }

    /// <summary>LEAVE_ROOM 15013 and UNSUBSCRIBLE 15001 — the game closed (TXLR:38-43, 85-91): the zone stops watching. No answer.</summary>
    private sealed class LeaveCommand : IZoneCommandHandler
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            request.Watches!.Unwatch(TaiXiuLiveBigSmallWire.Plugin);
            return Task.FromResult<Closing?>(null);
        }
    }

    /// <summary>
    /// ADD_BETTING 15002 <c>{b, sid, aid: 1, eid}</c> (TXLR:44-53; G T099/TXLiveController.ts:477-512) — one sum on one gate, taken whole or not
    /// at all at the core's desk. Answered after the COMMIT with 15002, the player's own on its gates; refused with cmd 1 and nothing sent to the
    /// core when the game's switch is closed (the lead's question 6), when the bet is late by the server's clock or names another round than the
    /// one taking bets (3001, silent: the page's countdown says it). A bet nobody knows the fate of is not answered now: the narrator reads the
    /// database and tells the zone what it holds. The player's gold comes with the lobby's push (cmd 317) after the ledger moved it.
    /// </summary>
    private sealed class BetCommand(TaiXiuLiveBigSmallNarrator narrator, ILiveBetDesk desk, TimeProvider time) : IZoneCommandHandler, IZoneCommandRefusal
    {
        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            if (!FrameValues.TryInteger(request.Body["b"], out var amount) || amount is < 1 or > MostSafe
                || !FrameValues.TryInteger(request.Body["eid"], out var eid) || TaiXiuLiveBigSmallNarration.GateOf(eid) is not { } gate
                || !FrameValues.TryInteger(request.Body["sid"], out var sid))
            {
                // A request a right client cannot send: refused, silently.
                return RefuseWith(request, TaiXiuLiveBigSmallWire.BettingClosed, "");
            }

            // 🔴 The game's switch, the ONLY gate of it on a bet: the core's batch does not read it. Closed, or never read on this host: nothing sent.
            if (!narrator.Open)
            {
                return RefuseWith(request, LiveGenerationBWire.Maintenance, TaiXiuLiveBigSmallWords.Maintenance);
            }

            // Late by the server's clock, or a chip of another round than the one taking bets (the last one's, sent as it closed): nothing sent.
            if (desk.TableOf(GameId) is not { } view
                || !TaiXiuLiveBigSmallNarration.TakesBets(view.Table, time.GetUtcNow())
                || TaiXiuLiveBigSmallNarration.RoundOf(view.Table)!.SessionId != sid)
            {
                return RefuseWith(request, TaiXiuLiveBigSmallWire.BettingClosed, TaiXiuLiveBigSmallWords.BettingClosed);
            }

            var session = request.Session!;
            var answer = await desk.BetAsync(GameId, session.PlayerId, session.LoginId, [new LiveBetLine(gate, amount)], cancellationToken);
            if (answer.Banned is { } banned)
            {
                // Banned from this game by the admin (part B2, gate G5): its words, nothing sent.
                return RefuseWith(request, TaiXiuLiveBigSmallWire.Refused, banned);
            }

            if (answer.NoRound)
            {
                return RefuseWith(request, TaiXiuLiveBigSmallWire.BettingClosed, TaiXiuLiveBigSmallWords.BettingClosed);
            }

            if (answer.Placement.Answer is { } taken)
            {
                if (taken.Fate is LiveBetFate.Taken or LiveBetFate.AlreadyTaken)
                {
                    return request.Reply(TaiXiuLiveBigSmallFrames.Bet(TaiXiuLiveBigSmallNarration.HeldOf(taken.Stakes, desk.TableOf(GameId)?.Table)));
                }

                var (code, words) = TaiXiuLiveBigSmallWords.For(taken.Refusal ?? LiveBetRefusal.RoundClosed);
                return RefuseWith(request, code, words);
            }

            if (answer.Placement.MayBeTaken)
            {
                // Never "refused", never sent again: the database says what it holds (HUONG-DAN-VIET-GAME-LIVE.md §2.4).
                narrator.Owe(request.Watches, answer.RoundId!.Value);
                return null;
            }

            return RefuseWith(request, TaiXiuLiveBigSmallWire.Refused, TaiXiuLiveBigSmallWords.Busy);
        }

        /// <summary>Too fast over the budget; busy when the zone is not logged in.</summary>
        public Closing? Refuse(ZoneRequest request, Unserved why) =>
            RefuseWith(
                request, TaiXiuLiveBigSmallWire.Refused, why == Unserved.OverBudget ? TaiXiuLiveBigSmallWords.TooFast : TaiXiuLiveBigSmallWords.Busy);
    }

    /// <summary>
    /// CHAT 15008 <c>{mgs}</c> (TXLR:57-63): said in the game's room (the core's: kept, told to the room on every host, its writer's zone too —
    /// the page shows a line only when it comes back). Only from a zone that watches the game. Too many lines, and the writer's chat box says
    /// so in red; a line the room does not keep for its rules is dropped without a word.
    /// </summary>
    private sealed class ChatCommand(ILivestreamChat chat) : IZoneCommandHandler, IZoneCommandRefusal
    {
        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            if (!request.Watches!.IsWatching(TaiXiuLiveBigSmallWire.Plugin) || !FrameValues.TryText(request.Body["mgs"], out var written))
            {
                return null;
            }

            return await chat.SayAsync(GameId, request.Session!, written, cancellationToken) switch
            {
                LivestreamChatRefusal.TooFast => RedLine(request, TaiXiuLiveBigSmallWords.ChatSpam),
                LivestreamChatRefusal.Unavailable => RedLine(request, TaiXiuLiveBigSmallWords.Busy),
                // A chat ban (part B3): the red line, in the writer's box only, with the owner's words.
                LivestreamChatRefusal.Banned => RedLine(request, chat.BannedWords(GameId, request.Session!.PlayerId) ?? IdentityMessages.ChatBanned),
                // Kept (the room tells it), or a line the page's own box cannot send.
                _ => null,
            };
        }

        /// <summary>Too many lines: a red line, in the writer's box only.</summary>
        public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? RedLine(request, TaiXiuLiveBigSmallWords.ChatSpam) : null;

        private static Closing? RedLine(ZoneRequest request, string words) =>
            request.Reply(TaiXiuLiveBigSmallFrames.Chat(new TaiXiuLiveBigSmallChatLine(null, words, null, TaiXiuLiveBigSmallWire.SystemLine)));
    }

    /// <summary>FETCH_JACKPOT_HISTORY 15011 (TXLR:72-77): no pop before step L5 — the page says it has none. Always answered.</summary>
    private sealed class JackpotHistoryCommand : IZoneCommandHandler, IZoneCommandRefusal
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(request.Reply(TaiXiuLiveBigSmallFrames.JackpotHistory()));

        public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(TaiXiuLiveBigSmallFrames.JackpotHistory()) : null;
    }
}

/// <summary>
/// What Tài Xỉu Live's gen-B version runs on a host of the gen-B wire (registered from the dialect's services, SocketDialects.AddSimmsJson):
/// its chat room, its narrator (a hosted service the host starts and stops) and its commands. Never through LiveGameCatalog: see
/// <see cref="TaiXiuLiveBigSmallNarrator"/>.
/// </summary>
internal static class TaiXiuLiveBigSmallHosting
{
    /// <summary>
    /// The room's rules: the page's input box, 40 characters (T097/ChatController.ts:67, told again in 15000's <c>mLC</c>); no balance to
    /// chat — the page asks none (its sendChat checks only that the line is not empty) —; no longest word.
    /// </summary>
    public static readonly LivestreamChatRules ChatRules = new(LeastBalance: 0, MostLength: TaiXiuLiveBigSmallWire.MostChatLength);

    public static IServiceCollection AddTaiXiuLiveBigSmall(this IServiceCollection services)
    {
        // The switch's reads: the host's store, as every game that reads its switch registers it (the first registration stands).
        services.TryAddSingleton<IGameSwitches, GameSwitchStore>();
        return services
            // The game's room of the core's chat (live-core-3): its players' lines kept and told on every host of this wire.
            .AddSingleton(new LivestreamChatRoom(TaiXiuLiveBigSmallNarrator.GameId, C5RoomId: null, ChatRules))
            .AddSingleton<TaiXiuLiveBigSmallNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<TaiXiuLiveBigSmallNarrator>())
            .AddSingleton<TaiXiuLiveBigSmallCommands>();
    }
}
