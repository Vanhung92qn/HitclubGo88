using System.Text.Json.Nodes;
using Games.RongHo;
using Platform.Core.Time;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.RongHo;
using Platform.Protocol.Dual;
using Platform.Protocol.RongHo;

namespace Platform.GameHost.Games.RongHo;

/// <summary>
/// Rồng Hổ on the Dual gateway (docs/HOP-DONG-RONG-HO.md §2, docs/HOP-DONG-DUAL.md §3): gid 507, one plugin, and its requests —
/// <c>[6,"ShakeDisk","DragonTigerPlugin",{cmd,…}]</c> (RongHoNetworkHandler.ts:145-199; RHViewController.ts:959-968,
/// 1623-1642). Its client opens a socket of its own, which logs in as the Dual socket does; every request needs it logged in:
/// the client sends them only once its LogIn is answered (RHViewController.ts:510-517).
/// </summary>
internal sealed class RongHoDualGame(
    RongHoSubscribeCommand subscribe,
    RongHoUnsubscribeCommand unsubscribe,
    RongHoBetCommand bet,
    RongHoBetMultiCommand betMulti,
    RongHoBetHistoryCommand betHistory,
    RongHoTopCommand top,
    RongHoJackpotHistoryCommand jackpotHistory,
    RongHoChatCommand chat,
    RongHoChatHistoryCommand chatHistory) : IDualGame
{
    /// <summary>Bets per PLAYER, over every socket it holds on the host: 10 at once, then one every 200 ms — as Bầu Cua's (a chip a click).</summary>
    public static readonly RequestBudget Bets = new("rongho bets", 10, TimeSpan.FromMilliseconds(200), PerPlayer: true);

    /// <summary>
    /// Joins (1950) per socket: 3 at once, then one every 2 s. The client sends one at each login and each return to the page
    /// (RHViewController.ts:261-279, 510-517): each costs reads and a table frame.
    /// </summary>
    public static readonly RequestBudget Subscriptions = new("rongho subscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>The bet history, the jackpot history and the chat history: 5 at once, then one every 250 ms, per player.</summary>
    public static readonly RequestBudget Queries = new("rongho queries", 5, TimeSpan.FromMilliseconds(250), PerPlayer: true);

    /// <summary>The ranking: asked by every client at each 202, 200 and 907 (RHViewController.ts:541, 638, 788) — a shared read.</summary>
    public static readonly RequestBudget Ranks = new("rongho ranks", 5, TimeSpan.FromSeconds(1));

    /// <summary>Chat lines per PLAYER: three at once, then one every 2 s. Over it a line is dropped without a word.</summary>
    public static readonly RequestBudget Chats = new("rongho chat", 3, TimeSpan.FromSeconds(2), PerPlayer: true);

    public long GameId => RongHoWire.GameId;

    public IReadOnlyList<string> Plugins { get; } = [RongHoWire.Plugin];

    public IReadOnlyList<DualCommand> Commands { get; } =
    [
        // Ordered, never dropped: an unanswered join leaves the client's loading overlay up for good.
        new(RongHoWire.Plugin, DualWire.Subscribe, QueueClass.Ordered, Subscriptions, RequiresLogin: true, subscribe),
        new(RongHoWire.Plugin, DualWire.Unsubscribe, QueueClass.Ordered, Budget: null, RequiresLogin: true, unsubscribe),
        new(RongHoWire.Plugin, RongHoWire.SelfBet, QueueClass.Ordered, Bets, RequiresLogin: true, bet, Stakes: true),
        new(RongHoWire.Plugin, DualWire.BetMulti, QueueClass.Ordered, Bets, RequiresLogin: true, betMulti, Stakes: true),
        new(RongHoWire.Plugin, DualWire.BetHistory, QueueClass.Ordered, Queries, RequiresLogin: true, betHistory),
        new(RongHoWire.Plugin, DualWire.FetchTop, QueueClass.Ordered, Ranks, RequiresLogin: true, top),
        new(RongHoWire.Plugin, DualWire.JackpotHistory, QueueClass.Ordered, Queries, RequiresLogin: true, jackpotHistory),
        new(RongHoWire.Plugin, RongHoWire.FetchChatHistory, QueueClass.Ordered, Queries, RequiresLogin: true, chatHistory),
        // Droppable: nothing waits for a chat line, and one lost under load leaves nothing hanging.
        new(RongHoWire.Plugin, DualWire.UserChat, QueueClass.Droppable, Chats, RequiresLogin: true, chat, Chats: true),
    ];
}

/// <summary>
/// SUBSCRIBE_INFO 1950 — into the table (RongHoNetworkHandler.joinRoom): answered 1950, then the table as it stands (202); the
/// zone watches the game from now on. The game's switch is read here, as Bầu Cua thường reads its own at a join: closed — or
/// no row, or not readable (a brake that fails stays shut, CLAUDE.md rule 16) — the answer is MAINTAIN (369): the client shows
/// its maintenance screen and comes back by itself every 6 s (RHMaintain.ts:30-63).
/// </summary>
internal sealed class RongHoSubscribeCommand(RongHoNarrator narrator, IGameSwitches switches, DatabaseWork database) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!await IsOpenAsync(cancellationToken))
        {
            request.Watches!.Unwatch(RongHoWire.Plugin);
            return request.Reply(RongHoFrames.Subscribed()) ?? request.Reply(RongHoFrames.Maintenance());
        }

        var session = request.Session!;
        var watcher = narrator.Watch(session.PlayerId, session.DisplayName, request.Watches!);
        if (request.Reply(RongHoFrames.Subscribed()) is { } closing)
        {
            return closing;
        }

        var table = await watcher.AnswerAsync(request.Codec, cancellationToken);
        return table.Length == 0 ? null : request.Connection.Enqueue(table);
    }

    /// <summary>
    /// Over its budget: answered all the same — the overlay waits for it — and a zone that does not watch yet watches from now,
    /// its table its first turn, after a pause. Not logged in: nothing; the client joins again once it is.
    /// </summary>
    public Closing? Refuse(ZoneRequest request, Unserved why)
    {
        if (why != Unserved.OverBudget)
        {
            return null;
        }

        if (!request.Watches!.IsWatching(RongHoWire.Plugin))
        {
            narrator.RetryTable(narrator.Watch(request.Session!.PlayerId, request.Session.DisplayName, request.Watches));
        }

        return request.Reply(RongHoFrames.Subscribed());
    }

    private async Task<bool> IsOpenAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await database.BoundedAsync(token => switches.ReadAsync(RongHoGame.GameId, token), cancellationToken) is { Open: true };
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}

/// <summary>
/// UNSUBSCRIBE_INFO 1951 — out of the table (RongHoNetworkHandler.leaveRoom; the game closed — the client sends it twice, VC
/// 460-466 — or the page hidden): the zone stops watching. No answer: the client's handler does nothing (VC:506-508).
/// </summary>
internal sealed class RongHoUnsubscribeCommand : IZoneCommandHandler
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        request.Watches!.Unwatch(RongHoWire.Plugin);
        return Task.FromResult<Closing?>(null);
    }
}

/// <summary>
/// SELF_BET 900, <c>{eid, v}</c> — one chip, <c>v</c>, ADDED to gate <c>eid</c> (RHViewController.ts:959-968): a quick refusal from
/// what this host sees of the round, then the bet waits for its batch (<see cref="RongHoBetWriter"/>) and is answered only once
/// its fate is known — taken (900, after the COMMIT, CLAUDE.md rule 19) or refused (ERROR_MESSAGE, E8).
/// </summary>
/// <remarks><c>teb</c> is answered 0, which the client skips (VC:1481): the totals come with the next OTHERS_BET, within a second.</remarks>
internal sealed class RongHoBetCommand(
    [FromKeyedServices(RongHoGame.GameId)] RongHoRoundView rounds,
    [FromKeyedServices(RongHoGame.GameId)] RongHoBetWriter writer,
    [FromKeyedServices(RongHoGame.GameId)] RongHoOptions options,
    BalanceReader balances)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!RongHoBets.TryReadStake(request.Body, "eid", "v", out var stake))
        {
            return request.Reply(RongHoFrames.Error(RongHoMessages.InvalidBet));
        }

        var placed = await RongHoBets.PlaceAsync(request.Session!, rounds, writer, [stake], cancellationToken);
        return placed is { Round: { } round, Answer: { } answer }
            ? request.Reply(answer.Fate is RongHoBetFate.Taken or RongHoBetFate.AlreadyTaken
                ? RongHoFrames.SelfBet(stake.GateId, stake.Amount, await RongHoBets.GoldAsync(answer, request.Session!.PlayerId, balances, cancellationToken), gateTotal: 0)
                : RongHoFrames.Error(RongHoMessages.For(answer.Refusal ?? BetRefusal.BettingClosed, round.MinimumStake, options.Limits.Of(stake.GateId))))
            : request.Reply(RongHoFrames.Error(placed.Message));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => RongHoBetRefusals.Refuse(request, why);
}

/// <summary>
/// BET_MULTI 1953, <c>{bs: [{eid, b}]}</c> — "đặt lại" and "x2": the last round's bets again, or twice, each ADDED to its gate
/// (RHViewController.ts:1623-1642). Taken or refused whole, as one request; answered as SELF_BET is.
/// </summary>
internal sealed class RongHoBetMultiCommand(
    [FromKeyedServices(RongHoGame.GameId)] RongHoRoundView rounds,
    [FromKeyedServices(RongHoGame.GameId)] RongHoBetWriter writer,
    [FromKeyedServices(RongHoGame.GameId)] RongHoOptions options,
    BalanceReader balances)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!TryRead(request.Body, out var stakes))
        {
            return request.Reply(RongHoFrames.Error(RongHoMessages.InvalidBet));
        }

        var placed = await RongHoBets.PlaceAsync(request.Session!, rounds, writer, stakes, cancellationToken);
        if (placed is not { Round: { } round, Answer: { } answer })
        {
            return request.Reply(RongHoFrames.Error(placed.Message));
        }

        if (answer.Fate is RongHoBetFate.Taken or RongHoBetFate.AlreadyTaken)
        {
            var gold = await RongHoBets.GoldAsync(answer, request.Session!.PlayerId, balances, cancellationToken);
            return request.Reply(RongHoFrames.BetMulti(gold, [.. stakes.Select(stake => new RongHoStake(stake.GateId, stake.Amount))]));
        }

        // The gates share one limit (GateLimits.Default): the first gate's names it.
        return request.Reply(RongHoFrames.Error(RongHoMessages.For(answer.Refusal ?? BetRefusal.BettingClosed, round.MinimumStake, options.Limits.Of(stakes[0].GateId))));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => RongHoBetRefusals.Refuse(request, why);

    /// <summary><c>bs</c>: one to seven gates, each named once — the client sends one per gate it bet on (VC:1627-1633).</summary>
    private static bool TryRead(JsonObject body, out IReadOnlyList<BetStake> stakes)
    {
        stakes = [];
        if (body["bs"] is not JsonArray list || list.Count is < 1 or > Gates.Count)
        {
            return false;
        }

        var read = new List<BetStake>(list.Count);
        foreach (var item in list)
        {
            if (item is not JsonObject entry || !RongHoBets.TryReadStake(entry, "eid", "b", out var stake) || read.Any(seen => seen.GateId == stake.GateId))
            {
                return false;
            }

            read.Add(stake);
        }

        stakes = read;
        return true;
    }
}

/// <summary>What SELF_BET and BET_MULTI share: their refusals.</summary>
internal static class RongHoBetRefusals
{
    /// <summary>Too fast (E8-f) over the budget; busy (E8-h) when the zone is not logged in.</summary>
    public static Closing? Refuse(ZoneRequest request, Unserved why) =>
        request.Reply(RongHoFrames.Error(why == Unserved.OverBudget ? RongHoMessages.TooFast : RongHoMessages.Busy));
}

/// <summary>
/// GET_BET_HISTORY 1954, <c>{limit, skip}</c> — the player's settled rounds, newest first (RongHoNetworkHandler.fetchHistory,
/// RHViewController.ts:692-751). Always answered: the popup's overlay waits for it — empty when the database fails.
/// </summary>
internal sealed class RongHoBetHistoryCommand([FromKeyedServices(RongHoGame.GameId)] RongHoHistoryStore history, DatabaseWork database)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The rounds of one page at most: the client asks 6.</summary>
    public const int MaxPage = 10;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var take = FrameValues.TryInteger(request.Body["limit"], out var limit) ? (int)Math.Clamp(limit, 1, MaxPage) : 6;
        var skip = FrameValues.TryInteger(request.Body["skip"], out var from) ? (int)Math.Clamp(from, 0, RongHoHistoryStore.MaxPlayerRounds) : 0;
        RongHoPlayerHistoryPage page;
        try
        {
            page = await database.BoundedAsync(token => history.ReadPlayerHistoryAsync(request.Session!.PlayerId, skip, take, token), cancellationToken);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return request.Reply(RongHoFrames.BetHistory([], 0));
        }

        return request.Reply(RongHoFrames.BetHistory(
            [
                .. page.Rounds.Select(round => new RongHoHistoryItem(
                    round.Gn,
                    round.FirstBetAt.ToUnixTimeMilliseconds(),
                    [.. round.Gates.Where(gate => gate.Stake > 0).Select(gate => new RongHoStake(gate.Gate, gate.Stake))],
                    round.Net,
                    Gates.Winning(round.Coup))),
            ],
            page.Total));
    }

    /// <summary>Over the budget: answered empty, never dropped — the overlay waits for an answer.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(RongHoFrames.BetHistory([], 0)) : null;
}

/// <summary>
/// FETCH_TOP 1960, <c>{t:"BET"}</c> — the day's top winners, the virtual top's racers among them when it is on (owner Q3): asked
/// by every client at each 202, 200 and 907 to badge the players it seats, and by the ranking popup. Always answered: the two
/// kinds of answer are told apart by their order only (RHViewController.ts:645-668).
/// </summary>
internal sealed class RongHoTopCommand(RongHoTop top) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
        request.Reply(RongHoFrames.Top(await top.RanksAsync(cancellationToken)));

    /// <summary>Over the budget: the last ranking read, never dropped.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(RongHoFrames.Top(top.Last)) : null;
}

/// <summary>
/// The day's top winners as every Rồng Hổ table is shown them: read at most once every <see cref="Kept"/> for the whole host,
/// one read at a time. The business day of <see cref="BusinessCalendar"/>. With the virtual top on, the real winners ranked by
/// amount among its racers (<see cref="RongHoVirtualTop"/>), each real one with its own amount (<see cref="RanksOf"/>).
/// </summary>
internal sealed class RongHoTop(
    [FromKeyedServices(RongHoGame.GameId)] RongHoHistoryStore history,
    DatabaseWork database,
    BusinessCalendar calendar,
    TimeProvider time,
    [FromKeyedServices(RongHoGame.GameId)] RongHoBotOptions bots,
    RongHoVirtualTop virtualTop)
{
    /// <summary>The lines of the ranking: the ten rows of the client's ranking popup (the scene's item_views), "Tiền Thắng".</summary>
    public const int Count = 10;

    /// <summary>How long a read ranking is shown before it is read again.</summary>
    public static readonly TimeSpan Kept = TimeSpan.FromSeconds(10);

    private readonly Lock _gate = new();
    private Read? _last;
    private Task<IReadOnlyList<RongHoRank>>? _reading;

    /// <summary>The ranking last read; empty before the first.</summary>
    public IReadOnlyList<RongHoRank> Last => Volatile.Read(ref _last)?.Ranks ?? [];

    public Task<IReadOnlyList<RongHoRank>> RanksAsync(CancellationToken cancellationToken)
    {
        Task<IReadOnlyList<RongHoRank>> reading;
        lock (_gate)
        {
            if (_last is { } last && time.GetElapsedTime(last.At) < Kept)
            {
                return Task.FromResult(last.Ranks);
            }

            if (_reading is null || _reading.IsCompleted)
            {
                _reading = ReadAsync();
            }

            reading = _reading;
        }

        return reading.WaitAsync(cancellationToken);
    }

    /// <summary>The <see cref="Count"/> best of the real winners and the racers together, by amount — ties by player id — ranked from 1.</summary>
    public static IReadOnlyList<RongHoRank> RanksOf(IReadOnlyList<RongHoWinner> winners, IReadOnlyList<RongHoWinner> racers)
    {
        ArgumentNullException.ThrowIfNull(winners);
        ArgumentNullException.ThrowIfNull(racers);
        return
        [
            .. winners.Concat(racers)
                .OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId).Take(Count)
                .Select((winner, index) => new RongHoRank(index + 1, winner.DisplayName, winner.Net)),
        ];
    }

    /// <summary>One read for every client asking meantime: under no caller's token — one leaving must not cancel the others'.</summary>
    private async Task<IReadOnlyList<RongHoRank>> ReadAsync()
    {
        var now = time.GetUtcNow();
        var day = calendar.BusinessDayOf(now);
        IReadOnlyList<RongHoWinner> winners;
        IReadOnlyList<RongHoWinner> racers;
        try
        {
            winners = await database.BoundedAsync(
                token => history.ReadTopWinnersAsync(calendar.StartOf(day), calendar.StartOf(day.AddDays(1)), Count, token), CancellationToken.None);
            racers = virtualTop.Shows(bots) ? await virtualTop.StandingsAsync(now, CancellationToken.None) : [];
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex))
        {
            return Last;
        }

        var ranks = RanksOf(winners, racers);
        Volatile.Write(ref _last, new Read(ranks, time.GetTimestamp()));
        return ranks;
    }

    private sealed record Read(IReadOnlyList<RongHoRank> Ranks, long At);
}

/// <summary>
/// FETCH_JP_HISTORY 1963 <c>{limit, skip}</c> (RongHoJackpotHistoryView.ts:138-183; the client asks 4 a page, skip 4 × (page − 1)):
/// a page of the game's pops, newest first, each with its largest shares (docs/HOP-DONG-RONG-HO.md §8) — empty while the
/// jackpot is off, or when the page cannot be read: the popup's overlay waits for an answer, any answer.
/// </summary>
internal sealed class RongHoJackpotHistoryCommand([FromKeyedServices(RongHoGame.GameId)] RongHoJackpot jackpot) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The most pops a page holds (the client asks 4).</summary>
    public const int MaxPage = 10;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var take = FrameValues.TryInteger(request.Body["limit"], out var limit) ? (int)Math.Clamp(limit, 1, MaxPage) : 4;
        var skip = FrameValues.TryInteger(request.Body["skip"], out var from) ? (int)Math.Clamp(from, 0, 100_000) : 0;
        try
        {
            var (pops, count) = await jackpot.HistoryAsync(take, skip, cancellationToken);
            return request.Reply(RongHoFrames.JackpotHistory(pops, count));
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex))
        {
            return request.Reply(RongHoFrames.NoJackpotHistory());
        }
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(RongHoFrames.NoJackpotHistory()) : null;
}

/// <summary>
/// INGAME_USER_CHAT 102, <c>{mgs}</c> (RongHoNetworkHandler.sendChat): a line typed in the chat box or one of its emotions
/// (RHChatController.ts:110-125; RongHoUserChatTextItem.ts:62-65), told by the narrator to every zone watching the table here,
/// its writer's own too (<see cref="RongHoNarrator.TellChat"/>). Only from a zone at the table (its 1950 taken), at most
/// <see cref="MaxLength"/> characters, and only a line the client could show as one line of text
/// (<see cref="TaiXiu.TaiXiuChatCommand.Line"/>). Nothing answers a line, told or dropped. The client keeps its own rules: it
/// sends nothing with less than 20K gold, nor 75 characters or more.
/// </summary>
internal sealed class RongHoChatCommand(RongHoNarrator narrator) : IZoneCommandHandler
{
    /// <summary>The client's chat box takes 65 characters (the scene's EditBox _maxLength).</summary>
    public const int MaxLength = 65;

    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (request.Watches!.IsWatching(RongHoWire.Plugin)
            && FrameValues.TryText(request.Body["mgs"], out var written)
            && TaiXiu.TaiXiuChatCommand.Line(written.Trim()) is { Length: <= MaxLength } line)
        {
            narrator.TellChat(request.Session!.PlayerId, request.Session.DisplayName, line);
        }

        return Task.FromResult<Closing?>(null);
    }
}

/// <summary>
/// FETCH_CHAT_HISTORY 1969 <c>{}</c> — asked at each join and each return (RHViewController.ts:278, 516): the last lines this
/// host told the table (<see cref="RongHoNarrator.ChatLines"/>), oldest first — kept in memory only, as no table keeps chat.
/// </summary>
internal sealed class RongHoChatHistoryCommand(RongHoNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(request.Reply(RongHoFrames.ChatHistory(narrator.ChatLines)));

    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(RongHoFrames.ChatHistory([])) : null;
}
