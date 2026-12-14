using System.Globalization;
using System.Text.Json.Nodes;
using Games.Sicbo.Live;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Sicbo.Live;

/// <summary>
/// Sicbo Live's part of one page's game socket (docs/THIET-KE-SICBO-LIVE.md §4–§6): what it has told the page, the frames of each change and
/// heartbeat, and the page's commands. Called on the socket's one work loop, one call at a time: no lock. Money only through the desk; what
/// it tells of money it read after the money's COMMIT. The page reads its balance itself (refresh-money) after 100, 103 and 104.
/// </summary>
internal sealed class SicboLiveSeat(C5LiveSocket socket, SicboLiveGame game) : IC5LiveSeat
{
    /// <summary>The rounds of a player's own bet history the popup is shown: what the page asks (<c>pageSize</c> 20, r000/C5SBL_WebSocketHandler.ts:75).</summary>
    public const int HistoryRounds = 20;

    /// <summary>The most lines of one bet: one a gate, all 52 at most (the page's rebet and × 2, r000/C5SBL_GameController.ts:676-691).</summary>
    public const int MostLines = 52;

    /// <summary>The tippers 114 lists: the ranking shows ten (r003/C5SBL_RankView.ts bindData; r001/C5SBL_ChatController.ts:161-193).</summary>
    public const int TopTippers = 10;

    /// <summary>The player's newest rounds read to learn what became of a round of theirs the table has moved past.</summary>
    public const int RoundsLookedBack = 5;

    /// <summary>What a busy desk is told.</summary>
    internal const string BusyWords = "Hệ thống đang bận, vui lòng thử lại!";

    /// <summary>How soon a 114 that could not be read is tried again: the page opens its chat only on it.</summary>
    public static readonly TimeSpan TopTipRetry = TimeSpan.FromSeconds(5);

    private bool _opened;

    /// <summary>The Dealer round whose 104 this page was told (or had seen the end of when it opened).</summary>
    private long _finishTold = -1;

    /// <summary>The scene last told: the Dealer round a bet of this page was taken on.</summary>
    private SicboLiveScene _last = SicboLiveScene.None;

    /// <summary>Our round and the player's totals on it as last told (103, or 100's <c>userBets</c>).</summary>
    private long? _stakesRound;
    private IReadOnlyDictionary<short, long> _stakesTold = new Dictionary<short, long>();

    /// <summary>Our round a bet of this page MAY be in (no answer to its COMMIT): its totals are read again at the next tell.</summary>
    private long? _resync;

    /// <summary>Our rounds the player has money on, not yet seen settled or refunded — each with its Dealer round's number (Q9).</summary>
    private readonly Dictionary<long, long> _pending = [];

    /// <summary>The Dealer round at which the rounds the table moved past were last looked up.</summary>
    private long _pendingLookedAt = -1;

    /// <summary>When the page's 216 waits for its 114 (a read failed): it is tried again from then.</summary>
    private DateTimeOffset? _topTipOwed;

    public async Task TellAsync(LiveTableView view, bool heartbeat, CancellationToken stop)
    {
        var now = game.Time.GetUtcNow();
        var scene = SicboLiveFrames.SceneOf(view, now, game.Timing);
        var shown = game.Shown(scene, now);
        if (!_opened)
        {
            if (!await OpenAsync(view, scene, shown, stop))
            {
                // A read failed: nothing told yet — the next tell (a second at most) tries again.
                return;
            }
        }

        // As the upstream: the round's 104, then its "starting" (docs/HOP-DONG-SICBO-LIVE.md §4).
        await TellFinishAsync(scene, stop);
        socket.Send(SicboLiveFrames.RoundUpdate(shown));
        _last = scene;
        await ResyncAsync(stop);
        await NoticeRefundsAsync(scene, stop);
        if (_topTipOwed is { } owed && now >= owed)
        {
            await TellTopTippersAsync(stop);
        }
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
            case SicboLiveWire.Bet:
                await BetAsync(command, stop);
                break;

            case SicboLiveWire.Tip:
                await TipAsync(command, stop);
                break;

            case SicboLiveWire.BetHistory:
                await TellHistoryAsync(stop);
                break;

            case SicboLiveWire.TopTip:
                await TellTopTippersAsync(stop);
                break;
        }
    }

    /// <summary>
    /// The page's opening: 100 with the Dealer's results and the player's bets on the round told, and its balance on a page that reads it
    /// there (<see cref="C5Extras.Balance"/>; never a 0 for one not read — CLAUDE.md rule 20). A Dealer result that is out with our round
    /// of it ended is already in the history the page is given: its 104 is not told (the page would draw it twice in its road).
    /// </summary>
    private async Task<bool> OpenAsync(LiveTableView view, SicboLiveScene scene, SicboLiveScene shown, CancellationToken stop)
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
            if (round.Status != LiveBetRoundStatus.Settled && standing.Stake > 0)
            {
                _pending[round.Id] = scene.RoundNumber;
            }
        }

        var subscribe = SicboLiveFrames.Subscribe(shown, socket.Session.DisplayName, view.Results, userBets);
        if (balance is { } read)
        {
            subscribe["balance"] = read;
        }

        socket.Send(subscribe);
        if (scene.Finished)
        {
            _finishTold = scene.RoundNumber;
        }

        _opened = true;
        return true;
    }

    /// <summary>
    /// 104, once a Dealer round, to every page at the table once its result is in and our round of it has ended (or there is none): every gate
    /// the dice win, and the player's winning gates with what each brought back — or <c>{}</c>. The page reads its balance after it.
    /// </summary>
    private async Task TellFinishAsync(SicboLiveScene scene, CancellationToken stop)
    {
        if (!scene.Finished || scene.ResultRaw is not { } raw || scene.RoundNumber == _finishTold)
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
                if (standing.Returned is { } returned && SicboLiveFrames.GateReturns(game.Rules, raw, standing.Stakes, returned) is { } returns)
                {
                    wins = returns;
                }
                else
                {
                    SicboLiveGame.Log.DoesNotAddUp(game.Logger, round.Id, socket.PlayerId);
                }
            }
        }

        socket.Send(SicboLiveFrames.Finish(scene.RoundNumber, raw, SicboLiveFrames.WinOptions(game.Rules, raw), wins));
        _finishTold = scene.RoundNumber;
        if (bet)
        {
            // Read Settled above: the round's settlement has committed.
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

    /// <summary>
    /// A round the player had money on that was refunded (the owner's Q9): said in words, and a 103 with no gates — the page reads its balance
    /// on it and moves no chip. The round on the table is seen as it is; the rounds the table moved past are looked up once a Dealer round.
    /// </summary>
    private async Task NoticeRefundsAsync(SicboLiveScene scene, CancellationToken stop)
    {
        if (_pending.Count == 0)
        {
            return;
        }

        if (scene.Round is { } round && _pending.TryGetValue(round.Id, out var number))
        {
            if (round.Status == LiveBetRoundStatus.Voided)
            {
                await RefundedAsync(round.Id, number, stop);
            }
            else if (round.Status == LiveBetRoundStatus.Settled)
            {
                _pending.Remove(round.Id);
            }
        }

        if (scene.RoundNumber == _pendingLookedAt || _pending.Keys.All(id => id == scene.Round?.Id))
        {
            return;
        }

        LivePlayerRounds rounds;
        try
        {
            rounds = await game.Database.BoundedAsync(
                token => game.Desk.ReadPlayerRoundsAsync(game.GameId, socket.PlayerId, 0, RoundsLookedBack, inPlayToo: true, token), stop);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            Failed(ex);
            return;
        }

        _pendingLookedAt = scene.RoundNumber;
        foreach (var (roundId, roundNumber) in _pending.ToList())
        {
            if (roundId == scene.Round?.Id)
            {
                continue;
            }

            var found = rounds.Rounds.FirstOrDefault(played => played.RoundId == roundId);
            if (found is { Status: LiveBetRoundStatus.Voided })
            {
                await RefundedAsync(roundId, roundNumber, stop);
            }
            else if (found is null or { Status: LiveBetRoundStatus.Settled })
            {
                _pending.Remove(roundId);
            }
        }
    }

    /// <summary>
    /// A round the player bet in, read Voided — its refund committed with it: told voided, a 103 with no gates (the page reads its balance
    /// after it), then the balance on a page that reads it only from us (<see cref="C5Extras.Balance"/>).
    /// </summary>
    private async Task RefundedAsync(long roundId, long roundNumber, CancellationToken stop)
    {
        _pending.Remove(roundId);
        socket.TellRoundVoided(SicboLiveFrames.Error(VoidedWords(roundNumber)));
        socket.Send(SicboLiveFrames.BetResponse(new Dictionary<short, long>()));
        await C5Balance.TellAfterRoundAsync(socket, game.Database, game.Ledger, Failed, stop);
    }

    /// <summary>What a page that bet in a round is told when the round is voided and its stakes refunded: its number, when it has one.</summary>
    internal static string VoidedWords(long roundNumber) => roundNumber > 0
        ? string.Create(CultureInfo.InvariantCulture, $"Ván #{roundNumber} đã bị huỷ, tiền cược đã được hoàn")
        : "Ván đã bị huỷ, tiền cược đã được hoàn";

    private async Task BetAsync(JsonObject command, CancellationToken stop)
    {
        if (LinesOf(command) is not { } lines)
        {
            socket.Refuse(C5Refusal.Bet(LiveBetRefusal.Malformed), SicboLiveFrames.Error(RefusalWords(LiveBetRefusal.Malformed)));
            return;
        }

        var answer = await game.Desk.BetAsync(game.GameId, socket.PlayerId, socket.LoginId, lines, stop);
        if (answer.Banned is { } banned)
        {
            // Banned from this game by the admin (part B2, gate G5): its words, nothing sent.
            socket.Refuse(C5Refusal.BetBanned, SicboLiveFrames.Error(banned));
            return;
        }

        if (answer.NoRound)
        {
            socket.Refuse(C5Refusal.Bet(LiveBetRefusal.RoundClosed), SicboLiveFrames.Error(RefusalWords(LiveBetRefusal.RoundClosed)));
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
                socket.Refuse(C5Refusal.Bet(said.Refusal ?? LiveBetRefusal.RoundClosed), SicboLiveFrames.Error(RefusalWords(said.Refusal ?? LiveBetRefusal.RoundClosed)));
            }
        }
        else if (placement.MayBeTaken)
        {
            // Nobody knows (CLAUDE.md §3.2 rule 10): nothing said; the next tell reads the round's truth.
            _resync = answer.RoundId;
        }
        else
        {
            socket.Refuse(C5Refusal.BetBusy, SicboLiveFrames.Error(BusyWords));
        }
    }

    /// <summary>
    /// 201: a gift of the page's (<see cref="SicboLiveWire.Gifts"/>) tipped in real coins, the player's main account to the house's tips (the
    /// core's tip, docs/HUONG-DAN-VIET-GAME-LIVE.md §2.6). Taken ⇒ the core tells the room's chat (DEALER_TIPS) and a 103 with no gates has the
    /// page read its balance. Refused ⇒ said (406). Nobody knows ⇒ nothing said, never tipped again.
    /// </summary>
    private async Task TipAsync(JsonObject command, CancellationToken stop)
    {
        if (GiftOf(command) is not { } amount)
        {
            socket.Refuse(C5Refusal.Tip(LiveTipRefusal.Malformed), SicboLiveFrames.Error(TipRefusalWords(LiveTipRefusal.Malformed)));
            return;
        }

        var answer = await game.Desk.TipAsync(game.GameId, socket.Session, amount, stop);
        if (answer.Banned is { } banned)
        {
            socket.Refuse(C5Refusal.TipBanned, SicboLiveFrames.Error(banned));
            return;
        }

        switch (answer.Fate)
        {
            case LiveTipFate.Taken:
                socket.Send(SicboLiveFrames.BetResponse(new Dictionary<short, long>()));
                socket.TellBalanceIfAny(answer.Balance);
                break;

            case LiveTipFate.Refused:
                socket.Refuse(C5Refusal.Tip(answer.Refusal ?? LiveTipRefusal.Malformed), SicboLiveFrames.Error(TipRefusalWords(answer.Refusal ?? LiveTipRefusal.Malformed)));
                break;

            case LiveTipFate.Busy:
                socket.Refuse(C5Refusal.TipBusy, SicboLiveFrames.Error("Đang xử lý tip trước, vui lòng thử lại!"));
                break;
        }
    }

    /// <summary>
    /// 216 ⇒ 114: the business day's top tippers, test accounts left out (the core's). The page opens its chat on this frame alone, so a read
    /// that failed is tried again a few seconds on — never an empty ranking that is not the day's (CLAUDE.md rule 20).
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
            _topTipOwed = game.Time.GetUtcNow() + TopTipRetry;
            return;
        }

        _topTipOwed = null;
        socket.Send(SicboLiveFrames.TipRanking(tippers));
    }

    /// <summary>218 ⇒ 116: the player's own ended rounds, newest first (settled ones drawn, refunded ones told but not drawn).</summary>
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

        socket.Send(SicboLiveFrames.BetHistory(game.Rules, rounds.Rounds, round => SicboLiveGame.Log.DoesNotAddUp(game.Logger, round.RoundId, socket.PlayerId)));
    }

    private void Told(long roundId, IReadOnlyDictionary<short, long> stakes)
    {
        _stakesRound = roundId;
        _stakesTold = stakes;
        if (stakes.Values.Any(amount => amount > 0))
        {
            _pending[roundId] = _last.Round?.Id == roundId ? _last.RoundNumber : _pending.GetValueOrDefault(roundId);
        }

        socket.Send(SicboLiveFrames.BetResponse(stakes));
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
            SicboLiveGame.Log.ReadFailed(game.Logger, exception, socket.PlayerId, heldBack);
        }
    }

    /// <summary>
    /// The lines of a 200 (r000/C5SBL_WebSocketHandler.ts:50-57; r000/C5SBL_BetButton.ts:83-93; r000/C5SBL_GameController.ts:676-691): <c>bets</c>,
    /// one to 52 <c>{type, amount}</c>, each a gate's wire name and a whole positive amount the page could hold. Anything else: no bet at all.
    /// A gate named twice is summed by the core.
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
                || bet["type"] is not JsonValue type || !type.TryGetValue<string>(out var name) || !SicboLiveGates.TryGateOf(name, out var gate)
                || bet["amount"] is not JsonValue amount || !amount.TryGetValue<long>(out var value)
                || value <= 0 || value > Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount)
            {
                return null;
            }

            lines.Add(new LiveBetLine(gate, value));
        }

        return lines;
    }

    /// <summary>The amount of a 201 (r000/C5SBL_WebSocketHandler.ts:59-67): one of the page's gifts, or none — never a tip of another amount.</summary>
    internal static long? GiftOf(JsonObject command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command["amount"] is JsonValue amount && amount.TryGetValue<long>(out var value) && SicboLiveWire.Gifts.Contains(value) ? value : null;
    }

    /// <summary>What a refused tip is told (the page's own words where it has them: r000/C5SBL_GameController.ts:694).</summary>
    internal static string TipRefusalWords(LiveTipRefusal refusal) => refusal switch
    {
        LiveTipRefusal.InsufficientFunds => "Số dư không đủ để tip!",
        LiveTipRefusal.SessionEnded => "Phiên đăng nhập đã hết, vui lòng vào lại!",
        LiveTipRefusal.GameClosed => "Bàn đang đóng!",
        _ => "Tip không hợp lệ",
    };

    /// <summary>What a refused bet is told (the page's own words where it has them: r000/C5SBL_GameController.ts:658, 665, 689).</summary>
    internal static string RefusalWords(LiveBetRefusal refusal) => refusal switch
    {
        LiveBetRefusal.RoundClosed => "Hết thời gian cược!",
        LiveBetRefusal.InsufficientFunds => "Số dư không đủ để đặt cược!",
        LiveBetRefusal.OverGateLimit => "Bạn không thể cược quá 500M một cửa!",
        LiveBetRefusal.OverRoundLimit => "Vượt mức cược tối đa của ván!",
        LiveBetRefusal.ExclusiveGate => "Không thể cược hai cửa đối nhau trong một ván!",
        LiveBetRefusal.SessionEnded => "Phiên đăng nhập đã hết, vui lòng vào lại!",
        _ => "Cược không hợp lệ",
    };

    private static bool Same(IReadOnlyDictionary<short, long> left, IReadOnlyDictionary<short, long> right) =>
        left.Count == right.Count && left.All(entry => right.TryGetValue(entry.Key, out var amount) && amount == entry.Value);
}
