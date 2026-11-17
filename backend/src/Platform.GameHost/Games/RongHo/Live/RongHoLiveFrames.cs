using System.Globalization;
using System.Text.Json.Nodes;
using Games.RongHo.Live;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.RongHo.Live;

/// <summary>Where the Dealer round told stands for the page (docs/THIET-KE-RONG-HO-LIVE.md §4.1); the seat turns it into the page's state.</summary>
internal enum RongHoLiveStage
{
    /// <summary>Between two rounds: the last result shows, the next round's betting has not opened for us (the page's <c>starting</c>).</summary>
    Starting,

    /// <summary>Our round takes bets, a second or more before its close (<c>betting</c>).</summary>
    Betting,

    /// <summary>No bets taken and no result to show: our round closed, settling, frozen — or none (<c>locked</c> once, then <c>waiting</c>).</summary>
    Closed,

    /// <summary>The Dealer's result is in and our round of it has ended, or there is none (<c>result</c> and 104 once, then <c>starting</c>).</summary>
    Shown,
}

/// <summary>
/// The Dealer round the page is told, and how: its number, its stage and seconds, the dealer, the winning gate once shown, our players' money
/// on it — and our round of it, if there is one.
/// </summary>
/// <param name="Result">The winning gate's wire name, once the stage is <see cref="RongHoLiveStage.Shown"/>.</param>
/// <param name="Round">Our round on this Dealer round; null when we have none (opened late, the game's switch closed).</param>
internal sealed record RongHoLiveScene(
    long RoundNumber,
    RongHoLiveStage Stage,
    int Timer,
    string DealerName,
    string? Result,
    IReadOnlyDictionary<short, long> TableBets,
    int Players,
    LiveBetRoundRecord? Round)
{
    /// <summary>Nothing to tell yet: no Dealer round has been seen.</summary>
    public static RongHoLiveScene None { get; } = new(0, RongHoLiveStage.Closed, 0, "", null, new Dictionary<short, long>(), 0, null);
}

/// <summary>
/// What a page was last told, as its seat remembers it: the round and state of its last 101, the round whose <c>locked</c> and whose result
/// (the result 101 and 104) it was told.
/// </summary>
internal readonly record struct RongHoLiveTold(long? Round, string? State, long LockedRound, long ResultRound)
{
    /// <summary>A page told nothing yet.</summary>
    public static RongHoLiveTold Nothing { get; } = new(null, null, -1, -1);
}

/// <summary>
/// Rồng Hổ Live's frames, built from the table as this host read it (docs/THIET-KE-RONG-HO-LIVE.md §4; the contract: docs/HOP-DONG-RONG-HO-LIVE.md
/// §3). Pure: the clock is handed in, nothing is read or sent here.
/// </summary>
internal static class RongHoLiveFrames
{
    /// <summary>The shortest betting the page is shown: under it the page reads <c>locked</c>, so its last <c>betting</c> is gone before our close.</summary>
    public static readonly TimeSpan LeastShownBetting = TimeSpan.FromSeconds(1);

    /// <summary>The Dealer results the opening frame carries: as many as the page's road shows (<c>maxSoiCau</c>, r000/C5_RHLViewController.ts:152).</summary>
    public const int HistoryLength = 35;

    /// <summary>
    /// The scene to tell now (§4.1). A new Dealer round with no round of ours yet, while the driver can still open one, is told as the gap
    /// between rounds — the last scene, its result still showing — so a round does not start with a flash of "Ngưng cược".
    /// </summary>
    public static RongHoLiveScene SceneOf(LiveTableView view, DateTimeOffset now, LiveRoundTiming timing, RongHoLiveScene? last)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(timing);
        var table = view.Table;
        if (table.Dealer is not { } dealer)
        {
            return last ?? RongHoLiveScene.None;
        }

        var ours = table.Round is { } round && round.SessionId == dealer.SessionId ? round : null;
        var canStillOpen = ours is null && !dealer.ResultIn
                           && dealer.ClosesAt is { } closes && now < closes - timing.CloseMargin - timing.LeastWindow;
        if (canStillOpen && last is not null && last.RoundNumber != dealer.SessionId)
        {
            return last.Stage == RongHoLiveStage.Shown ? last : last with { Stage = RongHoLiveStage.Starting, Timer = 0 };
        }

        var stage = RongHoLiveStage.Closed;
        string? result = null;
        var timer = 0;
        if (dealer.ResultIn)
        {
            // A result is in: no betting, whatever our round says. Shown once our round of it has ended; a result the rules cannot read is
            // never shown (its round is refunded).
            var winner = RongHoLiveGates.WinnerOf(dealer.ResultRaw);
            if (winner is not null && ours is null or { Status: LiveBetRoundStatus.Settled or LiveBetRoundStatus.Voided })
            {
                stage = RongHoLiveStage.Shown;
                result = dealer.ResultRaw;
            }
        }
        else if (ours is { Status: LiveBetRoundStatus.Open } open && open.ClosesAt - now >= LeastShownBetting)
        {
            stage = RongHoLiveStage.Betting;
            timer = (int)Math.Floor((open.ClosesAt - now).TotalSeconds);
        }
        else if (canStillOpen)
        {
            stage = RongHoLiveStage.Starting;
        }

        return new RongHoLiveScene(
            dealer.SessionId,
            stage,
            timer,
            dealer.DealerName ?? "",
            result,
            ours is null ? new Dictionary<short, long>() : Positive(table.Totals),
            ours is null ? 0 : table.Players,
            ours);
    }

    /// <summary>
    /// The states to tell a page of <paramref name="scene"/>, in order, from what it was told (docs/THIET-KE-RONG-HO-LIVE.md §4.1; the real
    /// upstream's run: HOP-DONG §4): <c>starting</c> before the first <c>betting</c> of a round when the page was not in the gap — it clears
    /// its bets of the last round only then (r000/C5_RHLViewController.ts:738, 743) —; <c>locked</c> once a round, then <c>waiting</c> — it says
    /// "Ngưng cược" at every <c>locked</c> (:743) —; <c>result</c> once a round (its 104 follows), then <c>starting</c>.
    /// </summary>
    public static IReadOnlyList<string> StatesOf(RongHoLiveScene scene, RongHoLiveTold told)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return scene.Stage switch
        {
            RongHoLiveStage.Betting when told.Round is { } round && round != scene.RoundNumber && told.State != RongHoLiveWire.Starting =>
                [RongHoLiveWire.Starting, RongHoLiveWire.Betting],
            RongHoLiveStage.Betting => [RongHoLiveWire.Betting],
            RongHoLiveStage.Closed => [told.LockedRound != scene.RoundNumber ? RongHoLiveWire.Locked : RongHoLiveWire.Waiting],
            RongHoLiveStage.Shown when told.ResultRound != scene.RoundNumber => [RongHoLiveWire.Result],
            _ => [RongHoLiveWire.Starting],
        };
    }

    /// <summary>What the page was told once <paramref name="state"/> of <paramref name="scene"/> was said.</summary>
    public static RongHoLiveTold After(RongHoLiveTold told, RongHoLiveScene scene, string state)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return told with
        {
            Round = scene.RoundNumber,
            State = state,
            LockedRound = state == RongHoLiveWire.Locked ? scene.RoundNumber : told.LockedRound,
            ResultRound = state == RongHoLiveWire.Result ? scene.RoundNumber : told.ResultRound,
        };
    }

    /// <summary>
    /// The scene with the virtual table's guests on it (docs/THIET-KE-RONG-HO-LIVE.md §4.5): their money added to each gate's, their number
    /// to the players'. Display only.
    /// </summary>
    public static RongHoLiveScene WithGuests(RongHoLiveScene scene, IReadOnlyDictionary<short, long> totals, int players)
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
    /// 100 INITIAL_MESSAGE (r000/C5_RHLViewController.ts:581-616): who the page is, the round, the Dealer's last results (newest first: the
    /// road's first item is the newest, :603-615), the players, and the player's own bets on the round told. No balance: the page reads it
    /// over REST alone (:752-764). No state: the 101 that follows sets it.
    /// </summary>
    public static JsonObject Initial(RongHoLiveScene scene, string user, IReadOnlyList<LiveResult> results, IReadOnlyDictionary<short, long> userBets)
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

            if (RongHoLiveGates.WinnerOf(result.ResultRaw) is not null)
            {
                history.Add(new JsonObject
                {
                    ["roundId"] = RoundIdOf(result.SessionId),
                    ["roundNumber"] = result.SessionId,
                    ["result"] = result.ResultRaw,
                });
            }
        }

        return new JsonObject
        {
            ["code"] = RongHoLiveWire.Initial,
            ["tableId"] = RongHoLiveWire.TableId,
            ["user"] = user,
            ["roundNumber"] = scene.RoundNumber,
            ["roundId"] = RoundIdOf(scene.RoundNumber),
            ["dealerName"] = scene.DealerName,
            ["players"] = scene.Players,
            ["history"] = history,
            ["userBets"] = ByGate(userBets),
        };
    }

    /// <summary>
    /// 101 ROUND_UPDATE in the page's <paramref name="state"/> (r000/C5_RHLViewController.ts:711-746), as the upstream sends it (HOP-DONG §11):
    /// <c>timer</c> but at <c>locked</c> and <c>result</c>; the result at <c>result</c> and <c>starting</c>.
    /// </summary>
    public static JsonObject RoundUpdate(RongHoLiveScene scene, string state)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var frame = new JsonObject
        {
            ["code"] = RongHoLiveWire.RoundUpdate,
            ["tableId"] = RongHoLiveWire.TableId,
            ["roundId"] = RoundIdOf(scene.RoundNumber),
            ["roundNumber"] = scene.RoundNumber,
            ["state"] = state,
        };
        if (state is not (RongHoLiveWire.Locked or RongHoLiveWire.Result))
        {
            frame["timer"] = state == RongHoLiveWire.Betting ? scene.Timer : 0;
        }

        frame["dealerName"] = scene.DealerName;
        frame["players"] = scene.Players;
        frame["tableBets"] = ByGate(scene.TableBets);
        if (scene.Result is { } result && state is RongHoLiveWire.Result or RongHoLiveWire.Starting)
        {
            frame["result"] = result;
        }

        return frame;
    }

    /// <summary>103 BET_ACCEPTED (r000/C5_RHLViewController.ts:670-689): the player's TOTAL on each gate of the round, the page redraws from it.</summary>
    public static JsonObject BetAccepted(IReadOnlyDictionary<short, long> stakes) =>
        new() { ["code"] = RongHoLiveWire.BetAccepted, ["bets"] = ByGate(stakes) };

    /// <summary>
    /// 104 ROUND_RESULT (r000/C5_RHLViewController.ts:617-669): the winning gate's wire name, exactly — the page compares it — and what each of
    /// the player's winning gates brought back, the stake included; <c>{}</c> for a player who won nothing (the upstream's, to everyone).
    /// </summary>
    public static JsonObject RoundResult(long roundNumber, string result, IReadOnlyDictionary<short, long> wins) =>
        new()
        {
            ["code"] = RongHoLiveWire.RoundResult,
            ["tableId"] = RongHoLiveWire.TableId,
            ["roundId"] = RoundIdOf(roundNumber),
            ["result"] = result,
            ["win"] = ByGate(wins),
        };

    /// <summary>406: the page turns its rebet buttons back on and says "Không đủ số dư" (r000/C5_RHLViewController.ts:697-699).</summary>
    public static JsonObject BetInsufficientBalance() => new() { ["code"] = RongHoLiveWire.BetInsufficientBalance };

    /// <summary>417: "Máy chủ không ổn định vui lòng thử lại sau" (r000/C5_RHLViewController.ts:703-709).</summary>
    public static JsonObject NoMessageReceived() => new() { ["code"] = RongHoLiveWire.NoMessageReceived };

    /// <summary>108: the tip went; the page reads its balance again (r000/C5_RHLViewController.ts:690-693).</summary>
    public static JsonObject TipAccepted() => new() { ["code"] = RongHoLiveWire.TipAccepted };

    /// <summary>413: "Không đủ số dư" (r000/C5_RHLViewController.ts:694-696).</summary>
    public static JsonObject TipInsufficientBalance() => new() { ["code"] = RongHoLiveWire.TipInsufficientBalance };

    /// <summary>412: the page's only other tip refusal — it says "Không đủ số dư" too (r000/C5_RHLViewController.ts:700-702; the owner's R8).</summary>
    public static JsonObject TipTransactionFailed() => new() { ["code"] = RongHoLiveWire.TipTransactionFailed };

    /// <summary>1 ERROR: the page reads none (r000/C5_RHLViewController.ts:577-710) — said all the same, never swallowed.</summary>
    public static JsonObject Error(string message) => new() { ["code"] = RongHoLiveWire.Error, ["message"] = message };

    /// <summary>114 TOP_TIPS (r000/C5_RHLRankViewController.ts:82-99): the day's top tippers, best first, each its <c>displayName</c> and <c>amount</c>.</summary>
    public static JsonObject TipRanking(IReadOnlyList<LiveTipper> tippers)
    {
        ArgumentNullException.ThrowIfNull(tippers);
        return new()
        {
            ["code"] = RongHoLiveWire.TipRanking,
            ["data"] = new JsonArray([.. tippers.Select(tipper => (JsonNode)new JsonObject { ["displayName"] = tipper.DisplayName, ["amount"] = tipper.Amount })]),
        };
    }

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

    /// <summary>The gates of <paramref name="returns"/> that brought something back: 104's <c>win</c>.</summary>
    public static IReadOnlyDictionary<short, long> Wins(IReadOnlyDictionary<short, long> returns) => Positive(returns);

    /// <summary>
    /// 106 BETS_HISTORY (r000/C5_RHLHistoryBetViewController.ts:78-91, 113-143): one entry a gate of an ENDED round, the round's entries
    /// together, the newest round first (the page merges neighbours of one round and sums <c>winAmount − betAmount</c>: <c>winAmount</c> is what
    /// the gate brought back, the stake included). A round in play is not shown — the page has no "pending" and would show its stake lost. A
    /// refunded round brings each stake back. <c>roundResult</c> is the winning gate, or "" for a refund — never null (the page splits it to
    /// draw the cards, r001/StringHelper.ts:103-110; with no cards there, it draws none).
    /// </summary>
    public static JsonObject BetHistory(ILiveRules rules, IReadOnlyList<LivePlayerRound> rounds, Action<LivePlayerRound>? doesNotAddUp = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(rounds);
        var bets = new JsonArray();
        foreach (var round in rounds)
        {
            IReadOnlyDictionary<short, long> returns;
            string result;
            switch (round.Status)
            {
                case LiveBetRoundStatus.Settled:
                    if (round is not { ResultRaw: { } raw, Returned: { } returned } || GateReturns(rules, raw, round.Stakes, returned) is not { } priced)
                    {
                        doesNotAddUp?.Invoke(round);
                        continue;
                    }

                    (returns, result) = (priced, raw);
                    break;

                case LiveBetRoundStatus.Voided:
                    (returns, result) = (round.Stakes, "");
                    break;

                default:
                    continue;
            }

            foreach (var (gate, stake) in round.Stakes.OrderBy(entry => entry.Key))
            {
                if (stake <= 0 || !RongHoLiveGates.TryGateOfId(gate, out var known))
                {
                    continue;
                }

                var back = returns.GetValueOrDefault(gate);
                bets.Add(new JsonObject
                {
                    ["betAmount"] = stake,
                    ["betOption"] = RongHoLiveGates.NameOf(known),
                    ["createdAt"] = round.FirstBetAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
                    ["roundNumber"] = round.SessionId,
                    ["roundResult"] = result,
                    ["status"] = round.Status == LiveBetRoundStatus.Voided ? RongHoLiveWire.Refund : back > 0 ? RongHoLiveWire.Win : RongHoLiveWire.Lose,
                    ["winAmount"] = back,
                });
            }
        }

        return new JsonObject { ["code"] = RongHoLiveWire.BetHistoryFrame, ["bets"] = bets };
    }

    /// <summary>A map of stored gates to amounts as the page keys it, by wire name, in the gates' order; gates that are not one of the four are left out.</summary>
    public static JsonObject ByGate(IReadOnlyDictionary<short, long> amounts)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        var byGate = new JsonObject();
        foreach (var (gate, amount) in amounts.OrderBy(entry => entry.Key))
        {
            if (RongHoLiveGates.TryGateOfId(gate, out var known))
            {
                byGate[RongHoLiveGates.NameOf(known)] = amount;
            }
        }

        return byGate;
    }

    /// <summary>The round's id on the wire: its number (the page keeps it on the road, never shows it, r000/C5_RHLViewController.ts:660-664).</summary>
    public static string RoundIdOf(long roundNumber) => roundNumber.ToString(CultureInfo.InvariantCulture);

    private static Dictionary<short, long> Positive(IReadOnlyDictionary<short, long> amounts) =>
        amounts.Where(entry => entry.Value > 0).ToDictionary(entry => entry.Key, entry => entry.Value);
}
