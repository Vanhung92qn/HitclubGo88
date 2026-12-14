using System.Text.Json.Nodes;
using Games.Baccarat.Live;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Baccarat.Live;

/// <summary>
/// Baccarat Live's part of one page's game socket (docs/THIET-KE-BACCARAT-LIVE.md §4–§6): what it has told the page, the frames of each
/// change and heartbeat, and the page's commands. Called on the socket's one work loop, one call at a time: no lock. Money only through the
/// desk; what it tells of money it read after the money's COMMIT. The page reads its balance from the REST refresh-money alone (it reads no
/// 102: r000/C5_BaccaratLiveWebSocketHandler.ts:21-56) — after a 103, a 104 and its own tip's chat line —, so no balance is told here.
/// </summary>
internal sealed class BaccaratLiveSeat(C5LiveSocket socket, BaccaratLiveGame game) : IC5LiveSeat
{
    /// <summary>The rounds of a player's own bet history the popup is shown (the owner's Q12).</summary>
    public const int HistoryRounds = 20;

    /// <summary>The most lines of one bet: one a gate, five at most (its rebet and its x2, r000/C5_BaccaratLiveController.ts:779-794).</summary>
    public const int MostLines = 5;

    /// <summary>The tippers 114 lists: the popup shows ten.</summary>
    public const int TopTippers = 10;

    /// <summary>The furthest 117 page asked for: the skip it makes stays a small number whatever the page sends.</summary>
    public const int MostJackpotPages = 10_000;

    private bool _opened;
    private BaccaratLiveScene? _last;

    /// <summary>The Dealer round whose 104 this page was told (or had seen the end of when it opened).</summary>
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
        var scene = BaccaratLiveFrames.SceneOf(view, now, game.Timing, _last);
        var shown = game.Shown(scene, now);
        if (!_opened && !await OpenAsync(view, scene, shown, stop))
        {
            // The player's bets could not be read: nothing told yet — the next tell (a second at most) tries again.
            return;
        }

        socket.Send(BaccaratLiveFrames.RoundUpdate(shown));
        _last = scene;
        await ResyncAsync(stop);
        await TellFinishAsync(scene, stop);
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
            case BaccaratLiveWire.Bet:
                await BetAsync(command, stop);
                break;
            case BaccaratLiveWire.Tip:
                await TipAsync(command, stop);
                break;
            case BaccaratLiveWire.BetHistory:
                await TellHistoryAsync(stop);
                break;
            case BaccaratLiveWire.TopTip:
                await TellTopTippersAsync(stop);
                break;
            case BaccaratLiveWire.JackpotHistory:
                await TellJackpotHistoryAsync(command, stop);
                break;
            case BaccaratLiveWire.JackpotDetail:
                await TellJackpotDetailAsync(command, stop);
                break;
        }
    }

    /// <summary>
    /// The page's opening: 100 with the Dealer's results and the player's bets on the round told, and its balance on a page that reads it
    /// there (<see cref="C5Extras.Balance"/>; never a 0 for one not read — CLAUDE.md rule 20). A Dealer result that is out with our round
    /// of it ended was seen whole before the page came: its 104 is not told.
    /// </summary>
    private async Task<bool> OpenAsync(LiveTableView view, BaccaratLiveScene scene, BaccaratLiveScene shown, CancellationToken stop)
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

        var initial = BaccaratLiveFrames.Initial(shown, socket.Session.DisplayName, view.Results, userBets);
        if (balance is { } read)
        {
            initial["balance"] = read;
        }

        socket.Send(initial);
        if (scene.State == BaccaratLiveWire.ShowResults && scene.Round is null or { Status: LiveBetRoundStatus.Settled or LiveBetRoundStatus.Voided })
        {
            _finishTold = scene.RoundNumber;
        }

        _opened = true;
        return true;
    }

    /// <summary>
    /// 104, once a Dealer round, to every page at the table once its result shows and our round of it has ended (or there is none): the
    /// player's winning gates, or <c>{}</c> (the page reads its balance on it either way — a refund shows). A round frozen to void waits for
    /// its refund. The road grows by the 104 alone (r000/C5_BaccaratLiveController.ts:646), so a page at the table hears every result. A
    /// round the upstream said popped tells every page so, and a player who bet on it its own share of the pop (the core's).
    /// </summary>
    private async Task TellFinishAsync(BaccaratLiveScene scene, CancellationToken stop)
    {
        if (scene.State != BaccaratLiveWire.ShowResults || scene.Result is not { } result || scene.ResultRaw is not { } raw
            || scene.RoundNumber == _finishTold
            || scene.Round is { Status: not (LiveBetRoundStatus.Settled or LiveBetRoundStatus.Voided) })
        {
            return;
        }

        IReadOnlyDictionary<short, long> wins = new Dictionary<short, long>();
        long jackpotWon = 0;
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
                    BaccaratLiveGame.Log.DoesNotAddUp(game.Logger, round.Id, socket.PlayerId);
                }

                // A pop the upstream said: the player's own share, decided and paid by the core before the round settled.
                if (scene.IsJackpot)
                {
                    if (await JackpotWonAsync(scene.RoundNumber, stop) is not { } won)
                    {
                        return;
                    }

                    jackpotWon = won;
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

        socket.Send(BaccaratLiveFrames.Finish(scene.RoundNumber, result, raw, wins, scene.IsJackpot, jackpotWon));
        _finishTold = scene.RoundNumber;
        if (bet)
        {
            // Read Settled or Voided above: the round's settlement or refund has committed.
            await C5Balance.TellAfterRoundAsync(socket, game.Database, game.Ledger, Failed, stop);
        }
    }

    /// <summary>
    /// The player's share of the pop of the Dealer round <paramref name="roundNumber"/>: 0 when it had none; null when the pop could not be
    /// read — the 104 waits for the next tell (never a share that is not the core's).
    /// </summary>
    private async Task<long?> JackpotWonAsync(long roundNumber, CancellationToken stop)
    {
        LiveJackpotPop? pop;
        try
        {
            pop = await game.Database.BoundedAsync(token => game.Jackpots.ReadPopAsync(game.GameId, roundNumber, token), stop);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            Failed(ex);
            return null;
        }

        return pop?.Shares.Where(share => share.Wallet && share.PersonId == socket.PlayerId).Sum(share => share.Won) ?? 0;
    }

    /// <summary>219 to 117: a page of the table's pops (the core's record of every pop the upstream said, newest first). A failed read tells nothing.</summary>
    private async Task TellJackpotHistoryAsync(JsonObject command, CancellationToken stop)
    {
        var page = PageOf(command, "page", MostJackpotPages);
        LiveSunwinPops pops;
        try
        {
            pops = await game.Database.BoundedAsync(
                token => game.Jackpots.ReadSunwinPopsAsync(
                    game.GameId, (page - 1) * BaccaratLiveWire.JackpotHistoryPage, BaccaratLiveWire.JackpotHistoryPage, sharesEach: 0, token),
                stop);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            Failed(ex);
            return;
        }

        socket.Send(BaccaratLiveFrames.JackpotHistory(pops));
    }

    /// <summary>220 to 118: one pop's winners at our table, a page of seven. A round that is no number, or a failed read, tells nothing.</summary>
    private async Task TellJackpotDetailAsync(JsonObject command, CancellationToken stop)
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

        socket.Send(BaccaratLiveFrames.JackpotDetail(pop, PageOf(command, "playerBetsPage", int.MaxValue / BaccaratLiveWire.JackpotDetailPage)));
    }

    /// <summary>A page number of a command: 1 when missing or not a whole number, at most <paramref name="most"/>.</summary>
    internal static int PageOf(JsonObject command, string name, int most)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command[name] is JsonValue value && value.TryGetValue<int>(out var page) ? Math.Clamp(page, 1, most) : 1;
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
            socket.Refuse(C5Refusal.Bet(LiveBetRefusal.Malformed), BaccaratLiveFrames.Refused(RefusalWords(LiveBetRefusal.Malformed)));
            return;
        }

        var answer = await game.Desk.BetAsync(game.GameId, socket.PlayerId, socket.LoginId, lines, stop);
        if (answer.Banned is { } banned)
        {
            // Banned from this game by the admin (part B2, gate G5): its words, nothing sent.
            socket.Refuse(C5Refusal.BetBanned, BaccaratLiveFrames.Refused(banned));
            return;
        }

        if (answer.NoRound)
        {
            socket.Refuse(C5Refusal.Bet(LiveBetRefusal.RoundClosed), BaccaratLiveFrames.Refused(RefusalWords(LiveBetRefusal.RoundClosed)));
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
                socket.Refuse(C5Refusal.Bet(said.Refusal ?? LiveBetRefusal.RoundClosed), BaccaratLiveFrames.Refused(RefusalWords(said.Refusal ?? LiveBetRefusal.RoundClosed)));
            }
        }
        else if (placement.MayBeTaken)
        {
            // Nobody knows (CLAUDE.md §3.2 rule 10): nothing said; the next tell reads the round's truth.
            _resync = answer.RoundId;
        }
        else
        {
            socket.Refuse(C5Refusal.BetBusy, BaccaratLiveFrames.Refused(Busy));
        }
    }

    /// <summary>
    /// 201: a gift of the page's (<see cref="BaccaratLiveWire.Gifts"/>) tipped in real coins, the player's main account to the house's tips
    /// (the core's tip, docs/HUONG-DAN-VIET-GAME-LIVE.md §2.6). Taken ⇒ nothing here: the core tells the room's chat the tip
    /// (DEALER_TIPS), and the page reads its balance on its own name's tip line (r002/C5BCL_ChatController.ts:125). Refused ⇒ 406, which the
    /// page shows. Nobody knows ⇒ nothing said, never tipped again.
    /// </summary>
    private async Task TipAsync(JsonObject command, CancellationToken stop)
    {
        if (GiftOf(command) is not { } amount)
        {
            socket.Refuse(C5Refusal.Tip(LiveTipRefusal.Malformed), BaccaratLiveFrames.Refused(TipRefusalWords(LiveTipRefusal.Malformed)));
            return;
        }

        var answer = await game.Desk.TipAsync(game.GameId, socket.Session, amount, stop);
        if (answer.Banned is { } banned)
        {
            socket.Refuse(C5Refusal.TipBanned, BaccaratLiveFrames.Refused(banned));
            return;
        }

        switch (answer.Fate)
        {
            case LiveTipFate.Refused:
                socket.Refuse(C5Refusal.Tip(answer.Refusal ?? LiveTipRefusal.Malformed), BaccaratLiveFrames.Refused(TipRefusalWords(answer.Refusal ?? LiveTipRefusal.Malformed)));
                break;
            case LiveTipFate.Busy:
                socket.Refuse(C5Refusal.TipBusy, BaccaratLiveFrames.Refused(Busy));
                break;
        }
    }

    /// <summary>
    /// 216 ⇒ 114: the business day's top tippers, test accounts left out (the core's). A read that failed tells nothing — never an empty
    /// ranking that is not the day's (CLAUDE.md rule 20); the page asks again at its next opening.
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

        socket.Send(BaccaratLiveFrames.BetHistory(game.Rules, rounds.Rounds, round => BaccaratLiveGame.Log.DoesNotAddUp(game.Logger, round.RoundId, socket.PlayerId)));
    }

    private void Told(long roundId, IReadOnlyDictionary<short, long> stakes)
    {
        _stakesRound = roundId;
        _stakesTold = stakes;
        socket.Send(BaccaratLiveFrames.BetAccepted(stakes));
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
            BaccaratLiveGame.Log.ReadFailed(game.Logger, exception, socket.PlayerId, heldBack);
        }
    }

    /// <summary>The words of a request nothing was done for (a busy writer, no answer of a full queue): the page asks again.</summary>
    internal const string Busy = "Hệ thống bận, vui lòng thử lại";

    /// <summary>
    /// The lines of a 200 (r000/C5_BaccaratLiveWebSocketHandler.ts:59-66; r000/C5_BaccaratLiveBetButton.ts:75-85): <c>bets</c>, one to five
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
                || bet["type"] is not JsonValue type || !type.TryGetValue<string>(out var name) || !BaccaratLiveGates.TryGateOf(name, out var gate)
                || bet["amount"] is not JsonValue amount || !amount.TryGetValue<long>(out var value)
                || value <= 0 || value > Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount)
            {
                return null;
            }

            lines.Add(new LiveBetLine(BaccaratLiveGates.Stored(gate), value));
        }

        return lines;
    }

    /// <summary>The amount of a 201 (r000/C5_BaccaratLiveWebSocketHandler.ts:68-76): one of the page's gifts, or none — never a tip of another amount.</summary>
    internal static long? GiftOf(JsonObject command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command["amount"] is JsonValue amount && amount.TryGetValue<long>(out var value) && BaccaratLiveWire.Gifts.Contains(value) ? value : null;
    }

    /// <summary>What a refused tip is told (406; the page's own check says "Số dư không đủ để tip!", r000/C5_BaccaratLiveController.ts:797).</summary>
    internal static string TipRefusalWords(LiveTipRefusal refusal) => refusal switch
    {
        LiveTipRefusal.InsufficientFunds => "Số dư không đủ để tip!",
        LiveTipRefusal.SessionEnded => "Phiên đăng nhập đã kết thúc",
        LiveTipRefusal.GameClosed => "Bàn đang tạm đóng",
        _ => "Quà tặng không hợp lệ",
    };

    /// <summary>
    /// What a refused bet is told (406, shown as it is): the page's own words where it has them (r000/C5_BaccaratLiveController.ts:770, 776,
    /// 792 — the owner's Q11).
    /// </summary>
    internal static string RefusalWords(LiveBetRefusal refusal) => refusal switch
    {
        LiveBetRefusal.RoundClosed => "Hết thời gian cược!",
        LiveBetRefusal.InsufficientFunds => "Số dư không đủ để đặt cược!",
        LiveBetRefusal.OverGateLimit => "Bạn không thể cược quá 500M một cửa!",
        LiveBetRefusal.OverRoundLimit => "Vượt mức cược tối đa của ván",
        LiveBetRefusal.BelowLeast => "Cược tối thiểu 10K",
        LiveBetRefusal.SessionEnded => "Phiên đăng nhập đã kết thúc",
        _ => "Cược không hợp lệ",
    };

    private static bool Same(IReadOnlyDictionary<short, long> left, IReadOnlyDictionary<short, long> right) =>
        left.Count == right.Count && left.All(entry => right.TryGetValue(entry.Key, out var amount) && amount == entry.Value);
}
