using System.Text.Json.Nodes;
using Games.LongTu;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.LongTu;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.LongTu;

namespace Platform.GameHost.Games.LongTu;

/// <summary>
/// Long Tu's requests on the generation-B clients' minigame socket — <c>["6","MiniGame","longTuPlugin",{cmd,…}]</c>
/// (docs/cong/go88/HOP-DONG-LONG-TU.md §5) — as the zone table declares them, each needing the zone logged in. Its plugin is this game's
/// alone, which is what keeps 15000-15008 apart from Tài Xỉu Live's same numbers on the live socket (CLAUDE.md §8).
/// </summary>
internal sealed class LongTuCommands(
    LongTuSubscribeCommand subscribe,
    LongTuUnsubscribeCommand unsubscribe,
    LongTuBetCommand bet,
    LongTuChatCommand chat,
    LongTuPlayersCommand players)
{
    /// <summary>Requests per PLAYER, as Tam Hoa's (a click is a chip): 10 at once, then one every 200 ms. Over it: "too fast".</summary>
    public static readonly RequestBudget Bets = new("longtu bets", 10, TimeSpan.FromMilliseconds(200), PerPlayer: true);

    /// <summary>Joins (15000) per socket, as Tam Hoa's: 3 at once, then one every 2 s.</summary>
    public static readonly RequestBudget Subscriptions = new("longtu subscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>Chat lines per PLAYER (3 in 5 s, as Tam Hoa's): 3 at once, then one every 5/3 s.</summary>
    public static readonly RequestBudget Chats = new("longtu chat", 3, TimeSpan.FromMilliseconds(1_667), PerPlayer: true);

    /// <summary>The player list (15016) per PLAYER: 5 at once, then one every second.</summary>
    public static readonly RequestBudget Queries = new("longtu queries", 5, TimeSpan.FromSeconds(1), PerPlayer: true);

    /// <summary>15000 subscribe, 15001 leave, 15002 bet, 15008 chat, 15016 the players. The client sends nothing else (§5).</summary>
    public IReadOnlyList<ZoneCommand> Declared { get; } =
    [
        // Ordered, never dropped: the scene waits for its table.
        new(LongTuWire.Zone, LongTuWire.Plugin, LongTuWire.Subscribe, QueueClass.Ordered, Subscriptions, RequiresLogin: true, subscribe),
        new(LongTuWire.Zone, LongTuWire.Plugin, LongTuWire.Unsubscribe, QueueClass.Ordered, Budget: null, RequiresLogin: true, unsubscribe),
        new(LongTuWire.Zone, LongTuWire.Plugin, LongTuWire.Bet, QueueClass.Ordered, Bets, RequiresLogin: true, bet,
            new ZoneStake(_ => LongTuGame.GameId, (_, words) => LongTuFrames.Error(words))),
        // Droppable: nothing waits for a chat line.
        new(LongTuWire.Zone, LongTuWire.Plugin, LongTuWire.Chat, QueueClass.Droppable, Chats, RequiresLogin: true, chat,
            Chat: new ZoneChat(_ => LongTuGame.GameId, (_, words) => LongTuFrames.Error(words))),
        new(LongTuWire.Zone, LongTuWire.Plugin, LongTuWire.Players, QueueClass.Ordered, Queries, RequiresLogin: true, players),
    ];
}

/// <summary>
/// 15000 — into the game (LTC:217; LTR:19-24): the table as it stands (§6.1); the zone watches the game from now on, in place of what it
/// watched of it. A table that cannot be read yet comes with a later turn of the zone.
/// </summary>
internal sealed class LongTuSubscribeCommand(LongTuNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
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
        if (why == Unserved.OverBudget && !request.Watches!.IsWatching(LongTuWire.Plugin))
        {
            narrator.RetryTable(narrator.Watch(request.Session!.PlayerId, request.Session.DisplayName, request.Session.AvatarId, request.Watches));
        }

        return null;
    }
}

/// <summary>15001 — out of the game (LTC:239; LTR:25-30): the zone stops watching. No answer.</summary>
internal sealed class LongTuUnsubscribeCommand : IZoneCommandHandler
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        request.Watches!.Unwatch(LongTuWire.Plugin);
        return Task.FromResult<Closing?>(null);
    }
}

/// <summary>
/// 15002 <c>{b, sid, aid, eid}</c> — one chip <c>b</c> ADDED to the cell <c>eid</c> names (LTC:836; LTR:31-40), taken on the round taking
/// bets and answered once its fate is known: 15002 with the player's cells after the COMMIT (CLAUDE.md rule 19), or the error frame
/// (§6.9). Every request is answered.
/// </summary>
internal sealed class LongTuBetCommand(LongTuBets bets) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!LongTuBets.TryReadStake(request.Body, out var turn, out var side, out var amount))
        {
            return request.Reply(LongTuFrames.Error(LongTuMessages.InvalidBet));
        }

        // The client's sid is the round IT thinks is running: it never chooses the round, but one from a round gone by means the client
        // is behind, and the tap belongs to a board the player is no longer looking at (§5).
        var sid = FrameValues.TryInteger(request.Body["sid"], out var named) ? named : (long?)null;
        return request.Reply(await bets.PlaceAsync(request.Session!, sid, turn, side, amount, cancellationToken));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => LongTuBets.Refuse(request, why);
}

/// <summary>Reading a tap, placing it, and answering it in Long Tu's frames.</summary>
internal sealed partial class LongTuBets(
    LongTuRoundView rounds,
    ILongTuRoundStore store,
    ILongTuTableFigures figures,
    TimeProvider time,
    LongTuMetrics metrics,
    ILogger<LongTuBets> logger)
{
    /// <summary>Attempts of one request while the database cannot say (as Tam Hoa's): the same request id each time.</summary>
    public const int Attempts = 3;

    /// <summary>
    /// A client's <c>eid</c> — <c>(turn + 1) × 1000 + side</c>, turned into the game's cell here, the one place
    /// (<see cref="LongTuWire.TryCellOf"/>) — and the amount <c>b</c>.
    /// </summary>
    public static bool TryReadStake(JsonObject body, out int turn, out BetSide side, out long amount)
    {
        ArgumentNullException.ThrowIfNull(body);
        (turn, side, amount) = (0, BetSide.Blue, 0);
        if (!FrameValues.TryInteger(body["eid"], out var eid) || !LongTuWire.TryCellOf(eid, out turn, out var read)
            || !FrameValues.TryInteger(body["b"], out amount) || amount is < 1 or > MoneyLimits.MaxAbsoluteAmount)
        {
            return false;
        }

        side = read == LongTuWire.Blue ? BetSide.Blue : BetSide.Red;
        return true;
    }

    /// <summary>Too fast over the budget; busy when the zone is not logged in (§6.9).</summary>
    public static Closing? Refuse(ZoneRequest request, Unserved why) =>
        request.Reply(LongTuFrames.Error(why == Unserved.OverBudget ? LongTuMessages.TooFast : LongTuMessages.Busy));

    /// <summary>
    /// The tap on the round taking bets — and on the TURN it is on, which the client's <c>eid</c> already names (LTC:827-840) —, under a
    /// request id made here: sent again with that SAME id while the database cannot answer (<see cref="ILongTuRoundStore.PlaceBetAgainAsync"/>),
    /// so a refusal is never told of a request that may be taken; told taken only after its COMMIT. The answer: 15002 with the player's
    /// own holding on each cell — read from the database for the player, never through the table's figures (§6.3) — or the error frame.
    /// </summary>
    public async Task<JsonArray> PlaceAsync(
        Session session, long? sid, int turn, BetSide side, long amount, CancellationToken cancellationToken)
    {
        if (rounds.BettingTurn() is not { } betting || (sid is { } named && named != betting.Round.Counter) || betting.Turn != turn)
        {
            metrics.Bet("not-open");
            return LongTuFrames.Error(LongTuMessages.BettingClosed);
        }

        var round = betting.Round;
        var request = new LongTuBetRequest(Guid.NewGuid(), round.Id, session.LoginId, session.PlayerId, turn, side, amount);
        var mayBeTaken = false;
        for (var attempt = 1; ; attempt++)
        {
            LongTuBetOutcome outcome;
            try
            {
                // Not the zone's token: a request sent is decided whether or not the zone still waits for its answer. After an attempt
                // whose outcome was not known, the ledger's key decides — a look before it could tell "closed" of a request still
                // committing.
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
                return LongTuFrames.Error(LongTuMessages.Busy);
            }

            if (outcome is { Verdict: LongTuBetVerdict.Taken or LongTuBetVerdict.AlreadyTaken })
            {
                metrics.Bet("taken");
                var own = outcome.Holding ?? await store.ReadHoldingAsync(round.Id, session.PlayerId, CancellationToken.None);
                var table = await figures.ReadBettingAsync(round, rounds.DatabaseNow ?? time.GetUtcNow(), CancellationToken.None);
                return LongTuFrames.OwnBets(own, table.Table.Stakes);
            }

            var refusal = outcome.Refusal ?? BetRefusal.BettingClosed;
            metrics.Bet("refused-" + refusal.ToString().ToLowerInvariant());
            return LongTuFrames.Error(LongTuMessages.For(refusal));
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Long Tu: request {RequestId} of player {PlayerId} on round #{Counter} got no answer from the database; the player was told the system is busy")]
        public static partial void Unanswered(ILogger logger, Guid requestId, long counter, long playerId, Exception exception);
    }
}

/// <summary>
/// 15008 <c>{mgs}</c> (LTC:386-388; LTR:41-47): a line told by the narrator to every zone in the game here, its writer's own too
/// (<see cref="LongTuNarrator.TellChat"/>). Only from a zone in the game, at most <see cref="MaxLength"/> characters, and only a line the
/// client could show as one line of text, as Tam Hoa's. Nothing answers a line, told or dropped; over its budget the zone is told "Bạn
/// đang chat quá nhanh" (§6.9).
/// </summary>
internal sealed class LongTuChatCommand(LongTuNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>As Tài Xỉu's minigame chat (<see cref="TaiXiu.TaiXiuChatCommand.MaxLength"/>).</summary>
    public const int MaxLength = TaiXiu.TaiXiuChatCommand.MaxLength;

    /// <summary>The client's words ("chatSpam").</summary>
    public const string TooFast = "Bạn đang chat quá nhanh";

    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (request.Watches!.IsWatching(LongTuWire.Plugin)
            && FrameValues.TryText(request.Body["mgs"], out var written)
            && TaiXiu.TaiXiuChatCommand.Line(written.Trim()) is { Length: <= MaxLength } line)
        {
            narrator.TellChat(request.Session!.PlayerId, request.Session.DisplayName, line);
        }

        return Task.FromResult<Closing?>(null);
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        why == Unserved.OverBudget ? request.Reply(LongTuFrames.Error(TooFast)) : null;
}

/// <summary>
/// 15016 <c>{}</c> (LTF:48-52; LTR:54-60): everyone at the table, the asker among them — the client says "nobody is here" when the list
/// holds one or none (LTC:392-394), so the asker is always in it (§6.7). Always answered.
/// </summary>
internal sealed class LongTuPlayersCommand(LongTuNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var session = request.Session!;
        return request.Reply(LongTuFrames.Players(await narrator.PlayersAsync(session.PlayerId, session.DisplayName, session.AvatarId, cancellationToken)));
    }

    /// <summary>Over its budget: an empty list, answered all the same.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(LongTuFrames.Players([])) : null;
}
