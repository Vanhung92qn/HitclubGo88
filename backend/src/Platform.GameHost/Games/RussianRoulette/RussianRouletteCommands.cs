using System.Text.Json.Nodes;
using Games.RussianRoulette;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.RussianRoulette;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.RussianRoulette;

namespace Platform.GameHost.Games.RussianRoulette;

/// <summary>
/// Russian Roulette's requests on the generation-B clients' minigame socket — <c>["6","MiniGame","roulettePlugin",{cmd,…}]</c>
/// (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §5) — as the zone table declares them, each needing the zone logged in. Its plugin is this game's
/// alone: no command of another game reaches it.
/// </summary>
internal sealed class RussianRouletteCommands(
    RussianRouletteSubscribeCommand subscribe,
    RussianRouletteUnsubscribeCommand unsubscribe,
    RussianRouletteBetCommand bet,
    RussianRouletteRebetCommand rebet,
    RussianRouletteChatCommand chat,
    RussianRouletteJackpotHistoryCommand jackpots,
    RussianRoulettePlayersCommand players)
{
    /// <summary>Requests per PLAYER, as Bát Môn's (a click is a chip): 10 at once, then one every 200 ms. Over it: "too fast".</summary>
    public static readonly RequestBudget Bets = new("russianroulette bets", 10, TimeSpan.FromMilliseconds(200), PerPlayer: true);

    /// <summary>Joins (8000) per socket, as Bát Môn's: 3 at once, then one every 2 s.</summary>
    public static readonly RequestBudget Subscriptions = new("russianroulette subscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>Chat lines per PLAYER (contract §5: 3 in 5 s, as Bát Môn's): 3 at once, then one every 5/3 s.</summary>
    public static readonly RequestBudget Chats = new("russianroulette chat", 3, TimeSpan.FromMilliseconds(1_667), PerPlayer: true);

    /// <summary>The player list (8016) and the jackpots (8011) per PLAYER: 5 at once, then one every second.</summary>
    public static readonly RequestBudget Queries = new("russianroulette queries", 5, TimeSpan.FromSeconds(1), PerPlayer: true);

    /// <summary>8000 subscribe, 8001 leave, 8002 bet, 8010 bets again, 8008 chat, 8011 jackpots, 8016 the players. The client sends nothing else (§5).</summary>
    public IReadOnlyList<ZoneCommand> Declared { get; } =
    [
        // Ordered, never dropped: the scene waits for its table.
        new(RussianRouletteWire.Zone, RussianRouletteWire.Plugin, RussianRouletteWire.Subscribe, QueueClass.Ordered, Subscriptions, RequiresLogin: true, subscribe),
        new(RussianRouletteWire.Zone, RussianRouletteWire.Plugin, RussianRouletteWire.Unsubscribe, QueueClass.Ordered, Budget: null, RequiresLogin: true, unsubscribe),
        new(RussianRouletteWire.Zone, RussianRouletteWire.Plugin, RussianRouletteWire.Bet, QueueClass.Ordered, Bets, RequiresLogin: true, bet,
            new ZoneStake(_ => RussianRouletteGame.GameId, (_, words) => RussianRouletteFrames.Error(words))),
        new(RussianRouletteWire.Zone, RussianRouletteWire.Plugin, RussianRouletteWire.Rebet, QueueClass.Ordered, Bets, RequiresLogin: true, rebet,
            new ZoneStake(_ => RussianRouletteGame.GameId, (_, words) => RussianRouletteFrames.Error(words))),
        // Droppable: nothing waits for a chat line.
        new(RussianRouletteWire.Zone, RussianRouletteWire.Plugin, RussianRouletteWire.Chat, QueueClass.Droppable, Chats, RequiresLogin: true, chat,
            Chat: new ZoneChat(_ => RussianRouletteGame.GameId, (_, words) => RussianRouletteFrames.Error(words))),
        new(RussianRouletteWire.Zone, RussianRouletteWire.Plugin, RussianRouletteWire.JackpotHistory, QueueClass.Ordered, Queries, RequiresLogin: true, jackpots),
        new(RussianRouletteWire.Zone, RussianRouletteWire.Plugin, RussianRouletteWire.Players, QueueClass.Ordered, Queries, RequiresLogin: true, players),
    ];
}

/// <summary>
/// 8000 — into the game (CTRL:98, 140, 145, 159; REQ:15-20): the table as it stands (§6.1); the zone watches the game from now on, in place of what it
/// watched of it. A table that cannot be read yet comes with a later turn of the zone.
/// </summary>
internal sealed class RussianRouletteSubscribeCommand(RussianRouletteNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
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
        if (why == Unserved.OverBudget && !request.Watches!.IsWatching(RussianRouletteWire.Plugin))
        {
            narrator.RetryTable(narrator.Watch(request.Session!.PlayerId, request.Session.DisplayName, request.Session.AvatarId, request.Watches));
        }

        return null;
    }
}

/// <summary>8001 — out of the game (CTRL:162; REQ:38-43): the zone stops watching. No answer.</summary>
internal sealed class RussianRouletteUnsubscribeCommand : IZoneCommandHandler
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        request.Watches!.Unwatch(RussianRouletteWire.Plugin);
        return Task.FromResult<Closing?>(null);
    }
}

/// <summary>
/// 8002 <c>{b, aid, eid}</c> — one chip <c>b</c> ADDED to gate <c>eid</c> (BIT:68-73; REQ:21-29), with no <c>sid</c>: taken on the round
/// taking bets, and answered once its fate is known — 8002 with the player's gates after the COMMIT (CLAUDE.md rule 19), or the error frame
/// (§6.10). Every request is answered.
/// </summary>
internal sealed class RussianRouletteBetCommand(RussianRouletteBets bets) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!RussianRouletteBets.TryReadStake(request.Body, "b", out var stake))
        {
            return request.Reply(RussianRouletteFrames.Error(RussianRouletteMessages.InvalidBet));
        }

        return request.Reply(await bets.PlaceAsync(request.Session!, sid: null, [stake], cancellationToken));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => RussianRouletteBets.Refuse(request, why);
}

/// <summary>
/// 8010 <c>{b: [{eid, v}], sid, aid, iRB}</c> — "Đặt lại" or "x2": the gates again, each ADDED (CHS:116, 134; REQ:44-53), taken or
/// refused whole, as one request, on round <c>sid</c> — refused "too late" when it is not the round taking bets (§5). Answered by one 8002
/// frame: the client has no branch of its own for an 8010 (§6.2).
/// </summary>
internal sealed class RussianRouletteRebetCommand(RussianRouletteBets bets) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!TryRead(request.Body, out var stakes) || !FrameValues.TryInteger(request.Body["sid"], out var sid))
        {
            return request.Reply(RussianRouletteFrames.Error(RussianRouletteMessages.InvalidBet));
        }

        return request.Reply(await bets.PlaceAsync(request.Session!, sid, stakes, cancellationToken));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => RussianRouletteBets.Refuse(request, why);

    /// <summary><c>b</c>: one to eight gates, each named once.</summary>
    private static bool TryRead(JsonObject body, out IReadOnlyList<BetStake> stakes)
    {
        stakes = [];
        if (body["b"] is not JsonArray list || list.Count < 1 || list.Count > Entries.All.Count)
        {
            return false;
        }

        var read = new List<BetStake>(list.Count);
        foreach (var item in list)
        {
            if (item is not JsonObject entry || !RussianRouletteBets.TryReadStake(entry, "v", out var stake) || read.Any(seen => seen.Entry == stake.Entry))
            {
                return false;
            }

            read.Add(stake);
        }

        stakes = read;
        return true;
    }
}

/// <summary>What 8002 and 8010 share: reading a stake by the client's eid, placing a request, answering it in Russian Roulette's frames.</summary>
internal sealed partial class RussianRouletteBets(
    RussianRouletteRoundView rounds, IRussianRouletteRoundStore store, TimeProvider time, RussianRouletteMetrics metrics, ILogger<RussianRouletteBets> logger)
{
    /// <summary>Attempts of one request while the database cannot say (as Bát Môn's): the same request id each time.</summary>
    public const int Attempts = 3;

    /// <summary>
    /// A client's <c>eid</c> — 10 green, 11 red, 1..6 the chambers — and an amount. The gate is the client's number itself
    /// (<see cref="Entries"/> uses the same eight), checked here, the one place.
    /// </summary>
    public static bool TryReadStake(JsonObject body, string amountName, out BetStake stake)
    {
        stake = default;
        if (!FrameValues.TryInteger(body["eid"], out var eid) || !Entries.IsEntry((int)eid)
            || !FrameValues.TryInteger(body[amountName], out var amount) || amount is < 1 or > MoneyLimits.MaxAbsoluteAmount)
        {
            return false;
        }

        stake = new BetStake((int)eid, amount);
        return true;
    }

    /// <summary>Too fast over the budget; busy when the zone is not logged in (§6.9).</summary>
    public static Closing? Refuse(ZoneRequest request, Unserved why) =>
        request.Reply(RussianRouletteFrames.Error(why == Unserved.OverBudget ? RussianRouletteMessages.TooFast : RussianRouletteMessages.Busy));

    /// <summary>
    /// The request on the round taking bets — round <paramref name="sid"/>, when the client names one —, under a request id made here: sent
    /// again with that SAME id while the database cannot answer — by <see cref="IRussianRouletteRoundStore.PlaceBetAgainAsync"/> once an attempt's
    /// outcome was not known, so a refusal is never told of a request that may be taken —; told taken only after its COMMIT. The answer:
    /// 8002 with the player's own holding on each gate and the table's — read from the database for the player, never through the table's
    /// figures (§6.3) — or the error frame.
    /// </summary>
    public async Task<JsonArray> PlaceAsync(Session session, long? sid, IReadOnlyList<BetStake> stakes, CancellationToken cancellationToken)
    {
        if (rounds.BettingRound() is not { } round || (sid is { } named && named != round.Counter))
        {
            metrics.Bet("not-open");
            return RussianRouletteFrames.Error(RussianRouletteMessages.BettingClosed);
        }

        var request = new RussianRouletteBetRequest(Guid.NewGuid(), round.Id, session.LoginId, session.PlayerId, stakes);
        var mayBeTaken = false;
        for (var attempt = 1; ; attempt++)
        {
            RussianRouletteBetOutcome outcome;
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
                return RussianRouletteFrames.Error(RussianRouletteMessages.Busy);
            }

            if (outcome is { Verdict: RussianRouletteBetVerdict.Taken or RussianRouletteBetVerdict.AlreadyTaken })
            {
                metrics.Bet("taken");
                var gates = outcome.Holding ?? await store.ReadHoldingAsync(round.Id, session.PlayerId, CancellationToken.None);
                return RussianRouletteFrames.OwnBets(RussianRouletteGates.Of(gates));
            }

            var refusal = outcome.Refusal ?? BetRefusal.BettingClosed;
            metrics.Bet("refused-" + refusal.ToString().ToLowerInvariant());
            return RussianRouletteFrames.Error(RussianRouletteMessages.For(refusal));
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Russian Roulette: request {RequestId} of player {PlayerId} on round #{Counter} got no answer from the database; the player was told the system is busy")]
        public static partial void Unanswered(ILogger logger, Guid requestId, long counter, long playerId, Exception exception);
    }
}

/// <summary>
/// 8008 <c>{mgs}</c> (CHAT:187; REQ:30-36): a line told by the narrator to every zone in the game here, its writer's own too
/// (<see cref="RussianRouletteNarrator.TellChat"/>). Only from a zone in the game, at most <see cref="MaxLength"/> characters, and only a line the
/// client could show as one line of text (<see cref="TaiXiu.TaiXiuChatCommand.Line"/>), as Bát Môn's. Nothing answers a line, told or
/// dropped; over its budget the zone is told "Bạn đang chat quá nhanh" (§6.10).
/// </summary>
internal sealed class RussianRouletteChatCommand(RussianRouletteNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>As Tài Xỉu's minigame chat (<see cref="TaiXiu.TaiXiuChatCommand.MaxLength"/>).</summary>
    public const int MaxLength = TaiXiu.TaiXiuChatCommand.MaxLength;

    /// <summary>The client's words ("chatSpam", CSV:6).</summary>
    public const string TooFast = "Bạn đang chat quá nhanh";

    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (request.Watches!.IsWatching(RussianRouletteWire.Plugin)
            && FrameValues.TryText(request.Body["mgs"], out var written)
            && TaiXiu.TaiXiuChatCommand.Line(written.Trim()) is { Length: <= MaxLength } line)
        {
            narrator.TellChat(request.Session!.PlayerId, request.Session.DisplayName, line);
        }

        return Task.FromResult<Closing?>(null);
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        why == Unserved.OverBudget ? request.Reply(RussianRouletteFrames.Error(TooFast)) : null;
}

/// <summary>8011 <c>{}</c> (MENU:29; REQ:54-59): the jackpots popped, newest first (§6.8). Always answered.</summary>
internal sealed class RussianRouletteJackpotHistoryCommand(RussianRouletteNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
        request.Reply(RussianRouletteFrames.JackpotHistory(await narrator.JackpotsAsync(cancellationToken)));

    /// <summary>Over its budget: an empty list — the client's loading ring waits for an answer (UI:160-163).</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(RussianRouletteFrames.JackpotHistory([])) : null;
}

/// <summary>
/// 8016 <c>{pS, pI}</c> (MENU:35; PLS:16, 54, 64; REQ:60-67): page <c>pI</c> (from 0) of <c>pS</c> players at the table, the richest first
/// (§6.7). Always answered.
/// </summary>
internal sealed class RussianRoulettePlayersCommand(RussianRouletteNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var page = FrameValues.TryInteger(request.Body["pI"], out var asked) ? (int)Math.Clamp(asked, 0, 10_000) : 0;
        var size = FrameValues.TryInteger(request.Body["pS"], out var sized) ? (int)Math.Clamp(sized, 1, RussianRouletteWire.MostPerPage) : RussianRouletteWire.MostPerPage;
        var session = request.Session!;
        var (count, players) = await narrator.PlayersAsync(session.PlayerId, session.DisplayName, session.AvatarId, page, size, cancellationToken);
        return request.Reply(RussianRouletteFrames.Players(count, players));
    }

    /// <summary>Over its budget: an empty page, answered all the same.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(RussianRouletteFrames.Players(0, [])) : null;
}
