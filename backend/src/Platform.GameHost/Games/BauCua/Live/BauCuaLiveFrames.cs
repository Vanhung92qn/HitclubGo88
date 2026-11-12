using System.Globalization;
using System.Text.Json.Nodes;
using Games.BauCua;
using Games.BauCua.Live;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.BauCua.Live;

/// <summary>
/// The Dealer round the page is told, and how (docs/THIET-KE-BAU-CUA-LIVE.md §4.1): its number, the page's state and seconds, the dealer,
/// the result once in, our players' money on it — and our round of it, if there is one.
/// </summary>
/// <param name="Result">The Dealer's three animals, only in <see cref="BauCuaLiveWire.ShowResults"/>; <paramref name="ResultRaw"/> beside them.</param>
/// <param name="Round">Our round on this Dealer round; null when we have none (opened late, the game's switch closed).</param>
internal sealed record BauCuaLiveScene(
    long RoundNumber,
    string State,
    int Timer,
    string DealerName,
    Dice? Result,
    string? ResultRaw,
    IReadOnlyDictionary<short, long> TableBets,
    int Players,
    LiveBetRoundRecord? Round)
{
    /// <summary>Nothing to tell yet: no Dealer round has been seen.</summary>
    public static BauCuaLiveScene None { get; } = new(0, BauCuaLiveWire.Locked, 0, "", null, null, new Dictionary<short, long>(), 0, null);
}

/// <summary>
/// Bầu Cua Live's frames, built from the table as this host read it (docs/THIET-KE-BAU-CUA-LIVE.md §4; the contract:
/// docs/HOP-DONG-BAU-CUA-LIVE.md §3). Pure: the clock is handed in, nothing is read or sent here.
/// </summary>
internal static class BauCuaLiveFrames
{
    /// <summary>The shortest betting the page is shown: under it the page reads <c>locked</c>, so its last <c>betting</c> is gone before our close.</summary>
    public static readonly TimeSpan LeastShownBetting = TimeSpan.FromSeconds(1);

    /// <summary>The most Dealer results the opening frame carries: as many as the upstream sends (its <c>history</c>, 100 rounds).</summary>
    public const int HistoryLength = 100;

    /// <summary>
    /// The scene to tell now (§4.1). A new Dealer round with no round of ours yet, while the driver can still open one, is not told yet: the
    /// page goes on with the round it was shown, so a round does not start with a flash of "Ngưng cược".
    /// </summary>
    public static BauCuaLiveScene SceneOf(LiveTableView view, DateTimeOffset now, LiveRoundTiming timing, BauCuaLiveScene? last)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(timing);
        var table = view.Table;
        if (table.Dealer is not { } dealer)
        {
            return last ?? BauCuaLiveScene.None;
        }

        var ours = table.Round is { } round && round.SessionId == dealer.SessionId ? round : null;
        if (ours is null && !dealer.ResultIn && last is not null && last.RoundNumber != dealer.SessionId
            && dealer.ClosesAt is { } closes && now < closes - timing.CloseMargin - timing.LeastWindow)
        {
            return last.State == BauCuaLiveWire.Betting ? last with { State = BauCuaLiveWire.Locked, Timer = 0 } : last;
        }

        var result = dealer.ResultIn ? BauCuaLiveAnimals.DiceOf(dealer.ResultRaw) : null;
        string state;
        var timer = 0;
        if (dealer.ResultIn)
        {
            // A result is in: no betting, whatever our round says; a result the rules cannot read is not shown.
            state = result is null ? BauCuaLiveWire.Locked : BauCuaLiveWire.ShowResults;
        }
        else if (ours is { Status: LiveBetRoundStatus.Open } open && open.ClosesAt - now >= LeastShownBetting)
        {
            state = BauCuaLiveWire.Betting;
            timer = (int)Math.Floor((open.ClosesAt - now).TotalSeconds);
        }
        else
        {
            state = BauCuaLiveWire.Locked;
        }

        return new BauCuaLiveScene(
            dealer.SessionId,
            state,
            timer,
            dealer.DealerName ?? "",
            state == BauCuaLiveWire.ShowResults ? result : null,
            state == BauCuaLiveWire.ShowResults ? dealer.ResultRaw : null,
            ours is null ? new Dictionary<short, long>() : Positive(table.Totals),
            ours is null ? 0 : table.Players,
            ours);
    }

    /// <summary>
    /// The scene with the virtual table's guests on it (docs/THIET-KE-BAU-CUA-LIVE.md §4.5): their money added to each gate's, their number
    /// to the players'. Display only.
    /// </summary>
    public static BauCuaLiveScene WithGuests(BauCuaLiveScene scene, IReadOnlyDictionary<short, long> totals, int players)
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
    /// 100 INITIAL (r000/C5BCLDataManager.ts:169-223): who the page is, its balance, the round, the table and chat room it must use from now
    /// on, the Dealer's last results (newest first: the page turns them over), the players, and the player's own bets on the round told.
    /// </summary>
    public static JsonObject Initial(BauCuaLiveScene scene, string user, long balance, IReadOnlyList<LiveResult> results, IReadOnlyDictionary<short, long> userBets)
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

            if (BauCuaLiveAnimals.DiceOf(result.ResultRaw) is not null)
            {
                history.Add(new JsonObject { ["roundNumber"] = result.SessionId, ["result"] = result.ResultRaw });
            }
        }

        return new JsonObject
        {
            ["code"] = BauCuaLiveWire.Initial,
            ["user"] = user,
            ["balance"] = balance,
            ["roundNumber"] = scene.RoundNumber,
            ["tableId"] = BauCuaLiveWire.TableId,
            ["chatRoomId"] = BauCuaLiveWire.ChatRoomId,
            ["history"] = history,
            ["players"] = scene.Players,
            ["userBets"] = ByAnimal(userBets),
        };
    }

    /// <summary>
    /// 101 ROUND_UPDATE (r000/C5BCLDataManager.ts:250-315): as the upstream sends it, <c>timer</c> only while betting and <c>result</c> — an
    /// ARRAY of the three animals — only when the results show.
    /// </summary>
    public static JsonObject RoundUpdate(BauCuaLiveScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var frame = new JsonObject
        {
            ["code"] = BauCuaLiveWire.RoundUpdate,
            ["roundNumber"] = scene.RoundNumber,
            ["state"] = scene.State,
            ["dealerName"] = scene.DealerName,
            ["players"] = scene.Players,
            ["tableBets"] = ByAnimal(scene.TableBets),
        };
        if (scene.State == BauCuaLiveWire.Betting)
        {
            frame["timer"] = scene.Timer;
        }

        if (scene.Result is { } dice)
        {
            frame["result"] = new JsonArray(BauCuaLiveAnimals.NameOf(dice.First), BauCuaLiveAnimals.NameOf(dice.Second), BauCuaLiveAnimals.NameOf(dice.Third));
        }

        return frame;
    }

    /// <summary>102 BALANCE (r000/C5BCLDataManager.ts:374-377).</summary>
    public static JsonObject Balance(long balance) => new() { ["code"] = BauCuaLiveWire.Balance, ["balance"] = balance };

    /// <summary>103 BET_ACCEPTED (r000/C5BCLDataManager.ts:379-420): the player's TOTAL on each gate of the round, the page redraws from it.</summary>
    public static JsonObject BetAccepted(IReadOnlyDictionary<short, long> stakes) =>
        new() { ["code"] = BauCuaLiveWire.BetAccepted, ["bets"] = ByAnimal(stakes) };

    /// <summary>
    /// 104 PLAYER_WIN_RESULT (r000/C5BCLDataManager.ts:317-372): the Dealer's result as a string, and what each of the player's winning gates
    /// brought back — <c>{}</c> for a player who won nothing (the upstream's, to everyone at the table).
    /// </summary>
    public static JsonObject WinResult(string resultRaw, IReadOnlyDictionary<short, long> wins) =>
        new() { ["code"] = BauCuaLiveWire.PlayerWinResult, ["result"] = resultRaw, ["win"] = ByAnimal(wins) };

    /// <summary>1 ERROR: the page reads none (r006/C5BCLNetWorkHandler.ts:195-221) — said all the same, never swallowed.</summary>
    public static JsonObject Error(string message) => new() { ["code"] = BauCuaLiveWire.Error, ["message"] = message };

    /// <summary>
    /// 114 TIP_RANKING (r000/C5BCLDataManager.ts:422-432, r002/C5BCLRankPopup.ts:173-184): the day's top tippers, best first, each its
    /// <c>displayName</c> and <c>amount</c> — the names the chat marks "[TIP n]" (r001/C5BCLChatController.ts:78-108).
    /// </summary>
    public static JsonObject TipRanking(IReadOnlyList<LiveTipper> tippers)
    {
        ArgumentNullException.ThrowIfNull(tippers);
        return new()
        {
            ["code"] = BauCuaLiveWire.TipRanking,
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
    /// 106 BET_HISTORY (r002/C5BCLHistoryBetPopup.ts:115-134): one entry a gate of a round, the round's entries together and the newest round
    /// first (the page merges neighbours of one round). A round in play reads "Chờ Kết Quả" (<c>RUNNING</c>, an empty <c>roundResult</c> —
    /// never null, the page splits it); a refunded one is not shown (nothing was played); <c>winAmount</c> is what the gate brought back,
    /// the stake included (the page shows <c>winAmount − betAmount</c>).
    /// </summary>
    public static JsonObject BetHistory(ILiveRules rules, IReadOnlyList<LivePlayerRound> rounds, Action<LivePlayerRound>? doesNotAddUp = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(rounds);
        var bets = new JsonArray();
        foreach (var round in rounds)
        {
            IReadOnlyDictionary<short, long>? returns = null;
            switch (round.Status)
            {
                case LiveBetRoundStatus.Settled:
                    returns = round is { ResultRaw: { } raw, Returned: { } returned } ? GateReturns(rules, raw, round.Stakes, returned) : null;
                    if (returns is null)
                    {
                        doesNotAddUp?.Invoke(round);
                        continue;
                    }

                    break;

                case LiveBetRoundStatus.Open or LiveBetRoundStatus.Closed:
                    break;

                default:
                    continue;
            }

            foreach (var (gate, stake) in round.Stakes.OrderBy(entry => entry.Key))
            {
                if (stake <= 0 || !BauCuaLiveAnimals.TryAnimalOfGate(gate, out var animal))
                {
                    continue;
                }

                var back = returns?[gate] ?? 0;
                bets.Add(new JsonObject
                {
                    ["roundNumber"] = round.SessionId,
                    ["createdAt"] = round.FirstBetAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
                    ["status"] = returns is null ? BauCuaLiveWire.Running : back > 0 ? BauCuaLiveWire.Win : BauCuaLiveWire.Lose,
                    ["roundResult"] = returns is null ? "" : round.ResultRaw,
                    ["betOption"] = BauCuaLiveAnimals.NameOf(animal),
                    ["betAmount"] = stake,
                    ["winAmount"] = back,
                });
            }
        }

        return new JsonObject { ["code"] = BauCuaLiveWire.BetHistoryFrame, ["bets"] = bets };
    }

    /// <summary>A map of stored gates to amounts as the page keys it, by wire name, in the animals' order; gates that are not one of the six are left out.</summary>
    public static JsonObject ByAnimal(IReadOnlyDictionary<short, long> amounts)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        var byAnimal = new JsonObject();
        foreach (var (gate, amount) in amounts.OrderBy(entry => entry.Key))
        {
            if (BauCuaLiveAnimals.TryAnimalOfGate(gate, out var animal))
            {
                byAnimal[BauCuaLiveAnimals.NameOf(animal)] = amount;
            }
        }

        return byAnimal;
    }

    private static Dictionary<short, long> Positive(IReadOnlyDictionary<short, long> amounts) =>
        amounts.Where(entry => entry.Value > 0).ToDictionary(entry => entry.Key, entry => entry.Value);
}
