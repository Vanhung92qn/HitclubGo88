using System.Text.Json.Nodes;
using Games.BauCua;
using Platform.Core.Time;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BauCua;
using Platform.Protocol.BauCua;
using Platform.Protocol.BauCua.LocThu;
using Platform.Protocol.Dual;

namespace Platform.GameHost.Games.BauCua.LocThu;

/// <summary>
/// Bầu Cua Lộc Thú on the Dual socket (docs/HOP-DONG-DUAL.md §3): gid 16, one plugin, and its requests —
/// <c>[6,"ShakeDisk","BauCuaPlugin",{cmd,…}]</c> (BauCuaNetworkHandler.ts:112-164, BauCuaController.ts:974-1028). Every one
/// needs the zone logged in: the client sends them only once ON_DUAL_LOGGED_IN (BauCuaController.ts:560-563).
/// </summary>
internal sealed class BauCuaLocThuDualGame(
    BauCuaLocThuSubscribeCommand subscribe,
    BauCuaLocThuUnsubscribeCommand unsubscribe,
    BauCuaLocThuBetCommand bet,
    BauCuaLocThuBetMultiCommand betMulti,
    BauCuaLocThuBetHistoryCommand betHistory,
    BauCuaLocThuTopCommand top,
    BauCuaLocThuJackpotHistoryCommand jackpotHistory,
    BauCuaLocThuChatCommand chat) : IDualGame
{
    /// <summary>
    /// Bets per PLAYER, over every socket it holds on the host: 10 at once, then one every 200 ms. Each chip clicked is a
    /// SELF_BET (BauCuaBetEntry.sendBet) — a player clicks a few a second, Tài Xỉu's one confirmed bet a click would be too
    /// slow a budget. Over it, the bet is answered "too fast" (E8-f), never dropped or closed.
    /// </summary>
    public static readonly RequestBudget Bets = new("baucua bets", 10, TimeSpan.FromMilliseconds(200), PerPlayer: true);

    /// <summary>
    /// Joins (1950) per socket: 3 at once, then one every 2 s. The client sends one at each login and each return to the
    /// page (BauCuaController.ts:560-563, 942-948): each costs reads and a table frame.
    /// </summary>
    public static readonly RequestBudget Subscriptions = new("baucua subscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>The bet history and the jackpot history: 5 at once, then one every 250 ms, per player — as Tài Xỉu's queries.</summary>
    public static readonly RequestBudget Queries = new("baucua queries", 5, TimeSpan.FromMilliseconds(250), PerPlayer: true);

    /// <summary>The ranking: asked by every client at each start and result (updateRankInfo) — answered from a shared read.</summary>
    public static readonly RequestBudget Ranks = new("baucua ranks", 5, TimeSpan.FromSeconds(1));

    /// <summary>
    /// Chat lines per PLAYER: three at once, then one every 2 s — the card tables' (TableCommands.ChatBudget). A line is a
    /// frame for every zone watching. Over it a line is dropped without a word (<see cref="BauCuaLocThuChatCommand"/>).
    /// </summary>
    public static readonly RequestBudget Chats = new("baucua chat", 3, TimeSpan.FromSeconds(2), PerPlayer: true);

    public long GameId => BauCuaLocThuWire.GameId;

    public IReadOnlyList<string> Plugins { get; } = [BauCuaLocThuWire.Plugin];

    public IReadOnlyList<DualCommand> Commands { get; } =
    [
        // Ordered, never dropped: an unanswered join leaves the client's loading overlay up for good.
        new(BauCuaLocThuWire.Plugin, DualWire.Subscribe, QueueClass.Ordered, Subscriptions, RequiresLogin: true, subscribe),
        new(BauCuaLocThuWire.Plugin, DualWire.Unsubscribe, QueueClass.Ordered, Budget: null, RequiresLogin: true, unsubscribe),
        new(BauCuaLocThuWire.Plugin, BauCuaLocThuWire.SelfBet, QueueClass.Ordered, Bets, RequiresLogin: true, bet, Stakes: true),
        new(BauCuaLocThuWire.Plugin, DualWire.BetMulti, QueueClass.Ordered, Bets, RequiresLogin: true, betMulti, Stakes: true),
        new(BauCuaLocThuWire.Plugin, DualWire.BetHistory, QueueClass.Ordered, Queries, RequiresLogin: true, betHistory),
        new(BauCuaLocThuWire.Plugin, DualWire.FetchTop, QueueClass.Ordered, Ranks, RequiresLogin: true, top),
        new(BauCuaLocThuWire.Plugin, DualWire.JackpotHistory, QueueClass.Ordered, Queries, RequiresLogin: true, jackpotHistory),
        // Droppable: nothing waits for a chat line, and one lost under load leaves nothing hanging.
        new(BauCuaLocThuWire.Plugin, DualWire.UserChat, QueueClass.Droppable, Chats, RequiresLogin: true, chat, Chats: true),
    ];
}

/// <summary>
/// SUBSCRIBE_INFO 1950 — into the table (BauCuaNetworkHandler.joinRoom): answered 1950 (the client takes its overlay down,
/// BauCuaController.ts:551-554), then the table as it stands (202); the zone watches the game from now on, in place of what
/// it watched of it. A table that cannot be read yet comes with a later turn of the zone.
/// </summary>
internal sealed class BauCuaLocThuSubscribeCommand(BauCuaLocThuNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var session = request.Session!;
        var watcher = narrator.Watch(session.PlayerId, session.DisplayName, request.Watches!);
        if (request.Reply(BauCuaLocThuFrames.Subscribed()) is { } closing)
        {
            return closing;
        }

        var table = await watcher.AnswerAsync(request.Codec, cancellationToken);
        return table.Length == 0 ? null : request.Connection.Enqueue(table);
    }

    /// <summary>
    /// Over its budget: answered all the same — the overlay waits for it — and a zone that does not watch yet watches from
    /// now, its table its first turn, after a pause. Not logged in: nothing; the client joins again once it is.
    /// </summary>
    public Closing? Refuse(ZoneRequest request, Unserved why)
    {
        if (why != Unserved.OverBudget)
        {
            return null;
        }

        if (!request.Watches!.IsWatching(BauCuaLocThuWire.Plugin))
        {
            narrator.RetryTable(narrator.Watch(request.Session!.PlayerId, request.Session.DisplayName, request.Watches));
        }

        return request.Reply(BauCuaLocThuFrames.Subscribed());
    }
}

/// <summary>
/// UNSUBSCRIBE_INFO 1951 — out of the table (BauCuaNetworkHandler.leaveRoom; the game closed, or turned off beside Tứ Linh):
/// the zone stops watching. No answer: the client's handler does nothing (BauCuaController.ts:556-558).
/// </summary>
internal sealed class BauCuaLocThuUnsubscribeCommand : IZoneCommandHandler
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        request.Watches!.Unwatch(BauCuaLocThuWire.Plugin);
        return Task.FromResult<Closing?>(null);
    }
}

/// <summary>
/// SELF_BET 900, <c>{eid, v}</c> — one chip, <c>v</c>, ADDED to gate <c>eid</c> (BauCuaController.ts:974-985): a quick refusal
/// from what this host sees of the round, then the bet waits for its batch (<see cref="BauCuaBetWriter"/>) and is answered
/// only once its fate is known — taken (900, after the COMMIT, CLAUDE.md rule 19) or refused (ERROR_MESSAGE, E8).
/// </summary>
/// <remarks>
/// <c>teb</c> — the gate's total — is answered 0, which the client skips (BauCuaController.ts:1573): the totals come with the
/// next OTHERS_BET, within a second; a total read for each chip would be a query per click.
/// </remarks>
internal sealed class BauCuaLocThuBetCommand(
    [FromKeyedServices(BauCuaLocThuOptions.GameId)] BauCuaRoundView rounds,
    [FromKeyedServices(BauCuaLocThuOptions.GameId)] BauCuaBetWriter writer,
    [FromKeyedServices(BauCuaLocThuOptions.GameId)] BauCuaOptions options,
    BalanceReader balances)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!BauCuaBets.TryReadStake(request.Body, "eid", "v", out var stake))
        {
            return request.Reply(BauCuaLocThuFrames.Error(BauCuaMessages.InvalidBet));
        }

        var placed = await BauCuaBets.PlaceAsync(request.Session!, rounds, writer, [stake], cancellationToken);
        return placed is { Round: { } round, Answer: { } answer }
            ? request.Reply(answer.Fate is BauCuaBetFate.Taken or BauCuaBetFate.AlreadyTaken
                ? BauCuaLocThuFrames.SelfBet(stake.GateId, stake.Amount, await BauCuaBets.GoldAsync(answer, request.Session!.PlayerId, balances, cancellationToken), gateTotal: 0)
                : BauCuaLocThuFrames.Error(BauCuaMessages.For(answer.Refusal ?? BetRefusal.BettingClosed, round.MinimumStake, options.Limits.Of(stake.GateId))))
            : request.Reply(BauCuaLocThuFrames.Error(placed.Message));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => BauCuaLocThuBets.Refuse(request, why);
}

/// <summary>
/// BET_MULTI 1953, <c>{bs: [{eid, b}]}</c> — "đặt lại" and "x2": the last round's bets again, or twice, each ADDED to its
/// gate (BauCuaController.ts:1004-1029). Taken or refused whole, as one request; answered as SELF_BET is.
/// </summary>
internal sealed class BauCuaLocThuBetMultiCommand(
    [FromKeyedServices(BauCuaLocThuOptions.GameId)] BauCuaRoundView rounds,
    [FromKeyedServices(BauCuaLocThuOptions.GameId)] BauCuaBetWriter writer,
    [FromKeyedServices(BauCuaLocThuOptions.GameId)] BauCuaOptions options,
    BalanceReader balances)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!TryRead(request.Body, out var stakes))
        {
            return request.Reply(BauCuaLocThuFrames.Error(BauCuaMessages.InvalidBet));
        }

        var placed = await BauCuaBets.PlaceAsync(request.Session!, rounds, writer, stakes, cancellationToken);
        if (placed is not { Round: { } round, Answer: { } answer })
        {
            return request.Reply(BauCuaLocThuFrames.Error(placed.Message));
        }

        if (answer.Fate is BauCuaBetFate.Taken or BauCuaBetFate.AlreadyTaken)
        {
            var gold = await BauCuaBets.GoldAsync(answer, request.Session!.PlayerId, balances, cancellationToken);
            return request.Reply(BauCuaLocThuFrames.BetMulti(gold, [.. stakes.Select(stake => new BauCuaStake(stake.GateId, stake.Amount))]));
        }

        // The gates share one limit (GateLimits.Default): the first gate's names it.
        return request.Reply(BauCuaLocThuFrames.Error(BauCuaMessages.For(answer.Refusal ?? BetRefusal.BettingClosed, round.MinimumStake, options.Limits.Of(stakes[0].GateId))));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => BauCuaLocThuBets.Refuse(request, why);

    /// <summary><c>bs</c>: one to six gates, each named once — the client sends one per gate it bet on (:1010-1018).</summary>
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
            if (item is not JsonObject entry || !BauCuaBets.TryReadStake(entry, "eid", "b", out var stake) || read.Any(seen => seen.GateId == stake.GateId))
            {
                return false;
            }

            read.Add(stake);
        }

        stakes = read;
        return true;
    }
}

/// <summary>What SELF_BET and BET_MULTI share beyond the family's (<see cref="BauCuaBets"/>): their refusals, in Lộc Thú's frames.</summary>
internal static class BauCuaLocThuBets
{
    /// <summary>Too fast (E8-f) over the budget; busy (E8-h) when the zone is not logged in.</summary>
    public static Closing? Refuse(ZoneRequest request, Unserved why) =>
        request.Reply(BauCuaLocThuFrames.Error(why == Unserved.OverBudget ? BauCuaMessages.TooFast : BauCuaMessages.Busy));
}

/// <summary>
/// GET_BET_HISTORY 1954, <c>{limit, skip}</c> — the player's settled rounds, newest first (BauCuaNetworkHandler.fetchHistory,
/// BauCuaController.ts:659-697). Always answered: the popup's overlay waits for it — empty when the database fails.
/// </summary>
internal sealed class BauCuaLocThuBetHistoryCommand([FromKeyedServices(BauCuaLocThuOptions.GameId)] BauCuaHistoryStore history, DatabaseWork database)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The rounds of one page at most: the client asks 6.</summary>
    public const int MaxPage = 10;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var take = FrameValues.TryInteger(request.Body["limit"], out var limit) ? (int)Math.Clamp(limit, 1, MaxPage) : 6;
        var skip = FrameValues.TryInteger(request.Body["skip"], out var from) ? (int)Math.Clamp(from, 0, BauCuaHistoryStore.MaxPlayerRounds) : 0;
        BauCuaPlayerHistoryPage page;
        try
        {
            page = await database.BoundedAsync(token => history.ReadPlayerHistoryAsync(request.Session!.PlayerId, skip, take, token), cancellationToken);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return request.Reply(BauCuaLocThuFrames.BetHistory([], 0));
        }

        return request.Reply(BauCuaLocThuFrames.BetHistory(
            [
                .. page.Rounds.Select(round => new BauCuaLocThuHistoryItem(
                    round.Gn,
                    round.FirstBetAt.ToUnixTimeMilliseconds(),
                    [.. round.Gates.Where(gate => gate.Stake > 0).Select(gate => new BauCuaStake(gate.Gate, gate.Stake))],
                    round.Net,
                    new BauCuaDice((int)round.Dice.First, (int)round.Dice.Second, (int)round.Dice.Third))),
            ],
            page.Total));
    }

    /// <summary>Over the budget: answered empty, never dropped — the overlay waits for an answer (Tài Xỉu's V14).</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(BauCuaLocThuFrames.BetHistory([], 0)) : null;
}

/// <summary>
/// FETCH_TOP 1960, <c>{t:"BET"}</c> — the day's top winners, real players only (owner Q7) unless the virtual top is on, its
/// racers then ranked among them (owner, 2026-10-15; <see cref="BauCuaLocThuTop"/>): asked by every client at each start and result
/// to badge the players it shows (updateRankInfo), and by the ranking popup. Always answered: a client left without an
/// answer stops asking (BauCuaController.ts:523-525, 639-657).
/// </summary>
internal sealed class BauCuaLocThuTopCommand(BauCuaLocThuTop top) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
        request.Reply(BauCuaLocThuFrames.Top(await top.RanksAsync(cancellationToken)));

    /// <summary>Over the budget: the last ranking read, never dropped.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(BauCuaLocThuFrames.Top(top.Last)) : null;
}

/// <summary>
/// The day's top winners as every Bầu Cua table is shown them: read at most once every <see cref="Kept"/> for the whole host,
/// one read at a time — every client asks at each start and result. The business day of <see cref="BusinessCalendar"/>, as
/// Sicbo's ranking (SicboRest). With the virtual top on (<see cref="BauCuaBotOptions.VirtualTopEnabled"/>), the real winners
/// ranked by amount among its racers (<see cref="BauCuaLocThuVirtualTop"/>), each real one with its own amount (<see cref="RanksOf"/>).
/// </summary>
internal sealed class BauCuaLocThuTop(
    [FromKeyedServices(BauCuaLocThuOptions.GameId)] BauCuaHistoryStore history,
    DatabaseWork database,
    BusinessCalendar calendar,
    TimeProvider time,
    [FromKeyedServices(BauCuaLocThuOptions.GameId)] BauCuaBotOptions bots,
    BauCuaLocThuVirtualTop virtualTop)
{
    /// <summary>
    /// The lines of the ranking: the ten rows of the client's ranking popup (prefab_baucua rank_node, the item_views of
    /// BauCuaBetRankView.ts:52-55 — one line per row, the rest dropped), its last column "Tiền Thắng".
    /// </summary>
    public const int Count = 10;

    /// <summary>How long a read ranking is shown before it is read again.</summary>
    public static readonly TimeSpan Kept = TimeSpan.FromSeconds(10);

    private readonly Lock _gate = new();
    private Read? _last;
    private Task<IReadOnlyList<BauCuaLocThuRank>>? _reading;

    /// <summary>The ranking last read; empty before the first.</summary>
    public IReadOnlyList<BauCuaLocThuRank> Last => Volatile.Read(ref _last)?.Ranks ?? [];

    public Task<IReadOnlyList<BauCuaLocThuRank>> RanksAsync(CancellationToken cancellationToken)
    {
        Task<IReadOnlyList<BauCuaLocThuRank>> reading;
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

    /// <summary>
    /// The ranking shown: the <see cref="Count"/> best of the real <paramref name="winners"/> and the virtual top's
    /// <paramref name="racers"/> together, by amount — ties by player id — ranked from 1, each with its own amount. Without
    /// racers, the real winners as read.
    /// </summary>
    public static IReadOnlyList<BauCuaLocThuRank> RanksOf(IReadOnlyList<BauCuaWinner> winners, IReadOnlyList<BauCuaWinner> racers)
    {
        ArgumentNullException.ThrowIfNull(winners);
        ArgumentNullException.ThrowIfNull(racers);
        return
        [
            .. winners.Concat(racers)
                .OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId).Take(Count)
                .Select((winner, index) => new BauCuaLocThuRank(index + 1, winner.DisplayName, winner.Net)),
        ];
    }

    /// <summary>One read for every client asking meantime: under no caller's token — one leaving must not cancel the others'.</summary>
    private async Task<IReadOnlyList<BauCuaLocThuRank>> ReadAsync()
    {
        var now = time.GetUtcNow();
        var day = calendar.BusinessDayOf(now);
        IReadOnlyList<BauCuaWinner> winners;
        IReadOnlyList<BauCuaWinner> racers;
        try
        {
            winners = await database.BoundedAsync(
                token => history.ReadTopWinnersAsync(calendar.StartOf(day), calendar.StartOf(day.AddDays(1)), Count, token), CancellationToken.None);
            // The virtual top's crowd names are read once a business day; its amounts are computed, never read nor written.
            racers = virtualTop.Shows(bots) ? await virtualTop.StandingsAsync(now, CancellationToken.None) : [];
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex))
        {
            // The ranking last read, or none: the client clears its own state with any answer.
            return Last;
        }

        var ranks = RanksOf(winners, racers);
        Volatile.Write(ref _last, new Read(ranks, time.GetTimestamp()));
        return ranks;
    }

    private sealed record Read(IReadOnlyList<BauCuaLocThuRank> Ranks, long At);
}

/// <summary>
/// FETCH_JP_HISTORY 1963 <c>{limit, skip}</c> (BauCuaJackpotHistoryView2.ts:71-163): a page of the version's pops, newest first,
/// each with its largest shares (docs/HOP-DONG-BAU-CUA.md §10) — empty while the jackpot is off, or when the page cannot be
/// read: the popup's overlay waits for an answer, any answer.
/// </summary>
internal sealed class BauCuaLocThuJackpotHistoryCommand([FromKeyedServices(BauCuaLocThuOptions.GameId)] BauCuaJackpot jackpot) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The most pops a page holds (the client shows 5).</summary>
    public const int MaxPage = 10;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var take = FrameValues.TryInteger(request.Body["limit"], out var limit) ? (int)Math.Clamp(limit, 1, MaxPage) : 5;
        var skip = FrameValues.TryInteger(request.Body["skip"], out var from) ? (int)Math.Clamp(from, 0, 100_000) : 0;
        try
        {
            var (pops, count) = await jackpot.HistoryAsync(take, skip, cancellationToken);
            return request.Reply(BauCuaLocThuFrames.JackpotHistory(pops, count));
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex))
        {
            return request.Reply(BauCuaLocThuFrames.NoJackpotHistory());
        }
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(BauCuaLocThuFrames.NoJackpotHistory()) : null;
}

/// <summary>
/// INGAME_USER_CHAT 102, <c>{mgs}</c> (BauCuaNetworkHandler.sendChat): a line typed in the chat popup, or one of its quick
/// lines or emotions (BauCuaUserChatPopup.ts:78-91, BauCuaUserChatTextItem.ts:63-69), told by the narrator to every zone
/// watching the table here, its writer's own too (<see cref="BauCuaLocThuNarrator.TellChat"/>). Only from a zone at the table (its
/// 1950 taken), at most <see cref="MaxLength"/> characters, and only a line the client could show as one line of text
/// (<see cref="TaiXiu.TaiXiuChatCommand.Line"/>). Nothing answers a line, told or dropped: the client waits for nothing, and an
/// ERROR_MESSAGE would toast on every Dual game open on the socket. The client keeps its own rules: it sends nothing with
/// less than 20K gold, nor a word longer than 10 characters.
/// </summary>
internal sealed class BauCuaLocThuChatCommand(BauCuaLocThuNarrator narrator) : IZoneCommandHandler
{
    /// <summary>The client's chat box takes 200 characters (prefab_baucua, eb_chat's EditBox).</summary>
    public const int MaxLength = 200;

    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (request.Watches!.IsWatching(BauCuaLocThuWire.Plugin)
            && FrameValues.TryText(request.Body["mgs"], out var written)
            && TaiXiu.TaiXiuChatCommand.Line(written.Trim()) is { Length: <= MaxLength } line)
        {
            narrator.TellChat(request.Session!.PlayerId, line);
        }

        return Task.FromResult<Closing?>(null);
    }
}
