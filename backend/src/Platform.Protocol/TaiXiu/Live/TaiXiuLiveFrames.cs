using System.Text.Json.Nodes;
using Platform.Protocol.Dual;

namespace Platform.Protocol.TaiXiu.Live;

/// <summary>
/// Tài Xỉu Live's frames, each spelled exactly as the client reads it (docs/HOP-DONG-TAI-XIU-LIVE.md §3), each through
/// <see cref="DualFrames.Extension"/> (gid 305, written last; the client never reads it). Every name is written out — no naming policy:
/// <c>timeBetCountdown</c>, <c>stopBetSecond</c>, <c>uC</c>, <c>Jws</c>, <c>gS</c> are case-exact. Abbreviation: TXC =
/// tai_xiu_livestream/_restored_scripts/r001/TaiXiuLiveStreamController.ts.
/// </summary>
public static class TaiXiuLiveFrames
{
    private const long MaxSafe = 9_007_199_254_740_991;

    /// <summary>
    /// SUBSCRIBE_INFO answered with the table (TXC:1172-1219). <c>coins</c>, <c>bs</c>, <c>b</c>, <c>htr</c> are read unchecked: always sent.
    /// 🔴 <c>htr</c> must never hold exactly 100 rows (TXC:1199: index −1, a TypeError): the core gives 200, or fewer than 100.
    /// </summary>
    public static JsonArray Table(TaiXiuLiveTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentOutOfRangeException.ThrowIfNegative(table.CountdownSeconds);
        ArgumentOutOfRangeException.ThrowIfNegative(table.StopBetSeconds);
        if (table.History.Count == 100)
        {
            throw new ArgumentException("A 1950 with exactly 100 results throws in the client (TaiXiuLiveStreamController.ts:1199).", nameof(table));
        }

        var payload = new JsonObject
        {
            ["cmd"] = Int(TaiXiuLiveWire.SubscribeInfo),
            ["sessionId"] = Int(table.SessionId),
            ["dealerName"] = table.DealerName ?? "",
            ["startTime"] = Millis(table.StartTime),
            ["timeBetCountdown"] = Int(table.CountdownSeconds),
            ["stopBetSecond"] = Int(table.StopBetSeconds),
            ["coins"] = new JsonArray([.. TaiXiuLiveWire.Coins.Select(coin => (JsonNode)Int(coin))]),
            ["bs"] = Totals(table.Gates),
            ["b"] = Stakes(table.Own, "v"),
            ["htr"] = History(table.History),
            ["maintain"] = table.Maintenance,
        };
        // Read only when truthy (TXC:1174-1175): a meter not known yet is left out, never sent as 0.
        if (table.JackpotAmount is > 0 and var jackpot)
        {
            payload["jackpotAmount"] = Int(Money(jackpot));
        }

        return DualFrames.Extension(TaiXiuLiveWire.GameId, payload);
    }

    /// <summary>
    /// START_GAME (TXC:539-564): a new round. <c>jackpotAmount</c> is read unchecked into the meter (TXC:546-550; undefined shows "NaN"):
    /// always a number.
    /// </summary>
    public static JsonArray StartGame(long sessionId, DateTimeOffset startTime, long countdownSeconds, string? dealerName, long jackpotAmount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(countdownSeconds);
        return DualFrames.Extension(TaiXiuLiveWire.GameId, new JsonObject
        {
            ["cmd"] = Int(TaiXiuLiveWire.StartGame),
            ["sessionId"] = Int(sessionId),
            ["startTime"] = Millis(startTime),
            ["timeBetCountdown"] = Int(countdownSeconds),
            ["dealerName"] = dealerName ?? "",
            ["jackpotAmount"] = Int(Money(jackpotAmount)),
        });
    }

    /// <summary>
    /// BET's answer, to 1952 AND 1953 (TXC:683-686 → 1133-1145; the client's 1953 handler is empty, TXC:660): what the player holds on each
    /// gate it holds, as <c>b</c> (not 1950's <c>v</c>), and its gold. Only gates held: the client takes <c>isPlaying</c> from the LAST row
    /// (TXC:1141).
    /// </summary>
    public static JsonArray Bet(IReadOnlyList<TaiXiuLiveStake> held, long gold)
    {
        ArgumentNullException.ThrowIfNull(held);
        if (held.Any(stake => stake.Amount <= 0))
        {
            throw new ArgumentException("A 1952 names only the gates the player holds (TaiXiuLiveStreamController.ts:1141).", nameof(held));
        }

        return DualFrames.Extension(TaiXiuLiveWire.GameId, new JsonObject
        {
            ["cmd"] = Int(TaiXiuLiveWire.Bet),
            ["bs"] = Stakes(held, "b"),
            ["m"] = Int(Money(gold)),
        });
    }

    /// <summary>UPDATE_BET_INFO (TXC:527-538): each gate's total and how many bet it.</summary>
    public static JsonArray BetInfo(IReadOnlyList<TaiXiuLiveGateTotal> gates) =>
        DualFrames.Extension(TaiXiuLiveWire.GameId, new JsonObject
        {
            ["cmd"] = Int(TaiXiuLiveWire.UpdateBetInfo),
            ["bs"] = Totals(gates),
        });

    /// <summary>
    /// FINISH (TXC:565-615). <c>wns</c> and <c>betTypeResult</c> are read unchecked: always sent. <c>wns</c> holds the RECEIVER's line
    /// alone, when the round paid it (TXC:574-580 reads only its own uid); <c>Jws</c> likewise its jackpot share, read only when
    /// <c>totalBetJackpotAmount</c> &gt; 0 (TXC:590-603).
    /// </summary>
    public static JsonArray Finish(TaiXiuLiveFinish finish)
    {
        ArgumentNullException.ThrowIfNull(finish);
        var wins = new JsonArray();
        if (finish.Own is { } own)
        {
            wins.Add(new JsonObject { ["uid"] = Uid(own.PlayerId), ["wm"] = Int(Money(own.Received)), ["m"] = Int(Money(own.Gold)) });
        }

        var jackpotWins = new JsonArray();
        if (finish.OwnJackpot is { } share)
        {
            jackpotWins.Add(new JsonObject { ["uid"] = Uid(share.PlayerId), ["wm"] = Int(Money(share.Won)) });
        }

        return DualFrames.Extension(TaiXiuLiveWire.GameId, new JsonObject
        {
            ["cmd"] = Int(TaiXiuLiveWire.Finish),
            ["sessionId"] = Int(finish.SessionId),
            ["startTime"] = Millis(finish.StartTime),
            ["dealerName"] = finish.DealerName ?? "",
            ["resultRaw"] = finish.ResultRaw,
            ["betTypeResult"] = string.Join(',', finish.WinningEids),
            ["wns"] = wins,
            ["totalBetJackpotAmount"] = Int(Money(finish.JackpotPopped)),
            ["Jws"] = jackpotWins,
        });
    }

    /// <summary>UPDATE_SESSION_INFO (TXC:669-678): a toast, the player's gold, and the meter — read unchecked (undefined shows "NaN").</summary>
    public static JsonArray SessionInfo(string message, long gold, long jackpotAmount)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return DualFrames.Extension(TaiXiuLiveWire.GameId, new JsonObject
        {
            ["cmd"] = Int(TaiXiuLiveWire.UpdateSessionInfo),
            ["msg"] = message,
            ["m"] = Int(Money(gold)),
            ["jackpotAmount"] = Int(Money(jackpotAmount)),
        });
    }

    /// <summary>UPDATE_AMOUNT_USER_INGAME (TXC:707-711): the maintenance screen, and the count under it.</summary>
    public static JsonArray UserCount(bool maintenance, long inRoom)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(inRoom);
        return DualFrames.Extension(TaiXiuLiveWire.GameId, new JsonObject
        {
            ["cmd"] = Int(TaiXiuLiveWire.UpdateAmountUserInGame),
            ["m"] = maintenance,
            ["uC"] = Int(inRoom),
        });
    }

    /// <summary>
    /// GET_BET_HISTORY's answer (TXC:622-653; the item TaiXiuLiveStreamBetHistoryItemView.ts:50-82): <c>items</c> and <c>count</c>, each
    /// round's dice <c>rs</c> when it has them, <c>gS</c> 2 for a refunded round, <c>wm</c> its net (signed: the item prints + or − then the
    /// absolute value), <c>bs</c> its stakes.
    /// </summary>
    public static JsonArray BetHistory(IReadOnlyList<TaiXiuLiveHistoryItem> items, long count)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var rows = new JsonArray();
        foreach (var item in items)
        {
            var row = new JsonObject();
            if (item.ResultRaw is { } dice)
            {
                row["rs"] = dice;
            }

            row["sid"] = Int(item.SessionId);
            row["gS"] = Int(item.Refunded ? 2 : 1);
            row["et"] = Millis(item.At);
            row["wm"] = Int(SignedMoney(item.Net));
            row["bs"] = Stakes(item.Stakes, "b");
            rows.Add(row);
        }

        return DualFrames.Extension(TaiXiuLiveWire.GameId, new JsonObject
        {
            ["cmd"] = Int(TaiXiuLiveWire.GetBetHistory),
            ["items"] = rows,
            ["count"] = Int(count),
        });
    }

    /// <summary>FETCH_CHAT_HISTORY's answer (TXLiveStreamChatController.ts:70-94): the lines, oldest first; <c>d</c> read unchecked.</summary>
    public static JsonArray ChatHistory(IReadOnlyList<TaiXiuLiveChatLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return DualFrames.Extension(TaiXiuLiveWire.GameId, new JsonObject
        {
            ["cmd"] = Int(TaiXiuLiveWire.FetchChatHistory),
            ["d"] = new JsonArray([.. lines.Select(line => (JsonNode)ChatLine(line))]),
        });
    }

    /// <summary>
    /// CHAT pushed (TXLiveStreamChatController.ts:96-109): one line. <c>mgs</c> must be a string (TXLiveStreamChatItem.ts:68); a line without
    /// <c>dn</c> is the system's, shown red without a name (:74, 82) — how the client itself says "Số dư của bạn phải trên 20.000…".
    /// </summary>
    public static JsonArray Chat(TaiXiuLiveChatLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var payload = ChatLine(line);
        payload["cmd"] = Int(TaiXiuLiveWire.Chat);
        return DualFrames.Extension(TaiXiuLiveWire.GameId, payload);
    }

    /// <summary>
    /// FETCH_TOP's answer (TXC:697-701): the board asked for — <c>"BET"</c> or <c>"TIP"</c> — with its rows, each <c>{r, dN, m}</c>
    /// (TaiXiuLiveStreamTipRankView.ts:37-47); <c>d</c> read unchecked.
    /// </summary>
    public static JsonArray Top(string board, IReadOnlyList<TaiXiuLiveTopRow>? rows = null) =>
        DualFrames.Extension(TaiXiuLiveWire.GameId, new JsonObject
        {
            ["cmd"] = Int(TaiXiuLiveWire.FetchTop),
            ["t"] = board,
            ["d"] = new JsonArray([.. (rows ?? []).Select(row => (JsonNode)new JsonObject
            {
                ["r"] = Int(row.Rank),
                ["dN"] = row.DisplayName,
                ["m"] = Int(Money(row.Amount)),
            })]),
        });

    /// <summary>
    /// SEND_TIP's answer once the tip's COMMIT is done (TXC:690-696, onTXLiveSendTip): its amount, the tipper's main balance after it, and the
    /// Dealer's name — the client toasts "Bạn Đã Tip <c>dn</c> <c>m</c>" and sets its gold to <c>ba</c>.
    /// </summary>
    public static JsonArray Tip(long amount, long balance, string dealerName) =>
        DualFrames.Extension(TaiXiuLiveWire.GameId, new JsonObject
        {
            ["cmd"] = Int(TaiXiuLiveWire.SendTip),
            ["m"] = Int(Money(amount)),
            ["ba"] = Int(Money(balance)),
            ["dn"] = dealerName,
        });

    /// <summary>
    /// FETCH_JP_HISTORY's answer (TaiXiuLiveStreamJackpotHistoryView.ts:98-141): <c>items</c> and <c>count</c>, each item
    /// <c>{jackpotValue, T, jackpotResult, sid, wns: [{wm, dn, bA}]}</c> — <c>jackpotResult</c> split on "," into the mini slot's faces
    /// (:113-117). Its loading overlay comes down only at the end of a parse that did not throw (:141): always both, well formed.
    /// </summary>
    public static JsonArray JackpotHistory(IReadOnlyList<TaiXiuLiveJackpotPopShown>? pops = null, long count = 0) =>
        DualFrames.Extension(TaiXiuLiveWire.GameId, new JsonObject
        {
            ["cmd"] = Int(TaiXiuLiveWire.FetchJackpotHistory),
            ["items"] = new JsonArray([.. (pops ?? []).Select(pop => (JsonNode)new JsonObject
            {
                ["jackpotValue"] = Int(Money(pop.Jackpot)),
                ["T"] = Millis(pop.At),
                ["jackpotResult"] = pop.JackpotResult,
                ["sid"] = Int(pop.SessionId),
                ["wns"] = new JsonArray([.. pop.Winners.Select(winner => (JsonNode)new JsonObject
                {
                    ["wm"] = Int(Money(winner.Won)),
                    ["dn"] = winner.DisplayName,
                    ["bA"] = Int(Money(winner.Stake)),
                })]),
            })]),
            ["count"] = Int(count),
        });

    /// <summary>
    /// SESSION_ANALYTIC's answer (TaiXiuLiveStreamSessionAnalyticsView.ts:151-228): a round's head and dice, and its four lists of bets
    /// (<c>htr</c>: exactly four, each <c>{bs: [{m, dn, st}]}</c>, the gates in order Tài, Xỉu, Chẵn, Lẻ — the view puts the first and the
    /// fourth in its left column, the second and the third in its right one, :174-221). A round not known goes as <c>rs: null</c>: the view
    /// then does nothing (:152), its overlay already down (TXC:680).
    /// </summary>
    /// <param name="bets">The four gates' bets, Tài, Xỉu, Chẵn, Lẻ; none: four empty lists.</param>
    public static JsonArray Analytics(long sessionId, TaiXiuLiveHistoryResult? round, IReadOnlyList<IReadOnlyList<TaiXiuLiveAnalyticsBet>>? bets = null)
    {
        if (bets is { Count: not 4 })
        {
            throw new ArgumentException("1965 lists exactly four gates' bets: the view reads htr[0] to htr[3].", nameof(bets));
        }

        var payload = new JsonObject
        {
            ["cmd"] = Int(TaiXiuLiveWire.SessionAnalytic),
            ["sid"] = Int(sessionId),
        };
        if (round is null)
        {
            payload["rs"] = null;
        }
        else
        {
            payload["st"] = Millis(round.StartTime);
            payload["rs"] = round.ResultRaw;
            payload["htr"] = new JsonArray([.. Enumerable.Range(0, 4).Select(gate => (JsonNode)new JsonObject
            {
                ["bs"] = new JsonArray([.. (bets?[gate] ?? []).Select(bet => (JsonNode)new JsonObject
                {
                    ["m"] = Int(Money(bet.Amount)),
                    ["dn"] = bet.DisplayName,
                    ["st"] = Millis(bet.At),
                })]),
            })]);
        }

        return DualFrames.Extension(TaiXiuLiveWire.GameId, payload);
    }

    /// <summary>ERROR_MESSAGE <c>{cmd: 1, mgs}</c>: a toast (TXC:702-706); <c>mgs</c> is required.</summary>
    public static JsonArray Error(string message) => DualFrames.Error(TaiXiuLiveWire.GameId, message);

    private static JsonObject ChatLine(TaiXiuLiveChatLine line)
    {
        var payload = new JsonObject { ["t"] = line.Tip is null ? "CHAT" : "TIP" };
        if (line.DisplayName is { } name)
        {
            payload["dn"] = name;
        }

        payload["mgs"] = line.Message;
        if (line.Tip is { } tip)
        {
            payload["dN"] = tip.DealerName;
            payload["tA"] = Int(Money(tip.Amount));
        }

        return payload;
    }

    private static JsonArray Totals(IReadOnlyList<TaiXiuLiveGateTotal> gates)
    {
        ArgumentNullException.ThrowIfNull(gates);
        return new JsonArray([.. gates.Select(gate => (JsonNode)new JsonObject
        {
            ["eid"] = gate.Eid,
            ["v"] = Int(Money(gate.Amount)),
            ["uC"] = Int(gate.Players),
        })]);
    }

    private static JsonArray Stakes(IReadOnlyList<TaiXiuLiveStake> stakes, string amountName)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        return new JsonArray([.. stakes.Select(stake => (JsonNode)new JsonObject
        {
            ["eid"] = stake.Eid,
            [amountName] = Int(Money(stake.Amount)),
        })]);
    }

    private static JsonArray History(IReadOnlyList<TaiXiuLiveHistoryResult> history)
    {
        ArgumentNullException.ThrowIfNull(history);
        return new JsonArray([.. history.Select(result => (JsonNode)new JsonObject
        {
            ["resultRaw"] = result.ResultRaw,
            ["sessionId"] = Int(result.SessionId),
            ["st"] = Millis(result.StartTime),
        })]);
    }

    private static string Uid(long playerId) => playerId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static JsonValue Millis(DateTimeOffset at) => Int(at.ToUnixTimeMilliseconds());

    private static long Money(long amount) =>
        amount is >= 0 and <= MaxSafe ? amount : throw new ArgumentOutOfRangeException(nameof(amount), amount, "Money on the wire is 0 to 2^53 − 1.");

    private static long SignedMoney(long amount) =>
        amount is >= -MaxSafe and <= MaxSafe ? amount : throw new ArgumentOutOfRangeException(nameof(amount), amount, "Money on the wire is within ±(2^53 − 1).");

    // Integers always as long: the codec writes a long in its smallest MessagePack form and as a JSON number.
    private static JsonValue Int(long value) => JsonValue.Create(value);
}

/// <summary>A gate's total and how many bet it, as 1950's and 1957's <c>bs</c> carry them.</summary>
public sealed record TaiXiuLiveGateTotal(string Eid, long Amount, long Players);

/// <summary>What a player holds on one gate.</summary>
public sealed record TaiXiuLiveStake(string Eid, long Amount);

/// <summary>A Dealer result as 1950's <c>htr</c> shows it: its dice as stored, its round, and when that round opened.</summary>
public sealed record TaiXiuLiveHistoryResult(string ResultRaw, long SessionId, DateTimeOffset StartTime);

/// <summary>The table as a 1950 shows it (docs/HOP-DONG-TAI-XIU-LIVE.md §3.1).</summary>
/// <param name="History">The Dealer's results, OLDEST first; never exactly 100.</param>
/// <param name="JackpotAmount">The meter, or null when not known yet (left out).</param>
public sealed record TaiXiuLiveTable(
    long SessionId,
    string? DealerName,
    DateTimeOffset StartTime,
    long CountdownSeconds,
    long StopBetSeconds,
    IReadOnlyList<TaiXiuLiveGateTotal> Gates,
    IReadOnlyList<TaiXiuLiveStake> Own,
    IReadOnlyList<TaiXiuLiveHistoryResult> History,
    long? JackpotAmount,
    bool Maintenance);

/// <summary>What a round paid its receiver: everything it received, the stakes included, and its gold after.</summary>
public sealed record TaiXiuLiveWin(long PlayerId, long Received, long Gold);

/// <summary>A receiver's share of a popped jackpot.</summary>
public sealed record TaiXiuLiveJackpotWin(long PlayerId, long Won);

/// <summary>A round's end as a 1956 tells it (docs/HOP-DONG-TAI-XIU-LIVE.md §3.5).</summary>
/// <param name="WinningEids">The gates the dice won, in gate order (<c>betTypeResult</c>).</param>
/// <param name="JackpotPopped">The jackpot the round popped, 0 when it did not.</param>
public sealed record TaiXiuLiveFinish(
    long SessionId,
    string ResultRaw,
    string? DealerName,
    DateTimeOffset StartTime,
    IReadOnlyList<string> WinningEids,
    long JackpotPopped,
    TaiXiuLiveWin? Own,
    TaiXiuLiveJackpotWin? OwnJackpot);

/// <summary>One round of a player's bet history (1954).</summary>
/// <param name="ResultRaw">The Dealer's dice, when the round was settled on them.</param>
/// <param name="At">When the player first bet in it.</param>
/// <param name="Net">What it returned less what was staked (0 for a refund).</param>
public sealed record TaiXiuLiveHistoryItem(long SessionId, string? ResultRaw, bool Refunded, DateTimeOffset At, long Net, IReadOnlyList<TaiXiuLiveStake> Stakes);

/// <summary>A chat line (1958, 1959): its writer's name (none for the system's), its words, and for a tip whom and how much.</summary>
public sealed record TaiXiuLiveChatLine(string? DisplayName, string Message, TaiXiuLiveTip? Tip = null);

/// <summary>A tip a chat line tells: the dealer who got it and the amount.</summary>
public sealed record TaiXiuLiveTip(string DealerName, long Amount);

/// <summary>A row of a 1960 board: its rank from 1, the player's name, the amount (won or tipped).</summary>
public sealed record TaiXiuLiveTopRow(int Rank, string DisplayName, long Amount);

/// <summary>One bet of a round as 1965's lists show it: the amount, who put it down, and when.</summary>
public sealed record TaiXiuLiveAnalyticsBet(long Amount, string DisplayName, DateTimeOffset At);

/// <summary>A Sunwin pop shared on our table as 1963 shows it: the amount, when, the mini slot's two faces ("3,3"), the Dealer's round, who got what.</summary>
public sealed record TaiXiuLiveJackpotPopShown(long Jackpot, DateTimeOffset At, string JackpotResult, long SessionId, IReadOnlyList<TaiXiuLiveJackpotWinnerShown> Winners);

/// <summary>One share of a pop as 1963 shows it: the name, what it came to, what it had staked on the popped gates.</summary>
public sealed record TaiXiuLiveJackpotWinnerShown(string DisplayName, long Won, long Stake);
