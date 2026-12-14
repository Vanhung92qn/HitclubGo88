using System.Text.Json.Nodes;
using Games.RongHo.Live;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.RongHo.Live;

/// <summary>
/// Rồng Hổ Live's part of one page's game socket (docs/THIET-KE-RONG-HO-LIVE.md §4–§6): what it has told the page, the frames of each change
/// and heartbeat, and the page's commands. Called on the socket's one work loop, one call at a time: no lock. Money only through the desk;
/// what it tells of money it read after the money's COMMIT. Every tell sends a frame: the page closes a socket silent for 3 s
/// (r000/C5_RHLNetworkController.ts:66-75).
/// </summary>
internal sealed class RongHoLiveSeat(C5LiveSocket socket, RongHoLiveGame game) : IC5LiveSeat
{
    /// <summary>The rounds of a player's own bet history the popup is shown (the owner's R-approval of the 323 number).</summary>
    public const int HistoryRounds = 30;

    /// <summary>The most lines of one bet: the page sends one a gate, four at most (its "Đặt lại" and "X2", r000/C5_RHLViewController.ts:332-443).</summary>
    public const int MostLines = 4;

    /// <summary>The tippers 114 lists: the popup shows ten (r000/C5_RHLRankViewController.ts:89).</summary>
    public const int TopTippers = 10;

    private bool _opened;
    private RongHoLiveScene? _last;

    /// <summary>What the page was told: its last 101, the round of its <c>locked</c>, the round of its result (or seen ended when it opened).</summary>
    private RongHoLiveTold _told = RongHoLiveTold.Nothing;

    /// <summary>Our round and the player's totals on it as last told (103, or 100's <c>userBets</c>).</summary>
    private long? _stakesRound;
    private IReadOnlyDictionary<short, long> _stakesTold = new Dictionary<short, long>();

    /// <summary>Our round a bet of this page MAY be in (no answer to its COMMIT): its totals are read again at the next tell.</summary>
    private long? _resync;

    public async Task TellAsync(LiveTableView view, bool heartbeat, CancellationToken stop)
    {
        // The scene is remembered as the table has it; the virtual table's guests are added to what is shown, each time anew.
        var now = game.Time.GetUtcNow();
        var scene = RongHoLiveFrames.SceneOf(view, now, game.Timing, _last);
        var shown = game.Shown(scene, now);
        if (!_opened && !await OpenAsync(view, scene, shown, stop))
        {
            // A read failed: the page is told the table, not opened — the next tell (a second at most) opens it.
            Say(shown, RongHoLiveWire.Waiting);
            return;
        }

        foreach (var state in RongHoLiveFrames.StatesOf(scene, _told))
        {
            if (state == RongHoLiveWire.Result && !await TellResultAsync(scene, shown, stop))
            {
                // The player's standing could not be read: the result waits for the next tell.
                Say(shown, RongHoLiveWire.Waiting);
                continue;
            }

            if (state != RongHoLiveWire.Result)
            {
                Say(shown, state);
            }
        }

        _last = scene;
        await ResyncAsync(stop);
    }

    public async Task HandleAsync(int code, JsonObject command, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (socket.NamesAnotherGame(command))
        {
            return;
        }

        switch (code)
        {
            case RongHoLiveWire.Bet:
                await BetAsync(command, stop);
                break;

            case RongHoLiveWire.Tip:
                await TipAsync(command, stop);
                break;

            case RongHoLiveWire.BetHistory:
                await TellHistoryAsync(stop);
                break;

            case RongHoLiveWire.TopTip:
                await TellTopTippersAsync(stop);
                break;
        }
    }

    private void Say(RongHoLiveScene shown, string state)
    {
        socket.Send(RongHoLiveFrames.RoundUpdate(shown, state));
        _told = RongHoLiveFrames.After(_told, shown, state);
    }

    /// <summary>
    /// The page's opening: 100 with the Dealer's results and the player's bets on the round told, and its balance on a page that reads it
    /// there (<see cref="C5Extras.Balance"/>; never a 0 for one not read — CLAUDE.md rule 20). A Dealer result that is shown with our round
    /// of it ended was seen whole before the page came: its 104 is not told, its <c>locked</c> neither.
    /// </summary>
    private async Task<bool> OpenAsync(LiveTableView view, RongHoLiveScene scene, RongHoLiveScene shown, CancellationToken stop)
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

        var initial = RongHoLiveFrames.Initial(shown, socket.Session.DisplayName, view.Results, userBets);
        if (balance is { } read)
        {
            initial["balance"] = read;
        }

        socket.Send(initial);
        if (scene.Stage == RongHoLiveStage.Shown)
        {
            _told = _told with { ResultRound = scene.RoundNumber };
        }

        _opened = true;
        return true;
    }

    /// <summary>
    /// The result, once a Dealer round, to every page at the table once our round of it has ended (or there is none): the one <c>result</c>
    /// 101 the upstream sends, then 104 — the player's winning gates, or <c>{}</c>. The page reads its balance itself at 104
    /// (r000/C5_RHLViewController.ts:626). False when the player's standing could not be read: nothing told, the next tell tries again.
    /// </summary>
    private async Task<bool> TellResultAsync(RongHoLiveScene scene, RongHoLiveScene shown, CancellationToken stop)
    {
        if (scene.Result is not { } result)
        {
            return false;
        }

        IReadOnlyDictionary<short, long> wins = new Dictionary<short, long>();
        var bet = false;
        if (scene.Round is { } round)
        {
            if (await StandingAsync(round.Id, stop) is not { } standing)
            {
                return false;
            }

            bet = standing.Stake > 0;
            if (round.Status == LiveBetRoundStatus.Settled && bet)
            {
                if (standing.Returned is { } returned && RongHoLiveFrames.GateReturns(game.Rules, result, standing.Stakes, returned) is { } returns)
                {
                    wins = RongHoLiveFrames.Wins(returns);
                }
                else
                {
                    RongHoLiveGame.Log.DoesNotAddUp(game.Logger, round.Id, socket.PlayerId);
                }
            }
        }

        Say(shown, RongHoLiveWire.Result);
        socket.Send(RongHoLiveFrames.RoundResult(scene.RoundNumber, result, wins));
        if (bet)
        {
            // Our round of it ended before its result is shown (RongHoLiveFrames.SceneOf): its settlement or refund has committed.
            await C5Balance.TellAfterRoundAsync(socket, game.Database, game.Ledger, Failed, stop);
        }

        return true;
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

    /// <summary>
    /// 200: the page has checked the time and its 500M a gate itself (r000/C5_RHLViewController.ts:521-535) and reads a refusal only as 406 —
    /// the others are said in a frame it does not read, never swallowed. Taken ⇒ 103, after which the page reads its balance itself (:671).
    /// </summary>
    private async Task BetAsync(JsonObject command, CancellationToken stop)
    {
        if (LinesOf(command) is not { } lines)
        {
            socket.Refuse(C5Refusal.Bet(LiveBetRefusal.Malformed), RongHoLiveFrames.Error("Cược không hợp lệ"));
            return;
        }

        var answer = await game.Desk.BetAsync(game.GameId, socket.PlayerId, socket.LoginId, lines, stop);
        if (answer.Banned is { } banned)
        {
            // Banned from this game by the admin (part B2, gate G5): its words, nothing sent.
            socket.Refuse(C5Refusal.BetBanned, RongHoLiveFrames.Error(banned));
            return;
        }

        if (answer.NoRound)
        {
            socket.Refuse(C5Refusal.Bet(LiveBetRefusal.RoundClosed), RongHoLiveFrames.Error(RefusalWords(LiveBetRefusal.RoundClosed)));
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
            else if (said.Refusal == LiveBetRefusal.InsufficientFunds)
            {
                socket.Refuse(C5Refusal.Bet(LiveBetRefusal.InsufficientFunds), RongHoLiveFrames.BetInsufficientBalance());
            }
            else
            {
                socket.Refuse(C5Refusal.Bet(said.Refusal ?? LiveBetRefusal.RoundClosed), RongHoLiveFrames.Error(RefusalWords(said.Refusal ?? LiveBetRefusal.RoundClosed)));
            }
        }
        else if (placement.MayBeTaken)
        {
            // Nobody knows (CLAUDE.md §3.2 rule 10): nothing said; the next tell reads the round's truth.
            _resync = answer.RoundId;
        }
        else
        {
            socket.Refuse(C5Refusal.BetBusy, RongHoLiveFrames.NoMessageReceived());
        }
    }

    /// <summary>
    /// 201: a gift of the page's (<see cref="RongHoLiveWire.Gifts"/>) tipped in real coins, the player's main account to the house's tips (the
    /// core's tip, docs/HUONG-DAN-VIET-GAME-LIVE.md §2.6). Taken ⇒ 108 (the page reads its balance; the core tells the room the tip). Short of
    /// coins ⇒ 413; any other refusal, or busy ⇒ 412 — the page's only other answer (the owner's R8). Nobody knows ⇒ nothing said, never tipped
    /// again: the balance tells.
    /// </summary>
    private async Task TipAsync(JsonObject command, CancellationToken stop)
    {
        if (GiftOf(command) is not { } amount)
        {
            socket.Refuse(C5Refusal.Tip(LiveTipRefusal.Malformed), RongHoLiveFrames.TipTransactionFailed());
            return;
        }

        var answer = await game.Desk.TipAsync(game.GameId, socket.Session, amount, stop);
        switch (answer.Fate)
        {
            case LiveTipFate.Taken:
                socket.Send(RongHoLiveFrames.TipAccepted());
                socket.TellBalanceIfAny(answer.Balance);
                break;

            case LiveTipFate.Refused when answer.Refusal == LiveTipRefusal.InsufficientFunds:
                socket.Refuse(C5Refusal.Tip(LiveTipRefusal.InsufficientFunds), RongHoLiveFrames.TipInsufficientBalance());
                break;

            case LiveTipFate.Refused or LiveTipFate.Busy:
                socket.Refuse(answer.Fate == LiveTipFate.Busy ? C5Refusal.TipBusy : C5Refusal.Tip(answer.Refusal ?? LiveTipRefusal.Malformed), RongHoLiveFrames.TipTransactionFailed());
                break;
        }
    }

    /// <summary>
    /// 216 ⇒ 114: the business day's top tippers, test accounts left out (the core's). A read that failed tells nothing — never an empty
    /// ranking that is not the day's (CLAUDE.md rule 20); the page asks again at its button.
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

        socket.Send(RongHoLiveFrames.TipRanking(tippers));
    }

    /// <summary>211 ⇒ 106: the player's ended rounds, newest first (a failed read tells nothing; the page shows "no data" after 2 s).</summary>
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

        socket.Send(RongHoLiveFrames.BetHistory(game.Rules, rounds.Rounds, round => RongHoLiveGame.Log.DoesNotAddUp(game.Logger, round.RoundId, socket.PlayerId)));
    }

    private void Told(long roundId, IReadOnlyDictionary<short, long> stakes)
    {
        _stakesRound = roundId;
        _stakesTold = stakes;
        socket.Send(RongHoLiveFrames.BetAccepted(stakes));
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
            RongHoLiveGame.Log.ReadFailed(game.Logger, exception, socket.PlayerId, heldBack);
        }
    }

    /// <summary>
    /// The lines of a 200 (r000/C5_RHLBetController.ts:39-86): <c>bets</c>, one to four <c>{type, amount}</c>, each a gate's wire name and a
    /// whole positive amount the page could hold. Anything else: no bet at all.
    /// </summary>
    internal static IReadOnlyList<LiveBetLine>? LinesOf(JsonObject command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command["bets"] is not JsonArray bets || bets.Count is 0 or > MostLines)
        {
            return null;
        }

        var lines = new List<LiveBetLine>(bets.Count);
        foreach (var item in bets)
        {
            if (item is not JsonObject bet
                || bet["type"] is not JsonValue type || !type.TryGetValue<string>(out var name) || !RongHoLiveGates.TryGate(name, out var gate)
                || bet["amount"] is not JsonValue amount || !amount.TryGetValue<long>(out var value)
                || value <= 0 || value > Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount)
            {
                return null;
            }

            lines.Add(new LiveBetLine(RongHoLiveGates.IdOf(gate), value));
        }

        return lines;
    }

    /// <summary>The amount of a 201 (r000/C5_RHLGiftPopupViewController.ts:130-139): one of the page's gifts, or none — never a tip of another amount.</summary>
    internal static long? GiftOf(JsonObject command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command["amount"] is JsonValue amount && amount.TryGetValue<long>(out var value) && RongHoLiveWire.Gifts.Contains(value) ? value : null;
    }

    /// <summary>What a refused bet is told (the page reads none of it but 406: it said its own words before it sent).</summary>
    internal static string RefusalWords(LiveBetRefusal refusal) => refusal switch
    {
        LiveBetRefusal.RoundClosed => "Đã hết thời gian cược",
        LiveBetRefusal.SessionEnded => "Phiên đăng nhập đã kết thúc",
        LiveBetRefusal.BelowLeast => "Cược tối thiểu 10K",
        LiveBetRefusal.OverGateLimit => "Bạn không thể cược quá 500M một cửa",
        LiveBetRefusal.OverRoundLimit => "Vượt mức cược tối đa của ván",
        LiveBetRefusal.InsufficientFunds => "Không đủ số dư",
        _ => "Cược không hợp lệ",
    };

    private static bool Same(IReadOnlyDictionary<short, long> left, IReadOnlyDictionary<short, long> right) =>
        left.Count == right.Count && left.All(entry => right.TryGetValue(entry.Key, out var amount) && amount == entry.Value);
}
