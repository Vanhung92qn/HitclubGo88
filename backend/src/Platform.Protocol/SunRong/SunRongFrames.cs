using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Protocol.Dual;

namespace Platform.Protocol.SunRong;

/// <summary>
/// Sun Rồng's frames, each spelled exactly as the client reads it, each through <see cref="DualFrames.Extension"/> (gid 501,
/// written last; the client reads <c>n[1].cmd</c> and never the gid, SDBNetworkHandler.ts:165-207). Contract:
/// docs/HOP-DONG-SUN-RONG.md §5. Every name is written out, no naming policy: <c>timeBetCountdown</c>, <c>jackpotResultRaw</c>,
/// <c>jW</c>, <c>uC</c> are case-exact. A colour travels as its name (<see cref="SunRongWire.GemName"/>), never its code.
/// </summary>
public static class SunRongFrames
{
    private const long MaxSafe = 9_007_199_254_740_991;

    /// <summary>
    /// SUBSCRIBE_INFO answered with the room (SDBViewController.ts:530-600, 706-716). <c>odds</c>, <c>bs</c>, <c>b</c>, <c>htr</c> and
    /// <c>version</c> are read unchecked: always sent. The wheel's segment of the current round is said only once it turns, its gems
    /// only once it ended: a turning round's gems go as <c>""</c>, which only makes the client's slot spin (SDBViewController.ts:575-579).
    /// </summary>
    public static JsonArray Table(SunRongTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentOutOfRangeException.ThrowIfNegative(table.CountdownSeconds);
        var payload = new JsonObject
        {
            ["cmd"] = Int(SunRongWire.Subscribe),
            ["sessionId"] = Int(table.RoundNumber),
            ["status"] = StatusName(table.Status),
            ["timeBetCountdown"] = Int(table.Status == SunRongTableStatus.Betting ? table.CountdownSeconds : 0),
            ["odds"] = Odds(table.Odds),
            ["bs"] = Gates(table.Gates, withPlayers: true),
            ["b"] = OwnTotals(table.Own, "v"),
            ["htr"] = Results(table.Results),
            ["anim"] = Int(table.Wheel.StopStyle),
        };
        if (table.JackpotAmount is { } jackpot)
        {
            payload["jackpotAmount"] = Int(Money(jackpot));
        }

        switch (table.Status)
        {
            case SunRongTableStatus.Resulting:
                if (table.Gems is not null)
                {
                    throw new ArgumentException("A turning round's gems are not told before its result.", nameof(table));
                }

                payload["resultIndex"] = Int(table.Wheel.Segment);
                payload["second"] = table.SpinSecondsLeft is { } left && left >= 0
                    ? left
                    : throw new ArgumentException("A turning round says how long it has left.", nameof(table));
                payload["jackpotResultRaw"] = string.Empty;
                break;
            case SunRongTableStatus.Ended:
                payload["resultIndex"] = Int(table.Wheel.Segment);
                payload["jackpotResultRaw"] = table.Gems is { } shown
                    ? Raw(shown)
                    : throw new ArgumentException("An ended round shows its gems.", nameof(table));
                break;
            default:
                payload["lastResultIndex"] = Int(table.Wheel.Segment);
                if (table.Gems is { } last)
                {
                    payload["lastJackpotResultRaw"] = Raw(last);
                }

                break;
        }

        payload["coins"] = Coins();
        payload["version"] = new JsonObject { ["version"] = SunRongWire.ClientVersion };
        return Frame(payload);
    }

    /// <summary>START_GAME (SDBViewController.ts:497-514): the round's number and the seconds to count down.</summary>
    public static JsonArray StartGame(long roundNumber, long countdownSeconds, long? jackpotAmount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(countdownSeconds);
        var payload = new JsonObject
        {
            ["cmd"] = Int(SunRongWire.StartGame),
            ["sessionId"] = Int(roundNumber),
            ["timeBetCountdown"] = Int(countdownSeconds),
        };
        if (jackpotAmount is { } jackpot)
        {
            payload["jackpotAmount"] = Int(Money(jackpot));
        }

        return Frame(payload);
    }

    /// <summary>
    /// UPDATE_BET_INFO (SDBViewController.ts:464-478): every colour's total. <c>uC</c> is handed to every button, none of which
    /// shows it (no <c>lbl_user</c> in either prefab): it says how many bet this round.
    /// </summary>
    public static JsonArray BetInfo(IReadOnlyList<SunRongGateTotal> gates, long bettors) => Frame(new JsonObject
    {
        ["cmd"] = Int(SunRongWire.UpdateBetInfo),
        ["bs"] = Gates(gates, withPlayers: false),
        ["uC"] = Int(bettors),
    });

    /// <summary>
    /// SLOTMACHINE_RESULT (SDBViewController.ts:479-496): the wheel starts a second later and turns to <c>resultIndex</c>. The first
    /// frame that tells a result: sent only once betting's close is committed.
    /// </summary>
    public static JsonArray SpinStarted(SunRongWheelAt wheel) => Frame(new JsonObject
    {
        ["cmd"] = Int(SunRongWire.SlotMachineResult),
        ["resultIndex"] = Int(wheel.Segment),
        ["anim"] = Int(wheel.StopStyle),
    });

    /// <summary>
    /// FINISH (SDBViewController.ts:632-681), once the round is settled and the wheel rests. <c>wns</c> carries the reader's own line
    /// only — the client reads no other (SDBViewController.ts:646-650) —, empty when the reader did not bet. <c>jackpotAmount</c> is
    /// read unchecked: always sent (JackpotItemView.ts:39-60 draws NaN without it).
    /// </summary>
    public static JsonArray Finish(
        long roundNumber,
        DateTimeOffset startedAt,
        int gemCode,
        SunRongGems gems,
        bool jackpot,
        long jackpotAmount,
        SunRongFinishLine? own)
    {
        var wns = new JsonArray();
        if (own is { } line)
        {
            wns.Add(new JsonObject
            {
                ["uid"] = Uid(line.PlayerId),
                ["wm"] = Int(Money(line.Returned)),
                ["m"] = Int(Money(line.Balance)),
                ["jW"] = Int(Money(line.JackpotWon)),
            });
        }

        return Frame(new JsonObject
        {
            ["cmd"] = Int(SunRongWire.Finish),
            ["wns"] = wns,
            ["result"] = SunRongWire.GemName(gemCode),
            ["sessionId"] = Int(roundNumber),
            ["startTime"] = Int(startedAt.ToUnixTimeMilliseconds()),
            ["jackpotResultRaw"] = Raw(gems),
            ["jackpotAmount"] = Int(Money(jackpotAmount)),
            ["jackpot"] = JsonValue.Create(jackpot),
        });
    }

    /// <summary>
    /// A bet taken, for its own player ONLY: <c>m</c> sets the gold on whoever reads it, uid unread (SDBViewController.ts:430-444).
    /// <c>bs</c> holds totals — the client sets each button to its <c>b</c> (SDBBetButton.ts:196-203). The answer to a rebet (1953)
    /// too: the client ignores 1953's own body (SDBViewController.ts:728). No balance known: <c>m</c> is −1, and the client keeps its
    /// label (docs/HOP-DONG-SUN-RONG.md §5.3).
    /// </summary>
    public static JsonArray BetTaken(IReadOnlyList<SunRongOwnStake> totals, long? balance) => Frame(new JsonObject
    {
        ["cmd"] = Int(SunRongWire.Bet),
        ["bs"] = OwnTotals(totals, "b"),
        ["m"] = Int(balance is { } gold ? Money(gold) : -1),
    });

    /// <summary>UPDATE_SESSION_INFO (SDBViewController.ts:717-727): floating words and the gold, set as said — a void's refund.</summary>
    public static JsonArray SessionInfo(string message, long balance)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return Frame(new JsonObject { ["cmd"] = Int(SunRongWire.UpdateSessionInfo), ["msg"] = message, ["m"] = Int(Money(balance)) });
    }

    /// <summary>USER_COUNT (SDBViewController.ts:459-463): how many are in the room.</summary>
    public static JsonArray UserCount(long count) =>
        Frame(new JsonObject { ["cmd"] = Int(SunRongWire.UserCount), ["uC"] = Int(count) });

    /// <summary>
    /// GET_BET_HISTORY answered (SDBViewController.ts:398-429; SDBBetHistoryItemView.ts:41-61). <c>wm</c> is net and signed: the client
    /// writes the minus itself and <c>formatNumber</c> drops the sign (StringUtils.ts:92-101). <c>count</c> pages the list, 6 a page.
    /// </summary>
    public static JsonArray History(long count, IReadOnlyList<SunRongHistoryLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var items = new JsonArray();
        foreach (var line in lines)
        {
            items.Add(new JsonObject
            {
                ["sid"] = Int(line.RoundNumber),
                ["rs"] = line.GemCode is { } gem ? SunRongWire.GemName(gem) : string.Empty,
                ["et"] = Int(line.At.ToUnixTimeMilliseconds()),
                ["wm"] = Int(Signed(line.Net)),
                ["bs"] = OwnTotals(line.Stakes, "b"),
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(SunRongWire.BetHistory), ["items"] = items, ["count"] = Int(count) });
    }

    /// <summary>FETCH_TOP answered (SDBViewController.ts:682-686; SDBBetRankView.ts:42-54): <c>t</c> must say "BET".</summary>
    public static JsonArray Top(IReadOnlyList<SunRongRankLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var items = new JsonArray();
        foreach (var line in lines)
        {
            items.Add(new JsonObject { ["r"] = Int(line.Rank), ["dn"] = line.DisplayName, ["m"] = Int(Money(line.Money)) });
        }

        return Frame(new JsonObject { ["cmd"] = Int(SunRongWire.FetchTop), ["t"] = SunRongWire.TopKind, ["d"] = items });
    }

    /// <summary>
    /// FETCH_JP_HISTORY answered (r000/SDBJackpotHistoryView.ts:123-162): a page of pops, newest first. <c>jackpotResult</c> names the
    /// three gems; the client draws all three with the first (r000/SDBJackpotHistoryItemView.ts:77-83).
    /// </summary>
    public static JsonArray Jackpots(IReadOnlyList<SunRongJackpotPopShown> pops, long count)
    {
        ArgumentNullException.ThrowIfNull(pops);
        var items = new JsonArray();
        foreach (var pop in pops)
        {
            var wns = new JsonArray();
            foreach (var winner in pop.Winners)
            {
                wns.Add(new JsonObject { ["wm"] = Int(Money(winner.Won)), ["dn"] = winner.DisplayName, ["bA"] = Int(Money(winner.Stake)) });
            }

            items.Add(new JsonObject
            {
                ["jackpotValue"] = Int(Money(pop.Amount)),
                ["T"] = Int(pop.At.ToUnixTimeMilliseconds()),
                ["jackpotResult"] = Raw(new SunRongGems(pop.GemCode, pop.GemCode, pop.GemCode)),
                ["sid"] = Int(pop.RoundNumber),
                ["wns"] = wns,
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(SunRongWire.JackpotHistory), ["items"] = items, ["count"] = Int(count) });
    }

    /// <summary>FETCH_LIST_PLAYER answered (SDBUserOnlinePopup.ts:81-94): an empty page makes the client step back a page.</summary>
    public static JsonArray Players(IReadOnlyList<SunRongPlayerLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var items = new JsonArray();
        foreach (var line in lines)
        {
            items.Add(new JsonObject
            {
                ["dn"] = line.DisplayName,
                ["uid"] = line.Uid,
                ["m"] = Int(Money(line.Money)),
                ["a"] = line.AvatarUrl,
                ["tB"] = Int(line.Rank),
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(SunRongWire.Players), ["ps"] = items });
    }

    /// <summary>FETCH_CHAT_HISTORY answered (SDBChatController.ts:54-78).</summary>
    public static JsonArray ChatHistory(IReadOnlyList<SunRongChatLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var items = new JsonArray();
        foreach (var line in lines)
        {
            items.Add(new JsonObject { ["dn"] = line.DisplayName, ["mgs"] = line.Message });
        }

        return Frame(new JsonObject { ["cmd"] = Int(SunRongWire.ChatHistory), ["d"] = items });
    }

    /// <summary>One line of chat (SDBChatController.ts:80-93).</summary>
    public static JsonArray Chat(SunRongChatLine line) =>
        Frame(new JsonObject { ["cmd"] = Int(SunRongWire.Chat), ["dn"] = line.DisplayName, ["mgs"] = line.Message });

    /// <summary>
    /// ERROR_MESSAGE (SDBViewController.ts:701-705): floating words — but "Cược không hợp lệ" is hidden and "Bạn không thể spam chat"
    /// goes to the chat box. <c>mgs</c> is required.
    /// </summary>
    public static JsonArray Error(string message) => DualFrames.Error(SunRongWire.GameId, message);

    /// <summary>The results the client is given: the last <see cref="SunRongWire.MostResults"/>, and never exactly 108.</summary>
    private static JsonArray Results(IReadOnlyList<SunRongResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        var skip = Math.Max(0, results.Count - SunRongWire.MostResults);
        if (results.Count - skip == SunRongWire.BrokenResultCount)
        {
            skip++;
        }

        var rows = new JsonArray();
        for (var index = skip; index < results.Count; index++)
        {
            var result = results[index];
            rows.Add(new JsonObject
            {
                ["result"] = SunRongWire.GemName(result.GemCode),
                ["sessionId"] = Int(result.RoundNumber),
                ["st"] = Int(result.At.ToUnixTimeMilliseconds()),
            });
        }

        return rows;
    }

    private static JsonArray Odds(IReadOnlyList<SunRongOdds> odds)
    {
        ArgumentNullException.ThrowIfNull(odds);
        var rows = new JsonArray();
        foreach (var odd in odds)
        {
            rows.Add(new JsonObject { ["name"] = SunRongWire.GemName(odd.GemCode), ["rate"] = Int(odd.Rate) });
        }

        return rows;
    }

    private static JsonArray Gates(IReadOnlyList<SunRongGateTotal> gates, bool withPlayers)
    {
        ArgumentNullException.ThrowIfNull(gates);
        var rows = new JsonArray();
        foreach (var gate in gates)
        {
            var row = new JsonObject { ["eid"] = SunRongWire.GemName(gate.GemCode) };
            if (withPlayers)
            {
                row["uC"] = Int(gate.Players);
            }

            row["v"] = Int(Money(gate.Stake));
            rows.Add(row);
        }

        return rows;
    }

    private static JsonArray OwnTotals(IReadOnlyList<SunRongOwnStake> totals, string amountName)
    {
        ArgumentNullException.ThrowIfNull(totals);
        var rows = new JsonArray();
        foreach (var total in totals)
        {
            rows.Add(new JsonObject { ["eid"] = SunRongWire.GemName(total.GemCode), [amountName] = Int(Money(total.Stake)) });
        }

        return rows;
    }

    private static JsonArray Coins()
    {
        var coins = new JsonArray();
        foreach (var chip in SunRongWire.Chips)
        {
            coins.Add(Int(chip));
        }

        return coins;
    }

    private static string Raw(SunRongGems gems) => string.Join(
        ',',
        SunRongWire.GemName(gems.First),
        SunRongWire.GemName(gems.Second),
        SunRongWire.GemName(gems.Third));

    private static string StatusName(SunRongTableStatus status) => status switch
    {
        SunRongTableStatus.Betting => "BETTING",
        SunRongTableStatus.Resulting => "RESULTING",
        SunRongTableStatus.Ended => "ENDED",
        SunRongTableStatus.Waiting => "WAITING",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "An undefined table status."),
    };

    // A sum on the wire is a JavaScript number (CLAUDE.md rule 13).
    private static long Money(long amount) =>
        amount is >= 0 and <= MaxSafe ? amount : throw new ArgumentOutOfRangeException(nameof(amount), amount, "A sum on the wire is between 0 and 2^53 - 1.");

    private static long Signed(long amount) =>
        amount is >= -MaxSafe and <= MaxSafe ? amount : throw new ArgumentOutOfRangeException(nameof(amount), amount, "A sum on the wire is within ±(2^53 - 1).");

    private static JsonArray Frame(JsonObject payload) => DualFrames.Extension(SunRongWire.GameId, payload);

    private static JsonValue Int(long value) => JsonValue.Create(value);

    private static string Uid(long playerId) => playerId.ToString(CultureInfo.InvariantCulture);
}
