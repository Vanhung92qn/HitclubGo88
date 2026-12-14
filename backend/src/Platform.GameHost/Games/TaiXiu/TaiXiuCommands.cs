using System.Text.Json.Nodes;
using Games.TaiXiu;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Protocol.TaiXiu;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// Tài Xỉu's requests on the minigame socket — [6,"MiniGame","taixiuPlugin",{cmd,…}] — as the zone table declares them
/// (docs/THIET-KE-P5.md §4.10).
/// </summary>
internal sealed class TaiXiuCommands(
    TaiXiuBetCommand bet,
    TaiXiuSubscribeCommand subscribe,
    TaiXiuUnsubscribeCommand unsubscribe,
    TaiXiuSessionDetailCommand sessionDetail,
    TaiXiuBetHistoryCommand betHistory,
    TaiXiuChatCommand chat,
    TaiXiuJackpotHistoryCommand jackpotHistory,
    ITaiXiuWire wire)
{
    /// <summary>
    /// Bets per socket: 10 at once, then one more every half second — the old system allowed 2 a second. A player clicks
    /// chips, then "ĐẶT CƯỢC": far below it. Over it, the bet is answered "too fast" (E8-f), never dropped or closed.
    /// </summary>
    public static readonly RequestBudget Bets = new("taixiu bets", 10, TimeSpan.FromMilliseconds(500));

    /// <summary>
    /// The session detail and the bet history together: 5 at once, then one every 250 ms — per PLAYER, over every socket it
    /// holds on the host: an answer is up to 120 KB and a read of 2,000 rows, and per socket one account asked 16 times
    /// as much (review P5.6, N-7). Each puts up an overlay that blocks the next until its answer, and the statistics
    /// popup's arrows ask for one session a click: four a second is as fast as a person browses them, with five at once
    /// for a quicker run — at one a second a player browsing for ten seconds was over it, and was told "Phiên chưa kết
    /// thúc" of finished sessions (review P5.6, C-12). Over the budget a request is answered empty, never dropped (V14).
    /// </summary>
    public static readonly RequestBudget Queries = new("taixiu queries", 5, TimeSpan.FromMilliseconds(250), PerPlayer: true);

    /// <summary>
    /// Subscriptions (1005) per socket: 3 at once, then one every 2 s. The client sends one after every minigame LogIn and
    /// one when the window first opens (MiniGameNodeController.ts:839, TaiXiuGameView.ts:821-823) — two or three as a page
    /// starts. Each costs a read and a 5 KB frame for a 30-byte request: without a budget one socket asked for ten a second
    /// (review P5.6, N-7). Over it, the request is dropped, never a close: the zone already watches.
    /// </summary>
    public static readonly RequestBudget Subscriptions = new("taixiu subscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>
    /// Chat lines: 2 at once, then one every 3 s (E8-g over it) — per PLAYER, over every socket it holds on the host: a
    /// line is a frame for every zone watching, and per socket one account wrote 16 times as many (review P5.6, N-1).
    /// </summary>
    public static readonly RequestBudget Chat = new("taixiu chat", 2, TimeSpan.FromSeconds(3), PerPlayer: true);

    /// <summary>
    /// Stops watching (1006, generation B): 3 at once, then one every 2 s, as the subscriptions. Over it the zone stops watching all the
    /// same (<see cref="TaiXiuUnsubscribeCommand.Refuse"/>): leaving costs nothing.
    /// </summary>
    public static readonly RequestBudget Unsubscriptions = new("taixiu unsubscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>Sunwin's requests (docs/HOP-DONG-TAI-XIU.md): bet, subscribe, session detail, bet history, chat.</summary>
    public IReadOnlyList<ZoneCommand> Declared =>
    [
        BetDeclared(),
        SubscribeDeclared(),
        SessionDetailDeclared(),
        new ZoneCommand(TaiXiuWire.Zone, TaiXiuWire.Plugin, TaiXiuWire.BetHistory, QueueClass.Ordered, Queries, RequiresLogin: true, betHistory),
        ChatDeclared(),
    ];

    /// <summary>
    /// The generation-B clients' requests (docs/cong/go88/HOP-DONG-TAI-XIU.md §2): Sunwin's but the bet history — they read it over
    /// REST, and never send 1009 (TRH:19-21) — with "stop watching" (1006) when the window closes, and the jackpot's history (1013) on the
    /// queries' budget.
    /// </summary>
    public IReadOnlyList<ZoneCommand> DeclaredForGenerationB =>
    [
        BetDeclared(),
        SubscribeDeclared(),
        new ZoneCommand(TaiXiuWire.Zone, TaiXiuWire.Plugin, TaiXiuWire.Unsubscribe, QueueClass.Ordered, Unsubscriptions, RequiresLogin: true, unsubscribe),
        SessionDetailDeclared(),
        ChatDeclared(),
        new ZoneCommand(TaiXiuWire.Zone, TaiXiuWire.Plugin, TaiXiuWire.JackpotHistory, QueueClass.Ordered, Queries, RequiresLogin: true, jackpotHistory),
    ];

    private ZoneCommand BetDeclared() =>
        new(TaiXiuWire.Zone, TaiXiuWire.Plugin, TaiXiuWire.Bet, QueueClass.Ordered, Bets, RequiresLogin: true, bet,
            new ZoneStake(_ => Platform.Infrastructure.Games.TaiXiu.TaiXiuRoundStore.GameId, (_, words) => wire.BetRefused(words)));

    private ZoneCommand SubscribeDeclared() =>
        new(TaiXiuWire.Zone, TaiXiuWire.Plugin, TaiXiuWire.Subscribe, QueueClass.Foldable, Subscriptions, RequiresLogin: true, subscribe);

    private ZoneCommand SessionDetailDeclared() =>
        new(TaiXiuWire.Zone, TaiXiuWire.Plugin, TaiXiuWire.SessionDetail, QueueClass.Ordered, Queries, RequiresLogin: true, sessionDetail);

    private ZoneCommand ChatDeclared() =>
        new(TaiXiuWire.Zone, TaiXiuWire.Plugin, TaiXiuWire.Chat, QueueClass.Droppable, Chat, RequiresLogin: true, chat,
            Chat: new ZoneChat(_ => Platform.Infrastructure.Games.TaiXiu.TaiXiuRoundStore.GameId, (_, words) => wire.Error(words)));
}

/// <summary>
/// BET 1000, [6,"MiniGame","taixiuPlugin",{cmd:1000,b,aid,sid,eid}] (TaiXiuGameView.ts:327-347): a quick refusal from what
/// this host sees of the round, then the bet waits for its batch (<see cref="BetWriter"/>) and is answered only once its
/// fate is known — taken (1000, after the COMMIT, CLAUDE.md rule 19) or refused ([5,{cmd:1,mgs}], E8). The client does
/// not stop betting at "00" and has no pending state: every refusal is the server's. A bet learnt after its round gets
/// no 1000: its zone is answered with the game as it stands, as its own 1005 is.
/// </summary>
internal sealed class TaiXiuBetCommand(TaiXiuRoundView rounds, BetWriter writer, TaiXiuNarrator narrator, ITaiXiuWire wire) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var session = request.Session!;
        if (!TryRead(request.Body, out var sid, out var side, out var amount))
        {
            return request.Reply(wire.BetRefused(TaiXiuMessages.InvalidBet));
        }

        if (rounds.BettingRound(sid) is not { } round)
        {
            return request.Reply(wire.BetRefused(TaiXiuMessages.BettingClosed));
        }

        // Taken while its round was open, the bet is told to the narrator by the writer itself, before this answer
        // (BetWriter.Taken): a snapshot this player's zones are pushed from then on shows it, whether or not this socket
        // is still there to be answered. That is the one place the narrator learns a bet.
        var placed = await writer.PlaceAsync(round.Id, new BetRequest(Guid.NewGuid(), session.LoginId, session.PlayerId, side, amount))
            .WaitAsync(cancellationToken);
        if (placed is { Receipt: not null, AfterItsRound: true })
        {
            // Taken, and learnt only once its round had stopped taking bets (BetWriter read the batch's fate): no 1000 —
            // it names no session, and the client paints "bet placed" on whatever round it shows by now (review P5.6
            // round 3, M3-2). The zone is answered as its own 1005 is: the game as it stands, its stake in its round,
            // read by key. Nor was the narrator told of the bet (BetWriter.Taken is not, for such a bet): the round
            // was sealed with it, so what is read of that round holds it, with what the close made of it.
            // Through the watcher the zone HAS — a second watcher in its place dropped what waited in the first, a
            // refund's notice among it (round 4, M4-4), and forgot that the zone was told its close, or was not.
            return TaiXiuSubscribeCommand.Hand(
                request, narrator, session.PlayerId, await narrator.AnswerAsItStandsAsync(session.PlayerId, request.Watches!, cancellationToken));
        }

        return request.Reply(placed switch
        {
            // The side's players as the room shows them: the positions the batch read, the crowd's names for its pool (P7c §7).
            { Receipt: { } receipt } => wire.BetAccepted(
                (int)side, receipt.PlayerSideStake, receipt.SideStake, receipt.SidePlayers + narrator.CrowdPlayers(round.Id, side)),
            { Refusal: { } refusal } => wire.BetRefused(TaiXiuMessages.For(refusal, round.Parameters.MinimumStake)),
            _ => wire.BetRefused(TaiXiuMessages.Busy),
        });
    }

    /// <summary>Too fast (E8-f) over the budget; busy (E8-h) when the minigame zone is not logged in.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        request.Reply(wire.BetRefused(why == Unserved.OverBudget ? TaiXiuMessages.TooFast : TaiXiuMessages.Busy));

    /// <summary>
    /// <c>b</c> a whole amount within the JavaScript-safe range, <c>aid</c> 1 (the one asset the client knows), <c>sid</c> a
    /// session number, <c>eid</c> 1 (Tài) or 2 (Xỉu). The minimum is the round's, checked in the batch.
    /// </summary>
    private static bool TryRead(JsonObject body, out long sid, out Side side, out long amount)
    {
        sid = 0;
        side = default;
        amount = 0;
        if (!FrameValues.TryInteger(body["b"], out amount) || amount is < 1 or > MoneyLimits.MaxAbsoluteAmount
            || !FrameValues.TryInteger(body["aid"], out var asset) || asset != TaiXiuWire.Asset
            || !FrameValues.TryInteger(body["sid"], out sid)
            || !FrameValues.TryInteger(body["eid"], out var eid) || SideExtensions.FromWire(eid) is not { } chosen)
        {
            return false;
        }

        side = chosen;
        return true;
    }
}

/// <summary>
/// SUBSCRIBE 1005, [6,"MiniGame","taixiuPlugin",{cmd:1005}] — after every minigame LogIn (MiniGameNodeController.ts:839)
/// and when the window first opens: the zone watches the game from now on, and is answered with a snapshot (§4.9). One
/// waiting answers for those sent meanwhile (Foldable). Not logged in, it is dropped: the client sends it again after its
/// LogIn. Over its budget (<see cref="TaiXiuCommands.Subscriptions"/>) it is dropped too: the zone already watches.
/// </summary>
internal sealed class TaiXiuSubscribeCommand(TaiXiuNarrator narrator, ITaiXiuWire wire) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        // The game is closed from the operator switch: answer the maintenance notice, not a snapshot of a frozen board. A
        // zone already watching keeps its watch and resumes on the next round's 1002 when the game is opened again.
        if (narrator.Closed)
        {
            return request.Reply(wire.Error(TaiXiuMessages.Maintenance));
        }

        // A new watcher in the place of the one the zone had, and its first take: the snapshot read by key, with what
        // the narrator handed that watcher while it was read. A read that fails, or a narrator with no round to show
        // yet, leaves the zone watching and owed this answer: a turn of the zone brings it, read by key then too.
        var player = request.Session!.PlayerId;
        return Hand(request, narrator, player, await narrator.Watch(player, request.Watches!).AnswerOwnAsync(request.Codec, cancellationToken));
    }

    /// <summary>
    /// The answer to a zone's own 1005 goes to its socket HERE, whoever asked for it — the client's cmd 1005, or the
    /// server in a 1000's place (<see cref="TaiXiuBetCommand"/>: a bet learnt after its round) — and here its debt ends:
    /// once the send queue has taken it, the notices of refunded rounds that went out with it are owed to the player no
    /// longer (<see cref="TaiXiuNarrator.NoticesAnswered"/>) — those the answer names, and no other. Not when the queue
    /// refused it: nothing went out. (A third answer is queued by the socket's own turn, not by a command — the retry of
    /// a snapshot that could not be read; the zone's watcher says the same of it at its next turn, which only follows a
    /// turn the queue took.) Nothing to hand when the answer is empty: it comes with a turn of the zone.
    /// </summary>
    internal static Closing? Hand(ZoneRequest request, TaiXiuNarrator narrator, long playerId, ZoneAnswer answer)
    {
        if (answer.Frames.Length == 0)
        {
            return null;
        }

        var closing = request.Connection.Enqueue(answer.Frames);
        if (closing is null)
        {
            narrator.NoticesAnswered(playerId, answer.Notices);
        }

        return closing;
    }

    /// <summary>
    /// Never an answer. Over the budget, the zone that already watches loses nothing: what is told keeps coming. One that
    /// does not — a session begun on a socket that spent its budget before — watches from now, and its snapshot comes as
    /// its first turn, after the pause of a snapshot tried again: no zone is left without the game for a budget. That
    /// snapshot answers this 1005: it is read by key.
    /// </summary>
    public Closing? Refuse(ZoneRequest request, Unserved why)
    {
        if (why == Unserved.OverBudget && !request.Watches!.IsWatching(TaiXiuWire.Plugin))
        {
            var watcher = narrator.Watch(request.Session!.PlayerId, request.Watches);
            watcher.OwnUnanswered();
            narrator.RetrySnapshot(watcher);
        }

        return null;
    }
}

/// <summary>
/// STOP WATCHING 1006, ["6","MiniGame","taixiuPlugin",{cmd:1006}] — the generation-B client closing its window (TRH:40-43; docs/cong/
/// go88/HOP-DONG-TAI-XIU.md §1): the zone watches the game no longer, and is told nothing of it until its next 1005. No answer: the
/// client waits for none. Not logged in, or over its budget, the zone stops watching all the same — leaving costs nothing.
/// </summary>
internal sealed class TaiXiuUnsubscribeCommand : IZoneCommandHandler, IZoneCommandRefusal
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        Leave(request);
        return Task.FromResult<Closing?>(null);
    }

    public Closing? Refuse(ZoneRequest request, Unserved why)
    {
        Leave(request);
        return null;
    }

    private static void Leave(ZoneRequest request) => request.Watches?.Unwatch(TaiXiuWire.Plugin);
}
