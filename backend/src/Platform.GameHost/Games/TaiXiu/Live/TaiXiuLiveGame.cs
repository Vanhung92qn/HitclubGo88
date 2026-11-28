using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Core.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.Core.Identity;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.TaiXiu.Live;
using Platform.Protocol.TaiXiu.Live;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.TaiXiu.Live;

/// <summary>
/// Tài Xỉu Live on the core's Sunwin shell (docs/THIET-KE-TAI-XIU-LIVE.md §4): gid 305, plugin <c>TaiXiuLivestreamPlugin</c> of zone
/// <c>Livestream</c>, served where the Dual zone is; its requests <c>[6,"Livestream","TaiXiuLivestreamPlugin",{cmd,…}]</c>
/// (TaiXiuLiveStreamNetwordHandler.ts:61-254). Every one needs the zone logged in: the client sends them once it is (TXC:657-659).
/// </summary>
internal sealed class TaiXiuLiveGame(
    TaiXiuLiveNarrator narrator,
    ILiveBetDesk desk,
    ILivestreamChat chat,
    LiveJackpotStore jackpots,
    LiveBetStore rounds,
    TaiXiuLiveCrowd crowd,
    TaiXiuLiveVirtualTable guests,
    TaiXiuLiveVirtualTop virtualTop,
    TaiXiuLiveBotOptions bots,
    DatabaseWork database,
    BalanceReader balances,
    TimeProvider time) : IDualGame
{
    /// <summary>The tip board's rows (1960 <c>t: "TIP"</c>): ten.</summary>
    public const int TopTippers = 10;

    /// <summary>The winners board's rows (1960 <c>t: "BET"</c>): ten, the board's item views (prefab_taixiulive.prefab, TaiXiuLiveStreamBetRankView).</summary>
    public const int TopWinners = 10;

    /// <summary>Joins (1950) per socket: 3 at once, then one every 2 s. Over it the table still comes: the client's overlay waits for it.</summary>
    public static readonly RequestBudget Subscriptions = new("taixiu-live subscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>Bets per PLAYER, over every socket it holds on the host: each chip clicked is a 1952 (TXC:1076-1078).</summary>
    public static readonly RequestBudget Bets = new("taixiu-live bets", 10, TimeSpan.FromMilliseconds(200), PerPlayer: true);

    /// <summary>The history and the analytics, per player: each is a read.</summary>
    public static readonly RequestBudget Queries = new("taixiu-live queries", 5, TimeSpan.FromMilliseconds(250), PerPlayer: true);

    /// <summary>The boards and the jackpot history.</summary>
    public static readonly RequestBudget Boards = new("taixiu-live boards", 5, TimeSpan.FromSeconds(1));

    /// <summary>Chat lines, per player: the room's own rule (LivestreamChat.LineBudget), so the zone's queue never holds more than the room takes.</summary>
    public static readonly RequestBudget Words = new("taixiu-live words", 3, TimeSpan.FromSeconds(2), PerPlayer: true);

    /// <summary>Tips, per player: real coins, one on its way at a time at the core (Busy past it).</summary>
    public static readonly RequestBudget Tips = new("taixiu-live tips", 3, TimeSpan.FromSeconds(2), PerPlayer: true);

    public long GameId => TaiXiuLiveWire.GameId;

    public IReadOnlyList<string> Plugins { get; } = [TaiXiuLiveWire.Plugin];

    public IReadOnlyList<DualCommand> Commands { get; } =
    [
        new(TaiXiuLiveWire.Plugin, TaiXiuLiveWire.SubscribeInfo, QueueClass.Ordered, Subscriptions, RequiresLogin: true, new SubscribeCommand(narrator)),
        new(TaiXiuLiveWire.Plugin, TaiXiuLiveWire.UnsubscribeInfo, QueueClass.Ordered, Budget: null, RequiresLogin: true, new UnsubscribeCommand()),
        new(TaiXiuLiveWire.Plugin, TaiXiuLiveWire.Bet, QueueClass.Ordered, Bets, RequiresLogin: true, new BetCommand(narrator, desk, balances, time, multi: false)),
        new(TaiXiuLiveWire.Plugin, TaiXiuLiveWire.BetMulti, QueueClass.Ordered, Bets, RequiresLogin: true, new BetCommand(narrator, desk, balances, time, multi: true)),
        new(TaiXiuLiveWire.Plugin, TaiXiuLiveWire.GetBetHistory, QueueClass.Ordered, Queries, RequiresLogin: true, new BetHistoryCommand(desk, database)),
        new(TaiXiuLiveWire.Plugin, TaiXiuLiveWire.SessionAnalytic, QueueClass.Ordered, Queries, RequiresLogin: true,
            new AnalyticsCommand(narrator, desk, rounds, crowd, guests, database)),
        new(TaiXiuLiveWire.Plugin, TaiXiuLiveWire.FetchTop, QueueClass.Ordered, Boards, RequiresLogin: true, new TopCommand(desk, virtualTop, bots, database, time)),
        new(TaiXiuLiveWire.Plugin, TaiXiuLiveWire.FetchJackpotHistory, QueueClass.Ordered, Boards, RequiresLogin: true,
            new JackpotHistoryCommand(jackpots, crowd, guests, database)),
        new(TaiXiuLiveWire.Plugin, TaiXiuLiveWire.SendTip, QueueClass.Ordered, Tips, RequiresLogin: true, new TipCommand(desk)),
        // Droppable: nothing waits for a chat line, and one lost under load leaves nothing hanging.
        new(TaiXiuLiveWire.Plugin, TaiXiuLiveWire.Chat, QueueClass.Droppable, Words, RequiresLogin: true, new ChatCommand(chat)),
        new(TaiXiuLiveWire.Plugin, TaiXiuLiveWire.FetchChatHistory, QueueClass.Droppable, Boards, RequiresLogin: true, new ChatHistoryCommand(chat, narrator)),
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
            if (answer.Banned is { } banned)
            {
                // Banned from this game by the admin (part B2, gate G5): its words, nothing sent.
                return request.Reply(TaiXiuLiveFrames.Error(banned));
            }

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
    /// SESSION_ANALYTIC 1965 <c>{sid}</c> (TXN:201-208): the round's head and dice from the results the table holds, and the bets of our round on it
    /// (docs/THIET-KE-TAI-XIU-LIVE.md §4.9): the players' at the core (live-core-6, in the order taken), the guests' as the table showed them — its
    /// plan drawn again for the round's opening and crowd. A round not held goes as no result, and the view does nothing; the database failing, the
    /// head with its lists empty.
    /// </summary>
    private sealed class AnalyticsCommand(
        TaiXiuLiveNarrator narrator, ILiveBetDesk desk, LiveBetStore rounds, TaiXiuLiveCrowd crowd, TaiXiuLiveVirtualTable guests, DatabaseWork database)
        : IZoneCommandHandler, IZoneCommandRefusal
    {
        /// <summary>The most bets of players a round's lists show (the core's most).</summary>
        public const int MostPlayerBets = 1_000;

        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            var sid = FrameValues.TryInteger(request.Body["sid"], out var asked) ? asked : 0;
            if ((narrator.LastTold is { } told ? TaiXiuLiveNarration.ResultOf(told.View.Results, sid) : null) is not { } result)
            {
                return request.Reply(TaiXiuLiveFrames.Analytics(sid, null));
            }

            LiveRoundBets? players;
            LiveBetRoundRecord? round = null;
            try
            {
                players = await database.BoundedAsync(token => desk.ReadRoundBetsAsync((short)TaiXiuLiveWire.GameId, sid, MostPlayerBets, token), cancellationToken);
                if (players is not null && guests.Enabled)
                {
                    round = await database.BoundedAsync(token => rounds.ReadRoundOfSessionAsync((short)TaiXiuLiveWire.GameId, sid, token), cancellationToken);
                }
            }
            catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
            {
                return request.Reply(TaiXiuLiveFrames.Analytics(sid, result));
            }

            var shown = round is null ? [] : guests.ShownIn(sid, round.OpensAt, round.ClosesAt - round.OpensAt, crowd.GuestsAt(round.OpensAt));
            return request.Reply(TaiXiuLiveFrames.Analytics(sid, result, TaiXiuLiveNarration.AnalyticsBets(players?.Bets ?? [], shown)));
        }

        public Closing? Refuse(ZoneRequest request, Unserved why) =>
            request.Reply(TaiXiuLiveFrames.Analytics(FrameValues.TryInteger(request.Body["sid"], out var sid) ? sid : 0, null));
    }

    /// <summary>
    /// FETCH_TOP 1960 <c>{t}</c> (TXN:183-199): the tip board, today's top tippers at the core (live-core-3, test accounts left out); the winners
    /// board ("Xếp Hạng / Tiền Thắng"), today's top winners at the core (live-core-6: what came back less what was put on it, with jackpot shares;
    /// test accounts and the crowd left out) with the virtual table's racers among them (§15), read again at most every
    /// <see cref="WinnersKept"/>. Always answered: the overlay waits — the last board, or an empty one, when the database fails.
    /// </summary>
    private sealed class TopCommand(ILiveBetDesk desk, TaiXiuLiveVirtualTop virtualTop, TaiXiuLiveBotOptions bots, DatabaseWork database, TimeProvider time)
        : IZoneCommandHandler, IZoneCommandRefusal
    {
        /// <summary>How long a read of the winners board serves every player (Sun Rồng's).</summary>
        public static readonly TimeSpan WinnersKept = TimeSpan.FromSeconds(10);

        private IReadOnlyList<TaiXiuLiveTopRow> _winners = [];
        private long _winnersReadAt;

        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            return BoardOf(request) == "TIP" ? await TippersAsync(request, cancellationToken) : await WinnersAsync(request, cancellationToken);
        }

        public Closing? Refuse(ZoneRequest request, Unserved why) =>
            request.Reply(BoardOf(request) == "TIP" ? TaiXiuLiveFrames.Top("TIP") : TaiXiuLiveFrames.Top("BET", Volatile.Read(ref _winners)));

        private async Task<Closing?> TippersAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            IReadOnlyList<LiveTipper> tippers;
            try
            {
                tippers = await database.BoundedAsync(token => desk.ReadTopTippersAsync((short)TaiXiuLiveWire.GameId, TopTippers, token), cancellationToken);
            }
            catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
            {
                return request.Reply(TaiXiuLiveFrames.Top("TIP"));
            }

            return request.Reply(TaiXiuLiveFrames.Top("TIP", [.. tippers.Select((tipper, index) => new TaiXiuLiveTopRow(index + 1, tipper.DisplayName, tipper.Amount))]));
        }

        private async Task<Closing?> WinnersAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            var readAt = Volatile.Read(ref _winnersReadAt);
            if (readAt != 0 && time.GetElapsedTime(readAt) < WinnersKept)
            {
                return request.Reply(TaiXiuLiveFrames.Top("BET", Volatile.Read(ref _winners)));
            }

            try
            {
                var winners = await database.BoundedAsync(token => desk.ReadTopWinnersAsync((short)TaiXiuLiveWire.GameId, TopWinners, token), cancellationToken);
                var now = time.GetUtcNow();
                var racers = virtualTop.Shows(bots) ? await virtualTop.StandingsAsync(now, cancellationToken) : [];
                Volatile.Write(ref _winners, [.. TaiXiuLiveVirtualTop.Ranked(winners, racers, TopWinners)
                    .Select((winner, index) => new TaiXiuLiveTopRow(index + 1, winner.DisplayName, winner.Amount))]);
                Volatile.Write(ref _winnersReadAt, time.GetTimestamp());
            }
            catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
            {
                // The last board read: the popup waits for an answer.
            }

            return request.Reply(TaiXiuLiveFrames.Top("BET", Volatile.Read(ref _winners)));
        }

        private static string BoardOf(ZoneRequest request) => FrameValues.TryText(request.Body["t"], out var board) && board == "TIP" ? "TIP" : "BET";
    }

    /// <summary>
    /// FETCH_JP_HISTORY 1963 <c>{limit, skip}</c> (TaiXiuLiveStreamJackpotHistoryView.ts:88-95): every pop of Sunwin's the feed saw (live-core-7; the
    /// owner's (b), 2026-11-13), newest first, our table's or not. Each lists its shares in the history's "Chi Tiết Nổ Hũ" (25 rows): those our
    /// table paid when it had a round there (the core's, players' and guests'), otherwise the guests the virtual table's plan puts on the popped
    /// gates that round, sharing Sunwin's amount by stake — 🔴 shown only, never a row, never the ledger. Always answered, well formed — empty
    /// when the database fails: the overlay waits.
    /// </summary>
    private sealed class JackpotHistoryCommand(LiveJackpotStore jackpots, TaiXiuLiveCrowd crowd, TaiXiuLiveVirtualTable guests, DatabaseWork database)
        : IZoneCommandHandler, IZoneCommandRefusal
    {
        /// <summary>The shares an item shows (the client's list: 25 rank rows).</summary>
        public const int SharesShown = 25;

        /// <summary>How far back a page may start: past it, an empty page.</summary>
        public const int MostSkip = 10_000;

        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            var limit = FrameValues.TryInteger(request.Body["limit"], out var asked) ? (int)Math.Clamp(asked, 1, 25) : 5;
            var skip = FrameValues.TryInteger(request.Body["skip"], out var from) ? (int)Math.Clamp(from, 0, MostSkip) : 0;
            try
            {
                var page = await database.BoundedAsync(
                    token => jackpots.ReadSunwinPopsAsync((int)TaiXiuLiveWire.GameId, skip, limit, SharesShown, token), cancellationToken);
                return request.Reply(TaiXiuLiveFrames.JackpotHistory(
                    [.. page.Pops.Select(pop => TaiXiuLiveNarration.SunwinPopShown(pop, pop.Ours is null ? GuestsOn(pop) : []))], page.Total));
            }
            catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
            {
                return Refuse(request, Unserved.OverBudget);
            }
        }

        public Closing? Refuse(ZoneRequest request, Unserved why) => request.Reply(TaiXiuLiveFrames.JackpotHistory());

        // The guests of a pop our table did not share: the plan of its round, the crowd at its opening (the feed's, else its result less a round).
        private IReadOnlyList<TaiXiuLiveJackpotWinnerShown> GuestsOn(LiveSunwinPop pop)
        {
            var opens = pop.OpensAt ?? pop.PoppedAt - TaiXiuLiveNarration.RoundBeforeItsResult;
            var shown = guests.ShownIn(pop.SessionId, opens, TaiXiuLiveNarration.PlannedBetting, crowd.GuestsAt(opens));
            return TaiXiuLiveNarration.GuestShares(pop.Jackpot, pop.Gates, shown, SharesShown);
        }
    }

    /// <summary>
    /// SEND_TIP 1961 <c>{m, sid}</c> (TXN:245-254): a tip in real coins from the player's main account to the house, at the core's desk
    /// (live-core-3: one ledger transaction, its chat line in it — the room tells it). Only one of the page's eight gifts
    /// (TXLiveStream_TipItemView.ts:22-33; the lobby's "Tip Dealer 10k" is one of them); answered after the COMMIT with the gold left and
    /// the Dealer's name (TXC:690-696). 🔴 A tip nobody knows the fate of is answered with nothing — never "failed", never sent again: the
    /// balance tells at the next frame that carries it.
    /// </summary>
    private sealed class TipCommand(ILiveBetDesk desk) : IZoneCommandHandler, IZoneCommandRefusal
    {
        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            if (!FrameValues.TryInteger(request.Body["m"], out var amount) || !TaiXiuLiveWire.TipAmounts.Contains(amount))
            {
                return request.Reply(TaiXiuLiveFrames.Error(TaiXiuLiveWire.QuietRefusal));
            }

            var answer = await desk.TipAsync((short)TaiXiuLiveWire.GameId, request.Session!, amount, cancellationToken);
            if (answer.Banned is { } banned)
            {
                return request.Reply(TaiXiuLiveFrames.Error(banned));
            }

            return answer.Fate switch
            {
                LiveTipFate.Taken => request.Reply(TaiXiuLiveFrames.Tip(
                    amount,
                    answer.Balance ?? throw new InvalidOperationException("A tip taken without its balance."),
                    desk.TableOf((short)TaiXiuLiveWire.GameId)?.Table.Dealer?.DealerName ?? TaiXiuLiveNarration.DealerFallback)),
                LiveTipFate.Refused => request.Reply(TaiXiuLiveFrames.Error(TaiXiuLiveWords.For(answer.Refusal ?? LiveTipRefusal.Malformed))),
                LiveTipFate.Busy => request.Reply(TaiXiuLiveFrames.Error(TaiXiuLiveWords.Busy)),
                _ => null,
            };
        }

        public Closing? Refuse(ZoneRequest request, Unserved why) =>
            request.Reply(TaiXiuLiveFrames.Error(why == Unserved.OverBudget ? TaiXiuLiveWords.TooFast : TaiXiuLiveWords.Busy));
    }

    /// <summary>
    /// CHAT 1958 <c>{mgs}</c> (TXLiveStreamChatController.ts:136-148): said in the game's room (the core's, live-core-3: kept, told to the
    /// room on every host, its writer's zone too — the client shows a line only when it comes back, §12). Only from a zone in the room. The
    /// room's rules are the page's (<see cref="TaiXiuLiveHosting.ChatRules"/>); a line a right client cannot send is dropped without a word;
    /// too many, or too little money, and the writer's chat box says so in red, as the client itself does (TXCH:139).
    /// </summary>
    private sealed class ChatCommand(ILivestreamChat chat) : IZoneCommandHandler, IZoneCommandRefusal
    {
        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            if (!request.Watches!.IsWatching(TaiXiuLiveWire.Plugin) || !FrameValues.TryText(request.Body["mgs"], out var written))
            {
                return null;
            }

            return await chat.SayAsync((short)TaiXiuLiveWire.GameId, request.Session!, written, cancellationToken) switch
            {
                LivestreamChatRefusal.TooFast => SystemLine(request, TaiXiuLiveWords.ChatSpam),
                LivestreamChatRefusal.InsufficientBalance => SystemLine(request, TaiXiuLiveWords.ChatBalance),
                LivestreamChatRefusal.Unavailable => SystemLine(request, TaiXiuLiveWords.Busy),

                // A chat ban (part B3): the red line, in the writer's box only, with the owner's words (§8).
                LivestreamChatRefusal.Banned => SystemLine(request, chat.BannedWords((short)TaiXiuLiveWire.GameId, request.Session!.PlayerId) ?? IdentityMessages.ChatBanned),
                // Kept (the room tells it), or a line the page's own box cannot send.
                _ => null,
            };
        }

        /// <summary>Too many lines: a red line without a name, in the writer's box only.</summary>
        public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? SystemLine(request, TaiXiuLiveWords.ChatSpam) : null;

        private static Closing? SystemLine(ZoneRequest request, string words) => request.Reply(TaiXiuLiveFrames.Chat(new TaiXiuLiveChatLine(null, words)));
    }

    /// <summary>
    /// FETCH_CHAT_HISTORY 1959 (TXLiveStreamChatController.ts:151-156), asked after every 1950 (TXC:1246): the room's newest lines, oldest first —
    /// the players' and tips' kept by the core, this host's guests' from its memory.
    /// </summary>
    private sealed class ChatHistoryCommand(ILivestreamChat chat, TaiXiuLiveNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
    {
        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            var lines = await chat.RecentAsync((short)TaiXiuLiveWire.GameId, cancellationToken);
            var dealer = narrator.LastTold?.View.Table.Dealer?.DealerName;
            return request.Reply(TaiXiuLiveFrames.ChatHistory([.. lines.Select(line => TaiXiuLiveNarration.ChatLineOf(line, dealer))]));
        }

        public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(TaiXiuLiveFrames.ChatHistory([])) : null;
    }
}

/// <summary>
/// What Tài Xỉu Live runs on the game host: its narrator (a hosted service the host starts and stops), its virtual table and chat, and its
/// game. One line of <see cref="LiveGameCatalog"/>: the configuration is the host's (<see cref="IConfiguration"/>), read when first asked.
/// </summary>
internal static class TaiXiuLiveHosting
{
    /// <summary>
    /// The room's rules, the page's own (HUONG-DAN-VIET-GAME-LIVE.md §2.7): 20,000 to chat (TXLiveStreamChatController.ts:139: the page refuses
    /// below it), lines of 150 characters at most — the page's input box (prefab_taixiulive.prefab:101111, its three boxes alike); no longest word.
    /// </summary>
    public static readonly LivestreamChatRules ChatRules = new(LeastBalance: 20_000, MostLength: 150);

    public static IServiceCollection AddTaiXiuLive(IServiceCollection services)
    {
        // The crowd's places of every game (Crowd:Uses), as the other games with names register them: the first registration stands.
        services.AddCrowdTimeline();
        return services
            // The game's room of the core's chat (live-core-3): its players' lines and tips kept and told on every host.
            .AddSingleton(new LivestreamChatRoom((short)TaiXiuLiveWire.GameId, C5RoomId: null, ChatRules))
            // The virtual table and its chat (docs/THIET-KE-TAI-XIU-LIVE.md §12, §14): display only, each with its switch (TaiXiuLive:Bots:*).
            .AddSingleton(provider => TaiXiuLiveBotOptions.FromConfiguration(provider.GetRequiredService<IConfiguration>()))
            .AddSingleton<TaiXiuLiveCrowd>()
            .AddSingleton<TaiXiuLiveCrowdStore>()
            .AddSingleton<TaiXiuLiveVirtualTable>()
            // What the table showed of its guests at our close, for Sunwin's jackpot shared on it (live-core-4, HUONG-DAN §2.11).
            .AddSingleton<ILiveShownStakes>(provider => new TaiXiuLiveShownStakes(provider.GetRequiredService<TaiXiuLiveVirtualTable>()))
            .AddSingleton<TaiXiuLiveBotChatter>()
            // The day's winners board's racers (§15): crowd names, invented amounts shown in 1960 alone.
            .AddSingleton<TaiXiuLiveVirtualTop>()
            .AddSingleton<TaiXiuLiveNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<TaiXiuLiveNarrator>())
            .AddSingleton<IDualGame, TaiXiuLiveGame>();
    }
}
