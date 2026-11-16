using System.Globalization;
using System.Text.Json.Nodes;
using Games.TaiXiu;
using Games.TaiXiu.C5Jackpot;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.TaiXiu.C5Jackpot;

/// <summary>
/// The Dealer round the page is told, and how (docs/THIET-KE-TAI-XIU-JACKPOT.md §4.1): its number, the page's state and seconds, the dealer, the
/// result once in, the money and the players on each gate — and our round of it, if there is one.
/// </summary>
/// <param name="ResultRaw">The Dealer's result, only in <see cref="TaiXiuC5JackpotWire.Starting"/> after the round (the upstream's own place for it).</param>
/// <param name="TableBets">What is on each gate of our round (the virtual table's guests added when shown).</param>
/// <param name="TableBetsPlayers">How many bet on each gate of our round (the guests added when shown).</param>
/// <param name="Round">Our round on this Dealer round; null when we have none (opened late, the game's switch closed, not opened yet).</param>
/// <param name="Jackpot">The running jackpot the upstream shows on the Dealer's table (its <c>jackpotAmounts.jackpot</c>, kept by the core's feed,
/// V433): display only — no pop of it is ours until the core's step B. Null while the feed has not seen it.</param>
/// <param name="Slot">The two slot faces the Dealer's round stopped on (<c>"1,1"</c>), once the mirror holds them and never while betting (the
/// page stops its reels on any frame that carries them, r000/C5TXJP_ViewController.ts:612-616).</param>
internal sealed record TaiXiuC5JackpotScene(
    long RoundNumber,
    string State,
    int Timer,
    string DealerName,
    string? ResultRaw,
    IReadOnlyDictionary<short, long> TableBets,
    IReadOnlyDictionary<short, int> TableBetsPlayers,
    LiveBetRoundRecord? Round,
    long? Jackpot = null,
    string? Slot = null)
{
    /// <summary>Nothing to tell yet: no Dealer round has been seen.</summary>
    public static TaiXiuC5JackpotScene None { get; } =
        new(0, TaiXiuC5JackpotWire.Locked, 0, "", null, new Dictionary<short, long>(), new Dictionary<short, int>(), null);
}

/// <summary>
/// Tài Xỉu Jackpot's frames, built from the table as this host read it (docs/THIET-KE-TAI-XIU-JACKPOT.md §4; the contract:
/// docs/HOP-DONG-TAI-XIU-JACKPOT.md §3). Pure: the clock is handed in, nothing is read or sent here.
/// </summary>
internal static class TaiXiuC5JackpotFrames
{
    /// <summary>The shortest betting the page is shown: under it the page reads <c>locked</c>, so its last <c>betting</c> is gone before our close.</summary>
    public static readonly TimeSpan LeastShownBetting = TimeSpan.FromSeconds(1);

    /// <summary>How long the upstream stays <c>locked</c> after its own close before <c>waiting</c> (capture of 2026-11-16: ~5 s every round).</summary>
    public static readonly TimeSpan LockedFor = TimeSpan.FromSeconds(5);

    /// <summary>The most Dealer results the opening frame carries: as many as the upstream sends (its <c>history</c>, 100 rounds).</summary>
    public const int HistoryLength = 100;

    /// <summary>
    /// The scene to tell now (§4.1). The upstream's own order: <c>betting</c> while our round takes bets (to our close, its seconds); then
    /// <c>locked</c> to the Dealer's close and 5 s past it; then <c>waiting</c> while the Dealer shakes; then <c>starting</c> with the result,
    /// which stays through the next Dealer round until our round of it opens. A result these rules cannot read is not shown (the round is
    /// refunded): the table waits.
    /// </summary>
    public static TaiXiuC5JackpotScene SceneOf(LiveTableView view, DateTimeOffset now, LiveRoundTiming timing, TaiXiuC5JackpotScene? last)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(timing);
        var table = view.Table;
        if (table.Dealer is not { } dealer)
        {
            return last ?? TaiXiuC5JackpotScene.None;
        }

        var ours = table.Round is { } round && round.SessionId == dealer.SessionId ? round : null;
        string state;
        var timer = 0;
        string? result = null;
        if (dealer.ResultIn)
        {
            if (TaiXiuC5JackpotRules.TryReadDice(dealer.ResultRaw) is not null)
            {
                state = TaiXiuC5JackpotWire.Starting;
                result = dealer.ResultRaw;
            }
            else
            {
                state = TaiXiuC5JackpotWire.Waiting;
            }
        }
        else if (ours is { Status: LiveBetRoundStatus.Open } open && open.ClosesAt - now >= LeastShownBetting)
        {
            state = TaiXiuC5JackpotWire.Betting;
            timer = (int)Math.Floor((open.ClosesAt - now).TotalSeconds);
        }
        else if (ours is null && dealer.ClosesAt is { } opening && now < opening - timing.CloseMargin - timing.LeastWindow)
        {
            // A new Dealer round our driver can still open: the page waits in "starting", as the upstream's own between two rounds.
            state = TaiXiuC5JackpotWire.Starting;
        }
        else
        {
            state = dealer.ClosesAt is { } closes && now >= closes + LockedFor ? TaiXiuC5JackpotWire.Waiting : TaiXiuC5JackpotWire.Locked;
        }

        return new TaiXiuC5JackpotScene(
            dealer.SessionId,
            state,
            timer,
            dealer.DealerName ?? "",
            result,
            ours is null ? new Dictionary<short, long>() : Positive(table.Totals),
            ours is null ? new Dictionary<short, int>() : table.PlayersByGate.Where(entry => entry.Value > 0).ToDictionary(entry => entry.Key, entry => entry.Value),
            ours,
            dealer.JackpotAmount,
            state != TaiXiuC5JackpotWire.Betting && TaiXiuC5JackpotSlot.TryRead(dealer.JackpotRaw) is not null ? dealer.JackpotRaw : null);
    }

    /// <summary>
    /// The scene with the virtual table's guests on it (§4.6): their money added to each gate's, their number to each gate's players. Display only.
    /// </summary>
    public static TaiXiuC5JackpotScene WithGuests(TaiXiuC5JackpotScene scene, IReadOnlyDictionary<short, long> totals, IReadOnlyDictionary<short, int> players)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(totals);
        ArgumentNullException.ThrowIfNull(players);
        if (totals.Count == 0 && players.Count == 0)
        {
            return scene;
        }

        var money = new Dictionary<short, long>(scene.TableBets);
        foreach (var (gate, amount) in totals)
        {
            money[gate] = money.GetValueOrDefault(gate) + amount;
        }

        var people = new Dictionary<short, int>(scene.TableBetsPlayers);
        foreach (var (gate, count) in players)
        {
            people[gate] = people.GetValueOrDefault(gate) + count;
        }

        return scene with { TableBets = money, TableBetsPlayers = people };
    }

    /// <summary>
    /// The frames of one tell after <paramref name="lastState"/> was told: the round update — preceded, when a round's betting would come
    /// without a <c>starting</c> before it, by one <c>starting</c> (the page clears its round's labels and its "Ngưng cược" mark only there,
    /// r000/C5TXJP_ViewController.ts:775; HOP-DONG §4).
    /// </summary>
    public static IReadOnlyList<JsonObject> FramesOf(TaiXiuC5JackpotScene scene, string? lastState)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (scene.State == TaiXiuC5JackpotWire.Betting && lastState is not null
            && lastState != TaiXiuC5JackpotWire.Starting && lastState != TaiXiuC5JackpotWire.Betting)
        {
            return [RoundUpdate(scene with { State = TaiXiuC5JackpotWire.Starting, Timer = 0, ResultRaw = null, Slot = null }), RoundUpdate(scene)];
        }

        return [RoundUpdate(scene)];
    }

    /// <summary>
    /// 100 INITIAL (r000/C5TXJP_ViewController.ts:610-647): who the page is, the round as it stands, the Dealer's last results (newest first, the
    /// first one's number required: :643) and the player's own bets on the round told.
    /// </summary>
    public static JsonObject Initial(TaiXiuC5JackpotScene scene, string user, IReadOnlyList<LiveResult> results, IReadOnlyDictionary<short, long> userBets)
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

            if (TaiXiuC5JackpotRules.TryReadDice(result.ResultRaw) is not null)
            {
                history.Add(new JsonObject { ["roundNumber"] = result.SessionId, ["result"] = result.ResultRaw });
            }
        }

        var frame = RoundUpdate(scene);
        frame["code"] = TaiXiuC5JackpotWire.Initial;
        frame["user"] = user;
        frame["history"] = history;
        frame["userBets"] = ByName(userBets);
        return frame;
    }

    /// <summary>
    /// 101 ROUND_UPDATE: the page has no branch for it — it reads the fields every frame may carry (r000/C5TXJP_ViewController.ts:573-605,
    /// 745-778). As the upstream sends it: every gate's money and players (0 where none), <c>timer</c> 0 outside betting, <c>result</c> in
    /// <c>starting</c> after the round, the running jackpot (<c>jackpotAmounts</c>, :617-620) when known, the slot's faces (<c>jackpot</c>, two
    /// strings, :612-616) once the round's are in.
    /// </summary>
    public static JsonObject RoundUpdate(TaiXiuC5JackpotScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var frame = new JsonObject
        {
            ["code"] = TaiXiuC5JackpotWire.RoundUpdate,
            ["roundNumber"] = scene.RoundNumber,
            ["state"] = scene.State,
            ["timer"] = scene.Timer,
            ["dealerName"] = scene.DealerName,
            ["tableBets"] = EveryGate(scene.TableBets),
            ["tableBetsPlayers"] = EveryGate(scene.TableBetsPlayers.ToDictionary(entry => entry.Key, entry => (long)entry.Value)),
        };
        if (scene.ResultRaw is { } result)
        {
            frame["result"] = result;
        }

        if (scene.Jackpot is { } jackpot)
        {
            frame["jackpotAmounts"] = new JsonObject { ["jackpot"] = jackpot };
        }

        if (SlotOf(scene.Slot) is { } slot)
        {
            frame["jackpot"] = slot;
        }

        return frame;
    }

    /// <summary>The slot's faces as the page indexes them (<c>parseInt(b[0])</c>, <c>parseInt(b[1])</c>): two strings, as the upstream's; null when unreadable.</summary>
    private static JsonArray? SlotOf(string? slot) =>
        TaiXiuC5JackpotSlot.TryRead(slot) is { } faces
            ? new JsonArray(faces.First.ToString(CultureInfo.InvariantCulture), faces.Second.ToString(CultureInfo.InvariantCulture))
            : null;

    /// <summary>
    /// 104 ROUND_RESULT (r000/C5TXJP_ViewController.ts:648-706), to everyone at the table, as the upstream: the result, the slot's faces when
    /// known, the gates it wins (Tài-or-Xỉu first), and what each of the player's winning gates brought back, the stake included — <c>{}</c> for a
    /// player who won nothing. <c>isJackpot</c> stays false until the core's step B pays a pop of ours: the page's pop (:668) with no share of it
    /// would tell a winner of nothing. Null when the result is not this game's.
    /// </summary>
    public static JsonObject? RoundResult(string resultRaw, IReadOnlyDictionary<short, long> wins, string? slot = null)
    {
        ArgumentNullException.ThrowIfNull(wins);
        if (TaiXiuC5JackpotRules.TryReadDice(resultRaw) is not { } dice)
        {
            return null;
        }

        var side = dice.Winner == Side.Tai ? TaiXiuC5JackpotGate.Tai : TaiXiuC5JackpotGate.Xiu;
        var parity = dice.Total % 2 == 0 ? TaiXiuC5JackpotGate.Even : TaiXiuC5JackpotGate.Odd;
        var frame = new JsonObject
        {
            ["code"] = TaiXiuC5JackpotWire.RoundResult,
            ["result"] = resultRaw,
            ["isJackpot"] = false,
            ["win_options"] = new JsonArray(TaiXiuC5JackpotWire.NameOf((short)side), TaiXiuC5JackpotWire.NameOf((short)parity)),
            ["win"] = ByName(Positive(wins)),
        };
        if (SlotOf(slot) is { } faces)
        {
            frame["jackpot"] = faces;
        }

        return frame;
    }

    /// <summary>103 BET_ACCEPTED (r000/C5TXJP_ViewController.ts:707-723): the player's TOTAL on each gate of the round, the page redraws from it.</summary>
    public static JsonObject BetAccepted(IReadOnlyDictionary<short, long> stakes) =>
        new() { ["code"] = TaiXiuC5JackpotWire.BetAccepted, ["bets"] = ByName(Positive(stakes)) };

    /// <summary>A frame that is its code alone: 108 (tip taken), 406 / 413 (not enough), 417 (the server is busy) — the page's own words follow.</summary>
    public static JsonObject Code(int code) => new() { ["code"] = code };

    /// <summary>1 ERROR: the page has no branch for it (r000/C5TXJP_ViewController.ts:606-744) — said all the same, never swallowed.</summary>
    public static JsonObject Error(string message) => new() { ["code"] = TaiXiuC5JackpotWire.Error, ["message"] = message };

    /// <summary>114 TOP_TIPS (r000/C5TXJP_RankViewController.ts:100-124): the day's top tippers, best first, each its <c>displayName</c> and <c>amount</c>.</summary>
    public static JsonObject TopTips(IReadOnlyList<LiveTipper> tippers)
    {
        ArgumentNullException.ThrowIfNull(tippers);
        return new()
        {
            ["code"] = TaiXiuC5JackpotWire.TopTipsFrame,
            ["data"] = new JsonArray([.. tippers.Select(tipper => (JsonNode)new JsonObject { ["displayName"] = tipper.DisplayName, ["amount"] = tipper.Amount })]),
        };
    }

    /// <summary>
    /// 117 JACKPOT_HISTORY (r000/C5TXJP_JackpotHistoryViewController.ts:119-138) with no pop: <c>history</c> is read before any check (:123), so it
    /// is always there. The pops come with the core's C5 jackpot (THIET-KE §4.5, G2c).
    /// </summary>
    public static JsonObject NoJackpotHistory() =>
        new() { ["code"] = TaiXiuC5JackpotWire.JackpotHistoryFrame, ["history"] = new JsonObject { ["count"] = 0, ["docs"] = new JsonArray() } };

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

    /// <summary>
    /// 106 BETS_HISTORY (r000/C5TXJP_HistoryBetViewController.ts:80-148): ended rounds only, newest first, one entry a gate of a round with its
    /// total (the page merges neighbours of one round and drops a second entry of one gate: :136-141). <c>winAmount</c> is what the gate brought
    /// back, the stake included (the page shows <c>winAmount − betAmount</c>: :130); a refunded round brings its stakes back and has no result.
    /// </summary>
    public static JsonObject BetHistory(ILiveRules rules, IReadOnlyList<LivePlayerRound> rounds, Action<LivePlayerRound>? doesNotAddUp = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(rounds);
        var bets = new JsonArray();
        foreach (var round in rounds)
        {
            IReadOnlyDictionary<short, long>? returns;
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

                case LiveBetRoundStatus.Voided:
                    returns = round.Stakes;
                    break;

                default:
                    continue;
            }

            foreach (var (gate, stake) in round.Stakes.OrderBy(entry => entry.Key))
            {
                if (stake <= 0 || TaiXiuC5JackpotWire.NameOf(gate) is not { } name)
                {
                    continue;
                }

                var back = returns.GetValueOrDefault(gate);
                bets.Add(new JsonObject
                {
                    ["roundNumber"] = round.SessionId,
                    ["createdAt"] = round.FirstBetAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
                    ["status"] = round.Status == LiveBetRoundStatus.Voided ? TaiXiuC5JackpotWire.Refund : back > 0 ? TaiXiuC5JackpotWire.Win : TaiXiuC5JackpotWire.Lose,
                    ["roundResult"] = round.Status == LiveBetRoundStatus.Settled ? round.ResultRaw : "",
                    ["betOption"] = name,
                    ["betAmount"] = stake,
                    ["winAmount"] = back,
                });
            }
        }

        return new JsonObject { ["code"] = TaiXiuC5JackpotWire.BetHistoryFrame, ["bets"] = bets };
    }

    /// <summary>A map of stored gates to amounts as the page keys it, by wire name; gates that are not one of the four are left out.</summary>
    public static JsonObject ByName(IReadOnlyDictionary<short, long> amounts)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        var byName = new JsonObject();
        foreach (var gate in TaiXiuC5JackpotWire.Gates)
        {
            if (amounts.TryGetValue(gate, out var amount))
            {
                byName[TaiXiuC5JackpotWire.NameOf(gate)!] = amount;
            }
        }

        return byName;
    }

    /// <summary>Every one of the four gates by wire name, 0 where nothing: the upstream's <c>tableBets</c> and <c>tableBetsPlayers</c>.</summary>
    private static JsonObject EveryGate(IReadOnlyDictionary<short, long> amounts)
    {
        var byName = new JsonObject();
        foreach (var gate in TaiXiuC5JackpotWire.Gates)
        {
            byName[TaiXiuC5JackpotWire.NameOf(gate)!] = amounts.GetValueOrDefault(gate);
        }

        return byName;
    }

    private static Dictionary<short, long> Positive(IReadOnlyDictionary<short, long> amounts) =>
        amounts.Where(entry => entry.Value > 0).ToDictionary(entry => entry.Key, entry => entry.Value);
}
