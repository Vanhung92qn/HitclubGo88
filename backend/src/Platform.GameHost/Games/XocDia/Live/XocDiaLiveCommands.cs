using System.Text.Json.Nodes;
using Games.XocDia.Live;
using Platform.Core.Live;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.Core.Identity;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.XocDia.Live;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.XocDia.Live;

/// <summary>
/// Xóc Đĩa Live on the core's zone "Livestream", served where the Dual zone is (docs/THIET-KE-LIVE.md §6.1, docs/THIET-KE-XOC-DIA-LIVE.md §5):
/// gid 306, one plugin, its requests <c>[6,"Livestream","ShakeDiskLivestreamPlugin",{cmd,…}]</c> (XocDiaLiveStreamNetworkHandler.ts:42-156).
/// Every request needs the zone logged in. Registered by ONE line of LiveGameCatalog (<see cref="XocDiaLiveHosting.AddXocDiaLive"/>).
/// </summary>
internal sealed class XocDiaLiveGame(
    XocDiaLiveSubscribeCommand subscribe,
    XocDiaLiveUnsubscribeCommand unsubscribe,
    XocDiaLiveBetCommand bet,
    XocDiaLiveHistoryCommand history,
    XocDiaLiveTopCommand top,
    XocDiaLiveChatCommand chat,
    XocDiaLiveChatHistoryCommand chatHistory,
    XocDiaLiveTipCommand tip,
    XocDiaLiveJackpotHistoryCommand jackpotHistory) : IDualGame
{
    /// <summary>Bets per PLAYER: ten at once, then one every 100 ms (Sun Rồng's).</summary>
    public static readonly RequestBudget Bets = new("xocdia-live bets", 10, TimeSpan.FromMilliseconds(100), PerPlayer: true);

    /// <summary>Joins (1950) per socket: 3 at once, then one every 2 s. The client sends one at each login and each time its tab shows.</summary>
    public static readonly RequestBudget Subscriptions = new("xocdia-live subscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>The pages of its popups, per player: 5 at once, then one every 250 ms.</summary>
    public static readonly RequestBudget Queries = new("xocdia-live queries", 5, TimeSpan.FromMilliseconds(250), PerPlayer: true);

    /// <summary>Tips per player: 3 at once, then one every second (the desk takes one at a time a player, more is Busy).</summary>
    public static readonly RequestBudget Tips = new("xocdia-live tips", 3, TimeSpan.FromSeconds(1), PerPlayer: true);

    /// <summary>The chat room the game registers: no upstream room, the page's own rules (XDLiveStreamChatController.ts:166; input_chat maxLength 150).</summary>
    public static readonly LivestreamChatRoom ChatRoom =
        new(XocDiaLiveRules.LiveGameId, C5RoomId: null, new LivestreamChatRules(XocDiaLiveWire.LeastChatBalance, XocDiaLiveWire.MostChatLength));

    public long GameId => XocDiaLiveWire.GameId;

    public IReadOnlyList<string> Plugins { get; } = [XocDiaLiveWire.Plugin];

    public IReadOnlyList<DualCommand> Commands { get; } =
    [
        new(XocDiaLiveWire.Plugin, XocDiaLiveWire.Subscribe, QueueClass.Ordered, Subscriptions, RequiresLogin: true, subscribe),
        new(XocDiaLiveWire.Plugin, XocDiaLiveWire.Unsubscribe, QueueClass.Ordered, Budget: null, RequiresLogin: true, unsubscribe),
        new(XocDiaLiveWire.Plugin, XocDiaLiveWire.Bet, QueueClass.Ordered, Bets, RequiresLogin: true, bet),
        new(XocDiaLiveWire.Plugin, XocDiaLiveWire.BetMulti, QueueClass.Ordered, Bets, RequiresLogin: true, bet),
        new(XocDiaLiveWire.Plugin, XocDiaLiveWire.BetHistory, QueueClass.Ordered, Queries, RequiresLogin: true, history),
        new(XocDiaLiveWire.Plugin, XocDiaLiveWire.FetchTop, QueueClass.Ordered, Queries, RequiresLogin: true, top),
        new(XocDiaLiveWire.Plugin, XocDiaLiveWire.JackpotHistory, QueueClass.Ordered, Queries, RequiresLogin: true, jackpotHistory),
        new(XocDiaLiveWire.Plugin, XocDiaLiveWire.ChatHistory, QueueClass.Ordered, Queries, RequiresLogin: true, chatHistory),
        // The room's own budget holds a player's lines (LivestreamChat.LineBudget); a full queue drops a line, never a socket.
        new(XocDiaLiveWire.Plugin, XocDiaLiveWire.Chat, QueueClass.Droppable, Budget: null, RequiresLogin: true, chat),
        new(XocDiaLiveWire.Plugin, XocDiaLiveWire.SendTip, QueueClass.Ordered, Tips, RequiresLogin: true, tip),
    ];
}

/// <summary>Xóc Đĩa Live's parts on the host, behind ONE line of LiveGameCatalog.</summary>
internal static class XocDiaLiveHosting
{
    public static IServiceCollection AddXocDiaLive(this IServiceCollection services)
    {
        // Only the version's own types (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.2): the bot layer's CrowdUses is the host's, registered with its games.
        return services
            .AddSingleton(XocDiaLiveGame.ChatRoom)
            .AddSingleton(provider => XocDiaLiveBotOptions.From(provider.GetRequiredService<IConfiguration>()))
            .AddSingleton<XocDiaLiveCrowd>()
            .AddSingleton<XocDiaLiveVirtualTable>()
            .AddSingleton<ILiveShownStakes>(provider => provider.GetRequiredService<XocDiaLiveVirtualTable>())
            .AddHostedService<XocDiaLiveCrowdRoster>()
            .AddSingleton<XocDiaLiveBotChatter>()
            .AddSingleton<XocDiaLiveNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<XocDiaLiveNarrator>())
            .AddSingleton<XocDiaLiveSubscribeCommand>()
            .AddSingleton<XocDiaLiveUnsubscribeCommand>()
            .AddSingleton<XocDiaLiveBetCommand>()
            .AddSingleton<XocDiaLiveHistoryCommand>()
            .AddSingleton<XocDiaLiveVirtualTop>()
            .AddSingleton<XocDiaLiveTopCommand>()
            .AddSingleton<XocDiaLiveChatCommand>()
            .AddSingleton<XocDiaLiveChatHistoryCommand>()
            .AddSingleton<XocDiaLiveTipCommand>()
            .AddSingleton<XocDiaLiveJackpotHistoryCommand>()
            .AddSingleton<IDualGame, XocDiaLiveGame>();
    }
}

/// <summary>SUBSCRIBE_INFO 1950: answered with the table (1950), and the zone watches from now on (the maintenance cover rides in it).</summary>
internal sealed class XocDiaLiveSubscribeCommand(XocDiaLiveNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var session = request.Session!;
        var watcher = narrator.Watch(session.PlayerId, session.DisplayName, request.Watches!);
        var table = await watcher.AnswerAsync(request.Codec, cancellationToken);
        return table.Length > 0 ? request.Connection.Enqueue(table) : null;
    }

    /// <summary>Over its budget: a zone that does not watch yet watches from now, its table its first turn, after a pause.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why)
    {
        if (why == Unserved.OverBudget && !request.Watches!.IsWatching(XocDiaLiveWire.Plugin))
        {
            narrator.RetryTable(narrator.Watch(request.Session!.PlayerId, request.Session.DisplayName, request.Watches));
        }

        return null;
    }
}

/// <summary>UNSUBSCRIBE_INFO 1951: the zone stops watching (its game hidden or left); answered 1951, which the client reads as nothing.</summary>
internal sealed class XocDiaLiveUnsubscribeCommand : IZoneCommandHandler
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        request.Watches!.Unwatch(XocDiaLiveWire.Plugin);
        return Task.FromResult(request.Reply(XocDiaLiveFrames.Unsubscribed()));
    }
}

/// <summary>
/// BET 1952 <c>{b, eid, sid}</c> and BET_MULTI 1953 <c>{bs:[{b, eid}], sid}</c> (XocDiaLiveStreamNetworkHandler.ts:135-156): one request at the
/// core's desk, taken whole or refused whole; answered 1952 — the player's totals on every gate and its balance — only after the COMMIT
/// (CLAUDE.md rule 19), or the game's words (docs/THIET-KE-XOC-DIA-LIVE.md §8). A bet whose outcome nobody knows is never told lost: its
/// standing is read again and told (rule 10).
/// </summary>
internal sealed class XocDiaLiveBetCommand(ILiveBetDesk desk, XocDiaLiveNarrator narrator, BalanceReader balances) : IZoneCommandHandler, IZoneCommandRefusal
{
    private static readonly short GameId = XocDiaLiveRules.LiveGameId;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var multi = request.Body["bs"] is not null;
        if (LinesOf(request.Body) is not { } lines || !FrameValues.TryInteger(request.Body["sid"], out var sid))
        {
            return request.Reply(XocDiaLiveFrames.Error(XocDiaLiveWire.Words.InvalidBet));
        }

        // The round the client bets on is the one it was told: a request for another (a stale screen) is not sent on.
        if (desk.TableOf(GameId)?.Table.Round is not { Status: LiveBetRoundStatus.Open } open || open.SessionId != sid)
        {
            return request.Reply(XocDiaLiveFrames.Error(XocDiaLiveWire.Words.BettingStopped));
        }

        var session = request.Session!;
        var answer = await desk.BetAsync(GameId, session.PlayerId, session.LoginId, lines, cancellationToken);
        if (answer.Banned is { } banned)
        {
            // Banned from this game by the admin (part B2, gate G5): its words, nothing sent.
            return request.Reply(XocDiaLiveFrames.Error(banned));
        }

        if (answer.NoRound)
        {
            return request.Reply(XocDiaLiveFrames.Error(XocDiaLiveWire.Words.BettingStopped));
        }

        if (answer.Placement.MayBeTaken)
        {
            // Nobody knows if it went in: nothing is said now; the standing, read once the writer settled, is told (rule 10).
            narrator.Recheck(request.Watches, answer.RoundId!.Value, session.PlayerId);
            return null;
        }

        if (answer.Placement.Answer is not { } placed)
        {
            return request.Reply(XocDiaLiveFrames.Error(XocDiaLiveWire.Words.Busy));
        }

        if (placed.Fate == LiveBetFate.Refused)
        {
            return request.Reply(XocDiaLiveFrames.Error(WordsOf(placed.Refusal, multi)));
        }

        var balance = placed.Balance ?? await BalanceOrNoneAsync(session.PlayerId, cancellationToken);
        if (balance is not { } gold)
        {
            // The bet is in; its balance could not be read: the table, read again, tells the zone what stands.
            narrator.Recheck(request.Watches, answer.RoundId!.Value, session.PlayerId);
            return null;
        }

        return request.Reply(XocDiaLiveFrames.OwnBets(XocDiaLiveNarrator.AllGates(placed.Stakes), gold));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => request.Reply(XocDiaLiveFrames.Error(XocDiaLiveWire.Words.Busy));

    /// <summary>The words of a refusal: the client's own where it has them (docs/THIET-KE-XOC-DIA-LIVE.md §8).</summary>
    internal static string WordsOf(LiveBetRefusal? refusal, bool multi) => refusal switch
    {
        // No reason: the batch's fate read once the round closed found the request not in it (LiveBetStore.ReadBetBatchFateAsync).
        null or LiveBetRefusal.RoundClosed => XocDiaLiveWire.Words.BettingStopped,
        LiveBetRefusal.InsufficientFunds => multi ? XocDiaLiveWire.Words.NotEnoughBalance : XocDiaLiveWire.Words.NotEnoughToBet,
        LiveBetRefusal.OverGateLimit or LiveBetRefusal.OverRoundLimit => XocDiaLiveWire.Words.OverLimit,
        LiveBetRefusal.ExclusiveGate => XocDiaLiveWire.Words.BothEvenAndOdd,
        LiveBetRefusal.SessionEnded => XocDiaLiveWire.Words.SessionEnded,
        _ => XocDiaLiveWire.Words.InvalidBet,
    };

    /// <summary>
    /// The request's lines: 1952's one chip <c>{b, eid}</c>, or 1953's list <c>bs</c> — a gate by its wire name, exactly; an amount a positive
    /// integer; no gate twice. Any other shape is none (the client never sends one).
    /// </summary>
    internal static IReadOnlyList<LiveBetLine>? LinesOf(JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var lines = new List<LiveBetLine>();
        if (body["bs"] is JsonArray list)
        {
            foreach (var item in list)
            {
                if (item is not JsonObject one || LineOf(one) is not { } line || lines.Any(seen => seen.Gate == line.Gate))
                {
                    return null;
                }

                lines.Add(line);
            }
        }
        else if (body["bs"] is null && LineOf(body) is { } single)
        {
            lines.Add(single);
        }

        return lines.Count is > 0 and <= LiveBetAdmission.MostLines ? lines : null;
    }

    private static LiveBetLine? LineOf(JsonObject item) =>
        FrameValues.TryText(item["eid"], out var name) && XocDiaLiveGates.TryParseWireName(name, out var gate)
        && FrameValues.TryInteger(item["b"], out var amount) && amount > 0
            ? new LiveBetLine((short)gate, amount)
            : null;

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
}

/// <summary>
/// GET_BET_HISTORY 1954 <c>{limit, skip}</c> (XocDiaLiveStreamBetHistoryView.ts:69-77): the player's ended rounds, newest first, from the core
/// (ReadPlayerRoundsAsync). Always answered; an empty page when the database fails.
/// </summary>
internal sealed class XocDiaLiveHistoryCommand(ILiveBetDesk desk, DatabaseWork database) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var limit = FrameValues.TryInteger(request.Body["limit"], out var asked) ? (int)Math.Clamp(asked, 1, LiveBetStore.MostPlayerRoundsPerPage) : 4;
        var skip = FrameValues.TryInteger(request.Body["skip"], out var from) ? (int)Math.Clamp(from, 0, int.MaxValue) : 0;
        try
        {
            var page = await database.BoundedAsync(
                token => desk.ReadPlayerRoundsAsync(XocDiaLiveRules.LiveGameId, request.Session!.PlayerId, skip, limit, inPlayToo: false, token), cancellationToken);
            return request.Reply(XocDiaLiveFrames.BetHistory([.. page.Rounds.Select(RoundOf)], page.Count));
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return request.Reply(XocDiaLiveFrames.BetHistory([], 0));
        }
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => request.Reply(XocDiaLiveFrames.BetHistory([], 0));

    /// <summary>A settled round with its result and net; a refunded one with neither — the client then writes "(Đã Huỷ)".</summary>
    internal static XocDiaLiveHistoryRound RoundOf(LivePlayerRound round)
    {
        ArgumentNullException.ThrowIfNull(round);
        var bets = XocDiaLiveNarrator.Held(round.Stakes);
        return round.Status == LiveBetRoundStatus.Settled
            ? new XocDiaLiveHistoryRound(round.SessionId, round.FirstBetAt, bets, round.Net ?? 0, XocDiaLiveWire.SettledState, round.ResultRaw ?? string.Empty)
            : new XocDiaLiveHistoryRound(round.SessionId, round.FirstBetAt, bets, 0, XocDiaLiveWire.VoidedState, string.Empty);
    }
}

/// <summary>
/// FETCH_TOP 1960 <c>{t}</c> (XocDiaLiveStreamNetworkHandler.ts:107-122), both of the business day (Asia/Ho_Chi_Minh), test accounts out:
/// <c>"TIP"</c>, the game's top tippers (ReadTopTippersAsync); <c>"BET"</c>, its top winners — net of the settled rounds, the jackpot shares in
/// (ReadTopWinnersAsync, live-core-6; r004/XocDiaLiveStreamBetRankItemView.ts: the amount under <c>txt_win_amount</c>) — with the day's racers
/// beside them while the virtual top is on (<see cref="XocDiaLiveVirtualTop"/>: invented amounts in this answer alone), read at most once every
/// <see cref="Kept"/> for the whole host (Tài Xỉu Live's and Sun Rồng's way). Ten rows, as the page has. Always answered: the last ranking read
/// when the database fails or the player is over budget.
/// </summary>
internal sealed class XocDiaLiveTopCommand(
    ILiveBetDesk desk, DatabaseWork database, XocDiaLiveBotOptions bots, XocDiaLiveVirtualTop virtualTop, TimeProvider time)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>How long a "BET" ranking read is told again.</summary>
    public static readonly TimeSpan Kept = TimeSpan.FromSeconds(10);

    private IReadOnlyList<XocDiaLiveTopRow> _winners = [];
    private long _winnersReadAt;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var kind = KindOf(request.Body);
        if (kind != XocDiaLiveWire.TopTips)
        {
            return request.Reply(XocDiaLiveFrames.Top(XocDiaLiveWire.TopBets, await WinnersAsync(cancellationToken)));
        }

        try
        {
            var tippers = await database.BoundedAsync(token => desk.ReadTopTippersAsync(XocDiaLiveRules.LiveGameId, XocDiaLiveWire.TopRows, token), cancellationToken);
            return request.Reply(XocDiaLiveFrames.Top(kind, RowsOf(tippers)));
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return request.Reply(XocDiaLiveFrames.EmptyTop(kind));
        }
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => KindOf(request.Body) == XocDiaLiveWire.TopTips
        ? request.Reply(XocDiaLiveFrames.EmptyTop(XocDiaLiveWire.TopTips))
        : request.Reply(XocDiaLiveFrames.Top(XocDiaLiveWire.TopBets, Volatile.Read(ref _winners)));

    /// <summary>The <see cref="XocDiaLiveWire.TopRows"/> best of the real winners and the racers together, by amount, ties by player id, ranked from 1.</summary>
    internal static IReadOnlyList<XocDiaLiveTopRow> RanksOf(IReadOnlyList<LiveWinner> winners, IReadOnlyList<LiveWinner> racers)
    {
        ArgumentNullException.ThrowIfNull(winners);
        ArgumentNullException.ThrowIfNull(racers);
        return RowsOf([.. winners.Concat(racers).OrderByDescending(winner => winner.Amount).ThenBy(winner => winner.PlayerId).Take(XocDiaLiveWire.TopRows)]);
    }

    /// <summary>The "BET" ranking: read again once <see cref="Kept"/> has gone by; the last one when the read fails.</summary>
    private async Task<IReadOnlyList<XocDiaLiveTopRow>> WinnersAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _winnersReadAt) != 0 && time.GetElapsedTime(Volatile.Read(ref _winnersReadAt)) < Kept)
        {
            return Volatile.Read(ref _winners);
        }

        try
        {
            var winners = await database.BoundedAsync(token => desk.ReadTopWinnersAsync(XocDiaLiveRules.LiveGameId, XocDiaLiveWire.TopRows, token), cancellationToken);
            var now = time.GetUtcNow();
            var racers = virtualTop.Shows(bots) ? await virtualTop.StandingsAsync(now, cancellationToken) : [];
            Volatile.Write(ref _winners, RanksOf(winners, racers));
            Volatile.Write(ref _winnersReadAt, time.GetTimestamp());
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            // The last ranking read: the popup waits for an answer.
        }

        return Volatile.Read(ref _winners);
    }

    /// <summary>The tippers in their order, ranked from 1.</summary>
    internal static IReadOnlyList<XocDiaLiveTopRow> RowsOf(IReadOnlyList<LiveTipper> tippers)
    {
        ArgumentNullException.ThrowIfNull(tippers);
        return [.. tippers.Select((tipper, index) => new XocDiaLiveTopRow(index + 1, tipper.DisplayName, tipper.Amount))];
    }

    /// <summary>The winners in their order, ranked from 1.</summary>
    internal static IReadOnlyList<XocDiaLiveTopRow> RowsOf(IReadOnlyList<LiveWinner> winners)
    {
        ArgumentNullException.ThrowIfNull(winners);
        return [.. winners.Select((winner, index) => new XocDiaLiveTopRow(index + 1, winner.DisplayName, winner.Amount))];
    }

    private static string KindOf(JsonObject body) =>
        FrameValues.TryText(body["t"], out var kind) && kind == XocDiaLiveWire.TopTips ? XocDiaLiveWire.TopTips : XocDiaLiveWire.TopBets;
}

/// <summary>
/// CHAT 1958 <c>{mgs}</c> (XDLiveStreamChatController.ts:162-176): a player's line to the game's room (ILivestreamChat.SayAsync — the room's
/// rules, its budget, the balance read from the ledger). Nothing is answered when it is kept: the line comes back to every zone, the sender's
/// too, as the room tells it (the page never shows its own line first). A refusal is told in the game's words.
/// </summary>
internal sealed class XocDiaLiveChatCommand(ILivestreamChat chat) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var written = FrameValues.TryText(request.Body["mgs"], out var text) ? text : null;
        var refusal = await chat.SayAsync(XocDiaLiveRules.LiveGameId, request.Session!, written, cancellationToken);

        // A chat ban (part B3): the page's error toast, with the owner's words (§8).
        if (refusal == LivestreamChatRefusal.Banned)
        {
            return request.Reply(XocDiaLiveFrames.Error(chat.BannedWords(XocDiaLiveRules.LiveGameId, request.Session!.PlayerId) ?? IdentityMessages.ChatBanned));
        }

        return refusal is { } why && WordsOf(why) is { } words ? request.Reply(XocDiaLiveFrames.Error(words)) : null;
    }

    /// <summary>Not logged in (no budget holds it here: the room's does).</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => request.Reply(XocDiaLiveFrames.Error(XocDiaLiveWire.Words.Busy));

    /// <summary>The words of a refusal; none for an empty line (the page sends none, and a blank needs no answer).</summary>
    internal static string? WordsOf(LivestreamChatRefusal refusal) => refusal switch
    {
        LivestreamChatRefusal.Empty => null,
        LivestreamChatRefusal.TooLong or LivestreamChatRefusal.LongWord => XocDiaLiveWire.Words.ChatTooLong,
        LivestreamChatRefusal.TooFast => XocDiaLiveWire.Words.ChatTooFast,
        LivestreamChatRefusal.InsufficientBalance => XocDiaLiveWire.Words.ChatTooPoor,
        LivestreamChatRefusal.NoRoom => XocDiaLiveWire.Words.ChatClosed,
        _ => XocDiaLiveWire.Words.Busy,
    };
}

/// <summary>
/// FETCH_CHAT_HISTORY 1959 (XDLiveStreamChatController.ts:97-121, 178-183): the room's newest lines, oldest first (ILivestreamChat.RecentAsync:
/// what the database keeps and this host's guests said). Always answered.
/// </summary>
internal sealed class XocDiaLiveChatHistoryCommand(ILivestreamChat chat) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var lines = await chat.RecentAsync(XocDiaLiveRules.LiveGameId, cancellationToken);
        return request.Reply(XocDiaLiveFrames.ChatHistory([.. lines.Select(XocDiaLiveNarrator.LineOf).OfType<XocDiaLiveChatLine>()]));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => request.Reply(XocDiaLiveFrames.ChatHistory([]));
}

/// <summary>
/// SEND_TIP 1961 <c>{m, sid}</c> (XocDiaLiveStreamNetworkHandler.ts:124-133): a tip of one of the page's gifts to the dealer, in real coins, to
/// the house (ILiveBetDesk.TipAsync: one ledger transaction, its chat line in it). Answered 1961 <c>{m, ba, dn}</c> only after its COMMIT
/// (CLAUDE.md rule 19) — the page says "Bạn Đã Tip &lt;dn&gt; &lt;m&gt;" and shows the balance (XocDiaLiveStreamController.ts:1029-1035) — or the
/// game's words. A tip whose outcome nobody knows is told nothing (rule 10): the page's balance tells, at its next refresh.
/// </summary>
internal sealed class XocDiaLiveTipCommand(ILiveBetDesk desk) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!FrameValues.TryInteger(request.Body["m"], out var amount) || !XocDiaLiveWire.Tips.Contains(amount))
        {
            // Never one the page sends: said as the page keeps silent (XocDiaLiveStreamController.ts:1044).
            return request.Reply(XocDiaLiveFrames.Error(XocDiaLiveWire.Words.InvalidBet));
        }

        // The dealer the core names the tip by: the table's, as this host last read it.
        var dealer = desk.TableOf(XocDiaLiveRules.LiveGameId)?.Table.Dealer?.DealerName;
        var answer = await desk.TipAsync(XocDiaLiveRules.LiveGameId, request.Session!, amount, cancellationToken);
        if (answer.Banned is { } banned)
        {
            return request.Reply(XocDiaLiveFrames.Error(banned));
        }

        return answer.Fate switch
        {
            LiveTipFate.Taken when answer.Balance is { } balance => request.Reply(XocDiaLiveFrames.Tipped(
                amount, balance, string.IsNullOrWhiteSpace(dealer) ? XocDiaLiveNarrator.DealerFallback : dealer)),
            LiveTipFate.Refused => request.Reply(XocDiaLiveFrames.Error(WordsOf(answer.Refusal))),
            LiveTipFate.Busy => request.Reply(XocDiaLiveFrames.Error(XocDiaLiveWire.Words.Busy)),
            _ => null,
        };
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => request.Reply(XocDiaLiveFrames.Error(XocDiaLiveWire.Words.Busy));

    /// <summary>The words of a refused tip: nothing was written.</summary>
    internal static string WordsOf(LiveTipRefusal? refusal) => refusal switch
    {
        LiveTipRefusal.InsufficientFunds => XocDiaLiveWire.Words.NotEnoughBalance,
        LiveTipRefusal.SessionEnded => XocDiaLiveWire.Words.SessionEnded,
        LiveTipRefusal.GameClosed => XocDiaLiveWire.Words.GameClosed,
        _ => XocDiaLiveWire.Words.InvalidBet,
    };
}

/// <summary>
/// FETCH_JP_HISTORY 1963 <c>{limit, skip}</c> (XocDiaLiveStreamJackpotHistoryView.ts:87-131): Sunwin's own pops of the game, newest first, five a
/// page — every one the feed saw, whatever our table did (the owner's choice (b) of 2026-11-13; LiveJackpotStore.ReadSunwinPopsAsync,
/// live-core-7) — and how many there are. Each pop's winners, 25 at most, largest first: those OUR table shared it among when it had a round
/// there (exactly as the core recorded them, none when nothing was shared), else the virtual table's guests of that very round on the popped
/// gate, drawn as its plan draws them and shared by the core's own rule (Tài Xỉu Live's way). Always answered; an empty page when the database
/// fails. Nothing here moves money, writes a row, or is told anywhere else.
/// </summary>
internal sealed class XocDiaLiveJackpotHistoryCommand(LiveJackpotStore jackpots, XocDiaLiveVirtualTable guests, DatabaseWork database)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The pops of a page: the page asks for 5.</summary>
    public const int MostPerPage = 5;

    /// <summary>The winners shown of a pop (the page's 25 rows).</summary>
    public const int WinnersShown = 25;

    /// <summary>When a pop's round opened betting is not known: its guests are those standing this long before its result (Tài Xỉu Live's).</summary>
    public static readonly TimeSpan OpenedBeforeResult = TimeSpan.FromSeconds(58);

    // The plan's stakes do not hang on the betting window (only when each chip goes down does): any window draws the round's own.
    private static readonly TimeSpan PlanWindow = TimeSpan.FromMinutes(1);

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var limit = FrameValues.TryInteger(request.Body["limit"], out var asked) ? (int)Math.Clamp(asked, 1, MostPerPage) : MostPerPage;
        var skip = FrameValues.TryInteger(request.Body["skip"], out var from) ? (int)Math.Clamp(from, 0, int.MaxValue) : 0;
        try
        {
            var page = await database.BoundedAsync(
                token => jackpots.ReadSunwinPopsAsync(XocDiaLiveRules.LiveGameId, skip, limit, WinnersShown, token), cancellationToken);
            return request.Reply(XocDiaLiveFrames.JackpotHistory(
                [.. page.Pops.Select(pop => PopOf(pop, guests.GuestsAt(pop.OpensAt ?? pop.PoppedAt - OpenedBeforeResult)))], page.Total));
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return request.Reply(XocDiaLiveFrames.JackpotHistory([], 0));
        }
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => request.Reply(XocDiaLiveFrames.JackpotHistory([], 0));

    /// <summary>
    /// A Sunwin pop as the popup shows it (pure): its round, when its result was recorded, the jackpot (0 when not known — never made up), the slot's
    /// four dice, and its winners — our table's own shares when it had a round there, else <paramref name="standing"/>'s stakes on the popped gates
    /// in that round's plan, the jackpot split among them (none without a known jackpot).
    /// </summary>
    internal static XocDiaLiveJackpotPop PopOf(LiveSunwinPop pop, IReadOnlyList<XocDiaLiveGuest> standing)
    {
        ArgumentNullException.ThrowIfNull(pop);
        ArgumentNullException.ThrowIfNull(standing);
        IEnumerable<XocDiaLiveJackpotShare> winners = pop.Ours is { } ours
            ? ours.Shares.Where(share => share.Won > 0).Select(share => new XocDiaLiveJackpotShare(share.Name, share.Won, share.Stake))
            : pop.Jackpot is > 0 and { } jackpot ? GuestsShares(pop.SessionId, pop.Gates, jackpot, standing) : [];
        return new XocDiaLiveJackpotPop(pop.SessionId, pop.PoppedAt, pop.Jackpot ?? 0, pop.JackpotRaw,
            [.. winners.OrderByDescending(share => share.Won).ThenByDescending(share => share.Stake).Take(WinnersShown)]);
    }

    /// <summary>The guests of round <paramref name="sessionId"/>'s plan on <paramref name="gates"/>, the jackpot shared among them by stake (the core's rule).</summary>
    private static IEnumerable<XocDiaLiveJackpotShare> GuestsShares(long sessionId, IReadOnlyList<short> gates, long jackpot, IReadOnlyList<XocDiaLiveGuest> standing)
    {
        var plan = XocDiaLiveVirtualPlan.ForRound(sessionId, PlanWindow, standing);
        JackpotStake[] stakes =
        [
            .. XocDiaLiveVirtualTable.StakesOf(plan).Where(line => gates.Contains(line.Gate))
                .Select(line => new JackpotStake(line.GuestId, line.Name, line.Amount)),
        ];
        return stakes.Length == 0
            ? []
            : JackpotShares.Split(jackpot, stakes).Where(share => share.Won > 0).Select(share => new XocDiaLiveJackpotShare(share.DisplayName, share.Won, share.Stake));
    }
}
