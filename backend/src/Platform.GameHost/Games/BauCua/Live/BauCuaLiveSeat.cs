using System.Text.Json.Nodes;
using Games.BauCua.Live;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.BauCua.Live;

/// <summary>
/// Bầu Cua Live's part of one page's game socket (docs/THIET-KE-BAU-CUA-LIVE.md §4–§6): what it has told the page, the frames of each change
/// and heartbeat, and the page's commands. Called on the socket's one work loop, one call at a time: no lock. Money only through the desk;
/// what it tells of money it read after the money's COMMIT.
/// </summary>
internal sealed class BauCuaLiveSeat(C5LiveSocket socket, BauCuaLiveGame game) : IC5LiveSeat
{
    /// <summary>The rounds of a player's own bet history the popup is shown (the owner's BL5).</summary>
    public const int HistoryRounds = 30;

    /// <summary>The most lines of one bet: the page sends one a gate, six at most (its rebet and its x2, r005/C5BCLTableManager.ts:176-192).</summary>
    public const int MostLines = 6;

    /// <summary>The tippers 114 lists: the popup shows ten (r002/C5BCLRankPopup.ts:175).</summary>
    public const int TopTippers = 10;

    private bool _opened;
    private BauCuaLiveScene? _last;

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
        var scene = BauCuaLiveFrames.SceneOf(view, now, game.Timing, _last);
        var shown = game.Shown(scene, now);
        if (!_opened)
        {
            if (!await OpenAsync(view, scene, shown, stop))
            {
                // Its balance could not be read: nothing told yet — the next tell (a second at most) tries again.
                return;
            }
        }

        socket.Send(socket.WithRoundId(BauCuaLiveFrames.RoundUpdate(shown), shown.RoundNumber));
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
            case BauCuaLiveWire.Bet:
                await BetAsync(command, stop);
                break;

            case BauCuaLiveWire.Tip:
                await TipAsync(command, stop);
                break;

            case BauCuaLiveWire.BetHistory:
                await TellHistoryAsync(stop);
                break;

            case BauCuaLiveWire.TopTip:
                await TellTopTippersAsync(stop);
                break;
        }
    }

    /// <summary>
    /// The page's opening: 100 with its balance (never a 0 for a balance not read — CLAUDE.md rule 20), the Dealer's results and the
    /// player's bets on the round told. A Dealer result that is out with our round of it ended was seen whole before the page came: its
    /// 104 is not told.
    /// </summary>
    private async Task<bool> OpenAsync(LiveTableView view, BauCuaLiveScene scene, BauCuaLiveScene shown, CancellationToken stop)
    {
        if (await BalanceAsync(stop) is not { } balance)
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

        socket.Send(socket.WithRoundId(BauCuaLiveFrames.Initial(shown, socket.Session.DisplayName, balance, view.Results, userBets), shown.RoundNumber));
        if (scene.State == BauCuaLiveWire.ShowResults && scene.Round is null or { Status: LiveBetRoundStatus.Settled or LiveBetRoundStatus.Voided })
        {
            _winTold = scene.RoundNumber;
        }

        _opened = true;
        return true;
    }

    /// <summary>
    /// 104, once a Dealer round, to every page at the table once its result shows and our round of it has ended (or there is none): the
    /// player's winning gates, or <c>{}</c>; then the balance to a player who had bets on it. A round frozen to void waits for its refund.
    /// </summary>
    private async Task TellWinAsync(BauCuaLiveScene scene, CancellationToken stop)
    {
        if (scene.State != BauCuaLiveWire.ShowResults || scene.ResultRaw is not { } raw || scene.RoundNumber == _winTold
            || scene.Round is { Status: not (LiveBetRoundStatus.Settled or LiveBetRoundStatus.Voided) })
        {
            return;
        }

        IReadOnlyDictionary<short, long> wins = new Dictionary<short, long>();
        var bet = false;
        if (scene.Round is { } round)
        {
            if (await StandingAsync(round.Id, stop) is not { } standing)
            {
                return;
            }

            bet = standing.Stake > 0;
            if (round.Status == LiveBetRoundStatus.Settled && bet)
            {
                if (standing.Returned is { } returned && BauCuaLiveFrames.GateReturns(game.Rules, raw, standing.Stakes, returned) is { } returns)
                {
                    wins = BauCuaLiveFrames.Wins(returns);
                }
                else
                {
                    BauCuaLiveGame.Log.DoesNotAddUp(game.Logger, round.Id, socket.PlayerId);
                }
            }
        }

        socket.Send(socket.WithRoundId(BauCuaLiveFrames.WinResult(raw, wins), scene.RoundNumber));
        _winTold = scene.RoundNumber;
        if (bet && await BalanceAsync(stop) is { } balance)
        {
            socket.Send(BauCuaLiveFrames.Balance(balance));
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
            socket.Refuse(C5Refusal.Bet(LiveBetRefusal.Malformed), BauCuaLiveFrames.Error("Cược không hợp lệ"));
            return;
        }

        var answer = await game.Desk.BetAsync(game.GameId, socket.PlayerId, socket.LoginId, lines, stop);
        if (answer.Banned is { } banned)
        {
            // Banned from this game by the admin (part B2, gate G5): its words, nothing sent.
            socket.Refuse(C5Refusal.BetBanned, BauCuaLiveFrames.Error(banned));
            return;
        }

        if (answer.NoRound)
        {
            socket.Refuse(C5Refusal.Bet(LiveBetRefusal.RoundClosed), BauCuaLiveFrames.Error(RefusalWords(LiveBetRefusal.RoundClosed)));
            return;
        }

        var placement = answer.Placement;
        if (placement.Answer is { } said)
        {
            if (said.Fate is LiveBetFate.Taken or LiveBetFate.AlreadyTaken)
            {
                Told(answer.RoundId!.Value, said.Stakes);
                if (said.Balance is { } balance)
                {
                    socket.Send(BauCuaLiveFrames.Balance(balance));
                }
            }
            else
            {
                socket.Refuse(C5Refusal.Bet(said.Refusal ?? LiveBetRefusal.RoundClosed), BauCuaLiveFrames.Error(RefusalWords(said.Refusal ?? LiveBetRefusal.RoundClosed)));
            }
        }
        else if (placement.MayBeTaken)
        {
            // Nobody knows (CLAUDE.md §3.2 rule 10): nothing said; the next tell reads the round's truth.
            _resync = answer.RoundId;
        }
        else
        {
            socket.Refuse(C5Refusal.BetBusy, BauCuaLiveFrames.Error("Hệ thống bận, vui lòng thử lại"));
        }
    }

    /// <summary>
    /// 201: a gift of the page's (<see cref="BauCuaLiveWire.Gifts"/>) tipped in real coins, the player's main account to the house's tips
    /// (the core's tip, docs/HUONG-DAN-VIET-GAME-LIVE.md §2.6; the owner, 2026-11-13). Taken ⇒ the balance after it — the room's chat is told
    /// the tip by the core (DEALER_TIPS). Refused ⇒ said (the page reads no error frame: it checked the balance itself before it sent,
    /// r001/C5BCLGiftPopup.ts:152-154). Nobody knows ⇒ nothing said, never tipped again: the page reads its balance after a tip anyway
    /// (r006/C5BCLNetWorkHandler.ts:167).
    /// </summary>
    private async Task TipAsync(JsonObject command, CancellationToken stop)
    {
        if (GiftOf(command) is not { } amount)
        {
            socket.Refuse(C5Refusal.Tip(LiveTipRefusal.Malformed), BauCuaLiveFrames.Error(TipRefusalWords(LiveTipRefusal.Malformed)));
            return;
        }

        var answer = await game.Desk.TipAsync(game.GameId, socket.Session, amount, stop);
        if (answer.Banned is { } banned)
        {
            socket.Refuse(C5Refusal.TipBanned, BauCuaLiveFrames.Error(banned));
            return;
        }

        switch (answer.Fate)
        {
            case LiveTipFate.Taken:
                if (answer.Balance is { } balance)
                {
                    socket.Send(BauCuaLiveFrames.Balance(balance));
                }

                break;

            case LiveTipFate.Refused:
                socket.Refuse(C5Refusal.Tip(answer.Refusal ?? LiveTipRefusal.Malformed), BauCuaLiveFrames.Error(TipRefusalWords(answer.Refusal ?? LiveTipRefusal.Malformed)));
                break;

            case LiveTipFate.Busy:
                socket.Refuse(C5Refusal.TipBusy, BauCuaLiveFrames.Error("Hệ thống bận, vui lòng thử lại"));
                break;
        }
    }

    /// <summary>
    /// 216 ⇒ 114: the business day's top tippers, test accounts left out (the core's). A read that failed tells nothing — never an empty
    /// ranking that is not the day's (CLAUDE.md rule 20); the page asks again at its ranking button (r002/C5BCLRankPopup.ts:157-160).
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

        socket.Send(BauCuaLiveFrames.TipRanking(tippers));
    }

    private async Task TellHistoryAsync(CancellationToken stop)
    {
        LivePlayerRounds rounds;
        try
        {
            rounds = await game.Desk.ReadPlayerRoundsAsync(game.GameId, socket.PlayerId, 0, HistoryRounds, inPlayToo: true, stop);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            Failed(ex);
            return;
        }

        socket.Send(BauCuaLiveFrames.BetHistory(game.Rules, rounds.Rounds, round => BauCuaLiveGame.Log.DoesNotAddUp(game.Logger, round.RoundId, socket.PlayerId)));
    }

    private void Told(long roundId, IReadOnlyDictionary<short, long> stakes)
    {
        _stakesRound = roundId;
        _stakesTold = stakes;
        socket.Send(BauCuaLiveFrames.BetAccepted(stakes));
    }

    private async Task<long?> BalanceAsync(CancellationToken stop)
    {
        try
        {
            var balances = await game.Database.BoundedAsync(token => game.Ledger.ReadPlayerBalancesAsync([socket.PlayerId], token), stop);
            foreach (var balance in balances)
            {
                if (balance.PlayerId == socket.PlayerId)
                {
                    return balance.Gold;
                }
            }

            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            Failed(ex);
            return null;
        }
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
            BauCuaLiveGame.Log.ReadFailed(game.Logger, exception, socket.PlayerId, heldBack);
        }
    }

    /// <summary>
    /// The lines of a 200 (r006/C5BCLNetWorkHandler.ts:133-140; r005/C5BCLTableManager.ts:165-171): <c>bets</c>, one to six
    /// <c>{type, amount}</c>, each an animal's wire name and a whole positive amount the page could hold. Anything else: no bet at all.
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
                || bet["type"] is not JsonValue type || !type.TryGetValue<string>(out var name) || !BauCuaLiveAnimals.TryAnimal(name, out var animal)
                || bet["amount"] is not JsonValue amount || !amount.TryGetValue<long>(out var value)
                || value <= 0 || value > Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount)
            {
                return null;
            }

            lines.Add(new LiveBetLine(BauCuaLiveAnimals.GateOf(animal), value));
        }

        return lines;
    }

    /// <summary>The amount of a 201 (r006/C5BCLNetWorkHandler.ts:159-168): one of the page's gifts, or none — never a tip of another amount.</summary>
    internal static long? GiftOf(JsonObject command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command["amount"] is JsonValue amount && amount.TryGetValue<long>(out var value) && BauCuaLiveWire.Gifts.Contains(value) ? value : null;
    }

    /// <summary>What a refused tip is told.</summary>
    internal static string TipRefusalWords(LiveTipRefusal refusal) => refusal switch
    {
        LiveTipRefusal.InsufficientFunds => "Số dư của bạn không đủ",
        LiveTipRefusal.SessionEnded => "Phiên đăng nhập đã kết thúc",
        LiveTipRefusal.GameClosed => "Bàn đang tạm đóng",
        _ => "Quà tặng không hợp lệ",
    };

    /// <summary>What a refused bet is told (the page reads none of it: it said its own words before it sent, r005/C5BCLNoti.ts:63-66).</summary>
    internal static string RefusalWords(LiveBetRefusal refusal) => refusal switch
    {
        LiveBetRefusal.RoundClosed => "Hết thời gian đặt cược",
        LiveBetRefusal.SessionEnded => "Phiên đăng nhập đã kết thúc",
        LiveBetRefusal.BelowLeast => "Cược tối thiểu 10K",
        LiveBetRefusal.OverGateLimit => "Cược tối đa 500M/cửa",
        LiveBetRefusal.OverRoundLimit => "Vượt mức cược tối đa của ván",
        LiveBetRefusal.InsufficientFunds => "Số dư của bạn không đủ",
        _ => "Cược không hợp lệ",
    };

    private static bool Same(IReadOnlyDictionary<short, long> left, IReadOnlyDictionary<short, long> right) =>
        left.Count == right.Count && left.All(entry => right.TryGetValue(entry.Key, out var amount) && amount == entry.Value);
}
