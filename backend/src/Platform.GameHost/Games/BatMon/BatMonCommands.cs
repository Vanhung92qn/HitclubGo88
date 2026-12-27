using System.Text.Json.Nodes;
using Games.BatMon;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BatMon;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.BatMon;

namespace Platform.GameHost.Games.BatMon;

/// <summary>
/// Bát Môn's requests on the generation-B clients' minigame socket — <c>["6","MiniGame","eightGatesPlugin",{cmd,…}]</c>
/// (docs/cong/go88/HOP-DONG-BAT-MON.md §5) — as the zone table declares them, each needing the zone logged in. Its plugin is this game's
/// alone: no command of another game reaches it.
/// </summary>
internal sealed class BatMonCommands(
    BatMonSubscribeCommand subscribe,
    BatMonUnsubscribeCommand unsubscribe,
    BatMonBetCommand bet,
    BatMonRebetCommand rebet,
    BatMonChatCommand chat,
    BatMonJackpotHistoryCommand jackpots,
    BatMonPlayersCommand players)
{
    /// <summary>Requests per PLAYER, as 3012's (a click is a chip): 10 at once, then one every 200 ms. Over it: "too fast".</summary>
    public static readonly RequestBudget Bets = new("batmon bets", 10, TimeSpan.FromMilliseconds(200), PerPlayer: true);

    /// <summary>Joins (6000) per socket, as 3012's: 3 at once, then one every 2 s.</summary>
    public static readonly RequestBudget Subscriptions = new("batmon subscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>Chat lines per PLAYER (contract §5, CSV:6 "more than 3 messages in 5 seconds"): 3 at once, then one every 5/3 s.</summary>
    public static readonly RequestBudget Chats = new("batmon chat", 3, TimeSpan.FromMilliseconds(1_667), PerPlayer: true);

    /// <summary>The player list (6016) and the jackpots (6011) per PLAYER: 5 at once, then one every second.</summary>
    public static readonly RequestBudget Queries = new("batmon queries", 5, TimeSpan.FromSeconds(1), PerPlayer: true);

    /// <summary>6000 subscribe, 6001 leave, 6002 bet, 6010 bets again, 6008 chat, 6011 jackpots, 6016 the players. The client sends nothing else (§5).</summary>
    public IReadOnlyList<ZoneCommand> Declared { get; } =
    [
        // Ordered, never dropped: the scene waits for its table.
        new(BatMonWire.Zone, BatMonWire.Plugin, BatMonWire.Subscribe, QueueClass.Ordered, Subscriptions, RequiresLogin: true, subscribe),
        new(BatMonWire.Zone, BatMonWire.Plugin, BatMonWire.Unsubscribe, QueueClass.Ordered, Budget: null, RequiresLogin: true, unsubscribe),
        new(BatMonWire.Zone, BatMonWire.Plugin, BatMonWire.Bet, QueueClass.Ordered, Bets, RequiresLogin: true, bet,
            new ZoneStake(_ => BatMonGame.GameId, (_, words) => BatMonFrames.Error(words))),
        new(BatMonWire.Zone, BatMonWire.Plugin, BatMonWire.Rebet, QueueClass.Ordered, Bets, RequiresLogin: true, rebet,
            new ZoneStake(_ => BatMonGame.GameId, (_, words) => BatMonFrames.Error(words))),
        // Droppable: nothing waits for a chat line.
        new(BatMonWire.Zone, BatMonWire.Plugin, BatMonWire.Chat, QueueClass.Droppable, Chats, RequiresLogin: true, chat,
            Chat: new ZoneChat(_ => BatMonGame.GameId, (_, words) => BatMonFrames.Error(words))),
        new(BatMonWire.Zone, BatMonWire.Plugin, BatMonWire.JackpotHistory, QueueClass.Ordered, Queries, RequiresLogin: true, jackpots),
        new(BatMonWire.Zone, BatMonWire.Plugin, BatMonWire.Players, QueueClass.Ordered, Queries, RequiresLogin: true, players),
    ];
}

/// <summary>
/// 6000 — into the game (EGR:28-36): the table as it stands (§6.1); the zone watches the game from now on, in place of what it watched of
/// it. A table that cannot be read yet comes with a later turn of the zone.
/// </summary>
internal sealed class BatMonSubscribeCommand(BatMonNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var session = request.Session!;
        var watcher = narrator.Watch(session.PlayerId, session.DisplayName, session.AvatarId, request.Watches!);
        var table = await watcher.AnswerAsync(request.Codec, cancellationToken);
        return table.Length == 0 ? null : request.Connection.Enqueue(table);
    }

    /// <summary>Over its budget: a zone that does not watch yet watches from now, its table its first turn, after a pause.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why)
    {
        if (why == Unserved.OverBudget && !request.Watches!.IsWatching(BatMonWire.Plugin))
        {
            narrator.RetryTable(narrator.Watch(request.Session!.PlayerId, request.Session.DisplayName, request.Session.AvatarId, request.Watches));
        }

        return null;
    }
}

/// <summary>6001 — out of the game (EGR:37-42): the zone stops watching. No answer.</summary>
internal sealed class BatMonUnsubscribeCommand : IZoneCommandHandler
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        request.Watches!.Unwatch(BatMonWire.Plugin);
        return Task.FromResult<Closing?>(null);
    }
}

/// <summary>
/// 6002 <c>{b, sid, aid, eid}</c> — one chip <c>b</c> ADDED to gate <c>eid</c> of round <c>sid</c> (EGC:900-915; EGR:43-52): taken on the round
/// taking bets, or refused "too late" when <c>sid</c> is another (§5), and answered once its fate is known — 6002 with the player's gates after
/// the COMMIT (CLAUDE.md rule 19), or the error frame (§6.10). Every request is answered.
/// </summary>
internal sealed class BatMonBetCommand(BatMonBets bets) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!BatMonBets.TryReadStake(request.Body, "eid", "b", out var stake) || !FrameValues.TryInteger(request.Body["sid"], out var sid))
        {
            return request.Reply(BatMonFrames.Error(BatMonMessages.InvalidBet));
        }

        return request.Reply(await bets.PlaceAsync(request.Session!, sid, [stake], cancellationToken));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => BatMonBets.Refuse(request, why);
}

/// <summary>
/// 6010 <c>{b: [{eid, v}], aid, iRB}</c> — "Đặt lại" or "x2": the gates again, each ADDED (EGC:1007-1038; EGR:53-61), taken or refused whole,
/// as one request, on the round taking bets — the client sends no <c>sid</c>. Answered by one 6002 frame, as a 6002 is (§6.2; question 5).
/// </summary>
internal sealed class BatMonRebetCommand(BatMonBets bets) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!TryRead(request.Body, out var stakes))
        {
            return request.Reply(BatMonFrames.Error(BatMonMessages.InvalidBet));
        }

        return request.Reply(await bets.PlaceAsync(request.Session!, sid: null, stakes, cancellationToken));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => BatMonBets.Refuse(request, why);

    /// <summary><c>b</c>: one to eight gates, each named once.</summary>
    private static bool TryRead(JsonObject body, out IReadOnlyList<BetStake> stakes)
    {
        stakes = [];
        if (body["b"] is not JsonArray list || list.Count is < 1 or > Wheels.Gates)
        {
            return false;
        }

        var read = new List<BetStake>(list.Count);
        foreach (var item in list)
        {
            if (item is not JsonObject entry || !BatMonBets.TryReadStake(entry, "eid", "v", out var stake) || read.Any(seen => seen.Gate == stake.Gate))
            {
                return false;
            }

            read.Add(stake);
        }

        stakes = read;
        return true;
    }
}

/// <summary>What 6002 and 6010 share: reading a stake by the client's eid, placing a request, answering it in Bát Môn's frames.</summary>
internal sealed partial class BatMonBets(
    BatMonRoundView rounds, IBatMonRoundStore store, BatMonNarrator narrator, TimeProvider time, BatMonMetrics metrics, ILogger<BatMonBets> logger)
{
    /// <summary>Attempts of one request while the database cannot say (as Keno 2415's): the same request id each time.</summary>
    public const int Attempts = 3;

    /// <summary>A client's <c>eid</c> (100..107) — turned into the gate here, the one place (<see cref="BatMonWire.TryGateOf"/>) — and an amount.</summary>
    public static bool TryReadStake(JsonObject body, string eidName, string amountName, out BetStake stake)
    {
        stake = default;
        if (!FrameValues.TryInteger(body[eidName], out var eid) || !BatMonWire.TryGateOf(eid, out var gate)
            || !FrameValues.TryInteger(body[amountName], out var amount) || amount is < 1 or > MoneyLimits.MaxAbsoluteAmount)
        {
            return false;
        }

        stake = new BetStake(gate, amount);
        return true;
    }

    /// <summary>Too fast (E8-f) over the budget; busy (E8-h) when the zone is not logged in.</summary>
    public static Closing? Refuse(ZoneRequest request, Unserved why) =>
        request.Reply(BatMonFrames.Error(why == Unserved.OverBudget ? BatMonMessages.TooFast : BatMonMessages.Busy));

    /// <summary>
    /// The request on the round taking bets — round <paramref name="sid"/>, when the client names one —, under a request id made here: sent
    /// again with that SAME id while the database cannot answer — by <see cref="IBatMonRoundStore.PlaceBetAgainAsync"/> once an attempt's
    /// outcome was not known, so a refusal is never told of a request that may be taken —; told taken only after its COMMIT. The answer:
    /// 6002 with the player's gates — its own holding on each, the table's as last told (at least its own) — or the error frame.
    /// </summary>
    public async Task<JsonArray> PlaceAsync(Session session, long? sid, IReadOnlyList<BetStake> stakes, CancellationToken cancellationToken)
    {
        if (rounds.BettingRound() is not { } round || (sid is { } named && named != round.Counter))
        {
            metrics.Bet("not-open");
            return BatMonFrames.Error(BatMonMessages.BettingClosed);
        }

        var request = new BatMonBetRequest(Guid.NewGuid(), round.Id, session.LoginId, session.PlayerId, stakes);
        var mayBeTaken = false;
        for (var attempt = 1; ; attempt++)
        {
            BatMonBetOutcome outcome;
            try
            {
                // Not the zone's token: a request sent is decided whether or not the zone still waits for its answer. After an attempt whose
                // outcome was not known, the ledger's key decides — a look before it could tell "closed" of a request still committing.
                outcome = mayBeTaken
                    ? await store.PlaceBetAgainAsync(request, CancellationToken.None)
                    : await store.PlaceBetAsync(request, CancellationToken.None);
            }
            catch (Exception ex) when (ex is LedgerOutcomeUnknownException or LedgerUnavailableException || DatabaseWork.IsTransient(ex))
            {
                mayBeTaken |= ex is LedgerOutcomeUnknownException;
                if (attempt < Attempts)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100 * attempt), time, CancellationToken.None);
                    continue;
                }

                Log.Unanswered(logger, request.RequestId, round.Counter, session.PlayerId, ex);
                metrics.Bet(mayBeTaken ? "unknown" : "unavailable");
                return BatMonFrames.Error(BatMonMessages.Busy);
            }

            if (outcome is { Verdict: BatMonBetVerdict.Taken or BatMonBetVerdict.AlreadyTaken })
            {
                metrics.Bet("taken");
                var own = outcome.Holding ?? await store.ReadHoldingAsync(round.Id, session.PlayerId, CancellationToken.None);
                var told = narrator.TotalsOf(round.Id);
                long[] totals = [.. Enumerable.Range(0, Wheels.Gates).Select(gate => Math.Max(told[gate], own[gate]))];
                return BatMonFrames.OwnBets(own, totals);
            }

            var refusal = outcome.Refusal ?? BetRefusal.BettingClosed;
            metrics.Bet("refused-" + refusal.ToString().ToLowerInvariant());
            return BatMonFrames.Error(BatMonMessages.For(refusal));
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Bát Môn: request {RequestId} of player {PlayerId} on round #{Counter} got no answer from the database; the player was told the system is busy")]
        public static partial void Unanswered(ILogger logger, Guid requestId, long counter, long playerId, Exception exception);
    }
}

/// <summary>
/// 6008 <c>{mgs}</c> (EGC:1045-1048; EGR:65-71): a line told by the narrator to every zone in the game here, its writer's own too
/// (<see cref="BatMonNarrator.TellChat"/>). Only from a zone in the game, at most <see cref="MaxLength"/> characters, and only a line the
/// client could show as one line of text (<see cref="TaiXiu.TaiXiuChatCommand.Line"/>), as Tài Xỉu's minigame chat (question 15). Nothing
/// answers a line, told or dropped; over its budget the zone is told "Bạn đang chat quá nhanh" (CSV:6).
/// </summary>
internal sealed class BatMonChatCommand(BatMonNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>As Tài Xỉu's minigame chat (<see cref="TaiXiu.TaiXiuChatCommand.MaxLength"/>).</summary>
    public const int MaxLength = TaiXiu.TaiXiuChatCommand.MaxLength;

    /// <summary>CSV:6 of the client's words ("chatSpam").</summary>
    public const string TooFast = "Bạn đang chat quá nhanh";

    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (request.Watches!.IsWatching(BatMonWire.Plugin)
            && FrameValues.TryText(request.Body["mgs"], out var written)
            && TaiXiu.TaiXiuChatCommand.Line(written.Trim()) is { Length: <= MaxLength } line)
        {
            narrator.TellChat(request.Session!.PlayerId, request.Session.DisplayName, line);
        }

        return Task.FromResult<Closing?>(null);
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        why == Unserved.OverBudget ? request.Reply(BatMonFrames.Error(TooFast)) : null;
}

/// <summary>6011 <c>{}</c> (EGC:1058-1062; EGR:72-77): the jackpots popped, newest first (§6.8). Always answered.</summary>
internal sealed class BatMonJackpotHistoryCommand(BatMonNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
        request.Reply(BatMonFrames.JackpotHistory(await narrator.JackpotsAsync(cancellationToken)));

    /// <summary>Over its budget: an empty list — the client's loading ring waits for an answer (V-BM-2 closes it on an empty list).</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(BatMonFrames.JackpotHistory([])) : null;
}

/// <summary>6016 <c>{pS, pI}</c> (EGC:1053-1057; PLU:56-75): page <c>pI</c> of the players in the game here, the richest first (§6.7). Always answered.</summary>
internal sealed class BatMonPlayersCommand(BatMonNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var page = FrameValues.TryInteger(request.Body["pI"], out var asked) ? (int)Math.Clamp(asked, 0, 10_000) : 0;
        var session = request.Session!;
        var (count, players) = await narrator.PlayersAsync(session.PlayerId, session.DisplayName, session.AvatarId, page, cancellationToken);
        return request.Reply(BatMonFrames.Players(count, players));
    }

    /// <summary>Over its budget: an empty page — the client hides its loading overlay on one (EGC:369-373).</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(BatMonFrames.Players(0, [])) : null;
}
