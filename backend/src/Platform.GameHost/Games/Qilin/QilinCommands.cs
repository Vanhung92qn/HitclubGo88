using System.Text.Json.Nodes;
using Games.Qilin;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Qilin;
using Platform.Protocol.Dual;
using Platform.Protocol.Qilin;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.Qilin;

/// <summary>
/// Kỳ Lân on the Dual gateway (docs/HOP-DONG-QILIN.md §3-4): gid 508, one plugin, its requests <c>[6,"ShakeDisk","QilinPlugin",{cmd,…}]</c>
/// (QilinGameData.ts:614-713). Its client opens a socket of its own (client patch: the Dual endpoint with the lobby's token); every
/// request needs it logged in. The client never sends 310, 1964 nor 1965: none is served.
/// </summary>
internal sealed class QilinDualGame(
    QilinSubscribeCommand subscribe,
    QilinUnsubscribeCommand unsubscribe,
    QilinBetCommand bet,
    QilinHistoryCommand betHistory,
    QilinTopCommand top,
    QilinJackpotHistoryCommand jackpotHistory,
    QilinChatCommand chat,
    QilinChatHistoryCommand chatHistory,
    QilinPlayersCommand players) : IDualGame
{
    /// <summary>Bets per PLAYER: ten at once, then one every 200 ms (as Rồng Hổ's); over it, "Thao tác quá nhanh, vui lòng thử lại."</summary>
    public static readonly RequestBudget Bets = new("qilin bets", 10, TimeSpan.FromMilliseconds(200), PerPlayer: true);

    /// <summary>Joins (1950) per socket: 3 at once, then one every 2 s. The client sends one at each login and each time its tab shows again.</summary>
    public static readonly RequestBudget Subscriptions = new("qilin subscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>The pages of its popups, per player: 5 at once, then one every 250 ms.</summary>
    public static readonly RequestBudget Queries = new("qilin queries", 5, TimeSpan.FromMilliseconds(250), PerPlayer: true);

    /// <summary>Chat lines per PLAYER: three at once, then one every 2 s.</summary>
    public static readonly RequestBudget Chats = new("qilin chat", 3, TimeSpan.FromSeconds(2), PerPlayer: true);

    public long GameId => QilinWire.GameId;

    public IReadOnlyList<string> Plugins { get; } = [QilinWire.Plugin];

    public IReadOnlyList<DualCommand> Commands { get; } =
    [
        new(QilinWire.Plugin, DualWire.Subscribe, QueueClass.Ordered, Subscriptions, RequiresLogin: true, subscribe),
        new(QilinWire.Plugin, DualWire.Unsubscribe, QueueClass.Ordered, Budget: null, RequiresLogin: true, unsubscribe),
        new(QilinWire.Plugin, QilinWire.SelfBet, QueueClass.Ordered, Bets, RequiresLogin: true, bet, Stakes: true),
        new(QilinWire.Plugin, DualWire.BetMulti, QueueClass.Ordered, Bets, RequiresLogin: true, bet, Stakes: true),
        new(QilinWire.Plugin, DualWire.BetHistory, QueueClass.Ordered, Queries, RequiresLogin: true, betHistory),
        new(QilinWire.Plugin, DualWire.FetchTop, QueueClass.Ordered, Queries, RequiresLogin: true, top),
        new(QilinWire.Plugin, DualWire.JackpotHistory, QueueClass.Ordered, Queries, RequiresLogin: true, jackpotHistory),
        new(QilinWire.Plugin, QilinWire.FetchChatHistory, QueueClass.Ordered, Queries, RequiresLogin: true, chatHistory),
        new(QilinWire.Plugin, QilinWire.HiddenPage, QueueClass.Ordered, Queries, RequiresLogin: true, players),
        // Droppable: nothing waits for a chat line, and one lost under load leaves nothing hanging.
        new(QilinWire.Plugin, DualWire.UserChat, QueueClass.Droppable, Chats, RequiresLogin: true, chat, Chats: true),
    ];
}

/// <summary>A request whose money outcome may be unknown: the same request again, with the same key, finds out (CLAUDE.md rule 10).</summary>
internal static class QilinRetry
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
/// SUBSCRIBE_GAME 1950: answered 1950 (the client leaves its waiting screen, asks the chat history), then USER_INFO 100 — the client's
/// only source of its own uid, name, avatar and gold, which it must have before the table to find itself in it (Q12, lead) — then the
/// table (202); the zone watches from now on. The game closed by its switch — or a switch that cannot be read (a brake that fails stays
/// shut, rule 16) — 369 after: the client shows its maintenance words and leaves 3 s later unless a round starts.
/// </summary>
internal sealed class QilinSubscribeCommand(QilinNarrator narrator, IGameSwitches switches, DatabaseWork database, BalanceReader balances)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var session = request.Session!;
        PlayerBalances balance;
        try
        {
            balance = await balances.AskAsync(session.PlayerId, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && (ex is OperationCanceledException || DatabaseWork.IsTransient(ex)))
        {
            // No 1950 without 100: the client asks again at its next show; its wait for the answer ends the game only after 15 s.
            return request.Reply(QilinFrames.Error(QilinMessages.Busy));
        }

        var open = await IsOpenAsync(cancellationToken);
        var watcher = narrator.Watch(session.PlayerId, session.DisplayName, request.Watches!);
        var first = Encode(
            request.Codec,
            [
                QilinFrames.Subscribed(),
                QilinFrames.UserInfo(session.PlayerId, session.DisplayName, Avatars.UrlFor(session.PlayerId), balance.Gold, balance.Safe),
            ]);
        if (request.Connection.Enqueue(first) is { } closing)
        {
            return closing;
        }

        var table = await watcher.AnswerAsync(request.Codec, cancellationToken);
        if (table.Length > 0 && request.Connection.Enqueue(table) is { } closed)
        {
            return closed;
        }

        return open ? null : request.Reply(QilinFrames.Maintenance());
    }

    /// <summary>Over its budget: a zone that does not watch yet watches from now, its table its first turn, after a pause.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why)
    {
        if (why == Unserved.OverBudget && !request.Watches!.IsWatching(QilinWire.Plugin))
        {
            narrator.RetryTable(narrator.Watch(request.Session!.PlayerId, request.Session.DisplayName, request.Watches));
        }

        return null;
    }

    private async Task<bool> IsOpenAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await database.BoundedAsync(token => switches.ReadAsync(QilinGame.GameId, token), cancellationToken) is { Open: true };
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}

/// <summary>UNSUBSCRIBE_GAME 1951: the zone stops watching (the client sends it when its app is hidden). The client reads no answer.</summary>
internal sealed class QilinUnsubscribeCommand : IZoneCommandHandler
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        request.Watches!.Unwatch(QilinWire.Plugin);
        return Task.FromResult<Closing?>(null);
    }
}

/// <summary>
/// BETTING_REQUEST 900 <c>{eid, v}</c> and BETTING_MULTI 1953 <c>{bs:[{eid, v}]}</c> (QilinGameData.ts:636-654): one request, taken whole
/// or refused whole in ONE ledger transaction (docs/THIET-KE-QILIN.md §8.1-8.2), on the round taking bets — the client names none. Answered
/// only after the COMMIT (rule 19): 900 with the chip ADDED, the gold after it and the gate's total on the table; 1953 with the player's
/// TOTAL on each gate it touched and the gold — never <c>ps</c> nor <c>ets</c> (with them the client clears its bets when it is not
/// listed). A refusal is the banner of §12.
/// </summary>
internal sealed class QilinBetCommand(
    [FromKeyedServices(QilinGame.GameId)] IQilinRoundStore store,
    QilinNarrator narrator,
    DatabaseWork database,
    QilinMetrics metrics,
    TimeProvider time) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>
    /// Whether <paramref name="round"/> opened after the request was read off the socket at <paramref name="readAt"/>: then the player
    /// could not have seen it, and the request — queued behind a stall while its own round closed and the next opened — is not for it.
    /// The client names no round in 900 or 1953 (docs/HOP-DONG-QILIN.md §5.4), so this stands in for Sun Rồng's <c>sid</c> check.
    /// Both clocks are the one machine's (the host's, and the database's <c>clock_timestamp()</c> that stamped the opening).
    /// </summary>
    internal static bool OpenedAfter(QilinRoundRecord round, DateTimeOffset readAt) => round.Times.Opens > readAt;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var multi = request.Body["bs"] is not null;
        if (StakesOf(request.Body) is not { } stakes || !BetAdmission.IsWellFormed(stakes))
        {
            metrics.Bet("malformed");
            return request.Reply(QilinFrames.Error(QilinMessages.BadBet));
        }

        // The round is read once: every attempt names it, so a retry finds what an attempt did whatever the round has become since.
        QilinRoundRecord? round;
        try
        {
            round = await database.BoundedAsync(store.ReadLatestRoundAsync, cancellationToken);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return request.Reply(QilinFrames.Error(QilinMessages.Busy));
        }

        if (round is not { Status: QilinRoundStatus.Open } open)
        {
            metrics.Bet(nameof(BetRefusal.BettingClosed));
            return request.Reply(QilinFrames.Error(QilinMessages.BettingClosed));
        }

        if (request.ReadAt != 0 && OpenedAfter(open, time.GetUtcNow() - time.GetElapsedTime(request.ReadAt)))
        {
            metrics.Bet("unseen");
            return request.Reply(QilinFrames.Error(QilinMessages.BettingClosed));
        }

        var session = request.Session!;
        // ONE request, one key, for every attempt: an attempt whose outcome is not known is found by the next — never applied again under
        // another key (CLAUDE.md rule 10). The key is made here, outside the attempts.
        var bet = new QilinBetRequest(Guid.NewGuid(), open.Id, open.Gn, session.LoginId, session.PlayerId, stakes);
        var placed = await QilinRetry.AskAsync(token => store.PlaceBetAsync(bet, token), database, cancellationToken);
        if (placed is null)
        {
            // Nobody knows if it went in: the table, read again, shows the zone what stands (CLAUDE.md rule 10).
            metrics.Bet("unknown");
            narrator.Refresh(request.Watches);
            return request.Reply(QilinFrames.Error(QilinMessages.Busy));
        }

        if (placed.Refusal is { } refusal)
        {
            metrics.Bet(refusal.ToString());
            return request.Reply(QilinFrames.Error(refusal switch
            {
                BetRefusal.InsufficientFunds => QilinMessages.NoFunds,
                BetRefusal.OverLimit => QilinMessages.OverLimit,
                BetRefusal.BelowMinimum or BetRefusal.Malformed => QilinMessages.BadBet,
                BetRefusal.SessionEnded => QilinMessages.SessionEnded,
                _ => QilinMessages.BettingClosed,
            }));
        }

        metrics.Bet(placed.AlreadyTaken ? "again" : "taken");
        if (placed.Balance is not { } gold)
        {
            // Found already taken: its balance was not read under the lock. The table shows the zone where it stands.
            narrator.Refresh(request.Watches);
            return null;
        }

        if (multi)
        {
            return request.Reply(QilinFrames.BetMulti(
                gold, [.. stakes.Select(stake => new QilinStake((int)stake.Gate, placed.Holding.GetValueOrDefault((int)stake.Gate)))]));
        }

        var chip = stakes[0];
        var total = await GateTotalOrNoneAsync(open.Id, (int)chip.Gate, cancellationToken);
        return request.Reply(QilinFrames.SelfBet((int)chip.Gate, chip.Amount, gold, total ?? placed.Holding.GetValueOrDefault((int)chip.Gate)));
    }

    /// <summary>
    /// The gate's total on the table after the bet, for <c>teb</c>: the client sets it, so the next 901 flies only the others' chips. A
    /// read that fails gives the player's own total: never less than what the gate holds of it.
    /// </summary>
    private async Task<long?> GateTotalOrNoneAsync(long roundId, int gate, CancellationToken cancellationToken)
    {
        try
        {
            var money = await database.BoundedAsync(token => store.ReadTableMoneyAsync(roundId, token), cancellationToken);
            return money.Gates.FirstOrDefault(total => total.Gate == gate).Stake is > 0 and var stake ? stake : null;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && DatabaseWork.IsTransient(ex))
        {
            return null;
        }
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        request.Reply(QilinFrames.Error(why == Unserved.OverBudget ? QilinMessages.TooFast : QilinMessages.Busy));

    /// <summary>The request's stakes: 900's one chip <c>{eid, v}</c>, or 1953's list <c>bs</c>. Any other shape is none.</summary>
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
        FrameValues.TryInteger(item["eid"], out var gate) && Gates.IsValid((int)Math.Clamp(gate, -1, Gates.Count))
        && FrameValues.TryInteger(item["v"], out var amount)
            ? new BetStake(Gates.Of((int)gate), amount)
            : null;
}

/// <summary>FETCH_BETTING_HISTORY 1954, <c>{limit, skip}</c> (the client asks 7 to know a next page of 6): the reader's rounds, refunds included.</summary>
internal sealed class QilinHistoryCommand([FromKeyedServices(QilinGame.GameId)] QilinHistoryStore history, DatabaseWork database)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The lines of one page at most: the client asks 7.</summary>
    public const int MaxPage = 10;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var take = FrameValues.TryInteger(request.Body["limit"], out var limit) ? (int)Math.Clamp(limit, 1, MaxPage) : 7;
        var skip = FrameValues.TryInteger(request.Body["skip"], out var from) ? (int)Math.Clamp(from, 0, 100_000) : 0;
        QilinPlayerHistoryPage page;
        try
        {
            page = await database.BoundedAsync(token => history.ReadPlayerHistoryAsync(request.Session!.PlayerId, skip, take, token), cancellationToken);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return request.Reply(QilinFrames.BetHistory([]));
        }

        return request.Reply(QilinFrames.BetHistory([.. page.Rounds.Select(Line)]));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(QilinFrames.BetHistory([])) : null;

    private static QilinHistoryItem Line(QilinPlayerRound round) =>
        new(
            round.Gn,
            round.FirstBetAt.ToUnixTimeMilliseconds(),
            [.. round.Gates.Select(gate => new QilinStake((int)gate.Gate, gate.Stake))],
            round.Net,
            round.Stop is { } stop ? (int)Board.ColourOf(stop) : null,
            round.Stop is { } tile ? (int)Board.ParityOf(tile) : null);
}

/// <summary>
/// FETCH_TOP_PLAYERS 1960, <c>{t:"BET"}</c>: the day's best net winners — the client's column is "Tiền thắng" — read at most once every
/// <see cref="Kept"/> for the whole host, on the business day of <see cref="BusinessCalendar"/>.
/// </summary>
internal sealed class QilinTopCommand(
    [FromKeyedServices(QilinGame.GameId)] QilinHistoryStore history,
    DatabaseWork database,
    BusinessCalendar calendar,
    TimeProvider time,
    QilinBotOptions bots,
    QilinVirtualTop virtualTop) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The lines of the ranking: the client shows 10.</summary>
    public const int Count = 10;

    public static readonly TimeSpan Kept = TimeSpan.FromSeconds(10);

    private IReadOnlyList<QilinRank> _last = [];
    private long _readAt;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _readAt) != 0 && time.GetElapsedTime(Volatile.Read(ref _readAt)) < Kept)
        {
            return request.Reply(QilinFrames.Top(Volatile.Read(ref _last)));
        }

        try
        {
            var now = time.GetUtcNow();
            var day = calendar.BusinessDayOf(now);
            var winners = await database.BoundedAsync(
                token => history.ReadTopWinnersAsync(calendar.StartOf(day), calendar.StartOf(day.AddDays(1)), Count, token), cancellationToken);
            var racers = virtualTop.Shows(bots) ? await virtualTop.StandingsAsync(now, cancellationToken) : [];
            Volatile.Write(ref _last, RanksOf(winners, racers));
            Volatile.Write(ref _readAt, time.GetTimestamp());
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            // The last ranking read: a popup waits for an answer.
        }

        return request.Reply(QilinFrames.Top(Volatile.Read(ref _last)));
    }

    /// <summary>The <see cref="Count"/> best of the real winners and the racers together, by amount, ties by player id, ranked from 1.</summary>
    public static IReadOnlyList<QilinRank> RanksOf(IReadOnlyList<QilinWinner> winners, IReadOnlyList<QilinWinner> racers) =>
    [
        .. winners.Concat(racers)
            .OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId).Take(Count)
            .Select((winner, index) => new QilinRank(index + 1, winner.DisplayName, winner.Net)),
    ];

    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(QilinFrames.Top(Volatile.Read(ref _last))) : null;
}

/// <summary>FETCH_JP_HISTORY 1963: the jackpot's pops — none until the jackpot comes (step 8). The popup waits for an answer.</summary>
internal sealed class QilinJackpotHistoryCommand(QilinJackpot jackpot) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The most pops one page reads: the popup asks 7 to know a next page of 6.</summary>
    public const int MaxPage = 7;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var take = FrameValues.TryInteger(request.Body["limit"], out var limit) ? (int)Math.Clamp(limit, 1, MaxPage) : MaxPage;
        var skip = FrameValues.TryInteger(request.Body["skip"], out var from) ? (int)Math.Clamp(from, 0, 100_000) : 0;
        IReadOnlyList<QilinJackpotPopLine> pops;
        try
        {
            pops = (await jackpot.HistoryAsync(skip, take, cancellationToken)).Pops;
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            pops = [];
        }

        return request.Reply(QilinFrames.JackpotHistory([.. pops.Select(pop => new QilinJackpotPopShown(
            pop.At,
            pop.Amount,
            [(int)pop.Gate, (int)pop.Gate, (int)pop.Gate],
            [.. pop.Winners.Select(winner => new QilinJackpotWinnerShown(winner.DisplayName, winner.Won, winner.Stake))]))]));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(QilinFrames.JackpotHistory([])) : null;
}

/// <summary>
/// CHAT 102, <c>{mgs}</c>: told to every zone in the room here, its writer's too (the client never shows its own line itself). Only from a
/// zone in the room, at most the client's own 50 characters, one showable line. Nothing answers a line.
/// </summary>
internal sealed class QilinChatCommand(QilinNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The longest line the client sends (its EditBox's <c>_maxLength</c>).</summary>
    public const int MaxLength = 50;

    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (request.Watches!.IsWatching(QilinWire.Plugin)
            && FrameValues.TryText(request.Body["mgs"], out var written)
            && TaiXiu.TaiXiuChatCommand.Line(written.Trim()) is { Length: <= MaxLength } line)
        {
            narrator.TellChat(request.Session!.PlayerId, request.Session.DisplayName, line);
        }

        return Task.FromResult<Closing?>(null);
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        why == Unserved.OverBudget ? request.Reply(QilinFrames.Error(QilinMessages.ChatSpam)) : null;
}

/// <summary>FETCH_CHAT_HISTORY 1969: the last lines this host told the room, oldest first; kept in memory only. The client asks after every 1950.</summary>
internal sealed class QilinChatHistoryCommand(QilinNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(request.Reply(QilinFrames.ChatHistory(narrator.ChatLines)));

    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(QilinFrames.ChatHistory([])) : null;
}

/// <summary>
/// UPDATE_HIDDEN_USER_ONLINE 1106, <c>{L, S}</c> (the popup asks 13 from <c>S</c>, 12 a page): who is in the room on this host, with their
/// gold read now. Answered empty when it cannot be read.
/// </summary>
internal sealed class QilinPlayersCommand(QilinNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>A page at most: the client asks 13.</summary>
    public const int MaxPage = 20;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var take = FrameValues.TryInteger(request.Body["L"], out var limit) ? (int)Math.Clamp(limit, 1, MaxPage) : 13;
        var skip = FrameValues.TryInteger(request.Body["S"], out var from) ? (int)Math.Clamp(from, 0, 100_000) : 0;
        try
        {
            return request.Reply(QilinFrames.HiddenPage(await narrator.RoomPageAsync(skip, take, cancellationToken)));
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is not OperationCanceledException)
        {
            return request.Reply(QilinFrames.HiddenPage([]));
        }
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(QilinFrames.HiddenPage([])) : null;
}
