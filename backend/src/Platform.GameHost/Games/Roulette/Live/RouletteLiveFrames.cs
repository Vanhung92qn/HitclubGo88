using System.Globalization;
using System.Text.Json.Nodes;
using Games.Roulette;
using Games.Roulette.Live;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Roulette.Live;

/// <summary>
/// The Dealer round the page is told, and how (docs/THIET-KE-ROULETTE-C5.md §4.1): its number, the page's state and seconds, the dealer, the
/// lucky numbers once the Dealer has lit them, the result once in, our players' money on it — and our round of it, if there is one.
/// </summary>
/// <param name="Result">The Dealer's result, only in <see cref="RouletteLiveWire.Result"/> and <see cref="RouletteLiveWire.Starting"/>; <paramref name="ResultRaw"/> beside it.</param>
/// <param name="Lucky">The round's lucky numbers and multipliers, once known (waiting, result, starting); null before.</param>
/// <param name="Round">Our round on this Dealer round; null when we have none (opened late, the game's switch closed).</param>
internal sealed record RouletteLiveScene(
    long RoundNumber,
    string State,
    int Timer,
    string DealerName,
    RouletteLiveResult? Result,
    string? ResultRaw,
    IReadOnlyDictionary<int, int>? Lucky,
    IReadOnlyDictionary<short, long> TableBets,
    int Players,
    LiveBetRoundRecord? Round)
{
    /// <summary>Nothing to tell yet: no Dealer round has been seen.</summary>
    public static RouletteLiveScene None { get; } =
        new(0, RouletteLiveWire.Locked, 0, "", null, null, null, new Dictionary<short, long>(), 0, null);
}

/// <summary>
/// Roulette C5's frames, built from the table as this host read it (docs/THIET-KE-ROULETTE-C5.md §4; the contract: docs/HOP-DONG-ROULETTE-C5.md
/// §3). Pure: the clock is handed in, nothing is read or sent here.
/// </summary>
internal static class RouletteLiveFrames
{
    /// <summary>The shortest betting the page is shown: under it the page reads <c>locked</c>, so its last <c>betting</c> is gone before our close.</summary>
    public static readonly TimeSpan LeastShownBetting = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long a result reads <c>result</c> before <c>starting</c>, as the upstream (about 0.2 s, then <c>starting</c> to the next round): the
    /// page draws the lucky numbers' "X…" in <c>waiting</c> and <c>starting</c> but not in <c>result</c> (r000/C5RoulletBetView.ts:411-415).
    /// </summary>
    public static readonly TimeSpan ResultShown = TimeSpan.FromSeconds(1);

    /// <summary>The most Dealer results the opening frame carries: as many as the upstream sends (its <c>history</c>, 100 rounds).</summary>
    public const int HistoryLength = 100;

    /// <summary>
    /// The scene to tell now (§4.1). A new Dealer round with no round of ours yet, while the driver can still open one, is not told yet: the
    /// page goes on with the round it was shown, so a round does not start with a flash of "Ngưng cược".
    /// </summary>
    public static RouletteLiveScene SceneOf(LiveTableView view, DateTimeOffset now, LiveRoundTiming timing, RouletteLiveScene? last)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(timing);
        var table = view.Table;
        if (table.Dealer is not { } dealer)
        {
            return last ?? RouletteLiveScene.None;
        }

        var ours = table.Round is { } round && round.SessionId == dealer.SessionId ? round : null;
        if (ours is null && !dealer.ResultIn && last is not null && last.RoundNumber != dealer.SessionId
            && dealer.ClosesAt is { } closes && now < closes - timing.CloseMargin - timing.LeastWindow)
        {
            return last.State == RouletteLiveWire.Betting ? last with { State = RouletteLiveWire.Locked, Timer = 0 } : last;
        }

        RouletteLiveResult? result = null;
        IReadOnlyDictionary<int, int>? lucky = null;
        string state;
        var timer = 0;
        if (dealer.ResultIn)
        {
            // A result is in: no betting, whatever our round says; a result the rules cannot read is not shown.
            result = RouletteLiveResult.TryRead(dealer.ResultRaw);
            lucky = result?.Lucky;
            state = result is null
                ? RouletteLiveWire.Locked
                : dealer.ResultRecordedAt is { } recorded && now - recorded < ResultShown ? RouletteLiveWire.Result : RouletteLiveWire.Starting;
        }
        else if (RouletteLiveResult.TryReadLightning(LightningOf(dealer)) is { } lit)
        {
            // The Dealer has locked and lit its lucky numbers: never betting again (the core takes no bet on such a round).
            lucky = lit;
            state = RouletteLiveWire.Waiting;
        }
        else if (ours is { Status: LiveBetRoundStatus.Open } open && open.ClosesAt - now >= LeastShownBetting)
        {
            state = RouletteLiveWire.Betting;
            timer = (int)Math.Floor((open.ClosesAt - now).TotalSeconds);
        }
        else
        {
            state = RouletteLiveWire.Locked;
        }

        return new RouletteLiveScene(
            dealer.SessionId,
            state,
            timer,
            dealer.DealerName ?? "",
            result,
            result is null ? null : dealer.ResultRaw,
            lucky,
            ours is null ? new Dictionary<short, long>() : Positive(table.Totals),
            ours is null ? 0 : table.Players,
            ours);
    }

    /// <summary>
    /// The lucky numbers of a Dealer round before its result, as the core keeps them (<c>LiveDealerRound.Lightning</c> of live-core-11, the
    /// part of the result after <c>|</c>); null until the core gives them — the table then reads <c>locked</c> until the result. Until
    /// live-core-11 is merged the mirror has no such field: this reads nothing (THIET-KE-ROULETTE-C5.md §12 L2).
    /// </summary>
    private static string? LightningOf(LiveDealerRound dealer)
    {
        ArgumentNullException.ThrowIfNull(dealer);
        return null;
    }

    /// <summary>
    /// The scene with the virtual table's guests on it (docs/THIET-KE-ROULETTE-C5.md §7): their money added to each gate's, their number to
    /// the players'. Display only.
    /// </summary>
    public static RouletteLiveScene WithGuests(RouletteLiveScene scene, IReadOnlyDictionary<short, long> totals, int players)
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
    /// 100 INITIAL (r000/C5RoulletDataManager.ts:217-231): who the page is, its balance, the round, the table and chat room it must use from
    /// now on, the Dealer's last results and the players. 🔴 <c>history</c> must hold at least 50 rounds — the page reads <c>e[0..49]</c>
    /// hard (:233-246) — newest first, each <c>result</c> a STRING (the statistics compare it with <c>===</c>, r000/C5RoulletStatistic.ts:130)
    /// with its <c>multipliers</c>. The page reads no <c>userBets</c>: the player's bets go in a 103 after the first 101.
    /// </summary>
    public static JsonObject Initial(RouletteLiveScene scene, string user, long balance, IReadOnlyList<LiveResult> results)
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

            if (RouletteLiveResult.TryRead(result.ResultRaw) is { } read)
            {
                history.Add(new JsonObject
                {
                    ["roundId"] = RoundIdOf(result.SessionId),
                    ["roundNumber"] = result.SessionId,
                    ["result"] = Text(read.Number),
                    ["multipliers"] = Multipliers(read.Lucky),
                });
            }
        }

        return new JsonObject
        {
            ["code"] = RouletteLiveWire.Initial,
            ["gameId"] = RouletteLiveWire.GameId,
            ["tableId"] = RouletteLiveWire.TableId,
            ["user"] = user,
            ["balance"] = balance,
            ["roundNumber"] = scene.RoundNumber,
            ["roundId"] = RoundIdOf(scene.RoundNumber),
            ["state"] = scene.State,
            ["history"] = history,
            ["players"] = scene.Players,
            ["chatRoomId"] = RouletteLiveWire.ChatRoomId,
        };
    }

    /// <summary>
    /// 101 ROUND_UPDATE (r000/C5RoulletDataManager.ts:257-293; r000/C5RoulletBetView.ts:285-416): as the upstream sends it, <c>timer</c> only
    /// while betting, <c>multipliers</c> once the lucky numbers are lit, <c>result</c> — a string — once in.
    /// </summary>
    public static JsonObject RoundUpdate(RouletteLiveScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var frame = new JsonObject
        {
            ["code"] = RouletteLiveWire.RoundUpdate,
            ["gameId"] = RouletteLiveWire.GameId,
            ["roundId"] = RoundIdOf(scene.RoundNumber),
            ["roundNumber"] = scene.RoundNumber,
            ["state"] = scene.State,
            ["dealerName"] = scene.DealerName,
            ["players"] = scene.Players,
            ["tableBets"] = ByName(scene.TableBets),
        };
        if (scene.State == RouletteLiveWire.Betting)
        {
            frame["timer"] = scene.Timer;
        }

        if (scene.Lucky is { } lucky)
        {
            frame["multipliers"] = Multipliers(lucky);
        }

        if (scene.Result is { } result)
        {
            frame["result"] = Text(result.Number);
        }

        return frame;
    }

    /// <summary>102 BALANCE (r000/C5RoulletDataManager.ts:324-327; no listener draws it — the page shows its balance from refresh-money).</summary>
    public static JsonObject Balance(long balance) => new() { ["code"] = RouletteLiveWire.Balance, ["balance"] = balance };

    /// <summary>103 BET_ACCEPTED (r000/C5RoulletDataManager.ts:329-340): the player's TOTAL on each gate of the round, the page redraws from it.</summary>
    public static JsonObject BetAccepted(IReadOnlyDictionary<short, long> stakes) =>
        new() { ["code"] = RouletteLiveWire.BetAccepted, ["bets"] = ByName(stakes) };

    /// <summary>
    /// 104 PLAYER_WIN_RESULT (r000/C5RoulletDataManager.ts:295-322; r000/C5RoulletBetView.ts:273-283; r005/C5RoulletMoneyWinNoti.ts:63-74): the
    /// number, the outside gates it wins as the upstream lists them (<see cref="WinOptions"/>), and what each of the player's winning gates
    /// brought back, the stake included — <c>{}</c> for a player who won nothing (the upstream's, to everyone at the table).
    /// </summary>
    public static JsonObject WinResult(long roundNumber, RouletteLiveResult result, IReadOnlyDictionary<short, long> wins)
    {
        ArgumentNullException.ThrowIfNull(result);
        return new()
        {
            ["code"] = RouletteLiveWire.PlayerWinResult,
            ["gameId"] = RouletteLiveWire.GameId,
            ["roundId"] = RoundIdOf(roundNumber),
            ["tableId"] = RouletteLiveWire.TableId,
            ["result"] = Text(result.Number),
            ["win_options"] = new JsonArray([.. WinOptions(result.Number).Select(name => (JsonNode)name)]),
            ["win"] = ByName(wins),
        };
    }

    /// <summary>
    /// What the upstream's 104 lists as the round's winners: the straight bet, then the colour, the parity, the half, the dozen and the column
    /// (the captured rounds 285214–285217: <c>["straight:19","red","odd","high","dozen_2","column_1"]</c>), and the straight bet alone for
    /// zero (<c>["straight:0"]</c>). The page lights the outside cells by these names (r000/C5RoulletBetView.ts:279).
    /// </summary>
    public static IReadOnlyList<string> WinOptions(int number)
    {
        if (!Wheel.IsNumber(number))
        {
            throw new ArgumentOutOfRangeException(nameof(number), number, "A number is 0 to 36.");
        }

        var straight = "straight:" + Text(number);
        if (number == 0)
        {
            return [straight];
        }

        return
        [
            straight,
            Wheel.ColorOf(number) == PocketColor.Red ? "red" : "black",
            number % 2 == 1 ? "odd" : "even",
            number <= 18 ? "low" : "high",
            "dozen_" + Text(((number - 1) / 12) + 1),
            "column_" + Text(((number - 1) % 3) + 1),
        ];
    }

    /// <summary>1 ERROR: the page reads none (r006/C5RoulletNetWorkHandler.ts:196-224) — said all the same, never swallowed.</summary>
    public static JsonObject Error(string message) => new() { ["code"] = RouletteLiveWire.Error, ["message"] = message };

    /// <summary>407 NOTI: the page's only one, "Bet limit reached" ⇒ "Bạn chỉ được cược tối đa 32 số" (r005/C5RoulletGameStateInfo.ts:262-264).</summary>
    public static JsonObject BetLimitReached() =>
        new() { ["code"] = RouletteLiveWire.Notice, ["message"] = RouletteLiveWire.BetLimitReached };

    /// <summary>
    /// 114 TIP_RANKING (r000/C5RoulletDataManager.ts:342-352, r002/C5RoulletRankPopup.ts:215-242): the day's top tippers, best first, each its
    /// <c>displayName</c> and <c>amount</c> — the names the chat marks "[TIP n]" in the order sent.
    /// </summary>
    public static JsonObject TipRanking(IReadOnlyList<LiveTipper> tippers)
    {
        ArgumentNullException.ThrowIfNull(tippers);
        return new()
        {
            ["code"] = RouletteLiveWire.TipRanking,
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
    /// 106 BET_HISTORY (r002/C5RoulletHistoryBetPopup.ts:124-151): one entry a gate of a round, the round's entries together and the newest
    /// round first (the page merges neighbours of one round). A round in play shows no money (<c>RUNNING</c>, an empty <c>roundResult</c> —
    /// never null, the page splits it); a refunded one is not shown (nothing was played, as 323); <c>roundResult</c> is the number alone (the
    /// page draws the sprite of its first "-" part); <c>winAmount</c> is what the gate brought back, the stake included.
    /// </summary>
    public static JsonObject BetHistory(ILiveRules rules, IReadOnlyList<LivePlayerRound> rounds, Action<LivePlayerRound>? doesNotAddUp = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(rounds);
        var bets = new JsonArray();
        foreach (var round in rounds)
        {
            IReadOnlyDictionary<short, long>? returns = null;
            string roundResult = "";
            switch (round.Status)
            {
                case LiveBetRoundStatus.Settled:
                    returns = round is { ResultRaw: { } raw, Returned: { } returned } ? GateReturns(rules, raw, round.Stakes, returned) : null;
                    if (returns is null || RouletteLiveResult.TryRead(round.ResultRaw) is not { } result)
                    {
                        doesNotAddUp?.Invoke(round);
                        continue;
                    }

                    roundResult = Text(result.Number);
                    break;

                case LiveBetRoundStatus.Open or LiveBetRoundStatus.Closed:
                    break;

                default:
                    continue;
            }

            foreach (var (gate, stake) in round.Stakes.OrderBy(entry => entry.Key))
            {
                if (stake <= 0 || !RouletteLiveGates.IsValid(gate))
                {
                    continue;
                }

                var back = returns?[gate] ?? 0;
                bets.Add(new JsonObject
                {
                    ["roundNumber"] = round.SessionId,
                    ["createdAt"] = round.FirstBetAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
                    ["status"] = returns is null ? RouletteLiveWire.Running : back > 0 ? RouletteLiveWire.Win : RouletteLiveWire.Lose,
                    ["roundResult"] = roundResult,
                    ["betOption"] = RouletteLiveGates.NameOf(gate),
                    ["betAmount"] = stake,
                    ["winAmount"] = back,
                });
            }
        }

        return new JsonObject { ["code"] = RouletteLiveWire.BetHistoryFrame, ["bets"] = bets };
    }

    /// <summary>A map of stored gates to amounts as the page keys it, by wire name, in gate order; gates that are not the page's are left out.</summary>
    public static JsonObject ByName(IReadOnlyDictionary<short, long> amounts)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        var byName = new JsonObject();
        foreach (var (gate, amount) in amounts.OrderBy(entry => entry.Key))
        {
            if (RouletteLiveGates.IsValid(gate))
            {
                byName[RouletteLiveGates.NameOf(gate)] = amount;
            }
        }

        return byName;
    }

    /// <summary>The lucky numbers as the upstream sends them: <c>{"straight:N": M}</c>, the page reads each as "straight:N:M" (r000/C5RoulletDataManager.ts:276-285).</summary>
    public static JsonObject Multipliers(IReadOnlyDictionary<int, int> lucky)
    {
        ArgumentNullException.ThrowIfNull(lucky);
        var multipliers = new JsonObject();
        foreach (var (number, multiplier) in lucky.OrderBy(entry => entry.Key))
        {
            multipliers[RouletteLiveResult.KeyOf(number)] = multiplier;
        }

        return multipliers;
    }

    /// <summary>A round's wire id as the upstream's shape (<c>"77886-…"</c>): the page keeps it in its history and reads nothing of it.</summary>
    public static string RoundIdOf(long roundNumber) => RouletteLiveWire.TableId + "-" + roundNumber.ToString(CultureInfo.InvariantCulture);

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static Dictionary<short, long> Positive(IReadOnlyDictionary<short, long> amounts) =>
        amounts.Where(entry => entry.Value > 0).ToDictionary(entry => entry.Key, entry => entry.Value);
}
