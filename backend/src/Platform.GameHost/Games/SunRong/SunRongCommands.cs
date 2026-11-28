using System.Text.Json.Nodes;
using Games.SunRong;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.SunRong;
using Platform.Protocol.SunRong;

namespace Platform.GameHost.Games.SunRong;

/// <summary>
/// Sun Rồng on the gateway its zone "XGame" shares with the Dual zone (docs/THIET-KE-SUN-RONG.md §4): gid 501, one plugin, its requests
/// <c>[6,"XGame","DragonWheelPlugin",{cmd,…}]</c> (SDBNetworkHandler.ts:97-255). Its client opens a socket of its own (get-bid's
/// <c>dragon_ball_ws_url</c>); every request needs it logged in.
/// </summary>
internal sealed class SunRongXGame(
    SunRongSubscribeCommand subscribe,
    SunRongUnsubscribeCommand unsubscribe,
    SunRongBetCommand bet,
    SunRongHistoryCommand betHistory,
    SunRongTopCommand top,
    SunRongJackpotHistoryCommand jackpotHistory,
    SunRongChatCommand chat,
    SunRongChatHistoryCommand chatHistory,
    SunRongPlayersCommand players) : IDualGame
{
    /// <summary>Bets per PLAYER: ten at once, then one every 100 ms; over it, "Thao tác quá nhanh, vui lòng thử lại."</summary>
    public static readonly RequestBudget Bets = new("sunrong bets", 10, TimeSpan.FromMilliseconds(100), PerPlayer: true);

    /// <summary>Joins (1950) per socket: 3 at once, then one every 2 s. The client sends one at each login and each time its tab shows again.</summary>
    public static readonly RequestBudget Subscriptions = new("sunrong subscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>The pages of its popups, per player: 5 at once, then one every 250 ms.</summary>
    public static readonly RequestBudget Queries = new("sunrong queries", 5, TimeSpan.FromMilliseconds(250), PerPlayer: true);

    /// <summary>Chat lines per PLAYER: three at once, then one every 2 s; over it, "Bạn không thể spam chat" (the client puts it in its chat box).</summary>
    public static readonly RequestBudget Chats = new("sunrong chat", 3, TimeSpan.FromSeconds(2), PerPlayer: true);

    public long GameId => SunRongWire.GameId;

    public IReadOnlyList<string> Plugins { get; } = [SunRongWire.Plugin];

    public IReadOnlyList<DualCommand> Commands { get; } =
    [
        new(SunRongWire.Plugin, SunRongWire.Subscribe, QueueClass.Ordered, Subscriptions, RequiresLogin: true, subscribe),
        new(SunRongWire.Plugin, SunRongWire.Unsubscribe, QueueClass.Ordered, Budget: null, RequiresLogin: true, unsubscribe),
        new(SunRongWire.Plugin, SunRongWire.Bet, QueueClass.Ordered, Bets, RequiresLogin: true, bet, Stakes: true),
        new(SunRongWire.Plugin, SunRongWire.BetMulti, QueueClass.Ordered, Bets, RequiresLogin: true, bet, Stakes: true),
        new(SunRongWire.Plugin, SunRongWire.BetHistory, QueueClass.Ordered, Queries, RequiresLogin: true, betHistory),
        new(SunRongWire.Plugin, SunRongWire.FetchTop, QueueClass.Ordered, Queries, RequiresLogin: true, top),
        new(SunRongWire.Plugin, SunRongWire.JackpotHistory, QueueClass.Ordered, Queries, RequiresLogin: true, jackpotHistory),
        new(SunRongWire.Plugin, SunRongWire.ChatHistory, QueueClass.Ordered, Queries, RequiresLogin: true, chatHistory),
        new(SunRongWire.Plugin, SunRongWire.Players, QueueClass.Ordered, Queries, RequiresLogin: true, players),
        // Droppable: nothing waits for a chat line, and one lost under load leaves nothing hanging.
        new(SunRongWire.Plugin, SunRongWire.Chat, QueueClass.Droppable, Chats, RequiresLogin: true, chat, Chats: true),
    ];
}

/// <summary>A request whose money outcome may be unknown: the same request again, with the same key, finds out (CLAUDE.md rule 10).</summary>
internal static class SunRongRetry
{
    /// <summary>Attempts after the first. A socket's work loop waits on them: few, and short.</summary>
    private const int Attempts = 2;

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(100);

    /// <summary>Null when the outcome is still not known after the attempts: the words say busy, nothing says it failed.</summary>
    public static async Task<T?> AskAsync<T>(Func<CancellationToken, Task<T>> ask, DatabaseWork database, CancellationToken cancellationToken)
        where T : class
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await database.BoundedAsync(ask, cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested
                                       && attempt < Attempts
                                       && ex is LedgerOutcomeUnknownException or LedgerUnavailableException)
            {
                await Task.Delay(Pause, cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested
                                       && (ex is LedgerOutcomeUnknownException or LedgerUnavailableException || DatabaseWork.IsTransient(ex)))
            {
                return null;
            }
        }
    }
}

/// <summary>
/// SUBSCRIBE_INFO 1950: answered with the room (1950), and the zone watches from now on. The game closed by its switch — or a switch
/// that cannot be read (a brake that fails stays shut, rule 16) — the room as it stands all the same, then the maintenance words: the
/// client has no maintenance screen (docs/THIET-KE-SUN-RONG.md §4).
/// </summary>
internal sealed class SunRongSubscribeCommand(SunRongNarrator narrator, IGameSwitches switches, DatabaseWork database) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var open = await IsOpenAsync(cancellationToken);
        var session = request.Session!;
        var watcher = narrator.Watch(session.PlayerId, session.DisplayName, request.Watches!);
        var table = await watcher.AnswerAsync(request.Codec, cancellationToken);
        if (table.Length > 0 && request.Connection.Enqueue(table) is { } closing)
        {
            return closing;
        }

        return open ? null : request.Reply(SunRongFrames.Error(SunRongMessages.Maintenance));
    }

    /// <summary>Over its budget: a zone that does not watch yet watches from now, its table its first turn, after a pause.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why)
    {
        if (why == Unserved.OverBudget && !request.Watches!.IsWatching(SunRongWire.Plugin))
        {
            narrator.RetryTable(narrator.Watch(request.Session!.PlayerId, request.Session.DisplayName, request.Watches));
        }

        return null;
    }

    private async Task<bool> IsOpenAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await database.BoundedAsync(token => switches.ReadAsync(SunRongGame.GameId, token), cancellationToken) is { Open: true };
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}

/// <summary>UNSUBSCRIBE_INFO 1951: the zone stops watching (its tab hidden, or the game left). The client reads no answer.</summary>
internal sealed class SunRongUnsubscribeCommand : IZoneCommandHandler
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        request.Watches!.Unwatch(SunRongWire.Plugin);
        return Task.FromResult<Closing?>(null);
    }
}

/// <summary>
/// BET 1952 <c>{b, eid, sid}</c> and BET_MULTI 1953 <c>{bs:[{b, eid}], sid}</c> (SDBNetworkHandler.ts:219-236): one request, taken whole or
/// refused whole in ONE ledger transaction (docs/THIET-KE-SUN-RONG.md §6.1-6.2). Answered 1952 — the reader's totals on the colours
/// of the request, and its balance — only after the COMMIT (rule 19), or the words of §9. The client ignores 1953's own body
/// (SDBViewController.ts:728): a rebet is answered 1952 too.
/// </summary>
internal sealed class SunRongBetCommand(
    [FromKeyedServices(SunRongGame.GameId)] ISunRongRoundStore store,
    SunRongNarrator narrator,
    DatabaseWork database,
    BalanceReader balances,
    SunRongMetrics metrics) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (StakesOf(request.Body) is not { } stakes || !FrameValues.TryInteger(request.Body["sid"], out var sid) || !BetAdmission.IsWellFormed(stakes))
        {
            metrics.Bet("malformed");
            return request.Reply(SunRongFrames.Error(SunRongMessages.BadBet));
        }

        // The round is read once: every attempt names it, so a retry finds what an attempt did whatever the round has become since.
        SunRongRoundRecord? round;
        try
        {
            round = await database.BoundedAsync(store.ReadLatestRoundAsync, cancellationToken);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return request.Reply(SunRongFrames.Error(SunRongMessages.Busy));
        }

        if (round is not { Status: SunRongRoundStatus.Open } open)
        {
            metrics.Bet(nameof(BetRefusal.BettingClosed));
            return request.Reply(SunRongFrames.Error(SunRongMessages.BettingClosed));
        }

        if (open.Gn != sid)
        {
            // Another round's request: hidden by the client, as the original's (docs/HOP-DONG-SUN-RONG.md §9).
            metrics.Bet("other-round");
            return request.Reply(SunRongFrames.Error(SunRongMessages.BadBet));
        }

        var session = request.Session!;
        // ONE request, one key, for every attempt: an attempt whose outcome is not known is found by the next — never applied again under
        // another key (CLAUDE.md rule 10; review round 1, finding 1).
        var bet = new SunRongBetRequest(Guid.NewGuid(), open.Id, sid, session.LoginId, session.PlayerId, stakes);
        var placed = await SunRongRetry.AskAsync(token => store.PlaceBetAsync(bet, token), database, cancellationToken);
        if (placed is null)
        {
            // Nobody knows if it went in: the table, read again, shows the zone what stands (CLAUDE.md rule 10).
            metrics.Bet("unknown");
            narrator.Refresh(request.Watches);
            return request.Reply(SunRongFrames.Error(SunRongMessages.Busy));
        }

        if (placed.Refusal is { } refusal)
        {
            metrics.Bet(refusal.ToString());
            return request.Reply(SunRongFrames.Error(refusal switch
            {
                BetRefusal.InsufficientFunds => SunRongMessages.NoFunds,
                BetRefusal.BelowMinimum or BetRefusal.OverLimit => SunRongMessages.BadStake,
                BetRefusal.SessionEnded => SunRongMessages.SessionEnded,
                BetRefusal.Malformed => SunRongMessages.BadBet,
                _ => SunRongMessages.BettingClosed,
            }));
        }

        metrics.Bet(placed.AlreadyTaken ? "again" : "taken");
        var balance = placed.Balance ?? await BalanceOrNoneAsync(session.PlayerId, cancellationToken);
        IReadOnlyList<SunRongOwnStake> totals = [.. stakes.Select(stake => new SunRongOwnStake((int)stake.Gem, placed.Holding.GetValueOrDefault((int)stake.Gem)))];
        return request.Reply(SunRongFrames.BetTaken(totals, balance));
    }

    /// <summary>
    /// The balance for an answer whose transaction did not read it (found already taken). A read that fails or is late leaves it out:
    /// the bet is in, and its answer goes all the same, the client keeping its label (m = −1; review round 1, finding 7).
    /// </summary>
    private async Task<long?> BalanceOrNoneAsync(long playerId, CancellationToken cancellationToken)
    {
        try
        {
            return (await balances.AskAsync(playerId, cancellationToken)).Gold;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && (ex is OperationCanceledException || DatabaseWork.IsTransient(ex)))
        {
            return null;
        }
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        request.Reply(SunRongFrames.Error(why == Unserved.OverBudget ? SunRongMessages.TooFast : SunRongMessages.Busy));

    /// <summary>
    /// The request's stakes: 1952's one chip <c>{b, eid}</c>, or 1953's list <c>bs</c>. A colour travels by its name (<c>"RED"</c>); any
    /// other shape is none — refused as the client never sends it.
    /// </summary>
    internal static IReadOnlyList<BetStake>? StakesOf(JsonObject body)
    {
        if (body["bs"] is JsonArray list)
        {
            var stakes = new List<BetStake>(list.Count);
            foreach (var item in list)
            {
                if (item is not JsonObject one || StakeOf(one) is not { } stake)
                {
                    return null;
                }

                stakes.Add(stake);
            }

            return stakes;
        }

        return StakeOf(body) is { } single ? [single] : null;
    }

    private static BetStake? StakeOf(JsonObject item) =>
        FrameValues.TryText(item["eid"], out var name) && SunRongWire.TryReadGem(name, out var code) && FrameValues.TryInteger(item["b"], out var amount)
            ? new BetStake(Gems.Of(code), amount)
            : null;
}

/// <summary>GET_BET_HISTORY 1954, <c>{limit, skip}</c> (SDBBetHistoryView.ts:74-84): the reader's rounds, refunds included. Always answered; empty when the database fails.</summary>
internal sealed class SunRongHistoryCommand([FromKeyedServices(SunRongGame.GameId)] SunRongHistoryStore history, DatabaseWork database)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The lines of one page at most: the client asks 6.</summary>
    public const int MaxPage = 10;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var take = FrameValues.TryInteger(request.Body["limit"], out var limit) ? (int)Math.Clamp(limit, 1, MaxPage) : 6;
        var skip = FrameValues.TryInteger(request.Body["skip"], out var from) ? (int)Math.Clamp(from, 0, 100_000) : 0;
        SunRongPlayerHistoryPage page;
        try
        {
            page = await database.BoundedAsync(token => history.ReadPlayerHistoryAsync(request.Session!.PlayerId, skip, take, token), cancellationToken);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return request.Reply(SunRongFrames.History(0, []));
        }

        return request.Reply(SunRongFrames.History(page.Total, [.. page.Rounds.Select(Line)]));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(SunRongFrames.History(0, [])) : null;

    private static SunRongHistoryLine Line(SunRongPlayerRound round) =>
        new(round.Gn, round.Stop is { } stop ? (int)stop : null, round.FirstBetAt, round.Net, [.. round.Gates.Select(gate => new SunRongOwnStake((int)gate.Gem, gate.Stake))]);
}

/// <summary>
/// FETCH_TOP 1960, <c>{t:"BET"}</c> (SDBNetworkHandler.ts:210-217): the day's best net winners — the client's column is "Tiền Thắng" —
/// read at most once every <see cref="Kept"/> for the whole host, on the business day of <see cref="BusinessCalendar"/> — with the virtual top's racers
/// beside them while it is on (<see cref="SunRongVirtualTop"/>: invented amounts in this answer alone).
/// </summary>
internal sealed class SunRongTopCommand(
    [FromKeyedServices(SunRongGame.GameId)] SunRongHistoryStore history,
    DatabaseWork database,
    BusinessCalendar calendar,
    SunRongBotOptions bots,
    SunRongVirtualTop virtualTop,
    TimeProvider time) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The lines of the ranking: the client shows 10.</summary>
    public const int Count = 10;

    public static readonly TimeSpan Kept = TimeSpan.FromSeconds(10);

    private IReadOnlyList<SunRongRankLine> _last = [];
    private long _readAt;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _readAt) != 0 && time.GetElapsedTime(Volatile.Read(ref _readAt)) < Kept)
        {
            return request.Reply(SunRongFrames.Top(Volatile.Read(ref _last)));
        }

        try
        {
            var now = time.GetUtcNow();
            var day = calendar.BusinessDayOf(now);
            var winners = await database.BoundedAsync(token => history.ReadTopWinnersAsync(calendar.StartOf(day), calendar.StartOf(day.AddDays(1)), Count, token), cancellationToken);
            var racers = virtualTop.Shows(bots) ? await virtualTop.StandingsAsync(now, cancellationToken) : [];
            Volatile.Write(ref _last, RanksOf(winners, racers));
            Volatile.Write(ref _readAt, time.GetTimestamp());
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            // The last ranking read: a popup waits for an answer.
        }

        return request.Reply(SunRongFrames.Top(Volatile.Read(ref _last)));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(SunRongFrames.Top(Volatile.Read(ref _last))) : null;

    /// <summary>The <see cref="Count"/> best of the real winners and the racers together, by amount, ties by player id, ranked from 1.</summary>
    public static IReadOnlyList<SunRongRankLine> RanksOf(IReadOnlyList<SunRongWinner> winners, IReadOnlyList<SunRongWinner> racers) =>
    [
        .. winners.Concat(racers)
            .OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId).Take(Count)
            .Select((winner, index) => new SunRongRankLine(index + 1, winner.DisplayName, winner.Net)),
    ];
}

/// <summary>
/// FETCH_JP_HISTORY 1963, <c>{limit, skip}</c> (r000/SDBJackpotHistoryView.ts:112-121; the popup pages by 5): the pops of rounds that
/// ended, newest first, with their largest shares; empty while the jackpot is off or the database fails.
/// </summary>
internal sealed class SunRongJackpotHistoryCommand(SunRongJackpot jackpot) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The pops of one page at most: the client asks 5.</summary>
    public const int MaxPage = 10;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var take = FrameValues.TryInteger(request.Body["limit"], out var limit) ? (int)Math.Clamp(limit, 1, MaxPage) : 5;
        var skip = FrameValues.TryInteger(request.Body["skip"], out var from) ? (int)Math.Clamp(from, 0, 100_000) : 0;
        (IReadOnlyList<SunRongJackpotPopLine> Pops, long Count) page;
        try
        {
            page = await jackpot.HistoryAsync(skip, take, cancellationToken);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return request.Reply(SunRongFrames.Jackpots([], 0));
        }

        return request.Reply(SunRongFrames.Jackpots(
            [
                .. page.Pops.Select(pop => new SunRongJackpotPopShown(
                    pop.At, pop.Gn, pop.Amount, (int)pop.Gem, [.. pop.Winners.Select(winner => new SunRongJackpotWinnerShown(winner.DisplayName, winner.Stake, winner.Won))])),
            ],
            page.Count));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(SunRongFrames.Jackpots([], 0)) : null;
}

/// <summary>
/// CHAT 1958, <c>{mgs}</c> (SDBChatController.ts:130-136): told to every zone in the room here, its writer's too. Only from a zone in the
/// room, under the client's own length (it refuses 75 characters and more, SDBChatController.ts:118-128), one showable line. Nothing
/// answers a line.
/// </summary>
internal sealed class SunRongChatCommand(SunRongNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The longest line the client sends.</summary>
    public const int MaxLength = 74;

    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (request.Watches!.IsWatching(SunRongWire.Plugin)
            && FrameValues.TryText(request.Body["mgs"], out var written)
            && TaiXiu.TaiXiuChatCommand.Line(written.Trim()) is { Length: <= MaxLength } line)
        {
            narrator.TellChat(request.Session!.DisplayName, line);
        }

        return Task.FromResult<Closing?>(null);
    }

    /// <summary>Too many lines: the client puts these words in its chat box (SDBViewController.ts:704).</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        why == Unserved.OverBudget ? request.Reply(SunRongFrames.Error(SunRongMessages.ChatSpam)) : null;
}

/// <summary>FETCH_CHAT_HISTORY 1959: the last lines this host told the room, oldest first; kept in memory only. The client asks after every 1950 (SDBViewController.ts:710).</summary>
internal sealed class SunRongChatHistoryCommand(SunRongNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(request.Reply(SunRongFrames.ChatHistory(narrator.ChatLines)));

    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(SunRongFrames.ChatHistory([])) : null;
}

/// <summary>
/// FETCH_LIST_PLAYER 1968, <c>{limit, skip}</c> (SDBUserOnlinePopup.ts:70-79): who is in the room on this host. Answered empty when it
/// cannot be read: the client steps back a page (SDBUserOnlinePopup.ts:81-94).
/// </summary>
internal sealed class SunRongPlayersCommand(SunRongNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>A page at most: the client asks 12 (9 standing).</summary>
    public const int MaxPage = 20;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var take = FrameValues.TryInteger(request.Body["limit"], out var limit) ? (int)Math.Clamp(limit, 1, MaxPage) : 12;
        var skip = FrameValues.TryInteger(request.Body["skip"], out var from) ? (int)Math.Clamp(from, 0, 100_000) : 0;
        try
        {
            return request.Reply(SunRongFrames.Players(await narrator.RoomPageAsync(skip, take, cancellationToken)));
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is not OperationCanceledException)
        {
            return request.Reply(SunRongFrames.Players([]));
        }
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(SunRongFrames.Players([])) : null;
}
