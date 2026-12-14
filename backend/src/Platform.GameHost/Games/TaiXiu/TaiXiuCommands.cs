using System.Text.Json.Nodes;
using Games.TaiXiu;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Protocol.TaiXiu;
using static Platform.GameHost.Realtime.SocketConnection;
using Platform.GameHost.Games.TaiXiu.Classic;
using Platform.GameHost.Games.TaiXiu.Md5;
using Platform.Protocol.TaiXiu.Classic;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// BET 1000, [6,"MiniGame","taixiuPlugin",{cmd:1000,b,aid,sid,eid}] (TaiXiuGameView.ts:327-347): a quick refusal from what
/// this host sees of the round, then the bet waits for its batch (<see cref="BetWriter"/>) and is answered only once its
/// fate is known — taken (1000, after the COMMIT, CLAUDE.md rule 19) or refused ([5,{cmd:1,mgs}], E8). The client does
/// not stop betting at "00" and has no pending state: every refusal is the server's. A bet learnt after its round gets
/// no 1000: its zone is answered with the game as it stands, as its own 1005 is.
/// </summary>
/// <param name="md5">
/// Tài Xỉu MD5's own (its 2002, <see cref="TaiXiuMd5Bets"/>): the all-in flag read, and its refusals worded with the round's caps. Null for
/// Tài Xỉu 100, which reads no <c>a</c>.
/// </param>
internal sealed class TaiXiuBetCommand(TaiXiuRoundView rounds, BetWriter writer, TaiXiuNarrator narrator, ITaiXiuWire wire, TaiXiuMd5Bets? md5 = null)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var session = request.Session!;
        var allIn = false;
        if (!TryRead(request.Body, out var sid, out var side, out var amount) || (md5 is not null && !TaiXiuMd5Bets.TryReadAllIn(request.Body, out allIn)))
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
        var placed = await writer.PlaceAsync(round.Id, new BetRequest(Guid.NewGuid(), session.LoginId, session.PlayerId, side, amount, allIn))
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
            { Refusal: { } refusal } => wire.BetRefused(md5 is null
                ? TaiXiuMessages.For(refusal, round.Parameters.MinimumStake)
                : await md5.RefusedAsync(refusal, round, request.Logger, cancellationToken)),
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
            || !FrameValues.TryInteger(body["aid"], out var asset) || asset != TaiXiuClassicWire.Asset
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
/// LogIn. Over its budget (<see cref="TaiXiuClassicCommands.Subscriptions"/>) it is dropped too: the zone already watches.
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
        if (why == Unserved.OverBudget && !request.Watches!.IsWatching(narrator.Plugin))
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
/// client waits for none. Not logged in, or over its budget, the zone stops watching all the same — leaving costs nothing. The game is
/// the wire's (<see cref="ITaiXiuWire.Plugin"/>): MD5's 2001 stops the zone watching MD5 alone.
/// </summary>
internal sealed class TaiXiuUnsubscribeCommand(ITaiXiuWire wire) : IZoneCommandHandler, IZoneCommandRefusal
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

    /// <summary>
    /// The window closed: the zone stops watching the game — and its lobby icon, when the zone sent the lobby's 10001, follows the round
    /// again from a fresh 1016 (<see cref="TaiXiuLobbyWatch.Resume"/>). A zone that never sent 10001 has no icon to tell, and a game whose
    /// window tells the icon nothing (<see cref="ITaiXiuWire.ShowsLobby"/>) never suspended it.
    /// </summary>
    private void Leave(ZoneRequest request)
    {
        request.Watches?.Unwatch(wire.Plugin);
        if (wire.ShowsLobby)
        {
            (request.Watches?.Watching(TaiXiuLobbyWatch.Key) as TaiXiuLobbyWatch)?.Resume();
        }
    }
}

/// <summary>
/// 10001 of a generation-B zone, [6,"MiniGame","lobbyPlugin",{cmd:10001}] after every minigame LogIn (WMH:111-137): the jackpots' as
/// they always were (<paramref name="jackpots"/>), and the zone's lobby icon follows Tài Xỉu from now on — its 1016 at once, then
/// the 1015s (<see cref="TaiXiuNarrator.WatchFromLobby"/>). Over its budget, the icon follows all the same: it costs no read, and
/// the jackpots' part is dropped as it was.
/// </summary>
internal sealed class TaiXiuLobbySubscribeCommand(TaiXiuNarrator narrator, IZoneCommandHandler jackpots) : IZoneCommandHandler, IZoneCommandRefusal
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        Follow(request);
        return jackpots.HandleAsync(request, cancellationToken);
    }

    public Closing? Refuse(ZoneRequest request, Unserved why)
    {
        if (why == Unserved.OverBudget)
        {
            Follow(request);
        }

        return jackpots is IZoneCommandRefusal refusal ? refusal.Refuse(request, why) : null;
    }

    private void Follow(ZoneRequest request)
    {
        if (request.Watches is { } zone)
        {
            narrator.WatchFromLobby(zone);
        }
    }
}

/// <summary>
/// 10002 of a generation-B zone, [6,"MiniGame","lobbyPlugin",{cmd:10002}] as the lobby scene ends or before a minigame LogOut
/// (WSMiniGamesHandle.ts:59-61, 94-100): the client said it left the lobby — its Tài Xỉu icon is told nothing more (the watch disposed:
/// <see cref="TaiXiuNarrator.LeaveLobby"/>). Its next 10001 makes a new one: a fresh 1016, as at the first. The jackpots' watch stays as it
/// always was: this command is Tài Xỉu's alone. Answered nothing.
/// </summary>
internal sealed class TaiXiuLobbyUnsubscribeCommand : IZoneCommandHandler, IZoneCommandRefusal
{
    public static TaiXiuLobbyUnsubscribeCommand Instance { get; } = new();

    private TaiXiuLobbyUnsubscribeCommand()
    {
    }

    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        Leave(request);
        return Task.FromResult<Closing?>(null);
    }

    /// <summary>Over its budget, the icon stops all the same: leaving costs nothing.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why)
    {
        Leave(request);
        return null;
    }

    private static void Leave(ZoneRequest request) => request.Watches?.Unwatch(TaiXiuLobbyWatch.Key);
}
