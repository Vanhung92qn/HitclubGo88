using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Core.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.TaiXiu.Live;
using Platform.Protocol.TaiXiu.Live;

namespace Platform.GameHost.Games.TaiXiu.Live;

/// <summary>
/// Tài Xỉu Live on the core's Sunwin shell (docs/THIET-KE-TAI-XIU-LIVE.md §4): gid 305, plugin <c>TaiXiuLivestreamPlugin</c> of zone
/// <c>Livestream</c>, served where the Dual zone is; its requests <c>[6,"Livestream","TaiXiuLivestreamPlugin",{cmd,…}]</c>
/// (TaiXiuLiveStreamNetwordHandler.ts:61-254). Every one needs the zone logged in: the client sends them once it is (TXC:657-659).
/// </summary>
internal sealed class TaiXiuLiveGame(TaiXiuLiveNarrator narrator, ILiveBetDesk desk, DatabaseWork database, BalanceReader balances, TimeProvider time) : IDualGame
{
    /// <summary>Joins (1950) per socket: 3 at once, then one every 2 s. Over it the table still comes: the client's overlay waits for it.</summary>
    public static readonly RequestBudget Subscriptions = new("taixiu-live subscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>Bets per PLAYER, over every socket it holds on the host: each chip clicked is a 1952 (TXC:1076-1078).</summary>
    public static readonly RequestBudget Bets = new("taixiu-live bets", 10, TimeSpan.FromMilliseconds(200), PerPlayer: true);

    /// <summary>The history and the analytics, per player: each is a read.</summary>
    public static readonly RequestBudget Queries = new("taixiu-live queries", 5, TimeSpan.FromMilliseconds(250), PerPlayer: true);

    /// <summary>The boards and the jackpot history.</summary>
    public static readonly RequestBudget Boards = new("taixiu-live boards", 5, TimeSpan.FromSeconds(1));

    /// <summary>Chat lines and tips, per player.</summary>
    public static readonly RequestBudget Words = new("taixiu-live words", 3, TimeSpan.FromSeconds(2), PerPlayer: true);

    public long GameId => TaiXiuLiveWire.GameId;

    public IReadOnlyList<string> Plugins { get; } = [TaiXiuLiveWire.Plugin];

    public IReadOnlyList<DualCommand> Commands { get; } =
    [
        new(TaiXiuLiveWire.Plugin, TaiXiuLiveWire.SubscribeInfo, QueueClass.Ordered, Subscriptions, RequiresLogin: true, new SubscribeCommand(narrator)),
        new(TaiXiuLiveWire.Plugin, TaiXiuLiveWire.UnsubscribeInfo, QueueClass.Ordered, Budget: null, RequiresLogin: true, new UnsubscribeCommand()),
        new(TaiXiuLiveWire.Plugin, TaiXiuLiveWire.Bet, QueueClass.Ordered, Bets, RequiresLogin: true, new BetCommand(narrator, desk, balances, time, multi: false)),
        new(TaiXiuLiveWire.Plugin, TaiXiuLiveWire.BetMulti, QueueClass.Ordered, Bets, RequiresLogin: true, new BetCommand(narrator, desk, balances, time, multi: true)),
        new(TaiXiuLiveWire.Plugin, TaiXiuLiveWire.GetBetHistory, QueueClass.Ordered, Queries, RequiresLogin: true, new BetHistoryCommand(desk, database)),
        new(TaiXiuLiveWire.Plugin, TaiXiuLiveWire.SessionAnalytic, QueueClass.Ordered, Queries, RequiresLogin: true, new AnalyticsCommand(narrator)),
        new(TaiXiuLiveWire.Plugin, TaiXiuLiveWire.FetchTop, QueueClass.Ordered, Boards, RequiresLogin: true, new TopCommand()),
        new(TaiXiuLiveWire.Plugin, TaiXiuLiveWire.FetchJackpotHistory, QueueClass.Ordered, Boards, RequiresLogin: true, new JackpotHistoryCommand()),
        new(TaiXiuLiveWire.Plugin, TaiXiuLiveWire.SendTip, QueueClass.Ordered, Words, RequiresLogin: true, new TipCommand()),
        // Droppable: nothing waits for a chat line, and one lost under load leaves nothing hanging.
        new(TaiXiuLiveWire.Plugin, TaiXiuLiveWire.Chat, QueueClass.Droppable, Words, RequiresLogin: true, new ChatCommand(narrator)),
        new(TaiXiuLiveWire.Plugin, TaiXiuLiveWire.FetchChatHistory, QueueClass.Droppable, Boards, RequiresLogin: true, new ChatHistoryCommand(narrator)),
    ];

    /// <summary>
    /// SUBSCRIBE_INFO 1950 — into the table (TXN:61-66): answered with the table (TXC:663-667 takes the overlay down and draws it); the zone
    /// watches the game from now on. A table that cannot be read yet comes with a later turn of the zone.
    /// </summary>
    private sealed class SubscribeCommand(TaiXiuLiveNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
    {
        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            var session = request.Session!;
            var watcher = narrator.Watch(session.PlayerId, session.DisplayName, request.Watches!);
            var table = await watcher.AnswerAsync(request.Codec, cancellationToken);
            return table.Length == 0 ? null : request.Connection.Enqueue(table);
        }

        /// <summary>Over the budget: the table all the same, at the zone's next turn. Not logged in: nothing — it joins again once it is.</summary>
        public Closing? Refuse(ZoneRequest request, Unserved why)
        {
            if (why != Unserved.OverBudget)
            {
                return null;
            }

            if (request.Watches!.IsWatching(TaiXiuLiveWire.Plugin))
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

    /// <summary>UNSUBSCRIBE_INFO 1951 — the game closed (TXC:1015-1019): the zone stops watching. No answer (TXC:668).</summary>
    private sealed class UnsubscribeCommand : IZoneCommandHandler
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            request.Watches!.Unwatch(TaiXiuLiveWire.Plugin);
            return Task.FromResult<Closing?>(null);
        }
    }

    /// <summary>
    /// BET 1952 <c>{b, eid, sid}</c> (TXN:210-220) and BET_MULTI 1953 <c>{bs: [{b, eid}], sid}</c> (TXN:234-243) — one chip on one gate, or
    /// the last round's bets again ×1 or ×2, taken whole or not at all at the core's desk (§4.6). Answered after the COMMIT with 1952 — the
    /// client's 1953 handler is empty (TXC:660) — or a toast; a bet nobody knows the fate of is not answered now: the narrator reads the
    /// database and tells the zone what it holds.
    /// </summary>
    private sealed class BetCommand(TaiXiuLiveNarrator narrator, ILiveBetDesk desk, BalanceReader balances, TimeProvider time, bool multi)
        : IZoneCommandHandler, IZoneCommandRefusal
    {
        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            if (!TryRead(request.Body, multi, out var lines) || !FrameValues.TryInteger(request.Body["sid"], out var sid))
            {
                return request.Reply(TaiXiuLiveFrames.Error(TaiXiuLiveWire.QuietRefusal));
            }

            if (desk.TableOf((short)TaiXiuLiveWire.GameId) is not { } view
                || !TaiXiuLiveNarration.TakesBets(view.Table, time.GetUtcNow())
                || TaiXiuLiveNarration.RoundOf(view.Table)!.SessionId != sid)
            {
                return request.Reply(TaiXiuLiveFrames.Error(TaiXiuLiveWords.BettingClosed));
            }

            var session = request.Session!;
            var answer = await desk.BetAsync((short)TaiXiuLiveWire.GameId, session.PlayerId, session.LoginId, lines, cancellationToken);
            if (answer.NoRound)
            {
                return request.Reply(TaiXiuLiveFrames.Error(TaiXiuLiveWords.BettingClosed));
            }

            if (answer.Placement.Answer is { } taken)
            {
                if (taken.Fate is LiveBetFate.Taken or LiveBetFate.AlreadyTaken)
                {
                    var gold = taken.Balance ?? (await balances.AskAsync(session.PlayerId, cancellationToken)).Gold;
                    return request.Reply(TaiXiuLiveFrames.Bet(TaiXiuLiveNarration.Held(taken.Stakes), gold));
                }

                return request.Reply(TaiXiuLiveFrames.Error(TaiXiuLiveWords.For(taken.Refusal ?? LiveBetRefusal.RoundClosed)));
            }

            if (answer.Placement.MayBeTaken)
            {
                // Never "refused", never sent again: the database says what it holds (HUONG-DAN-VIET-GAME-LIVE.md §2.4).
                narrator.Owe(request.Watches, answer.RoundId!.Value);
                return null;
            }

            return request.Reply(TaiXiuLiveFrames.Error(TaiXiuLiveWords.Busy));
        }

        /// <summary>Too fast over the budget; busy when the zone is not logged in.</summary>
        public Closing? Refuse(ZoneRequest request, Unserved why) =>
            request.Reply(TaiXiuLiveFrames.Error(why == Unserved.OverBudget ? TaiXiuLiveWords.TooFast : TaiXiuLiveWords.Busy));

        /// <summary>
        /// A 1952's one line, or a 1953's <c>bs</c> of one to four lines: each a whole positive amount within the JavaScript-safe range on a
        /// gate the client names (BIG, SMALL, EVEN, ODD). Anything else is a request a right client cannot send.
        /// </summary>
        private static bool TryRead(JsonObject body, bool multi, out IReadOnlyList<LiveBetLine> lines)
        {
            lines = [];
            if (!multi)
            {
                if (!TryLine(body, out var line))
                {
                    return false;
                }

                lines = [line];
                return true;
            }

            if (body["bs"] is not JsonArray list || list.Count is < 1 or > 4)
            {
                return false;
            }

            var read = new List<LiveBetLine>(list.Count);
            foreach (var item in list)
            {
                if (item is not JsonObject entry || !TryLine(entry, out var line))
                {
                    return false;
                }

                read.Add(line);
            }

            lines = read;
            return true;
        }

        private static bool TryLine(JsonObject entry, out LiveBetLine line)
        {
            line = default;
            if (!FrameValues.TryInteger(entry["b"], out var amount) || amount is < 1 or > 9_007_199_254_740_991
                || !FrameValues.TryText(entry["eid"], out var eid) || TaiXiuLiveWire.GateOf(eid) is not { } gate)
            {
                return false;
            }

            line = new LiveBetLine(gate, amount);
            return true;
        }
    }

    /// <summary>
    /// GET_BET_HISTORY 1954 <c>{limit, skip}</c> (TaiXiuLiveStreamBetHistoryView.ts:68-75): the player's ended rounds, newest first, at the
    /// core's desk. Always answered: the popup's overlay waits for it — empty when the database fails.
    /// </summary>
    private sealed class BetHistoryCommand(ILiveBetDesk desk, DatabaseWork database) : IZoneCommandHandler, IZoneCommandRefusal
    {
        /// <summary>How far back a page may start: past it, an empty page.</summary>
        public const int MostSkip = 10_000;

        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            var limit = FrameValues.TryInteger(request.Body["limit"], out var asked) ? (int)Math.Clamp(asked, 1, LiveBetStore.MostPlayerRoundsPerPage) : 4;
            var skip = FrameValues.TryInteger(request.Body["skip"], out var from) ? (int)Math.Clamp(from, 0, MostSkip) : 0;
            LivePlayerRounds page;
            try
            {
                page = await database.BoundedAsync(
                    token => desk.ReadPlayerRoundsAsync((short)TaiXiuLiveWire.GameId, request.Session!.PlayerId, skip, limit, inPlayToo: false, token),
                    cancellationToken);
            }
            catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
            {
                return request.Reply(TaiXiuLiveFrames.BetHistory([], 0));
            }

            return request.Reply(TaiXiuLiveFrames.BetHistory([.. page.Rounds.Select(TaiXiuLiveNarration.HistoryItemOf)], page.Count));
        }

        public Closing? Refuse(ZoneRequest request, Unserved why) => request.Reply(TaiXiuLiveFrames.BetHistory([], 0));
    }

    /// <summary>
    /// SESSION_ANALYTIC 1965 <c>{sid}</c> (TXN:201-208): the round's head and dice from the results the table holds, its lists empty
    /// (Q-TXL9 = A); a round not held goes as no result, and the view does nothing.
    /// </summary>
    private sealed class AnalyticsCommand(TaiXiuLiveNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            var sid = FrameValues.TryInteger(request.Body["sid"], out var asked) ? asked : 0;
            var round = narrator.LastTold is { } told ? TaiXiuLiveNarration.ResultOf(told.View.Results, sid) : null;
            return Task.FromResult(request.Reply(TaiXiuLiveFrames.Analytics(sid, round)));
        }

        public Closing? Refuse(ZoneRequest request, Unserved why) =>
            request.Reply(TaiXiuLiveFrames.Analytics(FrameValues.TryInteger(request.Body["sid"], out var sid) ? sid : 0, null));
    }

    /// <summary>FETCH_TOP 1960 <c>{t}</c> (TXN:183-199): the board asked for, empty in v1 (the core's Q8). Always answered: the overlay waits.</summary>
    private sealed class TopCommand : IZoneCommandHandler, IZoneCommandRefusal
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) => Task.FromResult(Refuse(request, Unserved.OverBudget));

        public Closing? Refuse(ZoneRequest request, Unserved why) =>
            request.Reply(TaiXiuLiveFrames.Top(FrameValues.TryText(request.Body["t"], out var board) && board == "TIP" ? "TIP" : "BET"));
    }

    /// <summary>FETCH_JP_HISTORY 1963 (TaiXiuLiveStreamJackpotHistoryView.ts:88-95): no pop yet. Always answered, well formed: the overlay waits.</summary>
    private sealed class JackpotHistoryCommand : IZoneCommandHandler, IZoneCommandRefusal
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) => Task.FromResult(Refuse(request, Unserved.OverBudget));

        public Closing? Refuse(ZoneRequest request, Unserved why) => request.Reply(TaiXiuLiveFrames.JackpotHistory());
    }

    /// <summary>SEND_TIP 1961 <c>{m, sid}</c> (TXN:245-254): refused until the core takes tips to the house (docs/THIET-KE-TAI-XIU-LIVE.md §13).</summary>
    private sealed class TipCommand : IZoneCommandHandler, IZoneCommandRefusal
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(request.Reply(TaiXiuLiveFrames.Error(TaiXiuLiveWords.TipsClosed)));

        public Closing? Refuse(ZoneRequest request, Unserved why) =>
            request.Reply(TaiXiuLiveFrames.Error(why == Unserved.OverBudget ? TaiXiuLiveWords.TooFast : TaiXiuLiveWords.Busy));
    }

    /// <summary>
    /// CHAT 1958 <c>{mgs}</c> (TXLiveStreamChatController.ts:136-148): told to every zone in the room here, its writer's too (§12). Only from a
    /// zone in the room, within the client's own box (150 characters, prefab_taixiulive.prefab:101111), one showable line. Nothing answers a
    /// line; too many, and the writer's chat box says so.
    /// </summary>
    private sealed class ChatCommand(TaiXiuLiveNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
    {
        /// <summary>The longest line the client's box sends.</summary>
        public const int MaxLength = 150;

        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            if (request.Watches!.IsWatching(TaiXiuLiveWire.Plugin)
                && FrameValues.TryText(request.Body["mgs"], out var written)
                && TaiXiuChatCommand.Line(written.Trim()) is { Length: <= MaxLength } line)
            {
                narrator.TellChat(request.Session!.DisplayName, line);
            }

            return Task.FromResult<Closing?>(null);
        }

        /// <summary>Too many lines: a red line without a name, in the writer's box only — how the client itself refuses a chat (TXCH:139).</summary>
        public Closing? Refuse(ZoneRequest request, Unserved why) =>
            why == Unserved.OverBudget ? request.Reply(TaiXiuLiveFrames.Chat(new TaiXiuLiveChatLine(null, TaiXiuLiveWords.ChatSpam))) : null;
    }

    /// <summary>
    /// FETCH_CHAT_HISTORY 1959 (TXLiveStreamChatController.ts:151-156), asked after every 1950 (TXC:1246): the last lines this host told the
    /// room, oldest first; kept in memory only.
    /// </summary>
    private sealed class ChatHistoryCommand(TaiXiuLiveNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(request.Reply(TaiXiuLiveFrames.ChatHistory(narrator.ChatLines)));

        public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(TaiXiuLiveFrames.ChatHistory([])) : null;
    }
}

/// <summary>
/// What Tài Xỉu Live runs on the game host: its narrator (a hosted service the host starts and stops), its virtual table and chat, and its
/// game. One line of <see cref="LiveGameCatalog"/>: the configuration is the host's (<see cref="IConfiguration"/>), read when first asked.
/// </summary>
internal static class TaiXiuLiveHosting
{
    public static IServiceCollection AddTaiXiuLive(IServiceCollection services)
    {
        // The crowd's places of every game (Crowd:Uses), as the other games with names register them: the first registration stands.
        services.TryAddSingleton(provider => CrowdUses.From(provider.GetRequiredService<IConfiguration>()));
        return services
            // The virtual table and its chat (docs/THIET-KE-TAI-XIU-LIVE.md §12, §14): display only, each with its switch (TaiXiuLive:Bots:*).
            .AddSingleton(provider => TaiXiuLiveBotOptions.FromConfiguration(provider.GetRequiredService<IConfiguration>()))
            .AddSingleton<TaiXiuLiveCrowd>()
            .AddSingleton<TaiXiuLiveCrowdStore>()
            .AddSingleton<TaiXiuLiveVirtualTable>()
            .AddSingleton<TaiXiuLiveBotChatter>()
            .AddSingleton<TaiXiuLiveNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<TaiXiuLiveNarrator>())
            .AddSingleton<IDualGame, TaiXiuLiveGame>();
    }
}
