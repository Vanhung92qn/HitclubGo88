using System.Globalization;
using System.Text.Json.Nodes;
using Games.XocDia.C5;
using Games.XocDia.C5Jackpot;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.XocDia.C5;

/// <summary>
/// The Dealer round the page is told, and how (docs/THIET-KE-XOC-DIA-C5.md §4.1): its number, the page's state and seconds, the dealer, the
/// result once in, our players' money on it — and our round of it, if there is one.
/// </summary>
/// <param name="ResultRaw">The Dealer's result as stored ("0".."4", the red faces; on Xóc Đĩa Jackpot "1|1_red=3", with its multiplier —
/// the rules price it so), only in <see cref="XocDiaC5Wire.Result"/>. The page is told the red faces alone (<see cref="XocDiaC5Gates.ShownResult"/>).</param>
/// <param name="Round">Our round on this Dealer round; null when we have none (opened late, the game's switch closed).</param>
/// <param name="JackpotGrand">The jackpot page's GRAND meter as the Dealer's round opened with it (329), null when not seen or no jackpot.</param>
/// <param name="JackpotMinor">Its MINOR meter.</param>
/// <param name="JackpotSlot">The round's slot (<c>jackpot_raw</c>), only with the result shown.</param>
/// <param name="IsJackpot">Whether the upstream said the round popped, only with the result shown.</param>
internal sealed record XocDiaC5Scene(
    long RoundNumber,
    string State,
    int Timer,
    string DealerName,
    string? ResultRaw,
    IReadOnlyDictionary<short, long> TableBets,
    int Players,
    LiveBetRoundRecord? Round,
    long? JackpotGrand = null,
    long? JackpotMinor = null,
    string? JackpotSlot = null,
    bool IsJackpot = false)
{
    /// <summary>Nothing to tell yet: no Dealer round has been seen.</summary>
    public static XocDiaC5Scene None { get; } = new(0, XocDiaC5Wire.Locked, 0, "", null, new Dictionary<short, long>(), 0, null);
}

/// <summary>
/// The C5 Xóc Đĩa page's frames, built from the table as this host read it (docs/THIET-KE-XOC-DIA-C5.md §4; the contract:
/// docs/HOP-DONG-XOC-DIA-C5.md §3). Pure: the clock is handed in, nothing is read or sent here. Shared by both C5 versions; what a version
/// names (its table, its chat room) comes in its <see cref="XocDiaC5Table"/>.
/// </summary>
internal static class XocDiaC5Frames
{
    /// <summary>The shortest betting the page is shown: under it the page reads <c>locked</c>, so its last <c>betting</c> is gone before our close.</summary>
    public static readonly TimeSpan LeastShownBetting = TimeSpan.FromSeconds(1);

    /// <summary>The most Dealer results the opening frame carries: as many as the upstream sends (its <c>history</c>, 100 rounds; the page keeps 60 or 40).</summary>
    public const int HistoryLength = 100;

    /// <summary>
    /// The scene to tell now (§4.1). A new Dealer round with no round of ours yet, while the driver can still open one, is not told yet: the
    /// page goes on with the round it was shown, so a round does not start with a flash of "Ngưng cược".
    /// </summary>
    public static XocDiaC5Scene SceneOf(LiveTableView view, DateTimeOffset now, LiveRoundTiming timing, XocDiaC5Scene? last, bool jackpot = false)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(timing);
        var table = view.Table;
        if (table.Dealer is not { } dealer)
        {
            return last ?? XocDiaC5Scene.None;
        }

        var ours = table.Round is { } round && round.SessionId == dealer.SessionId ? round : null;
        if (ours is null && !dealer.ResultIn && last is not null && last.RoundNumber != dealer.SessionId
            && dealer.ClosesAt is { } closes && now < closes - timing.CloseMargin - timing.LeastWindow)
        {
            return last.State == XocDiaC5Wire.Betting ? last with { State = XocDiaC5Wire.Locked, Timer = 0 } : last;
        }

        string state;
        var timer = 0;
        if (dealer.ResultIn)
        {
            // A result is in: no betting, whatever our round says; a result the page could not read is not shown — on the jackpot page,
            // nor one whose slot it could not: it stops its reels on it, and a result without one throws there
            // (C5XDLJP_JackpotViewController.ts:85).
            state = XocDiaC5Gates.TryReadRedsInEitherForm(dealer.ResultRaw, out _) && (!jackpot || XocDiaC5JackpotSlot.TryRead(dealer.JackpotRaw, out _))
                ? XocDiaC5Wire.Result
                : XocDiaC5Wire.Locked;
        }
        else if (ours is { Status: LiveBetRoundStatus.Open } open && open.ClosesAt - now >= LeastShownBetting)
        {
            state = XocDiaC5Wire.Betting;
            timer = (int)Math.Floor((open.ClosesAt - now).TotalSeconds);
        }
        else
        {
            state = XocDiaC5Wire.Locked;
        }

        return new XocDiaC5Scene(
            dealer.SessionId,
            state,
            timer,
            dealer.DealerName ?? "",
            state == XocDiaC5Wire.Result ? dealer.ResultRaw : null,
            ours is null ? new Dictionary<short, long>() : Positive(table.Totals),
            ours is null ? 0 : table.Players,
            ours,
            jackpot ? dealer.JackpotAmount : null,
            jackpot ? dealer.JackpotMinor : null,
            jackpot && state == XocDiaC5Wire.Result ? dealer.JackpotRaw : null,
            jackpot && state == XocDiaC5Wire.Result && dealer.IsJackpot);
    }

    /// <summary>
    /// The scene with the virtual table's guests on it (docs/THIET-KE-XOC-DIA-C5.md §6): their money added to each gate's, their number to the
    /// players'. Display only.
    /// </summary>
    public static XocDiaC5Scene WithGuests(XocDiaC5Scene scene, IReadOnlyDictionary<short, long> totals, int players)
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
    /// 100 INITIAL (r000/C5XDLDataManager.ts:169-231): who the page is, its balance, the round, the table and chat room it must use from now on,
    /// the Dealer's last results (newest first: the page keeps the first 60 or 40 as they come, :233-250), the players, and the player's own
    /// bets on the round told.
    /// </summary>
    public static JsonObject Initial(XocDiaC5Table table, XocDiaC5Scene scene, string user, long balance, IReadOnlyList<LiveResult> results, IReadOnlyDictionary<short, long> userBets)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(results);
        var history = new JsonArray();
        foreach (var result in results)
        {
            if (history.Count == HistoryLength)
            {
                break;
            }

            if (XocDiaC5Gates.ShownResult(result.ResultRaw) is { } shown)
            {
                history.Add(new JsonObject { ["roundNumber"] = result.SessionId, ["result"] = shown });
            }
        }

        return new JsonObject
        {
            ["code"] = XocDiaC5Wire.Initial,
            ["user"] = user,
            ["balance"] = balance,
            ["roundNumber"] = scene.RoundNumber,
            ["tableId"] = table.TableId,
            ["chatRoomId"] = table.ChatRoomId,
            ["history"] = history,
            ["players"] = scene.Players,
            ["userBets"] = ByGate(userBets),
        };
    }

    /// <summary>
    /// 101 ROUND_UPDATE (r000/C5XDLDataManager.ts:261-333): <c>timer</c> only while betting, <c>result</c> — the red faces, a string as the
    /// upstream sends it (the page reads it with <c>parseInt</c>, r007/C5XDLHelper.ts:65-85) — only when the result shows. Never a
    /// <c>multipliers</c> (the owner's XC2 = A; an empty array would make the page drop the whole frame, DM:318).
    /// </summary>
    public static JsonObject RoundUpdate(XocDiaC5Scene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var frame = new JsonObject
        {
            ["code"] = XocDiaC5Wire.RoundUpdate,
            ["roundNumber"] = scene.RoundNumber,
            ["state"] = scene.State,
            ["dealerName"] = scene.DealerName,
            ["players"] = scene.Players,
            ["tableBets"] = ByGate(scene.TableBets),
        };
        if (scene.State == XocDiaC5Wire.Betting)
        {
            frame["timer"] = scene.Timer;
        }

        if (XocDiaC5Gates.ShownResult(scene.ResultRaw) is { } shown)
        {
            frame["result"] = shown;
        }

        // The jackpot page (r000/C5XDLJPDataManager.ts:333-348): its two meters on every frame they are known; the round's slot — the reels
        // the page stops — and whether it popped only with the result, never while betting (a slot then stops the reels from spinning).
        if (scene is { JackpotGrand: { } grand, JackpotMinor: { } minor })
        {
            frame["jackpotAmounts"] = new JsonObject { [XocDiaC5JackpotSlot.GrandKey] = grand, [XocDiaC5JackpotSlot.MinorKey] = minor };
        }

        if (scene.JackpotSlot is { } slot)
        {
            frame["jackpot"] = new JsonArray([.. slot.Split(',').Select(cell => (JsonNode)JsonValue.Create(cell))]);
            frame["isJackpot"] = scene.IsJackpot;
        }

        return frame;
    }

    /// <summary>102 BALANCE (r000/C5XDLDataManager.ts:401-404).</summary>
    public static JsonObject Balance(long balance) => new() { ["code"] = XocDiaC5Wire.Balance, ["balance"] = balance };

    /// <summary>103 BET_ACCEPTED (r000/C5XDLDataManager.ts:406-453): the player's TOTAL on each gate of the round, the page redraws from it.</summary>
    public static JsonObject BetAccepted(IReadOnlyDictionary<short, long> stakes) =>
        new() { ["code"] = XocDiaC5Wire.BetAccepted, ["bets"] = ByGate(stakes) };

    /// <summary>
    /// 104 PLAYER_WIN_RESULT (r000/C5XDLDataManager.ts:335-399): the Dealer's result, and what each of the player's winning gates brought back,
    /// the stake included — <c>{}</c> for a player who won nothing (the upstream's, to everyone at the table).
    /// </summary>
    public static JsonObject WinResult(string resultRaw, IReadOnlyDictionary<short, long> wins, (string TierKey, long Amount)? jackpot = null)
    {
        // The jackpot page adds the player's own share of a pop under its tier's key (r000/C5XDLJPDataManager.ts:413-414; its "+" adds it,
        // r006/C5XDLJPMoneyWinNoti.ts:66).
        var win = ByGate(wins);
        if (jackpot is { } share)
        {
            win[share.TierKey] = share.Amount;
        }

        return new() { ["code"] = XocDiaC5Wire.PlayerWinResult, ["result"] = XocDiaC5Gates.ShownResult(resultRaw) ?? resultRaw, ["win"] = win };
    }

    /// <summary>
    /// 117 (r003/C5XDLJPJackpotHistoryPopup.ts:181-206): the jackpot's pops, newest first, five a page — each its round (<c>id</c>, the number
    /// <c>220</c> asks back), when it popped, its tier (<c>jackpotKey</c>) and bonus gate (<c>betType</c>), the amount it shared and how many of
    /// our players won a share. A pop whose slot or amount is not known is not shown (never a guess).
    /// </summary>
    public static JsonObject JackpotHistory(LiveSunwinPops pops)
    {
        ArgumentNullException.ThrowIfNull(pops);
        var docs = new JsonArray();
        foreach (var pop in pops.Pops)
        {
            if (!XocDiaC5JackpotSlot.TryRead(pop.JackpotRaw, out var slot) || slot.Tier is not { } tier || pop.Jackpot is not { } amount)
            {
                continue;
            }

            var key = TierKey(tier);
            docs.Add(new JsonObject
            {
                ["id"] = pop.SessionId.ToString(CultureInfo.InvariantCulture),
                ["number"] = pop.SessionId,
                ["updatedAt"] = Iso(pop.PoppedAt),
                ["result"] = XocDiaC5Gates.ShownResult(pop.ResultRaw) ?? pop.ResultRaw,
                ["jackpot"] = new JsonObject
                {
                    ["jackpotKey"] = key,
                    ["betType"] = XocDiaC5Gates.WireName(slot.BonusGate),
                    ["values"] = new JsonArray([.. pop.JackpotRaw.Split(',').Select(cell => (JsonNode)JsonValue.Create(cell))]),
                },
                ["jackpotProgressiveAmounts"] = new JsonObject { [key] = amount },
                ["jackpotWinnerCount"] = pop.Ours?.Shares.Count(share => share.Won > 0) ?? 0,
            });
        }

        return new JsonObject { ["code"] = XocDiaC5Wire.JackpotHistoryFrame, ["history"] = new JsonObject { ["count"] = pops.Total, ["docs"] = docs } };
    }

    /// <summary>
    /// 118 (r003/C5XDLJPJackpotHistoryDetails.ts:133-157): one pop's winners at our table — players and the virtual table's guests, the most
    /// won first, twenty a page — each its name, its stake on the bonus gate and its share. None when our table had no round on it.
    /// </summary>
    public static JsonObject JackpotHistoryDetails(long sessionId, DateTimeOffset? poppedAt, LiveJackpotPop? pop, int page)
    {
        var winners = pop?.Shares.Where(share => share.Won > 0).OrderByDescending(share => share.Won).ThenBy(share => share.Name, StringComparer.Ordinal).ToList() ?? [];
        var docs = new JsonArray([.. winners.Skip((Math.Max(page, 1) - 1) * XocDiaC5Wire.JackpotDetailsPage).Take(XocDiaC5Wire.JackpotDetailsPage)
            .Select(share => (JsonNode)new JsonObject { ["displayName"] = share.Name, ["betAmount"] = share.Stake, ["winJpAmount"] = share.Won })]);
        var detail = new JsonObject
        {
            ["id"] = sessionId.ToString(CultureInfo.InvariantCulture),
            ["number"] = sessionId,
            ["players"] = new JsonObject { ["count"] = winners.Count, ["docs"] = docs },
        };
        if ((pop?.DecidedAt ?? poppedAt) is { } at)
        {
            detail["updatedAt"] = Iso(at);
        }

        return new JsonObject { ["code"] = XocDiaC5Wire.JackpotHistoryDetailsFrame, ["detail"] = detail };
    }

    /// <summary>A tier's key as the page names it (<c>grandJP</c>, <c>minorJP</c>).</summary>
    public static string TierKey(XocDiaC5JackpotTier tier) => tier == XocDiaC5JackpotTier.Grand ? XocDiaC5JackpotSlot.GrandKey : XocDiaC5JackpotSlot.MinorKey;

    private static string Iso(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    /// <summary>1 ERROR: the page reads none (r006/C5XDLNetWorkHandler.ts:169-194) — said all the same, never swallowed.</summary>
    public static JsonObject Error(string message) => new() { ["code"] = XocDiaC5Wire.Error, ["message"] = message };

    /// <summary>114 TIP_RANKING (r002/C5XDLRankPopup.ts:170-179): the day's top tippers, best first, each its <c>displayName</c> and <c>amount</c>.</summary>
    public static JsonObject TipRanking(IReadOnlyList<LiveTipper> tippers)
    {
        ArgumentNullException.ThrowIfNull(tippers);
        return new()
        {
            ["code"] = XocDiaC5Wire.TipRanking,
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
    /// 106 BET_HISTORY (r002/C5XDLHistoryBetPopup.ts:115-130): one entry a gate of a round, the round's entries together and the newest round
    /// first (the page merges neighbours of one round). A round in play reads "Chờ Kết Quả" (<c>RUNNING</c>, an empty <c>roundResult</c>);
    /// a refunded one is not shown (nothing was played); <c>winAmount</c> is what the gate brought back, the stake included (the page shows
    /// <c>winAmount − betAmount</c>).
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
                if (stake <= 0 || !XocDiaC5Gates.TryGateOf(gate, out var named))
                {
                    continue;
                }

                var back = returns?[gate] ?? 0;
                bets.Add(new JsonObject
                {
                    ["roundNumber"] = round.SessionId,
                    ["createdAt"] = round.FirstBetAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
                    ["status"] = returns is null ? XocDiaC5Wire.Running : back > 0 ? XocDiaC5Wire.Win : XocDiaC5Wire.Lose,
                    ["roundResult"] = returns is null ? "" : XocDiaC5Gates.ShownResult(round.ResultRaw) ?? round.ResultRaw,
                    ["betOption"] = XocDiaC5Gates.WireName(named),
                    ["betAmount"] = stake,
                    ["winAmount"] = back,
                });
            }
        }

        return new JsonObject { ["code"] = XocDiaC5Wire.BetHistoryFrame, ["bets"] = bets };
    }

    /// <summary>A map of stored gates to amounts as the page keys it, by wire name, in the gates' stored order; numbers that are no gate are left out.</summary>
    public static JsonObject ByGate(IReadOnlyDictionary<short, long> amounts)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        var byGate = new JsonObject();
        foreach (var (gate, amount) in amounts.OrderBy(entry => entry.Key))
        {
            if (XocDiaC5Gates.TryGateOf(gate, out var named))
            {
                byGate[XocDiaC5Gates.WireName(named)] = amount;
            }
        }

        return byGate;
    }

    private static Dictionary<short, long> Positive(IReadOnlyDictionary<short, long> amounts) =>
        amounts.Where(entry => entry.Value > 0).ToDictionary(entry => entry.Key, entry => entry.Value);
}
