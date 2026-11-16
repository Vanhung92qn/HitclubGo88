using System.Globalization;
using System.Text.Json.Nodes;
using Games.Sicbo.Live;
using FamilyGates = Games.Sicbo.Gates;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Sicbo.Live;

/// <summary>
/// The Dealer round the page is told, and how (docs/THIET-KE-SICBO-LIVE.md §4.1): its number, the page's state and seconds, the dealer, the
/// result once in and readable, our players' money on it — and our round of it, if there is one.
/// </summary>
/// <param name="ResultRaw">The Dealer's three dice once in and readable by the rules; null otherwise.</param>
/// <param name="Round">Our round on this Dealer round; null when we have none (opened late, the game's switch closed).</param>
internal sealed record SicboLiveScene(
    long RoundNumber,
    string State,
    int Timer,
    string DealerName,
    string? ResultRaw,
    IReadOnlyDictionary<short, long> TableBets,
    int Players,
    LiveBetRoundRecord? Round)
{
    /// <summary>Nothing to tell yet: no Dealer round has been seen.</summary>
    public static SicboLiveScene None { get; } = new(0, SicboLiveWire.Starting, 0, "", null, new Dictionary<short, long>(), 0, null);

    /// <summary>
    /// Whether the round's 104 is due: its result is in and readable, and our round of it has ended — settled, or refunded — or there is
    /// none. A round frozen to be refunded waits for its refund.
    /// </summary>
    public bool Finished => ResultRaw is not null && Round is null or { Status: LiveBetRoundStatus.Settled or LiveBetRoundStatus.Voided };
}

/// <summary>
/// Sicbo Live's frames, built from the table as this host read it (docs/THIET-KE-SICBO-LIVE.md §4; the contract: docs/HOP-DONG-SICBO-LIVE.md
/// §3). Pure: the clock is handed in, nothing is read or sent here.
/// </summary>
internal static class SicboLiveFrames
{
    /// <summary>The shortest betting the page is shown: under it the page reads <c>locked</c>, so its last <c>betting</c> is gone before our close.</summary>
    public static readonly TimeSpan LeastShownBetting = TimeSpan.FromSeconds(1);

    /// <summary>The most Dealer results the opening frame carries: the upstream's 100 (its session history keeps 100, r004/C5SBL_SessionHistory.ts:228).</summary>
    public const int HistoryLength = 100;

    /// <summary>
    /// The scene to tell now (docs/THIET-KE-SICBO-LIVE.md §4.1):
    /// <list type="bullet">
    /// <item>our round open with a second or more to go ⇒ <c>betting</c>, the whole seconds to OUR close;</item>
    /// <item>the Dealer's result in, readable, our round of it ended (or none) ⇒ <c>starting</c> — the page's 104 is due, and <c>starting</c> is
    ///   what lets the next <c>betting</c> clear the board (the page clears it only from <c>waiting</c> or <c>locked</c>, as the upstream does);</item>
    /// <item>a new Dealer round with no round of ours yet, while the driver can still open one ⇒ <c>starting</c> (silent);</item>
    /// <item>anything else ⇒ <c>locked</c>: closed, frozen, a result the rules cannot read, a round opened too late.</item>
    /// </list>
    /// </summary>
    public static SicboLiveScene SceneOf(LiveTableView view, DateTimeOffset now, LiveRoundTiming timing)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(timing);
        var table = view.Table;
        if (table.Dealer is not { } dealer)
        {
            return SicboLiveScene.None;
        }

        var ours = table.Round is { } round && round.SessionId == dealer.SessionId ? round : null;
        var result = dealer.ResultIn && SicboLiveGates.DiceOf(dealer.ResultRaw) is not null ? dealer.ResultRaw : null;
        string state;
        var timer = 0;
        if (dealer.ResultIn)
        {
            state = result is not null && ours is null or { Status: LiveBetRoundStatus.Settled or LiveBetRoundStatus.Voided }
                ? SicboLiveWire.Starting
                : SicboLiveWire.Locked;
        }
        else if (ours is { Status: LiveBetRoundStatus.Open } open && open.ClosesAt - now >= LeastShownBetting)
        {
            state = SicboLiveWire.Betting;
            timer = (int)Math.Floor((open.ClosesAt - now).TotalSeconds);
        }
        else if (ours is null && dealer.ClosesAt is { } closes && now < closes - timing.CloseMargin - timing.LeastWindow)
        {
            state = SicboLiveWire.Starting;
        }
        else
        {
            state = SicboLiveWire.Locked;
        }

        return new SicboLiveScene(
            dealer.SessionId,
            state,
            timer,
            dealer.DealerName ?? "",
            result,
            ours is null ? new Dictionary<short, long>() : Positive(table.Totals),
            ours is null ? 0 : table.Players,
            ours);
    }

    /// <summary>
    /// The scene with the virtual table's guests on it (docs/THIET-KE-SICBO-LIVE.md §4.4): their money added to each gate's, their number to the
    /// players'. Display only.
    /// </summary>
    public static SicboLiveScene WithGuests(SicboLiveScene scene, IReadOnlyDictionary<short, long> totals, int players)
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
    /// 100 SUBSCRIBE_INFO (r000/C5SBL_GameController.ts:473-501): who the page is, the chat room it must use, the Dealer's last results NEWEST
    /// FIRST (the page turns them over and reads each <c>result</c> a character a die), the players, and the player's own bets on the round told.
    /// </summary>
    public static JsonObject Subscribe(SicboLiveScene scene, string user, IReadOnlyList<LiveResult> results, IReadOnlyDictionary<short, long> userBets)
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

            if (SicboLiveGates.DiceOf(result.ResultRaw) is not null)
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
            ["code"] = SicboLiveWire.Subscribe,
            ["tableId"] = SicboLiveWire.TableId,
            ["user"] = UserOf(user),
            ["roundNumber"] = scene.RoundNumber,
            ["roundId"] = RoundIdOf(scene.RoundNumber),
            ["chatRoomId"] = SicboLiveWire.ChatRoomId,
            ["history"] = history,
            ["qbPlayerCount"] = scene.Players,
            ["userBets"] = ByName(userBets),
        };
    }

    /// <summary>
    /// 101 UPDATE_BET_INFO (r000/C5SBL_GameController.ts:531-574): the state and its seconds, the round's number, the dealer, the players and
    /// the money on each gate — <c>tableBets</c> always there (the page reads its keys, :559), empty when nothing is on the table.
    /// </summary>
    public static JsonObject RoundUpdate(SicboLiveScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return new JsonObject
        {
            ["code"] = SicboLiveWire.RoundUpdate,
            ["tableId"] = SicboLiveWire.TableId,
            ["roundId"] = RoundIdOf(scene.RoundNumber),
            ["roundNumber"] = scene.RoundNumber,
            ["state"] = scene.State,
            ["timer"] = scene.Timer,
            ["dealerName"] = scene.DealerName,
            ["qbPlayerCount"] = scene.Players,
            ["tableBets"] = ByName(scene.TableBets),
        };
    }

    /// <summary>
    /// 104 FINISH (r000/C5SBL_GameController.ts:576-601): the Dealer's three dice, every gate they win (<c>win_options</c>, which the page lights
    /// and needs — :593-596), and what each of the player's winning gates brought back, the stake included — <c>{}</c> for a player who won
    /// nothing (the upstream's, to everyone at the table).
    /// </summary>
    public static JsonObject Finish(long roundNumber, string resultRaw, IReadOnlyList<string> winOptions, IReadOnlyDictionary<short, long> wins)
    {
        ArgumentNullException.ThrowIfNull(winOptions);
        return new JsonObject
        {
            ["code"] = SicboLiveWire.Finish,
            ["tableId"] = SicboLiveWire.TableId,
            ["roundId"] = RoundIdOf(roundNumber),
            ["result"] = resultRaw,
            ["win_options"] = new JsonArray([.. winOptions.Select(name => (JsonNode)JsonValue.Create(name))]),
            ["win"] = ByName(wins),
        };
    }

    /// <summary>The gates the Dealer's dice win, by wire name, in the gates' order; empty for a result the rules cannot read.</summary>
    public static IReadOnlyList<string> WinOptions(ILiveRules rules, string resultRaw)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return rules.Returns(resultRaw) is { } returns
            ? [.. returns.Where(entry => entry.Value > 0).Select(entry => entry.Key).Order().Select(SicboLiveGates.NameOf)]
            : [];
    }

    /// <summary>103 BET_RESPONSE (r000/C5SBL_GameController.ts:613-619): the player's TOTAL on each gate of the round; the page then reads its balance.</summary>
    public static JsonObject BetResponse(IReadOnlyDictionary<short, long> stakes) =>
        new() { ["code"] = SicboLiveWire.BetResponse, ["bets"] = ByName(stakes) };

    /// <summary>406 (r000/C5SBL_WebSocketHandler.ts:28-31): a message the page shows as it is.</summary>
    public static JsonObject Error(string message) => new() { ["code"] = SicboLiveWire.Error, ["message"] = message };

    /// <summary>
    /// 114 TOP_TIP (r001/C5SBL_ChatController.ts:81-88; r003/C5SBL_RankView.ts bindData): the day's top tippers, best first — an ARRAY, empty or
    /// not: the page opens its chat only on it (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.6).
    /// </summary>
    public static JsonObject TipRanking(IReadOnlyList<LiveTipper> tippers)
    {
        ArgumentNullException.ThrowIfNull(tippers);
        return new()
        {
            ["code"] = SicboLiveWire.TipRanking,
            ["data"] = new JsonArray([.. tippers.Select(tipper => (JsonNode)new JsonObject { ["displayName"] = tipper.DisplayName, ["amount"] = tipper.Amount })]),
        };
    }

    /// <summary>
    /// 116 (r000/C5SBL_WebSocketHandler.ts:39-41; r000/C5SBL_GameController.ts:625-651): a round each, newest first. A settled round is
    /// <c>CONCLUDED</c> with its result (read a character a die) and each gate's stake and what it brought back, the stake included (the popup
    /// shows <c>winAmount − betAmount</c>, r003/C5SBL_BetHistoryDetailItemView.ts:64); a refunded one is told <c>REFUNDED</c> — the page draws only
    /// what is concluded. A settled round whose gates do not add up to what it paid is left out, never told a guess.
    /// </summary>
    public static JsonObject BetHistory(ILiveRules rules, IReadOnlyList<LivePlayerRound> rounds, Action<LivePlayerRound>? doesNotAddUp = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(rounds);
        var data = new JsonArray();
        foreach (var round in rounds)
        {
            IReadOnlyDictionary<short, long>? returns = null;
            if (round.Status == LiveBetRoundStatus.Settled)
            {
                returns = round is { ResultRaw: { } raw, Returned: { } returned } ? GateReturns(rules, raw, round.Stakes, returned) : null;
                if (returns is null)
                {
                    doesNotAddUp?.Invoke(round);
                    continue;
                }
            }
            else if (round.Status != LiveBetRoundStatus.Voided)
            {
                continue;
            }

            var bets = new JsonArray();
            foreach (var (gate, stake) in round.Stakes.OrderBy(entry => entry.Key))
            {
                if (stake > 0 && FamilyGates.IsValid(gate))
                {
                    bets.Add(new JsonObject
                    {
                        ["betOption"] = SicboLiveGates.NameOf(gate),
                        ["betAmount"] = stake,
                        ["winAmount"] = returns?[gate] ?? stake,
                    });
                }
            }

            var entry = new JsonObject
            {
                ["roundStatus"] = returns is null ? SicboLiveWire.Refunded : SicboLiveWire.Concluded,
                ["roundNumber"] = round.SessionId,
                ["bets"] = bets,
            };
            if (returns is not null)
            {
                entry["roundResult"] = round.ResultRaw;
            }

            data.Add(entry);
        }

        return new JsonObject { ["code"] = SicboLiveWire.BetHistoryFrame, ["rounds"] = new JsonObject { ["data"] = data } };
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

    /// <summary>A map of stored gates to amounts as the page keys it, by wire name, in the gates' order; only amounts above 0, only the 52 gates.</summary>
    public static JsonObject ByName(IReadOnlyDictionary<short, long> amounts)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        var byName = new JsonObject();
        foreach (var (gate, amount) in amounts.OrderBy(entry => entry.Key))
        {
            if (amount > 0 && FamilyGates.IsValid(gate))
            {
                byName[SicboLiveGates.NameOf(gate)] = amount;
            }
        }

        return byName;
    }

    /// <summary>The round's id on the wire, as the upstream's: the table, a dash, the round (only kept by the page).</summary>
    public static string RoundIdOf(long roundNumber) => string.Create(CultureInfo.InvariantCulture, $"{SicboLiveWire.TableId}-{roundNumber}");

    /// <summary>
    /// The player's name as the opening frame's <c>user</c>: as it is, but a name that is exactly <c>Anonymous</c> — which the page takes for a dead
    /// ticket (<see cref="SicboLiveWire.Anonymous"/>) — gets a no-break space after it.
    /// </summary>
    public static string UserOf(string displayName) =>
        string.Equals(displayName, SicboLiveWire.Anonymous, StringComparison.Ordinal) ? displayName + " " : displayName;

    private static Dictionary<short, long> Positive(IReadOnlyDictionary<short, long> amounts) =>
        amounts.Where(entry => entry.Value > 0).ToDictionary(entry => entry.Key, entry => entry.Value);
}
