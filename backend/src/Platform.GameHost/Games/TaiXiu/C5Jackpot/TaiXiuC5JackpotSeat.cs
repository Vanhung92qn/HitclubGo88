using System.Text.Json.Nodes;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.TaiXiu.C5Jackpot;

/// <summary>
/// Tài Xỉu Jackpot's part of one page's game socket (docs/THIET-KE-TAI-XIU-JACKPOT.md §4–§6): what it has told the page, the frames of each change
/// and heartbeat, and the page's commands. Called on the socket's one work loop, one call at a time: no lock. Money only through the desk; what it
/// tells of money it read after the money's COMMIT. The page reads its balance itself (refresh-money, every 3 s and after 100/103/104/108):
/// no balance frame is sent.
/// </summary>
internal sealed class TaiXiuC5JackpotSeat(C5LiveSocket socket, TaiXiuC5JackpotGame game) : IC5LiveSeat
{
    /// <summary>The rounds of a player's own bet history the popup is shown (the owner, Q7: 30, ended rounds only).</summary>
    public const int HistoryRounds = 30;

    /// <summary>The most lines of one bet: one a gate, four at most (the page's rebet and x2, r000/C5TXJP_ViewController.ts:345-433).</summary>
    public const int MostLines = 4;

    /// <summary>The tippers 114 lists: the popup draws ten (r000/C5TXJP_RankViewController.ts:113-120).</summary>
    public const int TopTippers = 10;

    private bool _opened;
    private TaiXiuC5JackpotScene? _last;

    /// <summary>The state last told: a round's betting is preceded by a "starting" when it was not (<see cref="TaiXiuC5JackpotFrames.FramesOf"/>).</summary>
    private string? _lastState;

    /// <summary>The Dealer round whose 104 this page was told (or had seen the end of when it opened).</summary>
    private long _winTold = -1;

    /// <summary>Our round and the player's totals on it as last told (103, or 100's <c>userBets</c>).</summary>
    private long? _stakesRound;
    private IReadOnlyDictionary<short, long> _stakesTold = new Dictionary<short, long>();

    /// <summary>Our round a bet of this page MAY be in (no answer to its COMMIT): its totals are read again at the next tell.</summary>
    private long? _resync;

    public async Task TellAsync(LiveTableView view, bool heartbeat, CancellationToken stop)
    {
        // The scene is remembered as the table has it; the virtual table's guests are added to what is shown, each time anew.
        var now = game.Time.GetUtcNow();
        var scene = TaiXiuC5JackpotFrames.SceneOf(view, now, game.Timing, _last);
        var shown = game.Shown(scene, now);
        if (!_opened && !await OpenAsync(view, scene, shown, stop))
        {
            // Its bets could not be read: nothing told yet — the next tell (a second at most) tries again.
            return;
        }

        foreach (var frame in TaiXiuC5JackpotFrames.FramesOf(shown, _lastState))
        {
            socket.Send(socket.WithRoundId(frame, shown.RoundNumber));
        }

        _lastState = shown.State;
        _last = scene;
        await ResyncAsync(stop);
        await TellWinAsync(scene, stop);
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
            case TaiXiuC5JackpotWire.Bet:
                await BetAsync(command, stop);
                break;

            case TaiXiuC5JackpotWire.Tip:
                await TipAsync(command, stop);
                break;

            case TaiXiuC5JackpotWire.BetHistory:
                await TellHistoryAsync(stop);
                break;

            case TaiXiuC5JackpotWire.TopTips:
                await TellTopTippersAsync(stop);
                break;

            case TaiXiuC5JackpotWire.JackpotHistory:
                // No pop of ours yet: the core keeps no C5 jackpot (THIET-KE §4.5, G2c). Always a history, or the page throws (JH:123).
                socket.Send(TaiXiuC5JackpotFrames.NoJackpotHistory());
                break;

            // 220 (a pop's detail) asks for an id only a 117 entry gives: there is none until G2c.
        }
    }

    /// <summary>
    /// The page's opening: 100 with the round as it stands, the Dealer's results and the player's bets on the round while it is in play, and
    /// its balance on a page that reads it there (<see cref="C5Extras.Balance"/>; never a 0 for one not read — CLAUDE.md rule 20). A Dealer
    /// result that is out with our round of it ended was seen whole before the page came: its 104 is not told.
    /// </summary>
    private async Task<bool> OpenAsync(LiveTableView view, TaiXiuC5JackpotScene scene, TaiXiuC5JackpotScene shown, CancellationToken stop)
    {
        long? balance = null;
        if (socket.Extras.Balance && (balance = await C5Balance.ReadAsync(game.Database, game.Ledger, socket.PlayerId, Failed, stop)) is null)
        {
            return false;
        }

        IReadOnlyDictionary<short, long> userBets = new Dictionary<short, long>();
        if (scene.Round is { Status: LiveBetRoundStatus.Open or LiveBetRoundStatus.Closed or LiveBetRoundStatus.Voiding } round)
        {
            if (await StandingAsync(round.Id, stop) is not { } standing)
            {
                return false;
            }

            userBets = standing.Stakes;
            _stakesRound = round.Id;
            _stakesTold = standing.Stakes;
        }

        var initial = socket.WithRoundId(TaiXiuC5JackpotFrames.Initial(shown, socket.Session.DisplayName, view.Results, userBets), shown.RoundNumber);
        if (balance is { } read)
        {
            initial["balance"] = read;
        }

        socket.Send(initial);
        if (scene.ResultRaw is not null && scene.Round is null or { Status: LiveBetRoundStatus.Settled or LiveBetRoundStatus.Voided })
        {
            _winTold = scene.RoundNumber;
        }

        _lastState = shown.State;
        _opened = true;
        return true;
    }

    /// <summary>
    /// 104, once a Dealer round, to every page at the table once its result shows and our round of it has ended (or there is none): the player's
    /// winning gates, or <c>{}</c>. A round frozen to void waits for its refund.
    /// </summary>
    private async Task TellWinAsync(TaiXiuC5JackpotScene scene, CancellationToken stop)
    {
        if (scene.ResultRaw is not { } raw || scene.RoundNumber == _winTold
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
                if (standing.Returned is { } returned && TaiXiuC5JackpotFrames.GateReturns(game.Rules, raw, standing.Stakes, returned) is { } returns)
                {
                    wins = returns;
                }
                else
                {
                    TaiXiuC5JackpotGame.Log.DoesNotAddUp(game.Logger, round.Id, socket.PlayerId);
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

        if (TaiXiuC5JackpotFrames.RoundResult(raw, wins, scene.Slot) is { } frame)
        {
            socket.Send(socket.WithRoundId(frame, scene.RoundNumber));
        }

        _winTold = scene.RoundNumber;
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
            socket.Refuse(C5Refusal.Bet(LiveBetRefusal.Malformed), TaiXiuC5JackpotFrames.Error("Cược không hợp lệ"));
            return;
        }

        var answer = await game.Desk.BetAsync(game.GameId, socket.PlayerId, socket.LoginId, lines, stop);
        if (answer.Banned is { } banned)
        {
            // Banned from this game by the admin (part B2, gate G5): its words, nothing sent.
            socket.Refuse(C5Refusal.BetBanned, TaiXiuC5JackpotFrames.Error(banned));
            return;
        }

        if (answer.NoRound)
        {
            socket.Refuse(C5Refusal.Bet(LiveBetRefusal.RoundClosed), TaiXiuC5JackpotFrames.Error(RefusalWords(LiveBetRefusal.RoundClosed)));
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
                // The page's own "Không đủ số dư", and its rebet / x2 buttons back (r000/C5TXJP_ViewController.ts:731-733).
                socket.Refuse(C5Refusal.Bet(LiveBetRefusal.InsufficientFunds), TaiXiuC5JackpotFrames.Code(TaiXiuC5JackpotWire.BetInsufficientBalance));
            }
            else
            {
                socket.Refuse(C5Refusal.Bet(said.Refusal ?? LiveBetRefusal.RoundClosed), TaiXiuC5JackpotFrames.Error(RefusalWords(said.Refusal ?? LiveBetRefusal.RoundClosed)));
            }
        }
        else if (placement.MayBeTaken)
        {
            // Nobody knows (CLAUDE.md §3.2 rule 10): nothing said; the next tell reads the round's truth.
            _resync = answer.RoundId;
        }
        else
        {
            // Busy: nothing was written. The page's "Máy chủ không ổn định vui lòng thử lại sau" (the owner, Q10).
            socket.Refuse(C5Refusal.BetBusy, TaiXiuC5JackpotFrames.Code(TaiXiuC5JackpotWire.NoMessageReceived));
        }
    }

    /// <summary>
    /// 201: a gift of the page's (<see cref="TaiXiuC5JackpotWire.Gifts"/>) tipped in real coins, the player's main account to the house's tips (the
    /// core's tip, docs/HUONG-DAN-VIET-GAME-LIVE.md §2.6). Taken ⇒ 108 (the page reads its balance again); the room's chat is told by the core.
    /// Not enough ⇒ 413 (its own words). Nobody knows ⇒ nothing said, never tipped again.
    /// </summary>
    private async Task TipAsync(JsonObject command, CancellationToken stop)
    {
        if (GiftOf(command) is not { } amount)
        {
            socket.Refuse(C5Refusal.Tip(LiveTipRefusal.Malformed), TaiXiuC5JackpotFrames.Error(TipRefusalWords(LiveTipRefusal.Malformed)));
            return;
        }

        var answer = await game.Desk.TipAsync(game.GameId, socket.Session, amount, stop);
        switch (answer.Fate)
        {
            case LiveTipFate.Taken:
                socket.Send(TaiXiuC5JackpotFrames.Code(TaiXiuC5JackpotWire.TipAccepted));
                socket.TellBalanceIfAny(answer.Balance);
                break;

            case LiveTipFate.Refused when answer.Refusal == LiveTipRefusal.InsufficientFunds:
                socket.Refuse(C5Refusal.Tip(LiveTipRefusal.InsufficientFunds), TaiXiuC5JackpotFrames.Code(TaiXiuC5JackpotWire.TipInsufficientBalance));
                break;

            case LiveTipFate.Refused:
                socket.Refuse(C5Refusal.Tip(answer.Refusal ?? LiveTipRefusal.Malformed), TaiXiuC5JackpotFrames.Error(TipRefusalWords(answer.Refusal ?? LiveTipRefusal.Malformed)));
                break;

            case LiveTipFate.Busy:
                socket.Refuse(C5Refusal.TipBusy, TaiXiuC5JackpotFrames.Code(TaiXiuC5JackpotWire.NoMessageReceived));
                break;
        }
    }

    /// <summary>216 ⇒ 114: the business day's top tippers. A read that failed tells nothing — never an empty ranking that is not the day's.</summary>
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

        socket.Send(TaiXiuC5JackpotFrames.TopTips(tippers));
    }

    /// <summary>211 ⇒ 106: the player's own ended rounds (a round in play would read as a loss: the page has no "in play" for it).</summary>
    private async Task TellHistoryAsync(CancellationToken stop)
    {
        LivePlayerRounds rounds;
        try
        {
            rounds = await game.Database.BoundedAsync(
                token => game.Desk.ReadPlayerRoundsAsync(game.GameId, socket.PlayerId, 0, HistoryRounds, inPlayToo: false, token), stop);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            Failed(ex);
            return;
        }

        socket.Send(TaiXiuC5JackpotFrames.BetHistory(game.Rules, rounds.Rounds, round => TaiXiuC5JackpotGame.Log.DoesNotAddUp(game.Logger, round.RoundId, socket.PlayerId)));
    }

    private void Told(long roundId, IReadOnlyDictionary<short, long> stakes)
    {
        _stakesRound = roundId;
        _stakesTold = stakes;
        socket.Send(TaiXiuC5JackpotFrames.BetAccepted(stakes));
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
            TaiXiuC5JackpotGame.Log.ReadFailed(game.Logger, exception, socket.PlayerId, heldBack);
        }
    }

    /// <summary>
    /// The lines of a 200 (r000/C5TXJP_BetController.ts:38-84): <c>bets</c>, one to four <c>{type, amount}</c>, each a gate's wire name and a whole
    /// positive amount the page could hold. Anything else: no bet at all.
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
                || bet["type"] is not JsonValue type || !type.TryGetValue<string>(out var name) || !TaiXiuC5JackpotWire.TryGateOf(name, out var gate)
                || bet["amount"] is not JsonValue amount || !amount.TryGetValue<long>(out var value)
                || value <= 0 || value > Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount)
            {
                return null;
            }

            lines.Add(new LiveBetLine(gate, value));
        }

        return lines;
    }

    /// <summary>The amount of a 201 (r000/C5TXJP_GiftPopupViewController.ts:130-138): one of the page's gifts, or none — never a tip of another amount.</summary>
    internal static long? GiftOf(JsonObject command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command["amount"] is JsonValue amount && amount.TryGetValue<long>(out var value) && TaiXiuC5JackpotWire.Gifts.Contains(value) ? value : null;
    }

    /// <summary>What a refused tip is told (the page reads no error frame of these).</summary>
    internal static string TipRefusalWords(LiveTipRefusal refusal) => refusal switch
    {
        LiveTipRefusal.InsufficientFunds => "Không đủ số dư",
        LiveTipRefusal.SessionEnded => "Phiên đăng nhập đã kết thúc",
        LiveTipRefusal.GameClosed => "Bàn đang tạm đóng",
        _ => "Quà tặng không hợp lệ",
    };

    /// <summary>What a refused bet is told (the page reads none of it: it said its own words before it sent, r000/C5TXJP_ViewController.ts:527-541).</summary>
    internal static string RefusalWords(LiveBetRefusal refusal) => refusal switch
    {
        LiveBetRefusal.RoundClosed => "Đã hết thời gian cược",
        LiveBetRefusal.SessionEnded => "Phiên đăng nhập đã kết thúc",
        LiveBetRefusal.BelowLeast => "Cược tối thiểu 10K",
        LiveBetRefusal.NotAUnit => "Cược phải là bội số của 10K",
        LiveBetRefusal.OverGateLimit => "Bạn không thể cược quá 500M một cửa",
        LiveBetRefusal.OverRoundLimit => "Vượt mức cược tối đa của ván",
        LiveBetRefusal.InsufficientFunds => "Không đủ số dư",
        _ => "Cược không hợp lệ",
    };

    private static bool Same(IReadOnlyDictionary<short, long> left, IReadOnlyDictionary<short, long> right) =>
        left.Count == right.Count && left.All(entry => right.TryGetValue(entry.Key, out var amount) && amount == entry.Value);
}
