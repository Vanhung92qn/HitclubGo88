using System.Text.Json.Nodes;
using Games.Baccarat.LongBao;
using Platform.Core.Live;
using Platform.GameHost.Games.Baccarat.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Baccarat.LongBao;

/// <summary>
/// Baccarat Long Bảo's part of one page's game socket (docs/THIET-KE-BACCARAT-LONG-BAO.md §4–§6): what it has told the page, the frames of
/// each change and heartbeat, and the page's commands. Called on the socket's one work loop, one call at a time: no lock. Money only through
/// the desk; what it tells of money it read after the money's COMMIT. The page reads its balance from the REST refresh-money alone (it reads
/// no 102: r000/C5_BaccaratLiveLongBaoWebSocketHandler.ts:16-50) — after a 103, a 104 and its own tip's chat line —, so no balance is told here.
/// </summary>
internal sealed class BaccaratLongBaoSeat(C5LiveSocket socket, BaccaratLongBaoGame game) : IC5LiveSeat
{
    /// <summary>The rounds of a player's own bet history the popup is shown (the owner's Q8).</summary>
    public const int HistoryRounds = 20;

    /// <summary>The tippers 114 lists: the popup shows ten.</summary>
    public const int TopTippers = 10;

    private bool _opened;
    private BaccaratLongBaoScene? _last;

    /// <summary>The Dealer round whose 104 this page was told (or had seen the end of when it opened, or was told the end of without one).</summary>
    private long _finishTold = -1;

    /// <summary>Our round and the player's totals on it as last told (103, or 100's <c>userBets</c>).</summary>
    private long? _stakesRound;

    private IReadOnlyDictionary<short, long> _stakesTold = new Dictionary<short, long>();

    /// <summary>Our round a bet of this page MAY be in (no answer to its COMMIT): its totals are read again at the next tell.</summary>
    private long? _resync;

    public async Task TellAsync(LiveTableView view, bool heartbeat, CancellationToken stop)
    {
        // The scene is remembered as the table has it; the virtual table's guests are added to what is shown, each time anew.
        var now = game.Time.GetUtcNow();
        var scene = BaccaratLongBaoFrames.SceneOf(view, now, game.Timing, _last);
        var shown = game.Shown(scene, now);
        if (!_opened)
        {
            if (!await OpenAsync(view, scene, shown, stop))
            {
                // The player's bets could not be read: nothing told yet — the next tell (a second at most) tries again.
                return;
            }
        }
        else if (_last is { RoundNumber: > 0 } previous && previous.RoundNumber != scene.RoundNumber && previous.RoundNumber != _finishTold)
        {
            // The round the page was shown ended without a 104 (refunded, or a result the rules cannot read): its own end, so the next
            // betting clears the table (§4.1).
            socket.Send(BaccaratLongBaoFrames.RoundEnded(game.Shown(previous, now)));
            _finishTold = previous.RoundNumber;
        }

        socket.Send(BaccaratLongBaoFrames.RoundUpdate(shown));
        _last = scene;
        await ResyncAsync(stop);
        await TellFinishAsync(scene, stop);
    }

    public async Task HandleAsync(int code, JsonObject command, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(command);

        // 200, 201 and 211 carry no gameId (r000/C5_BaccaratLiveLongBaoWebSocketHandler.ts:52-74); one that names another game is not ours.
        if (socket.NamesAnotherGame(command))
        {
            return;
        }

        switch (code)
        {
            case BaccaratLongBaoWire.Bet:
                await BetAsync(command, stop);
                break;
            case BaccaratLongBaoWire.Tip:
                await TipAsync(command, stop);
                break;
            case BaccaratLongBaoWire.BetHistory:
                await TellHistoryAsync(stop);
                break;
            case BaccaratLongBaoWire.TopTip:
                await TellTopTippersAsync(stop);
                break;
        }
    }

    /// <summary>
    /// The page's opening: 100 with the Dealer's results and the player's bets on the round told, and its balance on a page that reads it
    /// there (<see cref="C5Extras.Balance"/>; never a 0 for one not read — CLAUDE.md rule 20). A Dealer result that is out with our round
    /// of it ended was seen whole before the page came: its 104 is not told.
    /// </summary>
    private async Task<bool> OpenAsync(LiveTableView view, BaccaratLongBaoScene scene, BaccaratLongBaoScene shown, CancellationToken stop)
    {
        long? balance = null;
        if (socket.Extras.Balance && (balance = await C5Balance.ReadAsync(game.Database, game.Ledger, socket.PlayerId, Failed, stop)) is null)
        {
            return false;
        }

        IReadOnlyDictionary<short, long> userBets = new Dictionary<short, long>();
        if (scene.Round is { Status: LiveBetRoundStatus.Open or LiveBetRoundStatus.Closed or LiveBetRoundStatus.Settled } round)
        {
            if (await StandingAsync(round.Id, stop) is not { } standing)
            {
                return false;
            }

            userBets = standing.Stakes;
            _stakesRound = round.Id;
            _stakesTold = standing.Stakes;
        }

        var initial = BaccaratLongBaoFrames.Initial(shown, socket.Session.DisplayName, view.Results, userBets);
        if (balance is { } read)
        {
            initial["balance"] = read;
        }

        socket.Send(initial);
        if (scene.State == BaccaratLongBaoWire.Result && scene.Round is null or { Status: LiveBetRoundStatus.Settled or LiveBetRoundStatus.Voided })
        {
            _finishTold = scene.RoundNumber;
        }

        _opened = true;
        return true;
    }

    /// <summary>
    /// 104, once a Dealer round, to every page at the table once its result shows and our round of it has ended (or there is none): the
    /// player's gates that brought something back, or <c>{}</c> (the page reads its balance on it either way — a refund shows). A round frozen
    /// to void waits for its refund. The road grows by the 104 alone (r000/C5_BaccaratLiveLongBaoController.ts:629), so a page at the table
    /// hears every result.
    /// </summary>
    private async Task TellFinishAsync(BaccaratLongBaoScene scene, CancellationToken stop)
    {
        if (scene.State != BaccaratLongBaoWire.Result || scene.Result is not { } result || scene.ResultRaw is not { } raw
            || scene.RoundNumber == _finishTold
            || scene.Round is { Status: not (LiveBetRoundStatus.Settled or LiveBetRoundStatus.Voided) })
        {
            return;
        }

        IReadOnlyDictionary<short, long> wins = new Dictionary<short, long>();
        var bet = false;
        if (scene.Round is { Status: LiveBetRoundStatus.Settled } round)
        {
            if (await StandingAsync(round.Id, stop) is not { } standing)
            {
                return;
            }

            bet = standing.Stake > 0;
            if (bet)
            {
                if (standing.Returned is { } returned && BaccaratLiveFrames.GateReturns(game.Rules, raw, standing.Stakes, returned) is { } returns)
                {
                    wins = BaccaratLiveFrames.Wins(returns);
                }
                else
                {
                    BaccaratLongBaoGame.Log.DoesNotAddUp(game.Logger, round.Id, socket.PlayerId);
                }
            }
        }
        else if (scene.Round is { Status: LiveBetRoundStatus.Voided } voided && socket.Extras.Balance)
        {
            // Whether the player had money on it, for its refund's 102 alone: a page that reads its balance itself is not held up by this read.
            if (await StandingAsync(voided.Id, stop) is not { } refunded)
            {
                return;
            }

            bet = refunded.Stake > 0;
        }

        socket.Send(BaccaratLongBaoFrames.Finish(scene.RoundNumber, result, raw, wins));
        _finishTold = scene.RoundNumber;
        if (bet)
        {
            // Read Settled or Voided above: the round's settlement or refund has committed.
            await C5Balance.TellAfterRoundAsync(socket, game.Database, game.Ledger, Failed, stop);
        }
    }

    /// <summary>After a bet nobody knows the fate of: the player's totals as the database has them, told if they are not what was told.</summary>
    private async Task ResyncAsync(CancellationToken stop)
    {
        if (_resync is not { } roundId || await StandingAsync(roundId, stop) is not { } standing)
        {
            return;
        }

        _resync = null;
        if (_stakesRound != roundId || !Same(_stakesTold, standing.Stakes))
        {
            Told(roundId, standing.Stakes);
        }
    }

    private async Task BetAsync(JsonObject command, CancellationToken stop)
    {
        if (LinesOf(command) is not { } lines)
        {
            socket.Refuse(C5Refusal.Bet(LiveBetRefusal.Malformed), BaccaratLongBaoFrames.Refused(BaccaratLiveSeat.RefusalWords(LiveBetRefusal.Malformed)));
            return;
        }

        var answer = await game.Desk.BetAsync(game.GameId, socket.PlayerId, socket.LoginId, lines, stop);
        if (answer.Banned is { } banned)
        {
            // Banned from this game by the admin (part B2, gate G5): its words, nothing sent.
            socket.Refuse(C5Refusal.BetBanned, BaccaratLongBaoFrames.Refused(banned));
            return;
        }

        if (answer.NoRound)
        {
            socket.Refuse(C5Refusal.Bet(LiveBetRefusal.RoundClosed), BaccaratLongBaoFrames.Refused(BaccaratLiveSeat.RefusalWords(LiveBetRefusal.RoundClosed)));
            return;
        }

        var placement = answer.Placement;
        if (placement.Answer is { } said)
        {
            if (said.Fate is LiveBetFate.Taken or LiveBetFate.AlreadyTaken)
            {
                Told(answer.RoundId!.Value, said.Stakes);
                socket.TellBalanceIfAny(said.Balance);
            }
            else
            {
                socket.Refuse(C5Refusal.Bet(said.Refusal ?? LiveBetRefusal.RoundClosed), BaccaratLongBaoFrames.Refused(BaccaratLiveSeat.RefusalWords(said.Refusal ?? LiveBetRefusal.RoundClosed)));
            }
        }
        else if (placement.MayBeTaken)
        {
            // Nobody knows (CLAUDE.md §3.2 rule 10): nothing said; the next tell reads the round's truth.
            _resync = answer.RoundId;
        }
        else
        {
            socket.Refuse(C5Refusal.BetBusy, BaccaratLongBaoFrames.Refused(BaccaratLiveSeat.Busy));
        }
    }

    /// <summary>
    /// 201: a gift of the page's (the C5 pages' twelve, scenes/c5_baccarat_longbao.scene <c>tipAmount</c>) tipped in real coins, the player's
    /// main account to the house's tips (the core's tip). Taken ⇒ nothing here: the core tells the room's chat the tip (DEALER_TIPS), and the
    /// page reads its balance on its own name's tip line (r002/C5BCLLB_ChatController.ts:121-123). Refused ⇒ 406. Nobody knows ⇒ nothing said,
    /// never tipped again.
    /// </summary>
    private async Task TipAsync(JsonObject command, CancellationToken stop)
    {
        if (BaccaratLiveSeat.GiftOf(command) is not { } amount)
        {
            socket.Refuse(C5Refusal.Tip(LiveTipRefusal.Malformed), BaccaratLongBaoFrames.Refused(BaccaratLiveSeat.TipRefusalWords(LiveTipRefusal.Malformed)));
            return;
        }

        var answer = await game.Desk.TipAsync(game.GameId, socket.Session, amount, stop);
        if (answer.Banned is { } banned)
        {
            socket.Refuse(C5Refusal.TipBanned, BaccaratLongBaoFrames.Refused(banned));
            return;
        }

        switch (answer.Fate)
        {
            case LiveTipFate.Refused:
                socket.Refuse(C5Refusal.Tip(answer.Refusal ?? LiveTipRefusal.Malformed), BaccaratLongBaoFrames.Refused(BaccaratLiveSeat.TipRefusalWords(answer.Refusal ?? LiveTipRefusal.Malformed)));
                break;
            case LiveTipFate.Busy:
                socket.Refuse(C5Refusal.TipBusy, BaccaratLongBaoFrames.Refused(BaccaratLiveSeat.Busy));
                break;
        }
    }

    /// <summary>
    /// 216 ⇒ 114: the business day's top tippers (the core's). A read that failed tells nothing — never an empty ranking that is not the day's;
    /// the page asks again at its next opening. Always an array otherwise: the page opens its chat on it (r002/C5BCLLB_ChatController.ts:83-89).
    /// </summary>
    private async Task TellTopTippersAsync(CancellationToken stop)
    {
        IReadOnlyList<LiveTipper> tippers;
        try
        {
            tippers = await game.Database.BoundedAsync(token => game.Desk.ReadTopTippersAsync(game.GameId, TopTippers, token), stop);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            Failed(ex);
            return;
        }

        socket.Send(BaccaratLiveFrames.TipRanking(tippers));
    }

    private async Task TellHistoryAsync(CancellationToken stop)
    {
        LivePlayerRounds rounds;
        try
        {
            rounds = await game.Desk.ReadPlayerRoundsAsync(game.GameId, socket.PlayerId, 0, HistoryRounds, inPlayToo: false, stop);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            Failed(ex);
            return;
        }

        socket.Send(BaccaratLongBaoFrames.BetHistory(game.Rules, rounds.Rounds, round => BaccaratLongBaoGame.Log.DoesNotAddUp(game.Logger, round.RoundId, socket.PlayerId)));
    }

    private void Told(long roundId, IReadOnlyDictionary<short, long> stakes)
    {
        _stakesRound = roundId;
        _stakesTold = stakes;
        socket.Send(BaccaratLongBaoFrames.BetAccepted(stakes));
    }

    private async Task<LivePlayerStanding?> StandingAsync(long roundId, CancellationToken stop)
    {
        try
        {
            return await game.Database.BoundedAsync(token => game.Desk.StandingAsync(roundId, socket.PlayerId, token), stop);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            Failed(ex);
            return null;
        }
    }

    private void Failed(Exception exception)
    {
        if (game.Failures.TryWrite(out var heldBack))
        {
            BaccaratLongBaoGame.Log.ReadFailed(game.Logger, exception, socket.PlayerId, heldBack);
        }
    }

    /// <summary>
    /// The lines of a 200 (r000/C5_BaccaratLiveLongBaoWebSocketHandler.ts:52-58; r000/C5_BaccaratLiveLongBaoBetButton.ts:128-138): <c>bets</c>,
    /// one to nine <c>{type, amount}</c>, each a gate's wire name and a whole positive amount the page could hold. Anything else: no bet at all.
    /// </summary>
    internal static IReadOnlyList<LiveBetLine>? LinesOf(JsonObject command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command["bets"] is not JsonArray bets || bets.Count is 0 or > BaccaratLongBaoWire.MostLines)
        {
            return null;
        }

        var lines = new List<LiveBetLine>(bets.Count);
        foreach (var item in bets)
        {
            if (item is not JsonObject bet
                || bet["type"] is not JsonValue type || !type.TryGetValue<string>(out var name) || !BaccaratLongBaoGates.TryGateOf(name, out var gate)
                || bet["amount"] is not JsonValue amount || !amount.TryGetValue<long>(out var value)
                || value <= 0 || value > Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount)
            {
                return null;
            }

            lines.Add(new LiveBetLine(BaccaratLongBaoGates.Stored(gate), value));
        }

        return lines;
    }

    private static bool Same(IReadOnlyDictionary<short, long> left, IReadOnlyDictionary<short, long> right) =>
        left.Count == right.Count && left.All(entry => right.TryGetValue(entry.Key, out var amount) && amount == entry.Value);
}
