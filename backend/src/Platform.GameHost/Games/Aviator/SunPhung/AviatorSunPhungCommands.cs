using System.Text.Json;
using System.Text.Json.Nodes;
using Games.Aviator;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Aviator;
using Platform.Protocol.Aviator.SunPhung;
using Platform.Protocol.Dual;

namespace Platform.GameHost.Games.Aviator.SunPhung;

/// <summary>
/// Aviator on the gateway its zone "XGame" shares with the Dual zone (docs/THIET-KE-AVIATOR.md §4): gid 506, one plugin, its requests
/// <c>[6,"XGame","SunPhungPlugin",{cmd,…}]</c> (AviatorNetWorkHandler.ts:185-283). Its client opens a socket of its own; every request needs
/// it logged in: the client joins only once its LogIn is answered (AviatorNetWorkHandler.ts:292).
/// </summary>
internal sealed class AviatorSunPhungXGame(
    AviatorSunPhungSubscribeCommand subscribe,
    AviatorSunPhungUnsubscribeCommand unsubscribe,
    AviatorSunPhungBetCommand bet,
    AviatorSunPhungCashOutCommand cashOut,
    AviatorSunPhungAutoCashOutCommand autoCashOut,
    AviatorSunPhungHistoryCommand betHistory,
    AviatorSunPhungTopCommand top,
    AviatorSunPhungJackpotHistoryCommand jackpotHistory,
    AviatorSunPhungChatCommand chat,
    AviatorSunPhungBragCommand brag,
    AviatorSunPhungChatHistoryCommand chatHistory,
    AviatorSunPhungPlayersCommand players) : IDualGame
{
    /// <summary>Bets per PLAYER: the client sends at most one a panel a round; this only stops a flood.</summary>
    public static readonly RequestBudget Bets = new("aviator bets", 10, TimeSpan.FromMilliseconds(200), PerPlayer: true);

    /// <summary>Cash-outs and automatic rates per PLAYER: generous, a player's money waits on them; over it the words say so, never silence.</summary>
    public static readonly RequestBudget CashOuts = new("aviator cash-outs", 20, TimeSpan.FromMilliseconds(100), PerPlayer: true);

    /// <summary>Joins (1950) per socket: 3 at once, then one every 2 s. The client sends one at each login and each reconnection.</summary>
    public static readonly RequestBudget Subscriptions = new("aviator subscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>The pages of its popups, per player: 5 at once, then one every 250 ms.</summary>
    public static readonly RequestBudget Queries = new("aviator queries", 5, TimeSpan.FromMilliseconds(250), PerPlayer: true);

    /// <summary>Chat lines and brags per PLAYER: three at once, then one every 2 s. Over it a line is dropped without a word.</summary>
    public static readonly RequestBudget Chats = new("aviator chat", 3, TimeSpan.FromSeconds(2), PerPlayer: true);

    public long GameId => AviatorSunPhungWire.GameId;

    public IReadOnlyList<string> Plugins { get; } = [AviatorSunPhungWire.Plugin];

    public IReadOnlyList<DualCommand> Commands { get; } =
    [
        new(AviatorSunPhungWire.Plugin, DualWire.Subscribe, QueueClass.Ordered, Subscriptions, RequiresLogin: true, subscribe),
        new(AviatorSunPhungWire.Plugin, DualWire.Unsubscribe, QueueClass.Ordered, Budget: null, RequiresLogin: true, unsubscribe),
        new(AviatorSunPhungWire.Plugin, AviatorSunPhungWire.Bet, QueueClass.Ordered, Bets, RequiresLogin: true, bet, Stakes: true),
        new(AviatorSunPhungWire.Plugin, AviatorSunPhungWire.CashOut, QueueClass.Ordered, CashOuts, RequiresLogin: true, cashOut),
        new(AviatorSunPhungWire.Plugin, AviatorSunPhungWire.AutoCashOut, QueueClass.Ordered, CashOuts, RequiresLogin: true, autoCashOut),
        new(AviatorSunPhungWire.Plugin, DualWire.BetHistory, QueueClass.Ordered, Queries, RequiresLogin: true, betHistory),
        new(AviatorSunPhungWire.Plugin, DualWire.FetchTop, QueueClass.Ordered, Queries, RequiresLogin: true, top),
        new(AviatorSunPhungWire.Plugin, DualWire.JackpotHistory, QueueClass.Ordered, Queries, RequiresLogin: true, jackpotHistory),
        new(AviatorSunPhungWire.Plugin, AviatorSunPhungWire.ChatHistory, QueueClass.Ordered, Queries, RequiresLogin: true, chatHistory),
        new(AviatorSunPhungWire.Plugin, AviatorSunPhungWire.Players, QueueClass.Ordered, Queries, RequiresLogin: true, players),
        // Droppable: nothing waits for a chat line, and one lost under load leaves nothing hanging.
        new(AviatorSunPhungWire.Plugin, AviatorSunPhungWire.Chat, QueueClass.Droppable, Chats, RequiresLogin: true, chat, Chats: true),
        new(AviatorSunPhungWire.Plugin, AviatorSunPhungWire.Brag, QueueClass.Droppable, Chats, RequiresLogin: true, brag, Chats: true),
    ];
}

/// <summary>A request whose money outcome may be unknown: the same request again, with the same key, finds out (CLAUDE.md rule 10).</summary>
internal static class AviatorSunPhungRetry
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

/// <summary>SUBSCRIBE_INFO 1950: answered 1950, then the table and the player's numbers; the zone watches from now on. The game's switch is read here: closed, or not readable (a brake that fails stays shut, rule 16), the answer is MAINTAIN (369), and the client comes back by itself every 6 s (AviatorMaintain.ts:44, 57).</summary>
internal sealed class AviatorSunPhungSubscribeCommand(AviatorSunPhungNarrator narrator, IGameSwitches switches, DatabaseWork database) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!await IsOpenAsync(cancellationToken))
        {
            request.Watches!.Unwatch(AviatorSunPhungWire.Plugin);
            return request.Reply(AviatorSunPhungFrames.Subscribed()) ?? request.Reply(AviatorSunPhungFrames.Maintenance());
        }

        var session = request.Session!;
        var watcher = narrator.Watch(session.PlayerId, session.DisplayName, request.Watches!);
        if (request.Reply(AviatorSunPhungFrames.Subscribed()) is { } closing)
        {
            return closing;
        }

        var table = await watcher.AnswerAsync(request.Codec, cancellationToken);
        return table.Length == 0 ? null : request.Connection.Enqueue(table);
    }

    /// <summary>Over its budget: answered all the same, and a zone that does not watch yet watches from now, its table its first turn, after a pause.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why)
    {
        if (why != Unserved.OverBudget)
        {
            return null;
        }

        if (!request.Watches!.IsWatching(AviatorSunPhungWire.Plugin))
        {
            narrator.RetryTable(narrator.Watch(request.Session!.PlayerId, request.Session.DisplayName, request.Watches));
        }

        return request.Reply(AviatorSunPhungFrames.Subscribed());
    }

    private async Task<bool> IsOpenAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await database.BoundedAsync(token => switches.ReadAsync(AviatorSunPhungGame.GameId, token), cancellationToken) is { Open: true };
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}

/// <summary>UNSUBSCRIBE_INFO 1951: the zone stops watching, and the answer is what takes the client back to the lobby (AviatorController.ts:177-181). Its open bets stay: an automatic rate is still paid.</summary>
internal sealed class AviatorSunPhungUnsubscribeCommand : IZoneCommandHandler
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        request.Watches!.Unwatch(AviatorSunPhungWire.Plugin);
        return Task.FromResult(request.Reply(AviatorSunPhungFrames.Left()));
    }
}

/// <summary>BET 900, <c>{eid, v, mul}</c> (AviatorNetWorkHandler.ts:192-200). Answered 900 only after the COMMIT (rule 19), or words.</summary>
internal sealed class AviatorSunPhungBetCommand(
    [FromKeyedServices(AviatorSunPhungGame.GameId)] IAviatorRoundStore store,
    AviatorSunPhungNarrator narrator,
    DatabaseWork database,
    BalanceReader balances,
    [FromKeyedServices(AviatorSunPhungGame.GameId)] AviatorMetrics metrics) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!FrameValues.TryInteger(request.Body["eid"], out var panel)
            || !FrameValues.TryInteger(request.Body["v"], out var stake)
            || !AviatorSunPhungRate.TryRead(request.Body["mul"], out var auto))
        {
            return request.Reply(AviatorSunPhungFrames.Error(AviatorSunPhungMessages.BadData));
        }

        switch (BetAdmission.Check(panel, stake, auto))
        {
            case BetVerdict.BadPanel or BetVerdict.BadRate:
                return request.Reply(AviatorSunPhungFrames.Error(AviatorSunPhungMessages.BadData));
            case BetVerdict.BadStake:
                return request.Reply(AviatorSunPhungFrames.Error(AviatorSunPhungMessages.BadStake));
        }

        var session = request.Session!;
        // The round is read once: every attempt names it, so a retry finds what an attempt did whatever the round has become since.
        long? round;
        try
        {
            round = await database.BoundedAsync(store.ReadBettingRoundAsync, cancellationToken);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return request.Reply(AviatorSunPhungFrames.Error(AviatorSunPhungMessages.Busy));
        }

        if (round is not { } roundId)
        {
            metrics.Bet(nameof(AviatorBetRefusal.Closed));
            return request.Reply(AviatorSunPhungFrames.Error(AviatorSunPhungMessages.BettingClosed));
        }

        var placed = await AviatorSunPhungRetry.AskAsync(
            token => store.PlaceBetAsync(new AviatorBetRequest(session.PlayerId, session.LoginId, (int)panel, stake, auto), roundId, token), database, cancellationToken);
        if (placed is null)
        {
            // Nobody knows if it went in: the table, read again, shows the zone what stands (CLAUDE.md rule 10).
            metrics.Bet("unknown");
            narrator.Refresh(request.Watches);
            return request.Reply(AviatorSunPhungFrames.Error(AviatorSunPhungMessages.Busy));
        }

        if (placed.Refusal is { } refusal)
        {
            metrics.Bet(refusal.ToString());
            return request.Reply(AviatorSunPhungFrames.Error(refusal switch
            {
                AviatorBetRefusal.NoFunds => AviatorSunPhungMessages.NoFunds,
                AviatorBetRefusal.PanelTaken => AviatorSunPhungMessages.BadStake,
                AviatorBetRefusal.LoginEnded => AviatorSunPhungMessages.SessionEnded,
                _ => AviatorSunPhungMessages.BettingClosed,
            }));
        }

        metrics.Bet(placed.AlreadyTaken ? "again" : "taken");
        var balance = placed.Balance ?? (await balances.AskAsync(session.PlayerId, cancellationToken)).Gold;
        return request.Reply(AviatorSunPhungFrames.BetTaken(panel, placed.Stake, balance));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        request.Reply(AviatorSunPhungFrames.Error(why == Unserved.OverBudget ? AviatorSunPhungMessages.TooFast : AviatorSunPhungMessages.Busy));
}

/// <summary>Reads a client's automatic rate from the wire.</summary>
internal static class AviatorSunPhungRate
{
    /// <summary>Absent or 0 is none; a number of two decimals is that rate in whole hundredths.</summary>
    public static bool TryRead(JsonNode? node, out int? rate)
    {
        rate = null;
        if (node is null)
        {
            return true;
        }

        return node is JsonValue value
            && value.GetValueKind() == JsonValueKind.Number
            && value.TryGetValue<double>(out var wire)
            && BetAdmission.TryReadAutoRate(wire, AviatorSunPhungGame.Production.Version.Curve.Cap, out rate);
    }
}

/// <summary>TAKE_PROFIT 1952, <c>{eid}</c>: the hand's cash-out (AviatorNetWorkHandler.ts:202-208). The server is the referee, at its rate of the moment it holds the round's row (docs/THIET-KE-AVIATOR.md §7). Measured from the frame read off the socket to the COMMIT (§8.4).</summary>
internal sealed class AviatorSunPhungCashOutCommand(
    [FromKeyedServices(AviatorSunPhungGame.GameId)] IAviatorRoundStore store,
    AviatorSunPhungNarrator narrator,
    DatabaseWork database,
    BalanceReader balances,
    TimeProvider time,
    [FromKeyedServices(AviatorSunPhungGame.GameId)] AviatorMetrics metrics) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!FrameValues.TryInteger(request.Body["eid"], out var panel) || !BetAdmission.IsPanel(panel))
        {
            return request.Reply(AviatorSunPhungFrames.Error(AviatorSunPhungMessages.BadData));
        }

        return await CashOutAsync(request, (int)panel, cancellationToken);
    }

    /// <summary>The cash-out itself, and its answer: also what a rate already passed comes to (<see cref="AviatorSunPhungAutoCashOutCommand"/>).</summary>
    public async Task<Closing?> CashOutAsync(ZoneRequest request, int panel, CancellationToken cancellationToken)
    {
        var session = request.Session!;
        var attempts = 0;
        var outcome = await AviatorSunPhungRetry.AskAsync(
            token =>
            {
                attempts++;
                return store.CashOutAsync(session.PlayerId, panel, token);
            },
            database,
            cancellationToken);
        if (outcome is null)
        {
            // Nobody knows if it went in: the table, read again with the balance, shows the zone what stands (CLAUDE.md rule 10).
            metrics.CashOut("unknown");
            narrator.Refresh(request.Watches);
            return request.Reply(AviatorSunPhungFrames.Error(AviatorSunPhungMessages.Busy));
        }

        metrics.CashOut(outcome.Fate.ToString());
        if (outcome.Fate == AviatorCashOutFate.AlreadyCashedOut && attempts == 1)
        {
            // Paid before this request: its 1952 went out, and the client's second (a double click, or 1953 and 1952 together, BetDefault:605) would draw a second
            // win. A retry of this very request, whose first attempt may have paid, is answered below.
            return null;
        }

        if (outcome.Fate is AviatorCashOutFate.CashedOut or AviatorCashOutFate.AlreadyCashedOut)
        {
            if (request.ReadAt != 0)
            {
                metrics.CashOutLatency(time.GetElapsedTime(request.ReadAt));
            }

            var balance = outcome.Balance ?? (await balances.AskAsync(session.PlayerId, cancellationToken)).Gold;
            return request.Reply(AviatorSunPhungFrames.CashedOut(session.PlayerId, session.DisplayName, panel, outcome.Rate!.Value, outcome.Won!.Value, balance));
        }

        return request.Reply(AviatorSunPhungFrames.Error(outcome.Fate switch
        {
            AviatorCashOutFate.TooLate => AviatorSunPhungMessages.Dead,
            AviatorCashOutFate.TooEarly => AviatorSunPhungMessages.NotFlying,
            _ => AviatorSunPhungMessages.BadData,
        }));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        request.Reply(AviatorSunPhungFrames.Error(why == Unserved.OverBudget ? AviatorSunPhungMessages.TooFast : AviatorSunPhungMessages.Busy));
}

/// <summary>
/// AUTO_TAKE_PROFIT 1953, <c>{eid, cc, mul}</c> (AviatorNetWorkHandler.ts:210-218): <c>cc</c> 0 sets the panel's automatic rate, 1 clears it. No
/// answer: the client reads none. A rate the bird has already passed is a cash-out now at the rate of now (the client sends its 1952 right
/// behind, AviatorGamePlayBetDefault.ts:605, and that one finds it done). Nothing to set it on, or too late: nothing is said.
/// </summary>
internal sealed class AviatorSunPhungAutoCashOutCommand(
    [FromKeyedServices(AviatorSunPhungGame.GameId)] IAviatorRoundStore store,
    AviatorSunPhungCashOutCommand cashOut,
    DatabaseWork database) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!FrameValues.TryInteger(request.Body["eid"], out var panel) || !BetAdmission.IsPanel(panel)
            || !FrameValues.TryInteger(request.Body["cc"], out var clear)
            || !AviatorSunPhungRate.TryRead(request.Body["mul"], out var asked)
            || !BetAdmission.IsAutoRate(asked))
        {
            return null;
        }

        var rate = clear == 0 ? asked : null;
        if (clear == 0 && rate is null)
        {
            return null;
        }

        var session = request.Session!;
        AviatorAutoFate fate;
        try
        {
            fate = await database.BoundedAsync(token => store.SetAutoRateAsync(session.PlayerId, (int)panel, rate, token), cancellationToken);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return request.Reply(AviatorSunPhungFrames.Error(AviatorSunPhungMessages.Busy));
        }

        return fate == AviatorAutoFate.CashOutNow ? await cashOut.CashOutAsync(request, (int)panel, cancellationToken) : null;
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        request.Reply(AviatorSunPhungFrames.Error(why == Unserved.OverBudget ? AviatorSunPhungMessages.TooFast : AviatorSunPhungMessages.Busy));
}

/// <summary>GET_BET_HISTORY 1954, <c>{limit, skip}</c> (AviatorHistoryBetView.ts:92-119). Always answered; empty when the database fails.</summary>
internal sealed class AviatorSunPhungHistoryCommand([FromKeyedServices(AviatorSunPhungGame.GameId)] AviatorHistoryStore history, DatabaseWork database)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The lines of one page at most: the client asks 6.</summary>
    public const int MaxPage = 10;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var take = FrameValues.TryInteger(request.Body["limit"], out var limit) ? (int)Math.Clamp(limit, 1, MaxPage) : 6;
        var skip = FrameValues.TryInteger(request.Body["skip"], out var from) ? (int)Math.Clamp(from, 0, 100_000) : 0;
        AviatorPlayerHistoryPage page;
        try
        {
            page = await database.BoundedAsync(token => history.ReadPlayerBetsAsync(request.Session!.PlayerId, skip, take, token), cancellationToken);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return request.Reply(AviatorSunPhungFrames.History(0, []));
        }

        return request.Reply(AviatorSunPhungFrames.History(page.Total, [.. page.Bets.Select(Line)]));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(AviatorSunPhungFrames.History(0, [])) : null;

    /// <summary>The client takes the stake from <c>wm</c> when <c>aM</c> is 0 (AviatorHistoryBetView.ts:106): a lost bet says its stake, negative.</summary>
    private static AviatorSunPhungHistoryLine Line(AviatorPlayerBet bet) => bet.Status switch
    {
        AviatorBetStatus.CashedOut => new AviatorSunPhungHistoryLine(bet.Gn, bet.CrashRate, bet.CashRate!.Value, bet.Won!.Value),
        AviatorBetStatus.Refunded => new AviatorSunPhungHistoryLine(bet.Gn, bet.CrashRate, RateCurve.Least, bet.Stake),
        _ => new AviatorSunPhungHistoryLine(bet.Gn, bet.CrashRate, 0, -bet.Stake),
    };
}

/// <summary>FETCH_TOP 1960, <c>{t:"BET"}</c> (AviatorRankingView.ts:60-73): the day's top winners, read at most once every <see cref="Kept"/> for the whole host, on the business day of <see cref="BusinessCalendar"/>.</summary>
internal sealed class AviatorSunPhungTopCommand(
    [FromKeyedServices(AviatorSunPhungGame.GameId)] AviatorHistoryStore history,
    DatabaseWork database,
    BusinessCalendar calendar,
    AviatorSunPhungBotOptions bots,
    AviatorSunPhungVirtualTop virtualTop,
    TimeProvider time) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The lines of the ranking: the client stops past 25.</summary>
    public const int Count = 25;

    public static readonly TimeSpan Kept = TimeSpan.FromSeconds(10);

    private IReadOnlyList<AviatorSunPhungRankLine> _last = [];
    private long _readAt;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (_readAt != 0 && time.GetElapsedTime(Volatile.Read(ref _readAt)) < Kept)
        {
            return request.Reply(AviatorSunPhungFrames.Top(Volatile.Read(ref _last)));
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

        return request.Reply(AviatorSunPhungFrames.Top(Volatile.Read(ref _last)));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(AviatorSunPhungFrames.Top(Volatile.Read(ref _last))) : null;

    /// <summary>The <see cref="Count"/> best of the real winners and the racers together, by amount, ties by player id, ranked from 1.</summary>
    public static IReadOnlyList<AviatorSunPhungRankLine> RanksOf(IReadOnlyList<AviatorWinner> winners, IReadOnlyList<AviatorWinner> racers) =>
    [
        .. winners.Concat(racers)
            .OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId).Take(Count)
            .Select((winner, index) => new AviatorSunPhungRankLine(index + 1, winner.DisplayName, winner.Net)),
    ];
}

/// <summary>
/// FETCH_JP_HISTORY 1963, <c>{limit, skip}</c> (AviatorNetWorkHandler.ts:267-274; the scene pages by 5): the pops of rounds that ended, newest
/// first, with their largest shares; empty while the jackpot is off or the database fails. The popup waits for an answer
/// (AviatorJackpotHistoryPanel.ts:145-148).
/// </summary>
internal sealed class AviatorSunPhungJackpotHistoryCommand(AviatorSunPhungJackpot jackpot) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The pops of one page at most: the client asks 5.</summary>
    public const int MaxPage = 10;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var take = FrameValues.TryInteger(request.Body["limit"], out var limit) ? (int)Math.Clamp(limit, 1, MaxPage) : 5;
        var skip = FrameValues.TryInteger(request.Body["skip"], out var from) ? (int)Math.Clamp(from, 0, 100_000) : 0;
        (IReadOnlyList<AviatorJackpotPopLine> Pops, long Count) page;
        try
        {
            page = await jackpot.HistoryAsync(skip, take, cancellationToken);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return request.Reply(AviatorSunPhungFrames.NoJackpots());
        }

        return request.Reply(AviatorSunPhungFrames.Jackpots(
            [
                .. page.Pops.Select(pop => new AviatorSunPhungJackpotPopShown(
                    pop.At, pop.Gn, pop.Amount, pop.CrashRate, [.. pop.Winners.Select(winner => new AviatorSunPhungJackpotWinnerShown(winner.DisplayName, winner.Stake, winner.Won))])),
            ],
            page.Count));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(AviatorSunPhungFrames.NoJackpots()) : null;
}

/// <summary>
/// CHAT 102, <c>{mgs}</c> (AviatorNetWorkHandler.ts:220-226): told to every zone at the table here, its writer's too. Only from a zone at the table, at most
/// <see cref="MaxLength"/> characters, one showable line, and 🔴 never with the marks the client draws as a brag (AviatorChatItemView.ts:242, 256): a typed line must
/// not pass for one. Nothing answers a line.
/// </summary>
internal sealed class AviatorSunPhungChatCommand(AviatorSunPhungNarrator narrator) : IZoneCommandHandler
{
    /// <summary>The client's chat box takes 150 characters (the scene's EditBox _maxLength).</summary>
    public const int MaxLength = 150;

    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (request.Watches!.IsWatching(AviatorSunPhungWire.Plugin)
            && FrameValues.TryText(request.Body["mgs"], out var written)
            && TaiXiu.TaiXiuChatCommand.Line(written.Trim()) is { Length: <= MaxLength } line
            && AviatorSunPhungFrames.MayBeTyped(line))
        {
            narrator.TellChat(request.Session!.DisplayName, line);
        }

        return Task.FromResult<Closing?>(null);
    }
}

/// <summary>
/// KHOE 103, <c>{eid}</c> (AviatorNetWorkHandler.ts:228-234): the win of the panel's newest bet told as a chat line the client draws as a brag, from what the bet stored,
/// never from the client (docs/HOP-DONG-AVIATOR.md §5.7). Panel 3 is the jackpot's, which the core does not have. Its newest bet not a win: nothing.
/// </summary>
internal sealed class AviatorSunPhungBragCommand(
    AviatorSunPhungNarrator narrator,
    [FromKeyedServices(AviatorSunPhungGame.GameId)] AviatorHistoryStore history,
    DatabaseWork database) : IZoneCommandHandler
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!request.Watches!.IsWatching(AviatorSunPhungWire.Plugin)
            || !FrameValues.TryInteger(request.Body["eid"], out var panel)
            || !BetAdmission.IsPanel(panel))
        {
            return null;
        }

        var session = request.Session!;
        try
        {
            if (await database.BoundedAsync(token => history.ReadNewestWinAsync(session.PlayerId, (int)panel, token), cancellationToken) is { } win)
            {
                narrator.TellChat(session.DisplayName, AviatorSunPhungFrames.BragLine(win.Rate, win.Won));
            }
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            // Nobody waits for a brag: the button is gone, the line simply does not come.
        }

        return null;
    }
}

/// <summary>FETCH_CHAT_HISTORY 1969: the last lines this host told the table, oldest first; kept in memory only. The client asks after every table (AviatorChatController.ts:78-80).</summary>
internal sealed class AviatorSunPhungChatHistoryCommand(AviatorSunPhungNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(request.Reply(AviatorSunPhungFrames.ChatHistory(narrator.ChatLines)));

    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(AviatorSunPhungFrames.ChatHistory([])) : null;
}

/// <summary>FETCH_LIST_PLAYER 1106, <c>{L, S}</c> (AviatorNetWorkHandler.ts:276-283): who is at the table on this host. Answered empty when it cannot be read: <c>ps</c> is read unchecked.</summary>
internal sealed class AviatorSunPhungPlayersCommand(AviatorSunPhungNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>A page at most: the client asks 9.</summary>
    public const int MaxPage = 20;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var take = FrameValues.TryInteger(request.Body["L"], out var limit) ? (int)Math.Clamp(limit, 1, MaxPage) : 9;
        var skip = FrameValues.TryInteger(request.Body["S"], out var from) ? (int)Math.Clamp(from, 0, 100_000) : 0;
        try
        {
            return request.Reply(AviatorSunPhungFrames.Players(await narrator.RoomPageAsync(skip, take, cancellationToken)));
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is not OperationCanceledException)
        {
            return request.Reply(AviatorSunPhungFrames.Players([]));
        }
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(AviatorSunPhungFrames.Players([])) : null;
}
