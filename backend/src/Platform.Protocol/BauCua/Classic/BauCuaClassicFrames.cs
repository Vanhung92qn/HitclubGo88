using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Protocol.Jackpot;
using Platform.Protocol.Tables;

namespace Platform.Protocol.BauCua.Classic;

/// <summary>
/// Bầu Cua Classic's frames, each spelled exactly as the client reads it, each an Extension frame <c>[5, {cmd, …}]</c> with
/// no gid — its socket is its own (docs/HOP-DONG-BAU-CUA.md §9). Client sources under Client/assets/: BCFSGV =
/// baucua/_restored_scripts/r000/BauCuaFullScreenGameView.ts, BGE / BGPV = base-betting-game/_restored_scripts/r000/
/// BetGameEntry.ts / BetGamePlayerView.ts. Every name is written out — no naming policy: <c>gS</c>, <c>rmT</c> are case-exact.
/// </summary>
public static class BauCuaClassicFrames
{
    /// <summary>
    /// QUICK_PLAY answered (BCFSGV:471-481): <c>ri.rid</c> the one room, joined at once on the same socket — <c>sid</c>,
    /// <c>b</c> and <c>Mu</c> the client reads and never uses. <paramref name="serverId"/>: the asking socket's own
    /// (docs/HOP-DONG-PHONG-NHA.md §4).
    /// </summary>
    public static JsonArray RoomFound(long serverId) =>
        TableFrames.TableFound(
            TableWire.QuickPlay,
            new TableTicket(BauCuaClassicWire.RoomId, serverId, BauCuaClassicWire.GameId, BauCuaClassicWire.Chips[0], BauCuaClassicWire.Seats));

    /// <summary>
    /// INGAME_JOIN_TABLE_INFOS (BCFSGV:491-527) — the only frame that stops the client's 5 s join timer (:307-312, 527): it
    /// must follow the join within it. <c>ps</c>, <c>coins</c> and <c>htr</c> are read unchecked — always sent. Every
    /// player's <c>b</c> is drawn as chips when the client joins betting (setCurrentBetState, :731-762): bets of a round still
    /// in play only. <c>htr</c> replaces the client's soi cầu (:596-610). <c>b</c>, <c>aid</c> and <c>Mu</c> of the table,
    /// and <c>pid</c> / <c>As</c> / <c>id</c> of a player, are read and unused: not sent.
    /// </summary>
    public static JsonArray JoinTableInfo(BauCuaClassicTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentOutOfRangeException.ThrowIfNegative(table.RemainingMilliseconds);
        ArgumentOutOfRangeException.ThrowIfNegative(table.HiddenPlayers);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(table.Results.Count, BauCuaClassicWire.ResultsShown);

        var players = new JsonArray();
        foreach (var player in table.Players)
        {
            players.Add(new JsonObject
            {
                ["uid"] = Uid(player.PlayerId),
                ["dn"] = player.DisplayName,
                ["m"] = Int(player.Gold),
                ["a"] = player.AvatarUrl,
                ["b"] = Stakes(player.Bets),
            });
        }

        var coins = new JsonArray();
        foreach (var chip in BauCuaClassicWire.Chips)
        {
            coins.Add(Int(chip));
        }

        var results = new JsonArray();
        foreach (var result in table.Results)
        {
            results.Add(Dice(result));
        }

        return Extension(new JsonObject
        {
            ["cmd"] = Int(TableWire.Snapshot),
            ["gS"] = Int((long)table.Phase),
            ["rmT"] = Int(table.RemainingMilliseconds),
            ["ps"] = players,
            ["ruc"] = Int(table.HiddenPlayers),
            ["coins"] = coins,
            ["htr"] = results,
        });
    }

    /// <summary>
    /// INGAME_USER_LEAVE_AND_JOIN_TABLE, a player come (BCFSGV:529-544): <c>p</c> as the room lists it — the client adds it to
    /// its players by gold (addPlayer reads <c>dn</c>, <c>uid</c>, <c>m</c>, <c>a</c>) and seats the richest.
    /// </summary>
    public static JsonArray PlayerJoined(long playerId, string displayName, long gold, string avatarUrl) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(TableWire.SeatChange),
            ["t"] = Int(1),
            ["p"] = new JsonObject { ["uid"] = Uid(playerId), ["dn"] = displayName, ["m"] = Int(gold), ["a"] = avatarUrl },
        });

    /// <summary>INGAME_USER_LEAVE_AND_JOIN_TABLE, a player gone (BCFSGV:545-548): the client drops it by <c>p.uid</c>.</summary>
    public static JsonArray PlayerLeft(long playerId) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(TableWire.SeatChange),
            ["t"] = Int(2),
            ["p"] = new JsonObject { ["uid"] = Uid(playerId) },
        });

    /// <summary>START_GAME: the client shakes the bowl 3 s, then counts the bets down from 20 s (BCFSGV:565-568, 685-716).</summary>
    public static JsonArray StartGame() => Extension(new JsonObject { ["cmd"] = Int(BauCuaClassicWire.StartGame) });

    /// <summary>
    /// SELF_BET taken (BCFSGV:552-560, 969-1003): <c>eid</c> the gate, <c>b</c> the chip just put down, <c>m</c> the player's
    /// gold after it, <c>teb</c> the gate's total — set on the table when above 0.
    /// </summary>
    public static JsonArray SelfBet(int gate, long added, long gold, long gateTotal) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(BauCuaClassicWire.SelfBet),
            ["eid"] = Int(Gate(gate)),
            ["b"] = Int(Amount(added)),
            ["m"] = Int(gold),
            ["teb"] = Int(Amount(gateTotal, allowZero: true)),
        });

    /// <summary>
    /// OTHERS_BET (BCFSGV:561-564, 1014-1049): <c>ets</c> each gate's total — all six, 0 where nothing lies; <c>ps</c> the
    /// players whose bets are told, each with what it holds IN ALL on each gate it bet (<c>b[].v</c>: the client flies the
    /// difference with what it has drawn — unlike Lộc Thú's 901, which tells the chips added) and its gold after them
    /// (<c>m</c>). For a player it does not show, and for itself, the client only updates the gold.
    /// </summary>
    public static JsonArray OthersBet(IReadOnlyList<long> gateTotals, IReadOnlyList<BauCuaClassicBettor> bettors)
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
                ["b"] = Stakes(bettor.Totals),
            });
        }

        return Extension(new JsonObject { ["cmd"] = Int(BauCuaClassicWire.OthersBet), ["ets"] = totals, ["ps"] = players });
    }

    /// <summary>
    /// FINISH_GAME, the result and the payment in one (BCFSGV:569-582, 818-867, 1051-1070):
    /// <list type="bullet">
    /// <item><c>rt</c> the dice. 🔴 <c>d4</c> always: the client lights the gates of all its dice but the LAST
    ///   (showResult, :1057), so with three the third die's gate would never light. It is the third die again: pays and the
    ///   soi cầu take the first three (:845-847, 1064-1067), and a value of 0..5 stays a gate wherever it is read.</item>
    /// <item><c>ps</c> each player paid — found by display name — with its gold after the settlement (<c>m</c>) and <c>wm</c>,
    ///   shown unsigned over a winner (BGE:458, BGPV:281-286, 346-356): what the round gave it back, its stake included, as
    ///   Lộc Thú's PAY_MONEY.</item>
    /// <item><c>ew</c> the gates that won, each with the uids of the players shown who bet on it (<c>wns</c>): their chips fly
    ///   back to them (BCFSGV:858-866, BGE:388-394).</item>
    /// </list>
    /// </summary>
    public static JsonArray FinishGame(BauCuaDice dice, IReadOnlyList<BauCuaClassicPayee> payees, IReadOnlyList<BauCuaClassicWinningGate> winningGates)
    {
        ArgumentNullException.ThrowIfNull(payees);
        ArgumentNullException.ThrowIfNull(winningGates);

        var result = Dice(dice);
        result["d4"] = Int(Gate(dice.Die3));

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

        return Extension(new JsonObject { ["cmd"] = Int(BauCuaClassicWire.FinishGame), ["rt"] = result, ["ps"] = paid, ["ew"] = gates });
    }

    /// <summary>
    /// INGAME_USER_CHAT told (BCFSGV:314-320, 373-376): <c>uid</c> the writer, <c>mgs</c> its line, shown in a bubble over the
    /// writer — its own place, its seat, or the crowd's button; a line "e_…" is an emotion, shown as its "emo_…" animation.
    /// </summary>
    public static JsonArray Chat(long writerId, string line)
    {
        ArgumentException.ThrowIfNullOrEmpty(line);
        return Extension(new JsonObject { ["cmd"] = Int(TableWire.Chat), ["uid"] = Uid(writerId), ["mgs"] = line });
    }

    /// <summary>
    /// INGAME_UPDATE_MONEY (BCFSGV:380-386): each player's gold set on its seat, its own included — what a round refunded
    /// whole leaves it with. The client's REFRESH_MONEY does nothing in this room (:418).
    /// </summary>
    public static JsonArray MoneyUpdated(IReadOnlyList<BauCuaClassicGold> golds)
    {
        ArgumentNullException.ThrowIfNull(golds);
        var players = new JsonArray();
        foreach (var gold in golds)
        {
            players.Add(new JsonObject { ["uid"] = Uid(gold.PlayerId), ["m"] = Int(gold.Gold) });
        }

        return Extension(new JsonObject { ["cmd"] = Int(BauCuaClassicWire.UpdateMoney), ["ps"] = players });
    }

    /// <summary>
    /// UPDATE_HIDDEN_USER_ONLINE with nobody (BCFSGV:387-404; asked by the players' list paging, BetGameUserOnlinePopup.ts:62-88):
    /// the room lists every player in INGAME_JOIN_TABLE_INFOS, none is hidden.
    /// </summary>
    public static JsonArray NoHiddenPlayers() =>
        Extension(new JsonObject { ["cmd"] = Int(BauCuaClassicWire.HiddenUserOnline), ["ps"] = new JsonArray() });

    /// <summary>
    /// MESSAGE_INGAME with <c>t</c> 3 (BCFSGV:419-424): the client shows <c>message</c> in a dialog and leaves the room — at
    /// once with no bet in the round, else once it ends. For the game closing.
    /// </summary>
    public static JsonArray Closing(string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return Extension(new JsonObject { ["cmd"] = Int(BauCuaClassicWire.MessageInGame), ["message"] = message, ["t"] = Int(3) });
    }

    /// <summary>
    /// ERROR_MESSAGE (BCFSGV:583-586): the client toasts <c>mgs</c>, but "Cược không hợp lệ", which it leaves untoasted — the
    /// answer to the zero-amount bets of "đặt lại" and "x2". 🔴 Never without <c>mgs</c>: the client reads its length.
    /// </summary>
    public static JsonArray Error(string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return Extension(new JsonObject { ["cmd"] = Int(TableWire.Error), ["mgs"] = message });
    }

    /// <summary>INGAME_GET_JACKPOTS (BCFSGV:337-339, 411-414): the pool's meter, pushed — the client never asks for it.</summary>
    public static JsonArray JackpotMeter(long amount) => Extension(Named(JackpotFrames.MeterOf(amount)));

    /// <summary>
    /// INGAME_JACKPOT (BCFSGV:341-361, 405-410): a pop — <paramref name="amount"/> the pool after it, and who won what; between
    /// FINISH_GAME and the next START_GAME (the meter's spine plays "win" until then).
    /// </summary>
    public static JsonArray JackpotPopped(long amount, IReadOnlyList<JackpotWinnerShown> winners) => Extension(Named(JackpotFrames.PopOf(amount, winners)));

    // The game the client reads beside the payload (and ignores): the classic's.
    private static JsonObject Named(JsonObject payload)
    {
        payload["gid"] = Int(BauCuaClassicWire.GameId);
        return payload;
    }

    private static JsonArray Extension(JsonObject payload) => [Int(TableWire.ExtensionResponse), payload];

    private static JsonArray Stakes(IReadOnlyList<BauCuaStake> stakes)
    {
        var list = new JsonArray();
        foreach (var stake in stakes)
        {
            list.Add(new JsonObject { ["eid"] = Int(Gate(stake.Gate)), ["v"] = Int(Amount(stake.Amount)) });
        }

        return list;
    }

    private static JsonObject Dice(BauCuaDice dice) =>
        new() { ["d1"] = Int(Gate(dice.Die1)), ["d2"] = Int(Gate(dice.Die2)), ["d3"] = Int(Gate(dice.Die3)) };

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
