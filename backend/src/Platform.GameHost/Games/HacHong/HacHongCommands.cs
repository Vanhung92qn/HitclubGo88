using System.Text.Json.Nodes;
using Games.HacHong;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.HacHong;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.HacHong;

namespace Platform.GameHost.Games.HacHong;

/// <summary>
/// Hắc Hồng's requests on the generation-B clients' minigame socket — <c>["6","MiniGame","redBlackPlugin",{cmd,…}]</c>
/// (docs/cong/go88/HOP-DONG-HAC-HONG.md §5) — as the zone table declares them, each needing the zone logged in. Its plugin is this game's
/// alone: no command of another game reaches it.
/// </summary>
internal sealed class HacHongCommands(
    HacHongSubscribeCommand subscribe,
    HacHongUnsubscribeCommand unsubscribe,
    HacHongBetCommand bet,
    HacHongRebetCommand rebet,
    HacHongChatCommand chat,
    HacHongJackpotHistoryCommand jackpots,
    HacHongPlayersCommand players)
{
    /// <summary>Requests per PLAYER, as Tam Hoa's (a click is a chip): 10 at once, then one every 200 ms. Over it: "too fast".</summary>
    public static readonly RequestBudget Bets = new("hachong bets", 10, TimeSpan.FromMilliseconds(200), PerPlayer: true);

    /// <summary>Joins (5000) per socket, as Tam Hoa's: 3 at once, then one every 2 s.</summary>
    public static readonly RequestBudget Subscriptions = new("hachong subscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>Chat lines per PLAYER (contract §5: 3 in 5 s, as Tam Hoa's): 3 at once, then one every 5/3 s.</summary>
    public static readonly RequestBudget Chats = new("hachong chat", 3, TimeSpan.FromMilliseconds(1_667), PerPlayer: true);

    /// <summary>The player list (5016) and the jackpots (5011) per PLAYER: 5 at once, then one every second.</summary>
    public static readonly RequestBudget Queries = new("hachong queries", 5, TimeSpan.FromSeconds(1), PerPlayer: true);

    /// <summary>5000 subscribe, 5001 leave, 5002 bet, 5010 bets again, 5008 chat, 5011 jackpots, 5016 the players. The client sends nothing else (§5).</summary>
    public IReadOnlyList<ZoneCommand> Declared { get; } =
    [
        // Ordered, never dropped: the scene waits for its table.
        new(HacHongWire.Zone, HacHongWire.Plugin, HacHongWire.Subscribe, QueueClass.Ordered, Subscriptions, RequiresLogin: true, subscribe),
        new(HacHongWire.Zone, HacHongWire.Plugin, HacHongWire.Unsubscribe, QueueClass.Ordered, Budget: null, RequiresLogin: true, unsubscribe),
        new(HacHongWire.Zone, HacHongWire.Plugin, HacHongWire.Bet, QueueClass.Ordered, Bets, RequiresLogin: true, bet,
            new ZoneStake(_ => HacHongGame.GameId, (_, words) => HacHongFrames.Error(words))),
        new(HacHongWire.Zone, HacHongWire.Plugin, HacHongWire.Rebet, QueueClass.Ordered, Bets, RequiresLogin: true, rebet,
            new ZoneStake(_ => HacHongGame.GameId, (_, words) => HacHongFrames.Error(words))),
        // Droppable: nothing waits for a chat line.
        new(HacHongWire.Zone, HacHongWire.Plugin, HacHongWire.Chat, QueueClass.Droppable, Chats, RequiresLogin: true, chat,
            Chat: new ZoneChat(_ => HacHongGame.GameId, (_, words) => HacHongFrames.Error(words))),
        new(HacHongWire.Zone, HacHongWire.Plugin, HacHongWire.JackpotHistory, QueueClass.Ordered, Queries, RequiresLogin: true, jackpots),
        new(HacHongWire.Zone, HacHongWire.Plugin, HacHongWire.Players, QueueClass.Ordered, Queries, RequiresLogin: true, players),
    ];
}

/// <summary>
/// 5000 — into the game (HHC:175-178; HRH:19-24): the table as it stands (§6.1); the zone watches the game from now on, in place of what
/// it watched of it. A table that cannot be read yet comes with a later turn of the zone.
/// </summary>
internal sealed class HacHongSubscribeCommand(HacHongNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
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
        if (why == Unserved.OverBudget && !request.Watches!.IsWatching(HacHongWire.Plugin))
        {
            narrator.RetryTable(narrator.Watch(request.Session!.PlayerId, request.Session.DisplayName, request.Session.AvatarId, request.Watches));
        }

        return null;
    }
}

/// <summary>5001 — out of the game (HHC:646-650; HRH:41-47): the zone stops watching. No answer.</summary>
internal sealed class HacHongUnsubscribeCommand : IZoneCommandHandler
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        request.Watches!.Unwatch(HacHongWire.Plugin);
        return Task.FromResult<Closing?>(null);
    }
}

/// <summary>
/// 5002 <c>{b, aid, eid}</c> — one chip <c>b</c> ADDED to entry <c>eid</c> (HBI:62-70; HRH:25-33), with no <c>sid</c>: taken on the round
/// taking bets, and answered once its fate is known — 5002 with the player's entries after the COMMIT (CLAUDE.md rule 19), or the error
/// frame (§6.9). Every request is answered.
/// </summary>
internal sealed class HacHongBetCommand(HacHongBets bets) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!HacHongBets.TryReadStake(request.Body, "b", out var stake))
        {
            return request.Reply(HacHongFrames.Error(HacHongMessages.InvalidBet));
        }

        return request.Reply(await bets.PlaceAsync(request.Session!, sid: null, [stake], cancellationToken));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => HacHongBets.Refuse(request, why);
}

/// <summary>
/// 5010 <c>{b: [{eid, v}], sid, aid, iRB}</c> — "Đặt lại" or "Gấp đôi": the entries again, each ADDED (HHC:592-628; HRH:48-57), taken or
/// refused whole, as one request, on round <c>sid</c> — refused "too late" when it is not the round taking bets (§5). Answered by one 5002
/// frame, as a 5002 is (§6.2).
/// </summary>
internal sealed class HacHongRebetCommand(HacHongBets bets) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!TryRead(request.Body, out var stakes) || !FrameValues.TryInteger(request.Body["sid"], out var sid))
        {
            return request.Reply(HacHongFrames.Error(HacHongMessages.InvalidBet));
        }

        return request.Reply(await bets.PlaceAsync(request.Session!, sid, stakes, cancellationToken));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => HacHongBets.Refuse(request, why);

    /// <summary><c>b</c>: one to nine entries, each named once.</summary>
    private static bool TryRead(JsonObject body, out IReadOnlyList<BetStake> stakes)
    {
        stakes = [];
        if (body["b"] is not JsonArray list || list.Count < 1 || list.Count > Entries.Count)
        {
            return false;
        }

        var read = new List<BetStake>(list.Count);
        foreach (var item in list)
        {
            if (item is not JsonObject entry || !HacHongBets.TryReadStake(entry, "v", out var stake)
                || read.Any(seen => seen.Entry == stake.Entry))
            {
                return false;
            }

            read.Add(stake);
        }

        stakes = read;
        return true;
    }
}

/// <summary>What 5002 and 5010 share: reading a stake by the client's eid, placing a request, answering it in Hắc Hồng's frames.</summary>
internal sealed partial class HacHongBets(
    HacHongRoundView rounds,
    IHacHongRoundStore store,
    IHacHongTableFigures figures,
    DatabaseWork database,
    TimeProvider time,
    HacHongMetrics metrics,
    ILogger<HacHongBets> logger)
{
    /// <summary>Attempts of one request while the database cannot say (as Tam Hoa's): the same request id each time.</summary>
    public const int Attempts = 3;

    /// <summary>A client's <c>eid</c> (0..8) — turned into the entry here, the one place (<see cref="HacHongWire.TryEntryOf"/>) — and an amount.</summary>
    public static bool TryReadStake(JsonObject body, string amountName, out BetStake stake)
    {
        stake = default;
        if (!FrameValues.TryInteger(body["eid"], out var eid) || !HacHongWire.TryEntryOf(eid, out var entry)
            || !FrameValues.TryInteger(body[amountName], out var amount) || amount is < 1 or > MoneyLimits.MaxAbsoluteAmount)
        {
            return false;
        }

        stake = new BetStake((BetEntry)entry, amount);
        return true;
    }

    /// <summary>Too fast over the budget; busy when the zone is not logged in (§6.9).</summary>
    public static Closing? Refuse(ZoneRequest request, Unserved why) =>
        request.Reply(HacHongFrames.Error(why == Unserved.OverBudget ? HacHongMessages.TooFast : HacHongMessages.Busy));

    /// <summary>
    /// The request on the round taking bets — round <paramref name="sid"/>, when the client names one —, under a request id made here: sent
    /// again with that SAME id while the database cannot answer — by <see cref="IHacHongRoundStore.PlaceBetAgainAsync"/> once an attempt's
    /// outcome was not known, so a refusal is never told of a request that may be taken —; told taken only after its COMMIT. The answer:
    /// 5002 with the player's own holding on each entry — read from the database for the player, never through the table's figures (§6.3) —
    /// beside the whole table's, which the client writes into its labels; or the error frame.
    /// </summary>
    public async Task<JsonArray> PlaceAsync(Session session, long? sid, IReadOnlyList<BetStake> stakes, CancellationToken cancellationToken)
    {
        if (rounds.BettingRound() is not { } round || (sid is { } named && named != round.Counter))
        {
            metrics.Bet("not-open");
            return HacHongFrames.Error(HacHongMessages.BettingClosed);
        }

        var request = new HacHongBetRequest(Guid.NewGuid(), round.Id, session.LoginId, session.PlayerId, stakes);
        var mayBeTaken = false;
        for (var attempt = 1; ; attempt++)
        {
            HacHongBetOutcome outcome;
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
                return HacHongFrames.Error(HacHongMessages.Busy);
            }

            if (outcome is { Verdict: HacHongBetVerdict.Taken or HacHongBetVerdict.AlreadyTaken })
            {
                metrics.Bet("taken");
                var own = outcome.Holding ?? await store.ReadHoldingAsync(round.Id, session.PlayerId, CancellationToken.None);
                var table = await database.BoundedAsync(token => figures.ReadTableAsync(round.Id, token), CancellationToken.None);
                return HacHongFrames.OwnBets(own, table.Stakes);
            }

            var refusal = outcome.Refusal ?? BetRefusal.BettingClosed;
            metrics.Bet("refused-" + refusal.ToString().ToLowerInvariant());
            return HacHongFrames.Error(HacHongMessages.For(refusal));
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Hac Hong: request {RequestId} of player {PlayerId} on round #{Counter} got no answer from the database; the player was told the system is busy")]
        public static partial void Unanswered(ILogger logger, Guid requestId, long counter, long playerId, Exception exception);
    }
}

/// <summary>
/// 5008 <c>{mgs}</c> (HCC:113-118; HRH:34-40): a line told by the narrator to every zone in the game here, its writer's own too
/// (<see cref="HacHongNarrator.TellChat"/>). Only from a zone in the game, at most <see cref="MaxLength"/> characters, and only a line the
/// client could show as one line of text (<see cref="TaiXiu.TaiXiuChatCommand.Line"/>), as Tam Hoa's. Nothing answers a line, told or
/// dropped; over its budget the zone is told "Bạn đang chat quá nhanh" (§6.9).
/// </summary>
internal sealed class HacHongChatCommand(HacHongNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>As Tài Xỉu's minigame chat (<see cref="TaiXiu.TaiXiuChatCommand.MaxLength"/>).</summary>
    public const int MaxLength = TaiXiu.TaiXiuChatCommand.MaxLength;

    /// <summary>The client's words ("chatSpam", CSV:6).</summary>
    public const string TooFast = "Bạn đang chat quá nhanh";

    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (request.Watches!.IsWatching(HacHongWire.Plugin)
            && FrameValues.TryText(request.Body["mgs"], out var written)
            && TaiXiu.TaiXiuChatCommand.Line(written.Trim()) is { Length: <= MaxLength } line)
        {
            narrator.TellChat(request.Session!.PlayerId, request.Session.DisplayName, line);
        }

        return Task.FromResult<Closing?>(null);
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        why == Unserved.OverBudget ? request.Reply(HacHongFrames.Error(TooFast)) : null;
}

/// <summary>5011 <c>{}</c> (HRH:58-63): the jackpots popped, newest first (§6.7). Always answered.</summary>
internal sealed class HacHongJackpotHistoryCommand(HacHongNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
        request.Reply(HacHongFrames.JackpotHistory(await narrator.JackpotsAsync(cancellationToken)));

    /// <summary>Over its budget: an empty list — the client's loading ring waits for an answer.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(HacHongFrames.JackpotHistory([])) : null;
}

/// <summary>
/// 5016 <c>{pS, pI}</c> (HPL:49-68; HRH:64-71): page <c>pI</c> (from 0) of <c>pS</c> players at the table, the richest first (§6.6).
/// Always answered.
/// </summary>
internal sealed class HacHongPlayersCommand(HacHongNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var page = FrameValues.TryInteger(request.Body["pI"], out var asked) ? (int)Math.Clamp(asked, 0, 10_000) : 0;
        var size = FrameValues.TryInteger(request.Body["pS"], out var sized) ? (int)Math.Clamp(sized, 1, HacHongWire.MostPerPage) : HacHongWire.MostPerPage;
        var session = request.Session!;
        var (count, players) = await narrator.PlayersAsync(session.PlayerId, session.DisplayName, session.AvatarId, page, size, cancellationToken);
        return request.Reply(HacHongFrames.PlayerPage(count, players));
    }

    /// <summary>Over its budget: an empty page, answered all the same.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(HacHongFrames.PlayerPage(0, [])) : null;
}
