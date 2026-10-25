using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Protocol.Dual;
using Platform.Protocol.Jackpot;

namespace Platform.Protocol.BauCua.LocThu;

/// <summary>
/// Bầu Cua Lộc Thú's frames, each spelled exactly as the client reads it, each through <see cref="DualFrames.Extension"/>
/// (its gid, written last). Client sources under Client/assets/baucualocthu/_restored_scripts/: BCC = r000/
/// BauCuaController.ts, BCE = r000/BauCuaBetEntry.ts, BCPV = r000/BauCuaPlayerView.ts, BCHIV = r002/BauCuaBetHistoryItemView.ts,
/// BCRV = r003/BauCuaBetRankView.ts, BCJHV = r002/BauCuaJackpotHistoryView2.ts. Contract: docs/HOP-DONG-BAU-CUA.md.
/// Every name is written out — no naming policy: <c>dN</c>, <c>gS</c>, <c>rmT</c> are case-exact.
/// </summary>
public static class BauCuaLocThuFrames
{
    /// <summary>SUBSCRIBE_INFO answered: the client takes its loading overlay down and lays the table out (BCC:551-554).</summary>
    public static JsonArray Subscribed() => Frame(new JsonObject { ["cmd"] = Int(DualWire.Subscribe) });

    /// <summary>
    /// INGAME_JOIN_TABLE_INFOS (BCC:583-629). <c>gr</c>, <c>ps</c> and <c>coins</c> are read unchecked — always sent. While not
    /// betting the client stops its slot machine on <c>dices</c> — the two reels of the round last shown, as the live table
    /// sends them — and shows the last of its own soi cầu list on the table (showLastResult): never the live round's result —
    /// its dice are drawn at the open (docs/THIET-KE-BAU-CUA.md §4.2).
    /// Every player's <c>b</c> is drawn on the table as chips (setCurrentBetState, both branches): bets of a round still in
    /// play only. <c>b</c>, <c>aid</c> and <c>Mu</c> of the table are read and unused: not sent.
    /// </summary>
    public static JsonArray JoinTableInfo(BauCuaLocThuTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentOutOfRangeException.ThrowIfNegative(table.RemainingMilliseconds);
        ArgumentOutOfRangeException.ThrowIfNegative(table.HiddenPlayers);

        var results = new JsonArray();
        foreach (var result in table.Results)
        {
            results.Add(ResultText(result));
        }

        var dices = new JsonArray();
        if (table.LastReels is { } reels)
        {
            dices.Add(Int(Gate(reels.First)));
            dices.Add(Int(Gate(reels.Second)));
        }

        var players = new JsonArray();
        foreach (var player in table.Players)
        {
            players.Add(new JsonObject
            {
                ["uid"] = Uid(player.PlayerId),
                ["dn"] = player.DisplayName,
                ["m"] = Int(player.Gold),
                ["a"] = player.AvatarUrl,
                ["b"] = Stakes(player.Bets, "v"),
            });
        }

        var coins = new JsonArray();
        foreach (var chip in BauCuaLocThuWire.Chips)
        {
            coins.Add(Int(chip));
        }

        return Frame(new JsonObject
        {
            ["cmd"] = Int(DualWire.JoinTableInfo),
            ["gS"] = Int((long)table.Phase),
            ["rmT"] = Int(table.RemainingMilliseconds),
            ["dices"] = dices,
            ["ps"] = players,
            ["gr"] = results,
            ["ruc"] = Int(table.HiddenPlayers),
            ["coins"] = coins,
        });
    }

    /// <summary>
    /// INGAME_USER_LEAVE_AND_JOIN_TABLE, a player come (BCC:703-726): <c>p</c> as the table lists it — the client adds it to
    /// its players by gold (addPlayer reads <c>dn</c>, <c>uid</c>, <c>m</c>, <c>a</c>) and seats the richest.
    /// </summary>
    public static JsonArray PlayerJoined(long playerId, string displayName, long gold, string avatarUrl) =>
        Frame(new JsonObject
        {
            ["cmd"] = Int(DualWire.UserLeaveOrJoin),
            ["t"] = Int(1),
            ["p"] = new JsonObject { ["uid"] = Uid(playerId), ["dn"] = displayName, ["m"] = Int(gold), ["a"] = avatarUrl },
        });

    /// <summary>INGAME_USER_LEAVE_AND_JOIN_TABLE, a player gone (BCC:719-722): the client drops it by <c>p.uid</c>.</summary>
    public static JsonArray PlayerLeft(long playerId) =>
        Frame(new JsonObject
        {
            ["cmd"] = Int(DualWire.UserLeaveOrJoin),
            ["t"] = Int(2),
            ["p"] = new JsonObject { ["uid"] = Uid(playerId) },
        });

    /// <summary>START_GAME: the client shakes the dish 3 s, then counts the bets down from 20 s (BCC:750-754, 1223-1251).</summary>
    public static JsonArray StartGame() => Frame(new JsonObject { ["cmd"] = Int(BauCuaLocThuWire.StartGame) });

    /// <summary>
    /// OTHERS_BET (BCC:744-748, 1623-1646): <c>ets</c> each gate's total — all six, 0 where nothing lies; <c>ps</c> the players
    /// whose bets are told, with the chips each put down SINCE the last telling (<c>b[].v</c>, each flown from its seat as a
    /// chip of that value) and its gold after them (<c>m</c>). The client animates only the players it shows; for itself it
    /// only updates its gold: its own chips come with SELF_BET.
    /// </summary>
    public static JsonArray OthersBet(IReadOnlyList<long> gateTotals, IReadOnlyList<BauCuaLocThuPlayerBets> bettors)
    {
        ArgumentNullException.ThrowIfNull(gateTotals);
        ArgumentNullException.ThrowIfNull(bettors);
        if (gateTotals.Count != 6)
        {
            throw new ArgumentException("One total for each of the six gates, by eid.", nameof(gateTotals));
        }

        var totals = new JsonArray();
        for (var gate = 0; gate < gateTotals.Count; gate++)
        {
            totals.Add(new JsonObject { ["eid"] = Int(gate), ["v"] = Int(Amount(gateTotals[gate], allowZero: true)) });
        }

        var players = new JsonArray();
        foreach (var bettor in bettors)
        {
            players.Add(new JsonObject
            {
                ["uid"] = Uid(bettor.PlayerId),
                ["dn"] = bettor.DisplayName,
                ["m"] = Int(bettor.Gold),
                ["b"] = Stakes(bettor.Added, "v"),
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(BauCuaLocThuWire.OthersBet), ["ets"] = totals, ["ps"] = players });
    }

    /// <summary>
    /// FINISH_GAME (BCC:756-767, 1360-1386): <c>rt</c> the dice — their skins, and the gates that glow —; <c>dice</c> the two
    /// reels the slot machine stops on, two animals of their own as the live table's (docs/THIET-KE-BAU-CUA.md §11).
    /// </summary>
    public static JsonArray FinishGame(BauCuaDice dice, BauCuaLocThuReels reels) =>
        Frame(new JsonObject
        {
            ["cmd"] = Int(BauCuaLocThuWire.FinishGame),
            ["rt"] = DiceObject(dice),
            ["dice"] = new JsonObject { ["d1"] = Int(Gate(reels.First)), ["d2"] = Int(Gate(reels.Second)) },
        });

    /// <summary>
    /// PAY_MONEY (BCC:769-775, 1388-1438): <c>ps</c> each player paid — found by display name — with its gold after the
    /// settlement (<c>m</c>; the client's own becomes its gold 2.7 s later) and <c>wm</c>, shown as "+wm" over a winner
    /// (BCPV:259-265, 289-302): what the round gave it back, its stake included, never negative. <c>ew</c> the gates that
    /// won, each with the uids of the players shown who bet on it (<c>wns</c>): their chips fly back to them (BCE:270-354).
    /// </summary>
    public static JsonArray PayMoney(IReadOnlyList<BauCuaLocThuPayee> payees, IReadOnlyList<BauCuaLocThuWinningGate> winningGates)
    {
        ArgumentNullException.ThrowIfNull(payees);
        ArgumentNullException.ThrowIfNull(winningGates);

        var paid = new JsonArray();
        foreach (var payee in payees)
        {
            paid.Add(new JsonObject
            {
                ["dn"] = payee.DisplayName,
                ["m"] = Int(payee.Gold),
                ["wm"] = Int(Amount(payee.Returned, allowZero: true)),
            });
        }

        var gates = new JsonArray();
        foreach (var gate in winningGates)
        {
            var winners = new JsonArray();
            foreach (var playerId in gate.PlayerIds)
            {
                winners.Add(Uid(playerId));
            }

            gates.Add(new JsonObject { ["eid"] = Int(Gate(gate.Gate)), ["wns"] = winners });
        }

        return Frame(new JsonObject { ["cmd"] = Int(BauCuaLocThuWire.PayMoney), ["ps"] = paid, ["ew"] = gates });
    }

    /// <summary>
    /// SELF_BET taken (BCC:733-742, 1568-1609): <c>eid</c> the gate, <c>b</c> the chip just put down, <c>m</c> the player's
    /// gold after it, <c>teb</c> the gate's total — set on the table when above 0.
    /// </summary>
    public static JsonArray SelfBet(int gate, long added, long gold, long gateTotal) =>
        Frame(new JsonObject
        {
            ["cmd"] = Int(BauCuaLocThuWire.SelfBet),
            ["eid"] = Int(Gate(gate)),
            ["b"] = Int(Amount(added)),
            ["m"] = Int(gold),
            ["teb"] = Int(Amount(gateTotal, allowZero: true)),
        });

    /// <summary>
    /// BET_MULTI taken — "đặt lại" or "x2" (BCC:728-731, 1554-1566): <c>m</c> the player's gold after it, <c>bs</c> what it
    /// put on each gate (<c>b</c>: the client remembers it as the gate's last bet, and flies it as a chip).
    /// </summary>
    public static JsonArray BetMulti(long gold, IReadOnlyList<BauCuaStake> added)
    {
        ArgumentNullException.ThrowIfNull(added);
        return Frame(new JsonObject { ["cmd"] = Int(DualWire.BetMulti), ["m"] = Int(gold), ["bs"] = Stakes(added, "b") });
    }

    /// <summary>
    /// GET_BET_HISTORY (BCC:659-697, BCHIV:44-72): one item per settled round. <c>sid</c> its number ("#sid"), <c>et</c> when
    /// the player bet (Unix ms), <c>bs</c> each gate staked, <c>wm</c> the round's net for the player (negative for a loss),
    /// <c>rs</c> the three animals ("1,0,5"), <c>st</c> non-zero (0 reads "Chờ kết quả"), <c>gS</c> 1 (2 would read "Đã Huỷ",
    /// 3 "Đã Đổi"). <c>count</c> the rounds of the whole history, for the pages. Empty is an answer: it takes the overlay down.
    /// </summary>
    public static JsonArray BetHistory(IReadOnlyList<BauCuaLocThuHistoryItem> items, int count)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        var rows = new JsonArray();
        foreach (var item in items)
        {
            rows.Add(new JsonObject
            {
                ["sid"] = Int(item.Gn),
                ["et"] = Int(item.BetAtUnixMilliseconds),
                ["bs"] = Stakes(item.Stakes, "v"),
                ["wm"] = Int(item.Net),
                ["gS"] = Int(1),
                ["rs"] = ResultText(item.Result),
                ["st"] = Int(1),
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(DualWire.BetHistory), ["items"] = rows, ["count"] = Int(count) });
    }

    /// <summary>
    /// FETCH_TOP (BCC:639-657, BCRV:37-47): <c>d</c> the ranking — <c>r</c> from 1, <c>dN</c> (capital N) the display name,
    /// <c>m</c> the amount. The client also badges the players it shows among the first three.
    /// </summary>
    public static JsonArray Top(IReadOnlyList<BauCuaLocThuRank> ranks)
    {
        ArgumentNullException.ThrowIfNull(ranks);
        var lines = new JsonArray();
        foreach (var rank in ranks)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(rank.Rank, 1);
            lines.Add(new JsonObject { ["r"] = Int(rank.Rank), ["dN"] = rank.DisplayName, ["m"] = Int(rank.Amount) });
        }

        return Frame(new JsonObject { ["cmd"] = Int(DualWire.FetchTop), ["d"] = lines });
    }

    /// <summary>
    /// FETCH_JP_HISTORY with nothing in it (BCJHV:91-110): the game has no approved jackpot (owner Q3, docs/HOP-DONG-DUAL.md
    /// L7) — the answer takes the overlay down.
    /// </summary>
    public static JsonArray NoJackpotHistory() =>
        Frame(new JsonObject { ["cmd"] = Int(DualWire.JackpotHistory), ["items"] = new JsonArray(), ["count"] = Int(0) });

    /// <summary>
    /// FETCH_JP_HISTORY answered (BauCuaJackpotHistoryView2.ts:101-163, docs/HOP-DONG-BAU-CUA.md §10): a page of the game's
    /// pops, newest first — when (<c>timestamp</c> in milliseconds: the client builds a Date from it), the pool that popped
    /// (<c>jackpotAmount</c>), the result laid (<c>results</c>; the client shows the first, five times) and who it was shared
    /// to, the largest share first (<c>winners</c>, at most 25 shown) — and how many pops there are (<c>count</c>, pages of 5).
    /// </summary>
    public static JsonArray JackpotHistory(IReadOnlyList<BauCuaJackpotPopShown> pops, long count)
    {
        ArgumentNullException.ThrowIfNull(pops);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var items = new JsonArray();
        foreach (var pop in pops)
        {
            var results = new JsonArray();
            foreach (var result in pop.Results)
            {
                results.Add(Int(Gate(result)));
            }

            var winners = new JsonArray();
            foreach (var winner in pop.Winners)
            {
                winners.Add(new JsonObject { ["displayName"] = winner.DisplayName, ["jackpotWin"] = Int(Amount(winner.Won, allowZero: true)), ["betAmount"] = Int(Amount(winner.Stake)) });
            }

            items.Add(new JsonObject
            {
                ["timestamp"] = Int(pop.At.ToUnixTimeMilliseconds()),
                ["jackpotAmount"] = Int(Amount(pop.Amount)),
                ["results"] = results,
                ["winners"] = winners,
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(DualWire.JackpotHistory), ["items"] = items, ["count"] = Int(count) });
    }

    /// <summary>INGAME_GET_JACKPOTS (BCC:825-833): the pool's meter, pushed — the client never asks for it.</summary>
    public static JsonArray JackpotMeter(long amount) => Frame(JackpotFrames.MeterOf(amount));

    /// <summary>INGAME_JACKPOT (BCC:815-823, 1095-1115): a pop — <paramref name="amount"/> the pool after it, and who won what.</summary>
    public static JsonArray JackpotPopped(long amount, IReadOnlyList<JackpotWinnerShown> winners) => Frame(JackpotFrames.PopOf(amount, winners));

    /// <summary>JACKPOT_IN_GAME_DUAL (DualSocket.ts:106, BCC:893-901, DualViewController.ts:741-752): the Dual games' pools.</summary>
    public static JsonArray JackpotDualPools(IReadOnlyList<JackpotPoolShown> pools) => Frame(JackpotFrames.DualPoolsOf(pools));

    /// <summary>
    /// INGAME_USER_CHAT told (BCC:782-788, 1066-1070, 1460-1469): <c>uid</c> the writer, <c>mgs</c> its line, shown in a bubble —
    /// over the player's own place when the uid is its own, over the writer's seat, over the crowd's button when the writer
    /// has none; a line "e_…" is an emotion, shown as its "emo_…" animation.
    /// </summary>
    public static JsonArray Chat(long writerId, string line)
    {
        ArgumentException.ThrowIfNullOrEmpty(line);
        return Frame(new JsonObject { ["cmd"] = Int(DualWire.UserChat), ["uid"] = Uid(writerId), ["mgs"] = line });
    }

    /// <summary>REFRESH_MONEY (BCC:863-873): <c>As</c> with both balances, the player's gold set from it.</summary>
    public static JsonArray RefreshMoney(long gold, long safe) =>
        Frame(new JsonObject
        {
            ["cmd"] = Int(BauCuaLocThuWire.RefreshMoney),
            ["As"] = new JsonObject { ["gold"] = Int(gold), ["safe"] = Int(safe) },
        });

    /// <summary>
    /// ERROR_MESSAGE: the client toasts <c>mgs</c> while its game is active, but "Cược không hợp lệ" (BCC:777-780) — and Xóc
    /// Đĩa Tứ Linh, when it is open on the same socket, toasts it too (docs/HOP-DONG-DUAL.md §1).
    /// </summary>
    public static JsonArray Error(string message) => DualFrames.Error(BauCuaLocThuWire.GameId, message);

    private static JsonArray Frame(JsonObject payload) => DualFrames.Extension(BauCuaLocThuWire.GameId, payload);

    private static JsonArray Stakes(IReadOnlyList<BauCuaStake> stakes, string amountName)
    {
        var list = new JsonArray();
        foreach (var stake in stakes)
        {
            list.Add(new JsonObject { ["eid"] = Int(Gate(stake.Gate)), [amountName] = Int(Amount(stake.Amount)) });
        }

        return list;
    }

    private static JsonObject DiceObject(BauCuaDice dice) =>
        new() { ["d1"] = Int(Gate(dice.Die1)), ["d2"] = Int(Gate(dice.Die2)), ["d3"] = Int(Gate(dice.Die3)) };

    /// <summary>"d1,d2,d3": a soi cầu entry and a history item's result (BCC:1135-1148, 674-679).</summary>
    private static string ResultText(BauCuaDice dice) =>
        string.Create(CultureInfo.InvariantCulture, $"{Gate(dice.Die1)},{Gate(dice.Die2)},{Gate(dice.Die3)}");

    /// <summary>The lobby's uid: the player id as text (ServerFrames.UserInfo) — the client finds a player by it.</summary>
    private static string Uid(long playerId) => playerId.ToString(CultureInfo.InvariantCulture);

    private static int Gate(int gate) =>
        gate is >= 0 and <= 5 ? gate : throw new ArgumentOutOfRangeException(nameof(gate), gate, "A gate (an animal) is 0 to 5.");

    private static long Amount(long amount, bool allowZero = false) =>
        amount > 0 || (allowZero && amount == 0)
            ? amount
            : throw new ArgumentOutOfRangeException(nameof(amount), amount, allowZero ? "An amount is never negative." : "An amount is positive.");

    // Integers always as long: the codec writes a long in its smallest MessagePack form and as a JSON number.
    private static JsonValue Int(long value) => JsonValue.Create(value);
}
