using System.Globalization;
using System.Text.Json.Nodes;
using Games.Baccarat;
using Games.Baccarat.Live;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Baccarat.Live;

/// <summary>
/// The Dealer round the page is told, and how (docs/THIET-KE-BACCARAT-LIVE.md §4.1): its number and the one before it, the page's state
/// and seconds, the dealer, the result once in, the money on it, the jackpot shown — and our round of it, if there is one.
/// </summary>
/// <param name="LastRoundNumber">The Dealer round before it: the page's <c>lastRoundId</c>, as the upstream says it in every state.</param>
/// <param name="Result">The Dealer's round read by the rules, only in <see cref="BaccaratLiveWire.ShowResults"/>; <paramref name="ResultRaw"/> beside it.</param>
/// <param name="Jackpot">The jackpot the page shows: the upstream's, when the mirror holds it; 0 otherwise (the owner's Q5/Q11, display only).</param>
/// <param name="Round">Our round on this Dealer round; null when we have none (opened late, the game's switch closed).</param>
/// <param name="IsJackpot">Whether the upstream said the round popped its jackpot (the mirror's <c>is_jackpot</c>), only with the result shown.</param>
internal sealed record BaccaratLiveScene(
    long RoundNumber,
    long LastRoundNumber,
    string State,
    int Timer,
    string DealerName,
    BaccaratLiveResult? Result,
    string? ResultRaw,
    IReadOnlyDictionary<short, long> TableBets,
    int Players,
    long Jackpot,
    LiveBetRoundRecord? Round,
    bool IsJackpot = false)
{
    /// <summary>Nothing to tell yet: no Dealer round has been seen.</summary>
    public static BaccaratLiveScene None { get; } =
        new(0, 0, BaccaratLiveWire.Locked, 0, "", null, null, new Dictionary<short, long>(), 0, 0, null);
}

/// <summary>
/// Baccarat Live's frames, built from the table as this host read it (docs/THIET-KE-BACCARAT-LIVE.md §4; the contract:
/// docs/HOP-DONG-BACCARAT-LIVE.md §3). Pure: the clock is handed in, nothing is read or sent here.
/// </summary>
internal static class BaccaratLiveFrames
{
    /// <summary>The shortest betting the page is shown: under it the page reads <c>locked</c>, so its last <c>betting</c> is gone before our close.</summary>
    public static readonly TimeSpan LeastShownBetting = TimeSpan.FromSeconds(1);

    /// <summary>The Dealer results the opening frame carries: as many as the upstream's (its <c>history</c>, 10 rounds — the live capture).</summary>
    public const int HistoryLength = 10;

    /// <summary>
    /// The scene to tell now (§4.1). A new Dealer round with no round of ours yet, while the driver can still open one, is not told yet: the
    /// page goes on with the round it was shown, so a round does not start with a flash of "Ngưng đặt cược!".
    /// </summary>
    public static BaccaratLiveScene SceneOf(LiveTableView view, DateTimeOffset now, LiveRoundTiming timing, BaccaratLiveScene? last)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(timing);
        var table = view.Table;
        if (table.Dealer is not { } dealer)
        {
            return last ?? BaccaratLiveScene.None;
        }

        var ours = table.Round is { } round && round.SessionId == dealer.SessionId ? round : null;
        if (ours is null && !dealer.ResultIn && last is not null && last.RoundNumber != dealer.SessionId
            && dealer.ClosesAt is { } closes && now < closes - timing.CloseMargin - timing.LeastWindow)
        {
            return last.State == BaccaratLiveWire.Betting ? last with { State = BaccaratLiveWire.Locked, Timer = 0 } : last;
        }

        var result = dealer.ResultIn ? BaccaratLiveResult.TryRead(dealer.ResultRaw) : null;
        string state;
        var timer = 0;
        if (dealer.ResultIn)
        {
            // A result is in: no betting, whatever our round says; a result the rules cannot read is not shown.
            state = result is null ? BaccaratLiveWire.Locked : BaccaratLiveWire.ShowResults;
        }
        else if (ours is { Status: LiveBetRoundStatus.Open } open && open.ClosesAt - now >= LeastShownBetting)
        {
            state = BaccaratLiveWire.Betting;
            timer = (int)Math.Floor((open.ClosesAt - now).TotalSeconds);
        }
        else
        {
            state = BaccaratLiveWire.Locked;
        }

        var shown = state == BaccaratLiveWire.ShowResults;
        return new BaccaratLiveScene(
            dealer.SessionId,
            LastRoundOf(dealer.SessionId, view.Results),
            state,
            timer,
            dealer.DealerName ?? "",
            shown ? result : null,
            shown ? dealer.ResultRaw : null,
            ours is null ? new Dictionary<short, long>() : Positive(table.Totals),
            ours is null ? 0 : table.Players,
            dealer.JackpotAmount ?? 0,
            ours,
            shown && dealer.IsJackpot);
    }

    /// <summary>
    /// The Dealer round before <paramref name="roundNumber"/>: the newest other result, or the number before it. The page tests whether
    /// <c>roundId</c>'s number contains <c>lastRoundId</c>'s (r000/C5_BaccaratLiveController.ts:600-602) — never, as with the upstream
    /// (whose <c>lastRoundId</c> is the round before in every state): two different round numbers of as many digits never contain each
    /// other, nor does a number its smaller predecessor of fewer digits. Its result is shown by the 104 alone, once.
    /// </summary>
    public static long LastRoundOf(long roundNumber, IReadOnlyList<LiveResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        foreach (var result in results)
        {
            if (result.SessionId != roundNumber)
            {
                return result.SessionId;
            }
        }

        return Math.Max(roundNumber - 1, 0);
    }

    /// <summary>A round's id on the wire: <c>"77778-&lt;n&gt;"</c>.</summary>
    public static string RoundId(long roundNumber) => BaccaratLiveWire.RoundIdPrefix + roundNumber.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The scene with the virtual table's guests on it (docs/THIET-KE-BACCARAT-LIVE.md §7): their money added to each gate's, their number
    /// to the players'. Display only.
    /// </summary>
    public static BaccaratLiveScene WithGuests(BaccaratLiveScene scene, IReadOnlyDictionary<short, long> totals, int players)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(totals);
        if (players == 0 && totals.Count == 0)
        {
            return scene;
        }

        var merged = new Dictionary<short, long>(scene.TableBets);
        foreach (var (gate, amount) in totals)
        {
            merged[gate] = merged.GetValueOrDefault(gate) + amount;
        }

        return scene with { TableBets = merged, Players = scene.Players + players };
    }

    /// <summary>
    /// 100 SUBSCRIBE_INFO (r000/C5_BaccaratLiveController.ts:532-555): who the page is, the chat room it must use from now on, the Dealer's
    /// last results NEWEST FIRST (the page turns them over, CTL:544-549), and the player's own bets on the round told. The rest as the
    /// upstream sends it (the live capture).
    /// </summary>
    public static JsonObject Initial(BaccaratLiveScene scene, string user, IReadOnlyList<LiveResult> results, IReadOnlyDictionary<short, long> userBets)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(results);
        var history = new JsonArray();
        foreach (var result in results)
        {
            if (history.Count == HistoryLength)
            {
                break;
            }

            if (BaccaratLiveResult.TryRead(result.ResultRaw) is not null)
            {
                history.Add(new JsonObject
                {
                    ["result"] = result.ResultRaw,
                    ["roundId"] = RoundId(result.SessionId),
                    ["roundNumber"] = result.SessionId,
                });
            }
        }

        return new JsonObject
        {
            ["code"] = BaccaratLiveWire.Initial,
            ["chatRoomId"] = BaccaratLiveWire.ChatRoomId,
            ["history"] = history,
            ["jackpotAmounts"] = Jackpot(scene.Jackpot),
            ["players"] = scene.Players,
            ["roundId"] = RoundId(scene.RoundNumber),
            ["roundNumber"] = scene.RoundNumber,
            ["state"] = scene.State,
            ["tableId"] = BaccaratLiveWire.TableId,
            ["user"] = user,
            ["userBets"] = ByGate(userBets),
        };
    }

    /// <summary>
    /// 101 UPDATE_BET_INFO (r000/C5_BaccaratLiveController.ts:586-640) as the upstream sends it: <c>timer</c> the seconds while betting, 0
    /// when locked, none when the results show; <c>tableBets</c> and <c>jackpotAmounts</c> always (the page reads both every time);
    /// <c>cards</c> and <c>result</c> only when the results show.
    /// </summary>
    public static JsonObject RoundUpdate(BaccaratLiveScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var frame = new JsonObject
        {
            ["code"] = BaccaratLiveWire.RoundUpdate,
            ["tableId"] = BaccaratLiveWire.TableId,
            ["roundId"] = RoundId(scene.RoundNumber),
            ["roundNumber"] = scene.RoundNumber,
            ["state"] = scene.State,
        };
        if (scene.State != BaccaratLiveWire.ShowResults)
        {
            frame["timer"] = scene.State == BaccaratLiveWire.Betting ? scene.Timer : 0;
        }

        frame["dealerName"] = scene.DealerName;
        frame["players"] = scene.Players;
        frame["jackpotAmounts"] = Jackpot(scene.Jackpot);
        frame["tableBets"] = ByGate(scene.TableBets);
        if (scene.Result is { } result)
        {
            frame["cards"] = new JsonObject
            {
                ["P"] = new JsonArray([.. result.Coup.Player.Select(card => (JsonNode)BaccaratLiveResult.CardText(card))]),
                ["B"] = new JsonArray([.. result.Coup.Banker.Select(card => (JsonNode)BaccaratLiveResult.CardText(card))]),
            };
            frame["result"] = scene.ResultRaw;
        }

        frame["lastRoundId"] = RoundId(scene.LastRoundNumber);
        return frame;
    }

    /// <summary>103 BET_RESPONSE (r000/C5_BaccaratLiveController.ts:721-726): the player's TOTAL on each gate of the round; the page redraws from it.</summary>
    public static JsonObject BetAccepted(IReadOnlyDictionary<short, long> stakes) =>
        new() { ["code"] = BaccaratLiveWire.BetAccepted, ["bets"] = ByGate(stakes) };

    /// <summary>
    /// 104 FINISH (r000/C5_BaccaratLiveController.ts:642-696): the Dealer's result, the gates it won (<c>win_options</c>, as the upstream
    /// sends them), whether the upstream said the round popped its jackpot (<c>isJackpot</c>: every page plays the jackpot's animation,
    /// :696), and what each of the player's winning gates brought back, the stake included — <c>{}</c> for a player who won nothing (the
    /// upstream's, to everyone at the table) — with the player's own share of the pop under <c>jackpot</c> (the page adds it to its win,
    /// :693), the core's, only when it is more than 0.
    /// </summary>
    public static JsonObject Finish(
        long roundNumber, BaccaratLiveResult result, string resultRaw, IReadOnlyDictionary<short, long> wins, bool isJackpot = false, long jackpotWon = 0)
    {
        ArgumentNullException.ThrowIfNull(result);
        var win = ByGate(wins);
        if (jackpotWon > 0)
        {
            win[JackpotKey] = jackpotWon;
        }

        return new JsonObject
        {
            ["code"] = BaccaratLiveWire.Finish,
            ["roundId"] = RoundId(roundNumber),
            ["tableId"] = BaccaratLiveWire.TableId,
            ["result"] = resultRaw,
            ["win_options"] = new JsonArray([.. result.WinningGates.Select(gate => (JsonNode)BaccaratLiveGates.WireName(gate))]),
            ["isJackpot"] = isJackpot,
            ["win"] = win,
        };
    }

    /// <summary>406 INSUFFICIENT_BET (r000/C5_BaccaratLiveWebSocketHandler.ts:28-32): the page shows <c>message</c> as it is.</summary>
    public static JsonObject Refused(string message) => new() { ["code"] = BaccaratLiveWire.Refused, ["message"] = message };

    /// <summary>
    /// 114 TOP_TIP (r000/C5_BaccaratLiveWebSocketHandler.ts:48-50): the day's top tippers, best first, each its <c>displayName</c> and
    /// <c>amount</c> (r004/C5BCRL_RankView.ts bindData) — an ARRAY always: the page opens its chat on it (r002/C5BCL_ChatController.ts:82-89).
    /// </summary>
    public static JsonObject TipRanking(IReadOnlyList<LiveTipper> tippers)
    {
        ArgumentNullException.ThrowIfNull(tippers);
        return new JsonObject
        {
            ["code"] = BaccaratLiveWire.TipRanking,
            ["message"] = "Top tips",
            ["data"] = new JsonArray([.. tippers.Select(tipper => (JsonNode)new JsonObject { ["displayName"] = tipper.DisplayName, ["amount"] = tipper.Amount })]),
        };
    }

    /// <summary>The key of the jackpot: the meter's (<c>jackpotAmounts</c>, <c>jackpotProgressiveAmounts</c>) and a 104's share (<c>win</c>).</summary>
    public const string JackpotKey = "jackpot";

    /// <summary>
    /// 117 JACKPOT (r004/C5BCRL_JackpotView.ts:135-180): a page of the table's pops the core recorded (every one the upstream said, whatever
    /// our table did on it), newest first — each its round (<c>id</c>, which 220 asks back; <c>number</c>), its cards (<c>result</c>, read
    /// by the page), when it popped (<c>createdAt</c>, ISO in UTC: the page cuts it at "T" and "." and adds 7 hours) and the amount
    /// (<c>jackpotProgressiveAmounts.jackpot</c>). A pop whose amount or cards are not known is not shown (never a guess). An empty page
    /// opens no popup (the page returns before it shows) — as before any pop.
    /// </summary>
    public static JsonObject JackpotHistory(LiveSunwinPops pops)
    {
        ArgumentNullException.ThrowIfNull(pops);
        var docs = new JsonArray();
        foreach (var pop in pops.Pops)
        {
            if (pop.Jackpot is not { } amount || BaccaratLiveResult.TryRead(pop.ResultRaw) is null)
            {
                continue;
            }

            docs.Add(new JsonObject
            {
                ["id"] = pop.SessionId.ToString(CultureInfo.InvariantCulture),
                ["number"] = pop.SessionId,
                ["result"] = pop.ResultRaw,
                ["createdAt"] = Iso(pop.PoppedAt),
                ["jackpotProgressiveAmounts"] = new JsonObject { [JackpotKey] = amount },
            });
        }

        return new JsonObject
        {
            ["code"] = BaccaratLiveWire.JackpotHistoryFrame,
            ["message"] = "Jackpot history",
            ["history"] = new JsonObject { ["count"] = pops.Total, ["docs"] = docs },
        };
    }

    /// <summary>
    /// 118 JACKPOT_ITEM (r004/C5BCRL_JackpotView.ts:186-197, r004/C5BCRL_JackpotItemDetail.ts:40-50): the winners of one pop at OUR table —
    /// players and the virtual table's guests the core shared it with —, the most won first, a page of
    /// <see cref="BaccaratLiveWire.JackpotDetailPage"/>: each its name, its stake on the gate that popped and its share. None when our table
    /// had no round on it (an empty page: the page stays where it is).
    /// </summary>
    public static JsonObject JackpotDetail(LiveJackpotPop? pop, int page)
    {
        var winners = pop?.Shares.Where(share => share.Won > 0).OrderByDescending(share => share.Won).ThenBy(share => share.Name, StringComparer.Ordinal).ToList() ?? [];
        var docs = new JsonArray([.. winners.Skip((Math.Max(page, 1) - 1) * BaccaratLiveWire.JackpotDetailPage).Take(BaccaratLiveWire.JackpotDetailPage)
            .Select(share => (JsonNode)new JsonObject { ["displayName"] = share.Name, ["betAmount"] = share.Stake, ["winJpAmount"] = share.Won })]);
        return new JsonObject
        {
            ["code"] = BaccaratLiveWire.JackpotDetailFrame,
            ["message"] = "Round detail",
            ["detail"] = new JsonObject { ["players"] = new JsonObject { ["count"] = winners.Count, ["docs"] = docs } },
        };
    }

    private static string Iso(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    /// <summary>
    /// What each gate of a settled round brought back, priced by the rules on its result: the store keeps the round's total alone
    /// (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.5). Null when the gates do not add up to what was paid — never told a guess.
    /// </summary>
    public static IReadOnlyDictionary<short, long>? GateReturns(ILiveRules rules, string resultRaw, IReadOnlyDictionary<short, long> stakes, long returned)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(stakes);
        if (rules.Returns(resultRaw) is not { } returns)
        {
            return null;
        }

        var paid = new Dictionary<short, long>(stakes.Count);
        var sum = 0L;
        foreach (var (gate, stake) in stakes)
        {
            if (!returns.TryGetValue(gate, out var bp))
            {
                return null;
            }

            var back = checked(stake * bp / LiveSettlement.BasisPoints);
            paid[gate] = back;
            sum = checked(sum + back);
        }

        return sum == returned ? paid : null;
    }

    /// <summary>The gates of <paramref name="returns"/> that brought something back: 104's <c>win</c> (a tie's refund included).</summary>
    public static IReadOnlyDictionary<short, long> Wins(IReadOnlyDictionary<short, long> returns) => Positive(returns);

    /// <summary>
    /// 106 BET_HISTORY (r000/C5_BaccaratLiveController.ts:740-763): one line a gate of a SETTLED round — the page splits each line's
    /// <c>roundResult</c>, so a round with none (in play, refunded) is never sent —, a round's lines together, the newest round first;
    /// <c>winAmount</c> is what the gate brought back, the stake included (the page shows <c>Σ winAmount − Σ betAmount</c>, BHI:91-101).
    /// </summary>
    public static JsonObject BetHistory(ILiveRules rules, IReadOnlyList<LivePlayerRound> rounds, Action<LivePlayerRound>? doesNotAddUp = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(rounds);
        var bets = new JsonArray();
        foreach (var round in rounds)
        {
            if (round.Status != LiveBetRoundStatus.Settled)
            {
                continue;
            }

            if (round is not { ResultRaw: { } raw, Returned: { } returned } || GateReturns(rules, raw, round.Stakes, returned) is not { } returns)
            {
                doesNotAddUp?.Invoke(round);
                continue;
            }

            foreach (var (gate, stake) in round.Stakes.OrderBy(entry => entry.Key))
            {
                if (stake <= 0 || !BaccaratLiveGates.TryOfStored(gate, out var known))
                {
                    continue;
                }

                var back = returns[gate];
                bets.Add(new JsonObject
                {
                    ["roundNumber"] = round.SessionId,
                    ["roundResult"] = raw,
                    ["status"] = back > 0 ? BaccaratLiveWire.Win : BaccaratLiveWire.Lose,
                    ["betOption"] = BaccaratLiveGates.WireName(known),
                    ["betAmount"] = stake,
                    ["winAmount"] = back,
                });
            }
        }

        return new JsonObject { ["code"] = BaccaratLiveWire.BetHistoryFrame, ["message"] = "Bets history", ["bets"] = bets };
    }

    /// <summary>A map of stored gates to amounts as the page keys it, by wire name, in gate order; numbers that are no gate are left out.</summary>
    public static JsonObject ByGate(IReadOnlyDictionary<short, long> amounts)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        var byGate = new JsonObject();
        foreach (var (stored, amount) in amounts.OrderBy(entry => entry.Key))
        {
            if (BaccaratLiveGates.TryOfStored(stored, out var gate))
            {
                byGate[BaccaratLiveGates.WireName(gate)] = amount;
            }
        }

        return byGate;
    }

    private static JsonObject Jackpot(long amount) => new() { ["jackpot"] = amount };

    private static Dictionary<short, long> Positive(IReadOnlyDictionary<short, long> amounts) =>
        amounts.Where(entry => entry.Value > 0).ToDictionary(entry => entry.Key, entry => entry.Value);
}
