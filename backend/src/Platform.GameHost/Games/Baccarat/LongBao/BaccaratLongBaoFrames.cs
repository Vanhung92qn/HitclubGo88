using System.Globalization;
using System.Text.Json.Nodes;
using Games.Baccarat.Live;
using Games.Baccarat.LongBao;
using Platform.Core.Live;
using Platform.GameHost.Games.Baccarat.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Baccarat.LongBao;

/// <summary>
/// The Dealer round the page is told, and how (docs/THIET-KE-BACCARAT-LONG-BAO.md §4.1): its number and the one before it, the page's state
/// and seconds, the dealer, the result once in, the money on it — and our round of it, if there is one.
/// </summary>
/// <param name="LastRoundNumber">The Dealer round before it: the page's <c>lastRoundId</c>.</param>
/// <param name="Result">The Dealer's round read by the rules, only in <see cref="BaccaratLongBaoWire.Result"/>; <paramref name="ResultRaw"/> beside it.</param>
/// <param name="Round">Our round on this Dealer round; null when we have none (opened late, the game's switch closed).</param>
internal sealed record BaccaratLongBaoScene(
    long RoundNumber,
    long LastRoundNumber,
    string State,
    int Timer,
    string DealerName,
    BaccaratLongBaoResult? Result,
    string? ResultRaw,
    IReadOnlyDictionary<short, long> TableBets,
    int Players,
    LiveBetRoundRecord? Round)
{
    /// <summary>Nothing to tell yet: no Dealer round has been seen.</summary>
    public static BaccaratLongBaoScene None { get; } =
        new(0, 0, BaccaratLongBaoWire.Locked, 0, "", null, null, new Dictionary<short, long>(), 0, null);
}

/// <summary>
/// Baccarat Long Bảo's frames, built from the table as this host read it (docs/THIET-KE-BACCARAT-LONG-BAO.md §4; the contract:
/// docs/HOP-DONG-BACCARAT-LONG-BAO.md §3). Pure: the clock is handed in, nothing is read or sent here.
/// </summary>
internal static class BaccaratLongBaoFrames
{
    /// <summary>The shortest betting the page is shown: under it the page reads <c>locked</c>, so its last <c>betting</c> is gone before our close.</summary>
    public static readonly TimeSpan LeastShownBetting = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The Dealer results the opening frame carries (the owner's Q5): the upstream sends its shoe's road (54 rounds at the capture); the mirror
    /// knows no shoe, so the newest fifty.
    /// </summary>
    public const int HistoryLength = 50;

    /// <summary>
    /// The scene to tell now (§4.1). A new Dealer round with no round of ours yet, while the driver can still open one, is not told yet: the
    /// page goes on with the round it was shown, so a round does not start with a flash of "Ngưng Đặt Cược!".
    /// </summary>
    public static BaccaratLongBaoScene SceneOf(LiveTableView view, DateTimeOffset now, LiveRoundTiming timing, BaccaratLongBaoScene? last)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(timing);
        var table = view.Table;
        if (table.Dealer is not { } dealer)
        {
            return last ?? BaccaratLongBaoScene.None;
        }

        var ours = table.Round is { } round && round.SessionId == dealer.SessionId ? round : null;
        if (ours is null && !dealer.ResultIn && last is not null && last.RoundNumber != dealer.SessionId
            && dealer.ClosesAt is { } closes && now < closes - timing.CloseMargin - timing.LeastWindow)
        {
            return last.State == BaccaratLongBaoWire.Betting ? last with { State = BaccaratLongBaoWire.Locked, Timer = 0 } : last;
        }

        var result = dealer.ResultIn ? BaccaratLongBaoResult.TryRead(dealer.ResultRaw) : null;
        string state;
        var timer = 0;
        if (dealer.ResultIn)
        {
            // A result is in: no betting, whatever our round says; a result the rules cannot read is not shown (its round is refunded).
            state = result is null ? BaccaratLongBaoWire.Locked : BaccaratLongBaoWire.Result;
        }
        else if (ours is { Status: LiveBetRoundStatus.Open } open && open.ClosesAt - now >= LeastShownBetting)
        {
            state = BaccaratLongBaoWire.Betting;
            timer = (int)Math.Floor((open.ClosesAt - now).TotalSeconds);
        }
        else
        {
            state = BaccaratLongBaoWire.Locked;
        }

        var shown = state == BaccaratLongBaoWire.Result;
        return new BaccaratLongBaoScene(
            dealer.SessionId,
            BaccaratLiveFrames.LastRoundOf(dealer.SessionId, view.Results),
            state,
            timer,
            dealer.DealerName ?? "",
            shown ? result : null,
            shown ? dealer.ResultRaw : null,
            ours is null ? new Dictionary<short, long>() : Positive(table.Totals),
            ours is null ? 0 : table.Players,
            ours);
    }

    /// <summary>A round's id on the wire: <c>"77779-&lt;n&gt;"</c>.</summary>
    public static string RoundId(long roundNumber) => BaccaratLongBaoWire.RoundIdPrefix + roundNumber.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The <c>lastRoundId</c> number told with <paramref name="roundNumber"/>: the round before it — unless its digits are found inside the
    /// round's, which the page reads as "the round shows its own result" in <c>showResults</c> (r000/C5_BaccaratLiveLongBaoController.ts:
    /// 565-567) and would draw from a frame with no result; then the round after it, which never is.
    /// </summary>
    public static long LastRoundToTell(long roundNumber, long lastRoundNumber) =>
        roundNumber.ToString(CultureInfo.InvariantCulture).Contains(lastRoundNumber.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            ? roundNumber + 1
            : lastRoundNumber;

    /// <summary>
    /// The scene with the virtual table's guests on it (docs/THIET-KE-BACCARAT-LONG-BAO.md §7.1): their money added to each gate's, their number
    /// to the players'. Display only.
    /// </summary>
    public static BaccaratLongBaoScene WithGuests(BaccaratLongBaoScene scene, IReadOnlyDictionary<short, long> totals, int players)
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
    /// 100 SUBSCRIBE_INFO (r000/C5_BaccaratLiveLongBaoController.ts:502-522): who the page is, the chat room it must use from now on, the
    /// Dealer's last results NEWEST FIRST (the page turns them over, CTL:511-516; <c>history</c> always there — the page walks it), and the
    /// player's own bets on the round told.
    /// </summary>
    public static JsonObject Initial(BaccaratLongBaoScene scene, string user, IReadOnlyList<LiveResult> results, IReadOnlyDictionary<short, long> userBets)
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

            if (BaccaratLongBaoResult.TryRead(result.ResultRaw) is not null)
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
            ["code"] = BaccaratLongBaoWire.Initial,
            ["tableId"] = BaccaratLongBaoWire.TableId,
            ["user"] = user,
            ["roundNumber"] = scene.RoundNumber,
            ["roundId"] = RoundId(scene.RoundNumber),
            ["state"] = scene.State,
            ["history"] = history,
            ["players"] = scene.Players,
            ["chatRoomId"] = BaccaratLongBaoWire.ChatRoomId,
            ["userBets"] = ByGate(userBets),
        };
    }

    /// <summary>
    /// 101 UPDATE_BET_INFO (r000/C5_BaccaratLiveLongBaoController.ts:551-620) as the upstream sends it: <c>timer</c> only while betting;
    /// <c>tableBets</c> always (the page reads it every time); <c>playerCards</c> and <c>bankerCards</c> always, the empty string until the
    /// result (the page splits one if the other is there, CTL:598-600); <c>multipliers</c> always empty (no lightning: the owner's Q2);
    /// <c>result</c> with the result.
    /// </summary>
    public static JsonObject RoundUpdate(BaccaratLongBaoScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var frame = new JsonObject
        {
            ["code"] = BaccaratLongBaoWire.RoundUpdate,
            ["tableId"] = BaccaratLongBaoWire.TableId,
            ["roundId"] = RoundId(scene.RoundNumber),
            ["roundNumber"] = scene.RoundNumber,
            ["state"] = scene.State,
        };
        if (scene.State == BaccaratLongBaoWire.Betting)
        {
            frame["timer"] = scene.Timer;
        }

        frame["playerCards"] = scene.Result?.PlayerCards ?? "";
        frame["bankerCards"] = scene.Result?.BankerCards ?? "";
        frame["dealerName"] = scene.DealerName;
        frame["players"] = scene.Players;
        frame["tableBets"] = ByGate(scene.TableBets);
        frame["multipliers"] = new JsonObject();
        if (scene.Result is not null)
        {
            frame["result"] = scene.ResultRaw;
        }

        frame["lastRoundId"] = RoundId(LastRoundToTell(scene.RoundNumber, scene.LastRoundNumber));
        return frame;
    }

    /// <summary>
    /// The 101 that ends a round the page was told no 104 of (refunded with no result, or a result the rules cannot read): the page's own
    /// <c>showResults</c> (§4.1) — its test of <c>roundId</c> against <c>lastRoundId</c> fails, so it reads nothing, and its next <c>betting</c>
    /// clears the table as after a 104 (r000/C5_BaccaratLiveLongBaoController.ts:555, 563-575).
    /// </summary>
    public static JsonObject RoundEnded(BaccaratLongBaoScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return new JsonObject
        {
            ["code"] = BaccaratLongBaoWire.RoundUpdate,
            ["tableId"] = BaccaratLongBaoWire.TableId,
            ["roundId"] = RoundId(scene.RoundNumber),
            ["roundNumber"] = scene.RoundNumber,
            ["state"] = BaccaratLongBaoWire.ShowResults,
            ["playerCards"] = "",
            ["bankerCards"] = "",
            ["dealerName"] = scene.DealerName,
            ["players"] = scene.Players,
            ["tableBets"] = ByGate(scene.TableBets),
            ["multipliers"] = new JsonObject(),
            ["lastRoundId"] = RoundId(LastRoundToTell(scene.RoundNumber, scene.LastRoundNumber)),
        };
    }

    /// <summary>103 BET_RESPONSE (r000/C5_BaccaratLiveLongBaoController.ts:712-717): the player's TOTAL on each gate of the round.</summary>
    public static JsonObject BetAccepted(IReadOnlyDictionary<short, long> stakes) =>
        new() { ["code"] = BaccaratLongBaoWire.BetAccepted, ["bets"] = ByGate(stakes) };

    /// <summary>
    /// 104 FINISH (r000/C5_BaccaratLiveLongBaoController.ts:622-643, 698-710): the Dealer's result, as written (the page reads the road from it
    /// and checks it for "tie" and "natural_tie"), the cards, the entries it won as the upstream lists them (<c>win_options</c>: the page lights
    /// a box per entry), and what each of the player's gates brought back, the stake included — <c>{}</c> for a player who won nothing.
    /// </summary>
    public static JsonObject Finish(long roundNumber, BaccaratLongBaoResult result, string resultRaw, IReadOnlyDictionary<short, long> wins)
    {
        ArgumentNullException.ThrowIfNull(result);
        return new JsonObject
        {
            ["code"] = BaccaratLongBaoWire.Finish,
            ["tableId"] = BaccaratLongBaoWire.TableId,
            ["roundId"] = RoundId(roundNumber),
            ["result"] = resultRaw,
            ["cards"] = new JsonObject
            {
                ["player"] = new JsonArray([.. result.Coup.Player.Select(card => (JsonNode)BaccaratLiveResult.CardText(card))]),
                ["banker"] = new JsonArray([.. result.Coup.Banker.Select(card => (JsonNode)BaccaratLiveResult.CardText(card))]),
            },
            ["win"] = ByGate(wins),
            ["win_options"] = new JsonArray([.. result.Entries.Select(entry => (JsonNode)entry.Option)]),
            ["multipliers"] = new JsonObject(),
        };
    }

    /// <summary>406 INSUFFICIENT_BET (r000/C5_BaccaratLiveLongBaoWebSocketHandler.ts:27-31): the page shows <c>message</c> as it is.</summary>
    public static JsonObject Refused(string message) => new() { ["code"] = BaccaratLongBaoWire.Refused, ["message"] = message };

    /// <summary>
    /// 106 BET_HISTORY (r000/C5_BaccaratLiveLongBaoController.ts:723-746): one line a gate of a SETTLED round — the page splits each line's
    /// <c>roundResult</c>, so a round with none (in play, refunded) is never sent —, a round's lines together (nine at most), the newest round
    /// first; <c>winAmount</c> is what the gate brought back, the stake included (the page shows <c>Σ winAmount − Σ betAmount</c> and
    /// "X" + <c>winAmount / betAmount</c>: r004/C5BCRLLB_BetHistoryItemView.ts:103-112, r004/C5BCRLLB_BetHistoryDetailItemView.ts:101).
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

            if (round is not { ResultRaw: { } raw, Returned: { } returned }
                || BaccaratLiveFrames.GateReturns(rules, raw, round.Stakes, returned) is not { } returns)
            {
                doesNotAddUp?.Invoke(round);
                continue;
            }

            foreach (var (gate, stake) in round.Stakes.OrderBy(entry => entry.Key))
            {
                if (stake <= 0 || !BaccaratLongBaoGates.TryOfStored(gate, out var known))
                {
                    continue;
                }

                var back = returns[gate];
                bets.Add(new JsonObject
                {
                    ["roundNumber"] = round.SessionId,
                    ["roundResult"] = raw,
                    ["status"] = back > 0 ? BaccaratLongBaoWire.Win : BaccaratLongBaoWire.Lose,
                    ["betOption"] = BaccaratLongBaoGates.WireName(known),
                    ["betAmount"] = stake,
                    ["winAmount"] = back,
                });
            }
        }

        return new JsonObject { ["code"] = BaccaratLongBaoWire.BetHistoryFrame, ["message"] = "Bets history", ["bets"] = bets };
    }

    /// <summary>A map of stored gates to amounts as the page keys it, by wire name, in gate order; numbers that are no gate are left out.</summary>
    public static JsonObject ByGate(IReadOnlyDictionary<short, long> amounts)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        var byGate = new JsonObject();
        foreach (var (stored, amount) in amounts.OrderBy(entry => entry.Key))
        {
            if (BaccaratLongBaoGates.TryOfStored(stored, out var gate))
            {
                byGate[BaccaratLongBaoGates.WireName(gate)] = amount;
            }
        }

        return byGate;
    }

    private static Dictionary<short, long> Positive(IReadOnlyDictionary<short, long> amounts) =>
        amounts.Where(entry => entry.Value > 0).ToDictionary(entry => entry.Key, entry => entry.Value);
}
