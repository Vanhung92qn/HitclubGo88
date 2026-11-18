using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Protocol.Dual;

namespace Platform.Protocol.XocDia.Live;

/// <summary>Money on one gate, the gate by its wire name (<c>EVEN</c>, <c>RED_X4</c>…).</summary>
public sealed record XocDiaLiveGateAmount(string Eid, long Amount);

/// <summary>A Dealer result of the cầu: its round's number and the red faces as the mirror stores them.</summary>
public sealed record XocDiaLiveResult(long SessionId, string ResultRaw);

/// <summary>
/// The table as SUBSCRIBE_INFO answers it (XocDiaLiveStreamController.ts:1132-1185).
/// </summary>
/// <param name="SessionId">The Dealer round shown (<c>#sessionId</c>), and the <c>sid</c> the client bets on.</param>
/// <param name="CountdownSeconds">Whole seconds of betting left; 0 when bets are not taken.</param>
/// <param name="StopBetSeconds">Where the client stops betting itself (<c>count &lt;= stopBetSecond</c>).</param>
/// <param name="StartTime">When the round's betting opened.</param>
/// <param name="Totals">Every gate's total on the table.</param>
/// <param name="Own">The receiver's own total on each gate it bet.</param>
/// <param name="Players">The people on the table (<c>uC</c>).</param>
/// <param name="History">The cầu, oldest first.</param>
public sealed record XocDiaLiveTable(
    long SessionId,
    string DealerName,
    DateTimeOffset StartTime,
    int CountdownSeconds,
    int StopBetSeconds,
    IReadOnlyList<XocDiaLiveGateAmount> Totals,
    IReadOnlyList<XocDiaLiveGateAmount> Own,
    int Players,
    IReadOnlyList<XocDiaLiveResult> History,
    long JackpotAmount,
    bool Maintain);

/// <summary>The receiver's own line of a result: what came back to it (stake included) and its balance after (<c>wns</c>).</summary>
public sealed record XocDiaLiveOwnWin(string Uid, long Returned, long Balance);

/// <summary>The receiver's own share of a popped jackpot (<c>Jws</c>).</summary>
public sealed record XocDiaLiveOwnJackpot(string Uid, long Won);

/// <summary>
/// A round's result as FINISH tells it (XocDiaLiveStreamController.ts:551-603).
/// </summary>
/// <param name="WinningGates">The wire names of the gates that win — the client glows each (<c>betTypeResult</c>).</param>
/// <param name="Own">The receiver's line, when it had a bet on the round settled.</param>
/// <param name="JackpotTotalBet">The bets on the popping gate when the jackpot popped (&gt; 0 plays the jackpot on every socket), else 0.</param>
/// <param name="OwnJackpot">The receiver's share of the jackpot, when it had one.</param>
public sealed record XocDiaLiveFinish(
    long SessionId,
    string DealerName,
    DateTimeOffset StartTime,
    string ResultRaw,
    IReadOnlyList<string> WinningGates,
    XocDiaLiveOwnWin? Own,
    long JackpotTotalBet,
    XocDiaLiveOwnJackpot? OwnJackpot);

/// <summary>One round of the receiver's bet history (1954; XocDiaLiveStreamController.ts:958-995).</summary>
/// <param name="Net">What it won or lost, signed (0 for a refunded round).</param>
/// <param name="State"><see cref="XocDiaLiveWire.SettledState"/> or <see cref="XocDiaLiveWire.VoidedState"/>.</param>
/// <param name="Result">The red faces of a settled round; "" for a refunded one (the client then shows "(Đã Huỷ)").</param>
public sealed record XocDiaLiveHistoryRound(long SessionId, DateTimeOffset BetTime, IReadOnlyList<XocDiaLiveGateAmount> Bets, long Net, int State, string Result);

/// <summary>A chat line: a player's (<see cref="XocDiaLiveWire.ChatLine"/>) or a tip (<see cref="XocDiaLiveWire.TipLine"/>).</summary>
/// <param name="DisplayName">Who wrote it, or who tipped.</param>
/// <param name="Message">The line (a tip's is "").</param>
/// <param name="DealerName">The tipped dealer (a tip only).</param>
/// <param name="TipAmount">The tip (0 for a chat line).</param>
public sealed record XocDiaLiveChatLine(string Kind, string DisplayName, string Message, string? DealerName, long TipAmount);

/// <summary>A row of a ranking: its place, who, how much (<c>{r, dN, m}</c>, r004/XocDiaLiveStreamTipRankView.ts).</summary>
public sealed record XocDiaLiveTopRow(int Rank, string DisplayName, long Amount);

/// <summary>One share of a popped jackpot in its history: who, how much, and what they had on the popping gate.</summary>
public sealed record XocDiaLiveJackpotShare(string DisplayName, long Won, long Stake);

/// <summary>A popped jackpot in its history (1963; XocDiaLiveStreamJackpotHistoryView.ts:97-131).</summary>
/// <param name="Slot">The mini slot's four dice, as the upstream wrote them.</param>
public sealed record XocDiaLiveJackpotPop(long SessionId, DateTimeOffset At, long Value, string Slot, IReadOnlyList<XocDiaLiveJackpotShare> Shares);

/// <summary>
/// Xóc Đĩa Live's frames, each spelled exactly as the client reads it, each through <see cref="DualFrames.Extension"/> (gid 306, written
/// last; the client reads <c>n[1].cmd</c> and never the gid, XocDiaLiveStreamNetworkHandler.ts:166-209). Contract:
/// docs/HOP-DONG-XOC-DIA-LIVE.md §3. Every name is written out, no naming policy. Only what the client reads is sent.
/// </summary>
public static class XocDiaLiveFrames
{
    private const long MaxSafe = 9_007_199_254_740_991;

    /// <summary>SUBSCRIBE_INFO answered with the table (XocDiaLiveStreamController.ts:1132-1185).</summary>
    public static JsonArray Table(XocDiaLiveTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentOutOfRangeException.ThrowIfNegative(table.CountdownSeconds);
        ArgumentOutOfRangeException.ThrowIfNegative(table.StopBetSeconds);
        ArgumentOutOfRangeException.ThrowIfNegative(table.Players);
        var coins = new JsonArray();
        foreach (var coin in XocDiaLiveWire.Coins)
        {
            coins.Add(Int(coin));
        }

        return Frame(new JsonObject
        {
            ["cmd"] = Int(XocDiaLiveWire.Subscribe),
            ["sessionId"] = Int(table.SessionId),
            ["dealerName"] = table.DealerName,
            ["startTime"] = Int(table.StartTime.ToUnixTimeMilliseconds()),
            ["timeBetCountdown"] = Int(table.CountdownSeconds),
            ["stopBetSecond"] = Int(table.StopBetSeconds),
            ["coins"] = coins,
            ["bs"] = Amounts(table.Totals, "v"),
            ["b"] = Amounts(table.Own, "v"),
            ["uC"] = Int(table.Players),
            ["htr"] = History(table.History),
            ["jackpotAmount"] = Int(Money(table.JackpotAmount)),
            ["maintain"] = table.Maintain,
        });
    }

    /// <summary>START_GAME: a new round (XocDiaLiveStreamController.ts:524-550).</summary>
    public static JsonArray Started(long sessionId, int countdownSeconds, string dealerName, DateTimeOffset startTime, long jackpotAmount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(countdownSeconds);
        ArgumentNullException.ThrowIfNull(dealerName);
        return Frame(new JsonObject
        {
            ["cmd"] = Int(XocDiaLiveWire.StartGame),
            ["sid"] = Int(sessionId),
            ["timeBetCountdown"] = Int(countdownSeconds),
            ["dealerName"] = dealerName,
            ["startTime"] = Int(startTime.ToUnixTimeMilliseconds()),
            ["jackpotAmount"] = Int(Money(jackpotAmount)),
        });
    }

    /// <summary>
    /// FINISH: the round's result (XocDiaLiveStreamController.ts:551-603). <c>wns</c> and <c>Jws</c> carry the receiver's own line only: the
    /// client takes the balance of a line it reads as its own (<c>uid == uid</c>), and nobody's money is anybody else's to see.
    /// </summary>
    public static JsonArray Finished(XocDiaLiveFinish finish)
    {
        ArgumentNullException.ThrowIfNull(finish);
        var wns = new JsonArray();
        if (finish.Own is { } own)
        {
            wns.Add(new JsonObject { ["uid"] = own.Uid, ["wm"] = Int(Money(own.Returned)), ["m"] = Int(Money(own.Balance)) });
        }

        var jws = new JsonArray();
        if (finish.OwnJackpot is { } jackpot)
        {
            jws.Add(new JsonObject { ["uid"] = jackpot.Uid, ["wM"] = Int(Money(jackpot.Won)) });
        }

        return Frame(new JsonObject
        {
            ["cmd"] = Int(XocDiaLiveWire.Finish),
            ["id"] = Int(finish.SessionId),
            ["resultRaw"] = finish.ResultRaw,
            ["betTypeResult"] = string.Join(',', finish.WinningGates),
            ["dealerName"] = finish.DealerName,
            ["startTime"] = Int(finish.StartTime.ToUnixTimeMilliseconds()),
            ["wns"] = wns,
            ["totalBetJackpotAmount"] = Int(Money(finish.JackpotTotalBet)),
            ["Jws"] = jws,
        });
    }

    /// <summary>
    /// BET, the answer to 1952 and to 1953 (the client ignores 1953's own answer, XocDiaLiveStreamController.ts:1002): the receiver's
    /// totals on every gate — assigned, not added (:1271-1283) — and its balance after, which the client takes as it is (<c>m</c> required).
    /// </summary>
    public static JsonArray OwnBets(IReadOnlyList<XocDiaLiveGateAmount> totals, long balance) =>
        Frame(new JsonObject
        {
            ["cmd"] = Int(XocDiaLiveWire.Bet),
            ["bs"] = Amounts(totals, "b"),
            ["m"] = Int(Money(balance)),
        });

    /// <summary>UPDATE_BET_INFO: every gate's total on the table and the people on it (XocDiaLiveStreamController.ts:1246-1259).</summary>
    public static JsonArray Betting(IReadOnlyList<XocDiaLiveGateAmount> totals, int players)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(players);
        return Frame(new JsonObject
        {
            ["cmd"] = Int(XocDiaLiveWire.UpdateBetInfo),
            ["bs"] = Amounts(totals, "v"),
            ["uC"] = Int(players),
        });
    }

    /// <summary>GET_BET_HISTORY's answer: a page of the receiver's rounds and how many it has (XocDiaLiveStreamController.ts:958-995).</summary>
    public static JsonArray BetHistory(IReadOnlyList<XocDiaLiveHistoryRound> rounds, long count)
    {
        ArgumentNullException.ThrowIfNull(rounds);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var items = new JsonArray();
        foreach (var round in rounds)
        {
            items.Add(new JsonObject
            {
                ["sid"] = Int(round.SessionId),
                ["et"] = Int(round.BetTime.ToUnixTimeMilliseconds()),
                ["bs"] = Amounts(round.Bets, "b"),
                ["wm"] = Int(Signed(round.Net)),
                ["gS"] = Int(round.State),
                ["rs"] = round.Result,
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(XocDiaLiveWire.BetHistory), ["items"] = items, ["count"] = Int(count) });
    }

    /// <summary>CHAT: one line for the room (XDLiveStreamChatController.ts:123-131).</summary>
    public static JsonArray Chat(XocDiaLiveChatLine line) => Frame(ChatPayload(line, new JsonObject { ["cmd"] = Int(XocDiaLiveWire.Chat) }));

    /// <summary>FETCH_CHAT_HISTORY's answer, oldest first (XDLiveStreamChatController.ts:97-121).</summary>
    public static JsonArray ChatHistory(IReadOnlyList<XocDiaLiveChatLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var d = new JsonArray();
        foreach (var line in lines)
        {
            d.Add(ChatPayload(line, []));
        }

        return Frame(new JsonObject { ["cmd"] = Int(XocDiaLiveWire.ChatHistory), ["d"] = d });
    }

    /// <summary>FETCH_TOP's answer: the ranking asked for, empty (the owner's Q8 of the core: no ranking in v1).</summary>
    public static JsonArray EmptyTop(string kind)
    {
        ArgumentNullException.ThrowIfNull(kind);
        return Frame(new JsonObject { ["cmd"] = Int(XocDiaLiveWire.FetchTop), ["t"] = kind, ["d"] = new JsonArray() });
    }

    /// <summary>FETCH_TOP's answer: the ranking asked for, its rows (the tips of the business day, r004/XocDiaLiveStreamTipRankView.ts).</summary>
    public static JsonArray Top(string kind, IReadOnlyList<XocDiaLiveTopRow> rows)
    {
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentNullException.ThrowIfNull(rows);
        var d = new JsonArray();
        foreach (var row in rows)
        {
            d.Add(new JsonObject { ["r"] = Int(row.Rank), ["dN"] = Plain(row.DisplayName), ["m"] = Int(Money(row.Amount)) });
        }

        return Frame(new JsonObject { ["cmd"] = Int(XocDiaLiveWire.FetchTop), ["t"] = kind, ["d"] = d });
    }

    /// <summary>SEND_TIP's answer once the tip is committed: "Bạn Đã Tip <c>dn</c> <c>m</c>", the balance <c>ba</c> (XocDiaLiveStreamController.ts:1029-1035).</summary>
    public static JsonArray Tipped(long amount, long balance, string dealerName)
    {
        ArgumentNullException.ThrowIfNull(dealerName);
        return Frame(new JsonObject
        {
            ["cmd"] = Int(XocDiaLiveWire.SendTip),
            ["m"] = Int(Money(amount)),
            ["ba"] = Int(Money(balance)),
            ["dn"] = dealerName,
        });
    }

    /// <summary>FETCH_JP_HISTORY's answer: a page of popped jackpots, newest first (XocDiaLiveStreamJackpotHistoryView.ts:97-131).</summary>
    public static JsonArray JackpotHistory(IReadOnlyList<XocDiaLiveJackpotPop> pops, long count)
    {
        ArgumentNullException.ThrowIfNull(pops);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var items = new JsonArray();
        foreach (var pop in pops)
        {
            var shares = new JsonArray();
            foreach (var share in pop.Shares)
            {
                shares.Add(new JsonObject { ["wm"] = Int(Money(share.Won)), ["dn"] = Plain(share.DisplayName), ["bA"] = Int(Money(share.Stake)) });
            }

            items.Add(new JsonObject
            {
                ["sid"] = Int(pop.SessionId),
                ["T"] = Int(pop.At.ToUnixTimeMilliseconds()),
                ["jackpotValue"] = Int(Money(pop.Value)),
                ["jackpotResult"] = pop.Slot,
                ["wns"] = shares,
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(XocDiaLiveWire.JackpotHistory), ["items"] = items, ["count"] = Int(count) });
    }

    /// <summary>UPDATE_SESSION_INFO: the jackpot, a message, and the receiver's balance (XocDiaLiveStreamController.ts:1011-1020).</summary>
    public static JsonArray SessionInfo(long jackpotAmount, string message, long balance)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return Frame(new JsonObject
        {
            ["cmd"] = Int(XocDiaLiveWire.UpdateSessionInfo),
            ["jackpotAmount"] = Int(Money(jackpotAmount)),
            ["msg"] = message,
            ["m"] = Int(Money(balance)),
        });
    }

    /// <summary>1967: the maintenance cover on or off (XocDiaLiveStreamController.ts:943-946).</summary>
    public static JsonArray Maintenance(bool on) =>
        Frame(new JsonObject { ["cmd"] = Int(XocDiaLiveWire.Maintenance), ["m"] = on });

    /// <summary>UNSUBSCRIBE_INFO's answer: the client does nothing with it (XocDiaLiveStreamController.ts:1010).</summary>
    public static JsonArray Unsubscribed() => Frame(new JsonObject { ["cmd"] = Int(XocDiaLiveWire.Unsubscribe) });

    /// <summary>ERROR_MESSAGE <c>{cmd: 1, mgs}</c>: shown, unless it is <see cref="XocDiaLiveWire.Words.InvalidBet"/> (XocDiaLiveStreamController.ts:1041-1045).</summary>
    public static JsonArray Error(string message) => DualFrames.Error(XocDiaLiveWire.GameId, message);

    private static JsonObject ChatPayload(XocDiaLiveChatLine line, JsonObject payload)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.Kind is not (XocDiaLiveWire.ChatLine or XocDiaLiveWire.TipLine))
        {
            throw new ArgumentException("A chat line is CHAT or TIP.", nameof(line));
        }

        payload["t"] = line.Kind;
        payload["dn"] = Plain(line.DisplayName);
        payload["mgs"] = Plain(line.Message);
        payload["tA"] = Int(Money(line.TipAmount));
        if (line.Kind == XocDiaLiveWire.TipLine)
        {
            payload["dN"] = Plain(line.DealerName ?? throw new ArgumentException("A tip names its dealer.", nameof(line)));
        }

        return payload;
    }

    /// <summary>
    /// Text a player wrote, as the chat may show it: the page builds a RichText of a name and a line (XDLiveStreamChatItem.ts:116, 121), so its
    /// tags' brackets become look-alikes and nobody's line paints another's (Tài Xỉu Live's way).
    /// </summary>
    public static string Plain(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Replace('<', '‹').Replace('>', '›');
    }

    private static JsonArray Amounts(IReadOnlyList<XocDiaLiveGateAmount> amounts, string amountName)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        var array = new JsonArray();
        foreach (var amount in amounts)
        {
            array.Add(new JsonObject { ["eid"] = amount.Eid, [amountName] = Int(Money(amount.Amount)) });
        }

        return array;
    }

    private static JsonArray History(IReadOnlyList<XocDiaLiveResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        var array = new JsonArray();
        foreach (var result in results)
        {
            array.Add(new JsonObject { ["resultRaw"] = result.ResultRaw, ["sessionId"] = Int(result.SessionId) });
        }

        return array;
    }

    private static long Money(long amount) =>
        amount is >= 0 and <= MaxSafe ? amount : throw new ArgumentOutOfRangeException(nameof(amount), amount, "Money on the wire is 0 to 2^53 - 1.");

    private static long Signed(long amount) =>
        amount is >= -MaxSafe and <= MaxSafe ? amount : throw new ArgumentOutOfRangeException(nameof(amount), amount, "Money on the wire is within ±(2^53 - 1).");

    private static JsonArray Frame(JsonObject payload) => DualFrames.Extension(XocDiaLiveWire.GameId, payload);

    private static JsonValue Int(long value) => JsonValue.Create(value);

    /// <summary>A player's id as the lobby gives it to the client (<c>uid</c>, Realtime/ServerFrames.cs:47).</summary>
    public static string Uid(long playerId) => playerId.ToString(CultureInfo.InvariantCulture);
}
