using System.Text.Json.Nodes;
using Games.XocDia.C5;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.XocDia.C5;

/// <summary>
/// A C5 Xóc Đĩa version's part of one page's game socket (docs/THIET-KE-XOC-DIA-C5.md §4–§5): what it has told the page, the frames of
/// each change and heartbeat, and the page's commands. Called on the socket's one work loop, one call at a time: no lock. Money only through
/// the desk; what it tells of money it read after the money's COMMIT.
/// </summary>
internal sealed class XocDiaC5Seat<TVersion>(C5LiveSocket socket, XocDiaC5Game<TVersion> game) : IC5LiveSeat
    where TVersion : IXocDiaC5Version
{
    /// <summary>The rounds of a player's own bet history the popup is shown (the owner's XC9).</summary>
    public const int HistoryRounds = 30;

    /// <summary>The most lines of one bet: the page sends one a gate, seven at most (its rebet and its x2, r005/C5XDLTableManager.ts:178-194).</summary>
    public const int MostLines = 7;

    /// <summary>The tippers 114 lists: the popup shows ten (r002/C5XDLRankPopup.ts:175).</summary>
    public const int TopTippers = 10;

    private bool _opened;
    private XocDiaC5Scene? _last;

    /// <summary>The Dealer round whose 104 this page was told (or had seen the end of when it opened).</summary>
    private long _winTold = -1;

    /// <summary>Our round and the player's totals on it as last told (103, or 100's <c>userBets</c>).</summary>
    private long? _stakesRound;
    private IReadOnlyDictionary<short, long> _stakesTold = new Dictionary<short, long>();

    /// <summary>Our round a bet of this page MAY be in (no answer to its COMMIT): its totals are read again at the next tell.</summary>
    private long? _resync;

    /// <summary>When each pop of the last jackpot history (117) told popped: its details (118) say it when our table had no round on it.</summary>
    private Dictionary<long, DateTimeOffset> _poppedAt = [];

    /// <summary>The most pages of the jackpot history the page may ask (five pops a page).</summary>
    public const int MostJackpotPages = 200;

    public async Task TellAsync(LiveTableView view, bool heartbeat, CancellationToken stop)
    {
        // The scene is remembered as the table has it; the virtual table's guests are added to what is shown, each time anew.
        var now = game.Time.GetUtcNow();
        var scene = XocDiaC5Frames.SceneOf(view, now, game.Timing, _last, game.Table.Jackpot);
        var shown = game.Shown(scene, now);
        if (!_opened)
        {
            if (!await OpenAsync(view, scene, shown, stop))
            {
                // Its balance could not be read: nothing told yet — the next tell (a second at most) tries again.
                return;
            }
        }

        socket.Send(socket.WithRoundId(XocDiaC5Frames.RoundUpdate(shown), shown.RoundNumber));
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
            case XocDiaC5Wire.Bet:
                await BetAsync(command, stop);
                break;

            case XocDiaC5Wire.Tip:
                await TipAsync(command, stop);
                break;

            case XocDiaC5Wire.BetHistory:
                await TellHistoryAsync(stop);
                break;

            case XocDiaC5Wire.TopTip:
                await TellTopTippersAsync(stop);
                break;

            case XocDiaC5Wire.JackpotHistory when game.Table.Jackpot:
                await TellJackpotHistoryAsync(command, stop);
                break;

            case XocDiaC5Wire.JackpotHistoryDetails when game.Table.Jackpot:
                await TellJackpotDetailsAsync(command, stop);
                break;
        }
    }

    /// <summary>
    /// The page's opening: 100 with its balance (never a 0 for a balance not read — CLAUDE.md rule 20), the Dealer's results and the player's
    /// bets on the round told. A Dealer result that is out with our round of it ended was seen whole before the page came: its 104 is not told.
    /// </summary>
    private async Task<bool> OpenAsync(LiveTableView view, XocDiaC5Scene scene, XocDiaC5Scene shown, CancellationToken stop)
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

        socket.Send(socket.WithRoundId(XocDiaC5Frames.Initial(game.Table, shown, socket.Session.DisplayName, balance, view.Results, userBets), shown.RoundNumber));
        if (scene.State == XocDiaC5Wire.Result && scene.Round is null or { Status: LiveBetRoundStatus.Settled or LiveBetRoundStatus.Voided })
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
    private async Task TellWinAsync(XocDiaC5Scene scene, CancellationToken stop)
    {
        if (scene.State != XocDiaC5Wire.Result || scene.ResultRaw is not { } raw || scene.RoundNumber == _winTold
            || scene.Round is { Status: not (LiveBetRoundStatus.Settled or LiveBetRoundStatus.Voided) })
        {
            return;
        }

        IReadOnlyDictionary<short, long> wins = new Dictionary<short, long>();
        (string, long)? jackpot = null;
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
                if (standing.Returned is { } returned && XocDiaC5Frames.GateReturns(game.Rules, raw, standing.Stakes, returned) is { } returns)
                {
                    wins = XocDiaC5Frames.Wins(returns);
                }
                else
                {
                    XocDiaC5Log.DoesNotAddUp(game.Logger, game.Table.Name, round.Id, socket.PlayerId);
                }
            }

            // A pop the upstream said on a slot of one tier: the player's own share, decided and paid by the core before the round settled. Its
            // flag on a slot of one NUMBER whose bonus gate the bowl wins is the slot's multiplier, no pop: no share to wait for there, the 104
            // goes as it is (waiting would hold it back for good).
            if (scene.IsJackpot && round.Status == LiveBetRoundStatus.Settled && bet
                && global::Games.XocDia.C5Jackpot.XocDiaC5JackpotSlot.TryRead(scene.JackpotSlot, out var slot) && slot.Tier is not null)
            {
                if (await JackpotShareAsync(scene, stop) is not { } share)
                {
                    return;
                }

                jackpot = share.Amount > 0 ? share : null;
            }
        }

        socket.Send(socket.WithRoundId(XocDiaC5Frames.WinResult(raw, wins, jackpot), scene.RoundNumber));
        _winTold = scene.RoundNumber;
        if (bet && await BalanceAsync(stop) is { } balance)
        {
            socket.Send(XocDiaC5Frames.Balance(balance));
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
            socket.Refuse(C5Refusal.Bet(LiveBetRefusal.Malformed), XocDiaC5Frames.Error("Cược không hợp lệ"));
            return;
        }

        var answer = await game.Desk.BetAsync(game.GameId, socket.PlayerId, socket.LoginId, lines, stop);
        if (answer.Banned is { } banned)
        {
            // Banned from this game by the admin (part B2, gate G5): its words, nothing sent.
            socket.Refuse(C5Refusal.BetBanned, XocDiaC5Frames.Error(banned));
            return;
        }

        if (answer.NoRound)
        {
            socket.Refuse(C5Refusal.Bet(LiveBetRefusal.RoundClosed), XocDiaC5Frames.Error(RefusalWords(LiveBetRefusal.RoundClosed)));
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
                    socket.Send(XocDiaC5Frames.Balance(balance));
                }
            }
            else
            {
                socket.Refuse(C5Refusal.Bet(said.Refusal ?? LiveBetRefusal.RoundClosed), XocDiaC5Frames.Error(RefusalWords(said.Refusal ?? LiveBetRefusal.RoundClosed)));
            }
        }
        else if (placement.MayBeTaken)
        {
            // Nobody knows (CLAUDE.md §3.2 rule 10): nothing said; the next tell reads the round's truth.
            _resync = answer.RoundId;
        }
        else
        {
            socket.Refuse(C5Refusal.BetBusy, XocDiaC5Frames.Error("Hệ thống bận, vui lòng thử lại"));
        }
    }

    /// <summary>
    /// 201: a gift of the page's (<see cref="XocDiaC5Wire.Gifts"/>) tipped in real coins, the player's main account to the house's tips (the
    /// core's tip, docs/HUONG-DAN-VIET-GAME-LIVE.md §2.6). Taken ⇒ the balance after it — the room's chat is told the tip by the core
    /// (DEALER_TIPS). Refused ⇒ said (the page reads no error frame: it checked the balance itself before it sent, r001/C5XDLGiftPopup.ts:145).
    /// Nobody knows ⇒ nothing said, never tipped again: the page reads its balance after a tip anyway (r006/C5XDLNetWorkHandler.ts:158).
    /// </summary>
    private async Task TipAsync(JsonObject command, CancellationToken stop)
    {
        if (GiftOf(command) is not { } amount)
        {
            socket.Refuse(C5Refusal.Tip(LiveTipRefusal.Malformed), XocDiaC5Frames.Error(TipRefusalWords(LiveTipRefusal.Malformed)));
            return;
        }

        var answer = await game.Desk.TipAsync(game.GameId, socket.Session, amount, stop);
        if (answer.Banned is { } banned)
        {
            socket.Refuse(C5Refusal.TipBanned, XocDiaC5Frames.Error(banned));
            return;
        }

        switch (answer.Fate)
        {
            case LiveTipFate.Taken:
                if (answer.Balance is { } balance)
                {
                    socket.Send(XocDiaC5Frames.Balance(balance));
                }

                break;

            case LiveTipFate.Refused:
                socket.Refuse(C5Refusal.Tip(answer.Refusal ?? LiveTipRefusal.Malformed), XocDiaC5Frames.Error(TipRefusalWords(answer.Refusal ?? LiveTipRefusal.Malformed)));
                break;

            case LiveTipFate.Busy:
                socket.Refuse(C5Refusal.TipBusy, XocDiaC5Frames.Error("Hệ thống bận, vui lòng thử lại"));
                break;
        }
    }

    /// <summary>
    /// 216 ⇒ 114: the business day's top tippers, test accounts left out (the core's). A read that failed tells nothing — never an empty
    /// ranking that is not the day's (CLAUDE.md rule 20); the page asks again at its ranking button.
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

        socket.Send(XocDiaC5Frames.TipRanking(tippers));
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

        socket.Send(XocDiaC5Frames.BetHistory(game.Rules, rounds.Rounds, round => XocDiaC5Log.DoesNotAddUp(game.Logger, game.Table.Name, round.RoundId, socket.PlayerId)));
    }

    /// <summary>
    /// The player's share of the pop of <paramref name="scene"/>'s round, under its tier's key: 0 when it had none; null when the pop could not
    /// be read - 104 waits for the next tell (never told a share that is not the core's).
    /// </summary>
    private async Task<(string TierKey, long Amount)?> JackpotShareAsync(XocDiaC5Scene scene, CancellationToken stop)
    {
        if (!global::Games.XocDia.C5Jackpot.XocDiaC5JackpotSlot.TryRead(scene.JackpotSlot, out var slot) || slot.Tier is not { } tier)
        {
            return null;
        }

        LiveJackpotPop? pop;
        try
        {
            pop = await game.Database.BoundedAsync(token => game.Jackpots.ReadPopAsync(game.GameId, scene.RoundNumber, token), stop);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            Failed(ex);
            return null;
        }

        var won = pop?.Shares.Where(share => share.Wallet && share.PersonId == socket.PlayerId).Sum(share => share.Won) ?? 0;
        return (XocDiaC5Frames.TierKey(tier), won);
    }

    /// <summary>219 to 117: a page of the jackpot's pops (the core's record of every pop the upstream said, newest first). A failed read tells nothing.</summary>
    private async Task TellJackpotHistoryAsync(JsonObject command, CancellationToken stop)
    {
        var page = PageOf(command, "page", MostJackpotPages);
        LiveSunwinPops pops;
        try
        {
            pops = await game.Database.BoundedAsync(
                token => game.Jackpots.ReadSunwinPopsAsync(game.GameId, (page - 1) * XocDiaC5Wire.JackpotHistoryPage, XocDiaC5Wire.JackpotHistoryPage, 100, token), stop);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            Failed(ex);
            return;
        }

        _poppedAt = pops.Pops.ToDictionary(pop => pop.SessionId, pop => pop.PoppedAt);
        socket.Send(XocDiaC5Frames.JackpotHistory(pops));
    }

    /// <summary>220 to 118: one pop's winners at our table, a page of twenty. A round that is no number, or a failed read, tells nothing.</summary>
    private async Task TellJackpotDetailsAsync(JsonObject command, CancellationToken stop)
    {
        if (command["roundId"] is not JsonValue id || !id.TryGetValue<string>(out var text)
            || !long.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var sessionId))
        {
            return;
        }

        LiveJackpotPop? pop;
        try
        {
            pop = await game.Database.BoundedAsync(token => game.Jackpots.ReadPopAsync(game.GameId, sessionId, token), stop);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            Failed(ex);
            return;
        }

        var page = PageOf(command, "playerBetsPage", int.MaxValue / XocDiaC5Wire.JackpotDetailsPage);
        socket.Send(XocDiaC5Frames.JackpotHistoryDetails(sessionId, _poppedAt.TryGetValue(sessionId, out var at) ? at : null, pop, page));
    }

    /// <summary>A page number of a command: 1 when missing or not a whole number, at most <paramref name="most"/>.</summary>
    internal static int PageOf(JsonObject command, string name, int most)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command[name] is JsonValue value && value.TryGetValue<int>(out var page) ? Math.Clamp(page, 1, most) : 1;
    }

    private void Told(long roundId, IReadOnlyDictionary<short, long> stakes)
    {
        _stakesRound = roundId;
        _stakesTold = stakes;
        socket.Send(XocDiaC5Frames.BetAccepted(stakes));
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
            XocDiaC5Log.ReadFailed(game.Logger, exception, game.Table.Name, socket.PlayerId, heldBack);
        }
    }

    /// <summary>
    /// The lines of a 200 (r006/C5XDLNetWorkHandler.ts:124-131; r005/C5XDLTableManager.ts:157-194): <c>bets</c>, one to seven
    /// <c>{type, amount}</c>, each a gate's wire name and a whole positive amount the page could hold. Anything else: no bet at all.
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
                || bet["type"] is not JsonValue type || !type.TryGetValue<string>(out var name) || !XocDiaC5Gates.TryParseWireName(name, out var gate)
                || bet["amount"] is not JsonValue amount || !amount.TryGetValue<long>(out var value)
                || value <= 0 || value > Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount)
            {
                return null;
            }

            lines.Add(new LiveBetLine(XocDiaC5Gates.GateOf(gate), value));
        }

        return lines;
    }

    /// <summary>The amount of a 201 (r006/C5XDLNetWorkHandler.ts:150-159): one of the page's gifts, or none — never a tip of another amount.</summary>
    internal static long? GiftOf(JsonObject command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command["amount"] is JsonValue amount && amount.TryGetValue<long>(out var value) && XocDiaC5Wire.Gifts.Contains(value) ? value : null;
    }

    /// <summary>What a refused tip is told.</summary>
    internal static string TipRefusalWords(LiveTipRefusal refusal) => refusal switch
    {
        LiveTipRefusal.InsufficientFunds => "Số dư của bạn không đủ",
        LiveTipRefusal.SessionEnded => "Phiên đăng nhập đã kết thúc",
        LiveTipRefusal.GameClosed => "Bàn đang tạm đóng",
        _ => "Quà tặng không hợp lệ",
    };

    /// <summary>What a refused bet is told (the page reads none of it: it said its own words before it sent, r005/C5XDLNoti.ts).</summary>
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
