using System.Text.Json.Nodes;
using Games.TamHoa;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TamHoa;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.TamHoa;

namespace Platform.GameHost.Games.TamHoa;

/// <summary>
/// Tam Hoa's requests on the generation-B clients' minigame socket — <c>["6","MiniGame","dynastyWheelPlugin",{cmd,…}]</c>
/// (docs/cong/go88/HOP-DONG-TAM-HOA.md §5) — as the zone table declares them, each needing the zone logged in. Its plugin is this game's
/// alone: no command of another game reaches it.
/// </summary>
internal sealed class TamHoaCommands(
    TamHoaSubscribeCommand subscribe,
    TamHoaUnsubscribeCommand unsubscribe,
    TamHoaBetCommand bet,
    TamHoaRebetCommand rebet,
    TamHoaChatCommand chat,
    TamHoaJackpotHistoryCommand jackpots,
    TamHoaPlayersCommand players)
{
    /// <summary>Requests per PLAYER, as Bát Môn's (a click is a chip): 10 at once, then one every 200 ms. Over it: "too fast".</summary>
    public static readonly RequestBudget Bets = new("tamhoa bets", 10, TimeSpan.FromMilliseconds(200), PerPlayer: true);

    /// <summary>Joins (11000) per socket, as Bát Môn's: 3 at once, then one every 2 s.</summary>
    public static readonly RequestBudget Subscriptions = new("tamhoa subscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>Chat lines per PLAYER (contract §5: 3 in 5 s, as Bát Môn's): 3 at once, then one every 5/3 s.</summary>
    public static readonly RequestBudget Chats = new("tamhoa chat", 3, TimeSpan.FromMilliseconds(1_667), PerPlayer: true);

    /// <summary>The player list (11016) and the jackpots (11011) per PLAYER: 5 at once, then one every second.</summary>
    public static readonly RequestBudget Queries = new("tamhoa queries", 5, TimeSpan.FromSeconds(1), PerPlayer: true);

    /// <summary>11000 subscribe, 11001 leave, 11002 bet, 11010 bets again, 11008 chat, 11011 jackpots, 11016 the players. The client sends nothing else (§5).</summary>
    public IReadOnlyList<ZoneCommand> Declared { get; } =
    [
        // Ordered, never dropped: the scene waits for its table.
        new(TamHoaWire.Zone, TamHoaWire.Plugin, TamHoaWire.Subscribe, QueueClass.Ordered, Subscriptions, RequiresLogin: true, subscribe),
        new(TamHoaWire.Zone, TamHoaWire.Plugin, TamHoaWire.Unsubscribe, QueueClass.Ordered, Budget: null, RequiresLogin: true, unsubscribe),
        new(TamHoaWire.Zone, TamHoaWire.Plugin, TamHoaWire.Bet, QueueClass.Ordered, Bets, RequiresLogin: true, bet,
            new ZoneStake(_ => TamHoaGame.GameId, (_, words) => TamHoaFrames.Error(words))),
        new(TamHoaWire.Zone, TamHoaWire.Plugin, TamHoaWire.Rebet, QueueClass.Ordered, Bets, RequiresLogin: true, rebet,
            new ZoneStake(_ => TamHoaGame.GameId, (_, words) => TamHoaFrames.Error(words))),
        // Droppable: nothing waits for a chat line.
        new(TamHoaWire.Zone, TamHoaWire.Plugin, TamHoaWire.Chat, QueueClass.Droppable, Chats, RequiresLogin: true, chat,
            Chat: new ZoneChat(_ => TamHoaGame.GameId, (_, words) => TamHoaFrames.Error(words))),
        new(TamHoaWire.Zone, TamHoaWire.Plugin, TamHoaWire.JackpotHistory, QueueClass.Ordered, Queries, RequiresLogin: true, jackpots),
        new(TamHoaWire.Zone, TamHoaWire.Plugin, TamHoaWire.Players, QueueClass.Ordered, Queries, RequiresLogin: true, players),
    ];
}

/// <summary>
/// 11000 — into the game (DWC:175-178; DRH:19-24): the table as it stands (§6.1); the zone watches the game from now on, in place of what it
/// watched of it. A table that cannot be read yet comes with a later turn of the zone.
/// </summary>
internal sealed class TamHoaSubscribeCommand(TamHoaNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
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
        if (why == Unserved.OverBudget && !request.Watches!.IsWatching(TamHoaWire.Plugin))
        {
            narrator.RetryTable(narrator.Watch(request.Session!.PlayerId, request.Session.DisplayName, request.Session.AvatarId, request.Watches));
        }

        return null;
    }
}

/// <summary>11001 — out of the game (DWC:646-650, 780-781; DRH:41-47): the zone stops watching. No answer.</summary>
internal sealed class TamHoaUnsubscribeCommand : IZoneCommandHandler
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        request.Watches!.Unwatch(TamHoaWire.Plugin);
        return Task.FromResult<Closing?>(null);
    }
}

/// <summary>
/// 11002 <c>{b, aid, eid}</c> — one chip <c>b</c> ADDED to gate <c>eid</c> (DBI:21-31; DRH:25-33), with no <c>sid</c>: taken on the round
/// taking bets, and answered once its fate is known — 11002 with the player's gates after the COMMIT (CLAUDE.md rule 19), or the error frame
/// (§6.9). Every request is answered.
/// </summary>
internal sealed class TamHoaBetCommand(TamHoaBets bets) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!TamHoaBets.TryReadStake(request.Body, "b", out var stake))
        {
            return request.Reply(TamHoaFrames.Error(TamHoaMessages.InvalidBet));
        }

        return request.Reply(await bets.PlaceAsync(request.Session!, sid: null, [stake], cancellationToken));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => TamHoaBets.Refuse(request, why);
}

/// <summary>
/// 11010 <c>{b: [{eid, v}], sid, aid, iRB}</c> — "Đặt lại" or "Gấp đôi": the gates again, each ADDED (DWC:592-628; DRH:48-57), taken or
/// refused whole, as one request, on round <c>sid</c> — refused "too late" when it is not the round taking bets (§5). Answered by one 11002
/// frame, as an 11002 is (§6.2; question 8).
/// </summary>
internal sealed class TamHoaRebetCommand(TamHoaBets bets) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!TryRead(request.Body, out var stakes) || !FrameValues.TryInteger(request.Body["sid"], out var sid))
        {
            return request.Reply(TamHoaFrames.Error(TamHoaMessages.InvalidBet));
        }

        return request.Reply(await bets.PlaceAsync(request.Session!, sid, stakes, cancellationToken));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => TamHoaBets.Refuse(request, why);

    /// <summary><c>b</c>: one to three gates, each named once.</summary>
    private static bool TryRead(JsonObject body, out IReadOnlyList<BetStake> stakes)
    {
        stakes = [];
        if (body["b"] is not JsonArray list || list.Count is < 1 or > Wheel.Gates)
        {
            return false;
        }

        var read = new List<BetStake>(list.Count);
        foreach (var item in list)
        {
            if (item is not JsonObject entry || !TamHoaBets.TryReadStake(entry, "v", out var stake) || read.Any(seen => seen.Gate == stake.Gate))
            {
                return false;
            }

            read.Add(stake);
        }

        stakes = read;
        return true;
    }
}

/// <summary>What 11002 and 11010 share: reading a stake by the client's eid, placing a request, answering it in Tam Hoa's frames.</summary>
internal sealed partial class TamHoaBets(
    TamHoaRoundView rounds, ITamHoaRoundStore store, TimeProvider time, TamHoaMetrics metrics, ILogger<TamHoaBets> logger)
{
    /// <summary>Attempts of one request while the database cannot say (as Bát Môn's): the same request id each time.</summary>
    public const int Attempts = 3;

    /// <summary>A client's <c>eid</c> (1..3) — turned into the gate here, the one place (<see cref="TamHoaWire.TryGateOf"/>) — and an amount.</summary>
    public static bool TryReadStake(JsonObject body, string amountName, out BetStake stake)
    {
        stake = default;
        if (!FrameValues.TryInteger(body["eid"], out var eid) || !TamHoaWire.TryGateOf(eid, out var gate)
            || !FrameValues.TryInteger(body[amountName], out var amount) || amount is < 1 or > MoneyLimits.MaxAbsoluteAmount)
        {
            return false;
        }

        stake = new BetStake(gate, amount);
        return true;
    }

    /// <summary>Too fast over the budget; busy when the zone is not logged in (§6.9).</summary>
    public static Closing? Refuse(ZoneRequest request, Unserved why) =>
        request.Reply(TamHoaFrames.Error(why == Unserved.OverBudget ? TamHoaMessages.TooFast : TamHoaMessages.Busy));

    /// <summary>
    /// The request on the round taking bets — round <paramref name="sid"/>, when the client names one —, under a request id made here: sent
    /// again with that SAME id while the database cannot answer — by <see cref="ITamHoaRoundStore.PlaceBetAgainAsync"/> once an attempt's
    /// outcome was not known, so a refusal is never told of a request that may be taken —; told taken only after its COMMIT. The answer:
    /// 11002 with the player's own holding on each gate — read from the database for the player, never through the table's figures (§6.3) —
    /// or the error frame.
    /// </summary>
    public async Task<JsonArray> PlaceAsync(Session session, long? sid, IReadOnlyList<BetStake> stakes, CancellationToken cancellationToken)
    {
        if (rounds.BettingRound() is not { } round || (sid is { } named && named != round.Counter))
        {
            metrics.Bet("not-open");
            return TamHoaFrames.Error(TamHoaMessages.BettingClosed);
        }

        var request = new TamHoaBetRequest(Guid.NewGuid(), round.Id, session.LoginId, session.PlayerId, stakes);
        var mayBeTaken = false;
        for (var attempt = 1; ; attempt++)
        {
            TamHoaBetOutcome outcome;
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
                return TamHoaFrames.Error(TamHoaMessages.Busy);
            }

            if (outcome is { Verdict: TamHoaBetVerdict.Taken or TamHoaBetVerdict.AlreadyTaken })
            {
                metrics.Bet("taken");
                var own = outcome.Holding ?? await store.ReadHoldingAsync(round.Id, session.PlayerId, CancellationToken.None);
                return TamHoaFrames.OwnBets(own);
            }

            var refusal = outcome.Refusal ?? BetRefusal.BettingClosed;
            metrics.Bet("refused-" + refusal.ToString().ToLowerInvariant());
            return TamHoaFrames.Error(TamHoaMessages.For(refusal));
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Tam Hoa: request {RequestId} of player {PlayerId} on round #{Counter} got no answer from the database; the player was told the system is busy")]
        public static partial void Unanswered(ILogger logger, Guid requestId, long counter, long playerId, Exception exception);
    }
}

/// <summary>
/// 11008 <c>{mgs}</c> (DCC:113-118; DRH:34-40): a line told by the narrator to every zone in the game here, its writer's own too
/// (<see cref="TamHoaNarrator.TellChat"/>). Only from a zone in the game, at most <see cref="MaxLength"/> characters, and only a line the
/// client could show as one line of text (<see cref="TaiXiu.TaiXiuChatCommand.Line"/>), as Bát Môn's. Nothing answers a line, told or
/// dropped; over its budget the zone is told "Bạn đang chat quá nhanh" (§6.9).
/// </summary>
internal sealed class TamHoaChatCommand(TamHoaNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>As Tài Xỉu's minigame chat (<see cref="TaiXiu.TaiXiuChatCommand.MaxLength"/>).</summary>
    public const int MaxLength = TaiXiu.TaiXiuChatCommand.MaxLength;

    /// <summary>The client's words ("chatSpam", CSV:6).</summary>
    public const string TooFast = "Bạn đang chat quá nhanh";

    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (request.Watches!.IsWatching(TamHoaWire.Plugin)
            && FrameValues.TryText(request.Body["mgs"], out var written)
            && TaiXiu.TaiXiuChatCommand.Line(written.Trim()) is { Length: <= MaxLength } line)
        {
            narrator.TellChat(request.Session!.PlayerId, request.Session.DisplayName, line);
        }

        return Task.FromResult<Closing?>(null);
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        why == Unserved.OverBudget ? request.Reply(TamHoaFrames.Error(TooFast)) : null;
}

/// <summary>11011 <c>{}</c> (DMM:31-36; DRH:58-63): the jackpots popped, newest first (§6.7). Always answered.</summary>
internal sealed class TamHoaJackpotHistoryCommand(TamHoaNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
        request.Reply(TamHoaFrames.JackpotHistory(await narrator.JackpotsAsync(cancellationToken)));

    /// <summary>Over its budget: an empty list — the client's loading ring waits for an answer (DWC:222).</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(TamHoaFrames.JackpotHistory([])) : null;
}

/// <summary>
/// 11016 <c>{pS, pI}</c> (DMM:37-42; DPL:49-68; DRH:64-71): page <c>pI</c> (from 0) of the players at the table, the richest first, <c>pS</c> a
/// page but no more than the client draws (<see cref="TamHoaWire.MostPerPage"/>; §6.6). Always answered.
/// </summary>
internal sealed class TamHoaPlayersCommand(TamHoaNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var page = FrameValues.TryInteger(request.Body["pI"], out var asked) ? (int)Math.Clamp(asked, 0, 10_000) : 0;
        var size = FrameValues.TryInteger(request.Body["pS"], out var sized) ? (int)Math.Clamp(sized, 1, TamHoaWire.MostPerPage) : TamHoaWire.MostPerPage;
        var session = request.Session!;
        var (count, players) = await narrator.PlayersAsync(session.PlayerId, session.DisplayName, session.AvatarId, page, size, cancellationToken);
        return request.Reply(TamHoaFrames.Players(count, players));
    }

    /// <summary>Over its budget: an empty page, answered all the same.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(TamHoaFrames.Players(0, [])) : null;
}
