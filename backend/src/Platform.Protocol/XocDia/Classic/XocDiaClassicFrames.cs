using System.Text.Json.Nodes;
using Platform.Protocol.Tables;

namespace Platform.Protocol.XocDia.Classic;

/// <summary>
/// The classic Xóc Đĩa's frames (docs/HOP-DONG-XOC-DIA.md §11.6), each spelled exactly as the client reads it, each an Extension
/// frame <c>[5, {cmd, …}]</c> with no gid (client sources as <see cref="XocDiaClassicWire"/>'s). Every name is written out — no
/// naming policy: <c>gS</c>, <c>rmT</c>, <c>Mu</c> are case-exact. Where the client reads a card table's frame the same way — a
/// table found (307, 308), a chat line (102), an error (1) — the frame is the card tables' own (<see cref="TableFrames"/>); the
/// table list (300) is the lobby's.
/// </summary>
public static class XocDiaClassicFrames
{
    /// <summary>
    /// The uid of the virtual table's crowd in a 901 (<see cref="OthersBet"/>): no player's — no player has id 0, which
    /// <see cref="TableWire.Uid"/> refuses — so the client finds nobody to fly from and its hidden players fly the gates' new money.
    /// </summary>
    public const string CrowdUid = "0";

    /// <summary>
    /// QUICK_PLAY or CREATE_TABLE answered with table <paramref name="table"/> (TableViewController.ts:418-441): the client joins
    /// <c>ri.rid</c> on the socket of <c>ri.sid</c> — <paramref name="serverId"/>, the asking socket's own (docs/HOP-DONG-PHONG-NHA.md
    /// §4). A new table is never made: CREATE_TABLE is answered with the table of its stake (owner, 2026-10-16). QUICK_PLAY_WITH_BET
    /// (313) the client never sends for this game.
    /// </summary>
    public static JsonArray TableFound(long command, int table, long serverId)
    {
        if (command is not (TableWire.QuickPlay or TableWire.CreateTable))
        {
            throw new ArgumentOutOfRangeException(nameof(command), command, "A table is the answer to 307 or 308.");
        }

        return TableFrames.TableFound(
            command,
            new TableTicket(XocDiaClassicWire.RoomOf(table), serverId, XocDiaClassicWire.GameId, XocDiaClassicWire.Stakes[table], XocDiaClassicWire.Seats));
    }

    /// <summary>
    /// INGAME_JOIN_TABLE_INFOS (XV:763-803), the table as one socket joins it — the first turn of its watch, after the join's
    /// answer:
    /// <list type="bullet">
    /// <item><c>ets</c> the six gates' totals (XV:1305-1316). Its <c>ert</c> goes to the gate's rate label, which no gate of the
    ///   prefab has (PF: the entries carry no <c>lbl_rate</c>; BetGameEntry.ts:130-132): not sent.</item>
    /// <item><c>gS</c> and <c>rmT</c> (ms): betting, the client counts down from <c>rmT</c>; else it waits.</item>
    /// <item><c>Mu</c> above 9 shows the players' button (XV:771-772).</item>
    /// <item><c>ps</c> every player listed, each with <c>b</c> — read whenever the round takes bets (setCurrentBetState,
    ///   XV:903-929: without it a TypeError): always sent, empty between rounds. The client puts the eight richest on its
    ///   seats itself.</item>
    /// <item><c>ruc</c>, <c>coins</c> and <c>tr</c>, read unchecked: always sent.</item>
    /// </list>
    /// <c>b</c> and <c>aid</c> of the table, and <c>pid</c> / <c>As</c> / <c>id</c> of a player, are read and unused: not sent.
    /// </summary>
    public static JsonArray JoinTableInfo(XocDiaClassicTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentOutOfRangeException.ThrowIfNegative(table.RemainingMilliseconds);
        ArgumentOutOfRangeException.ThrowIfNegative(table.HiddenPlayers);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(table.Results.Count, XocDiaClassicWire.ResultsShown);

        var players = new JsonArray();
        foreach (var player in table.Players)
        {
            ArgumentNullException.ThrowIfNull(player.DisplayName);
            ArgumentNullException.ThrowIfNull(player.AvatarUrl);
            players.Add(new JsonObject
            {
                ["uid"] = TableWire.Uid(player.PlayerId),
                ["dn"] = player.DisplayName,
                ["m"] = Int(Gold(player.Gold)),
                ["a"] = player.AvatarUrl,
                ["b"] = Stakes(player.Bets),
            });
        }

        var results = new JsonArray();
        foreach (var whiteCount in table.Results)
        {
            results.Add(Int(WhiteCount(whiteCount)));
        }

        return Extension(new JsonObject
        {
            ["cmd"] = Int(TableWire.Snapshot),
            ["ets"] = GateTotals(table.GateTotals),
            ["gS"] = Int((long)table.Phase),
            ["rmT"] = Int(table.RemainingMilliseconds),
            ["Mu"] = Int(XocDiaClassicWire.Seats),
            ["ps"] = players,
            ["ruc"] = Int(table.HiddenPlayers),
            ["coins"] = Chips(table.Chips),
            ["tr"] = results,
        });
    }

    /// <summary>
    /// INGAME_USER_LEAVE_AND_JOIN_TABLE, a player come (XV:805-820): <c>p</c> as the table lists it — the client adds it to its
    /// players by gold (addPlayer reads <c>dn</c>, <c>uid</c>, <c>m</c>, <c>a</c>) and seats the eight richest.
    /// </summary>
    public static JsonArray PlayerJoined(long playerId, string displayName, long gold, string avatarUrl)
    {
        ArgumentNullException.ThrowIfNull(displayName);
        ArgumentNullException.ThrowIfNull(avatarUrl);
        return Extension(new JsonObject
        {
            ["cmd"] = Int(TableWire.SeatChange),
            ["t"] = Int(1),
            ["p"] = new JsonObject { ["uid"] = TableWire.Uid(playerId), ["dn"] = displayName, ["m"] = Int(Gold(gold)), ["a"] = avatarUrl },
        });
    }

    /// <summary>INGAME_USER_LEAVE_AND_JOIN_TABLE, a player gone (XV:821-824): the client drops it by <c>p.uid</c>.</summary>
    public static JsonArray PlayerLeft(long playerId) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(TableWire.SeatChange),
            ["t"] = Int(2),
            ["p"] = new JsonObject { ["uid"] = TableWire.Uid(playerId) },
        });

    /// <summary>
    /// START_GAME (XV:843-846, 1025-1056): the client clears the chips, shakes the bowl 0.3 + 2.5 + 0.2 s, says "Xin mời đặt
    /// cược!" and counts the bets down from 20 s. Nothing else is read (<c>B</c> is unused).
    /// </summary>
    public static JsonArray StartGame() => Extension(new JsonObject { ["cmd"] = Int(XocDiaClassicWire.StartGame) });

    /// <summary>
    /// SELF_BET taken (XV:828-838, 1332-1368): <c>eid</c> the gate, <c>b</c> the chip just put down — added to the player's own
    /// on the gate (BetGameEntry.setCurrentBet) — and <c>m</c> the player's gold after it. The client then asks the lobby for its
    /// money (310). <c>teb</c> 0, as Tứ Linh's: the client sets the gate's total over every player only from a positive one
    /// (XV:1337; BetGameEntry.setTotalBet), and the next 901 tells the totals within half a second — never a total from before
    /// another host's bets.
    /// </summary>
    public static JsonArray SelfBet(int gate, long added, long gold) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(XocDiaClassicWire.SelfBet),
            ["eid"] = Int(Gate(gate)),
            ["b"] = Int(Amount(added)),
            ["m"] = Int(Gold(gold)),
            ["teb"] = Int(0),
        });

    /// <summary>
    /// OTHERS_BET (XV:839-842, 1403-1430): <c>ets</c> each gate's total — all six, 0 where nothing lies (the client keeps its own
    /// then); <c>ps</c> the players whose new bets are told (<see cref="XocDiaClassicBettor"/>: only the gates bet on since,
    /// each with what the player holds there IN ALL — unlike Tứ Linh's 901, which tells the chips added) and their gold after.
    /// For itself, the client only updates the gold. <paramref name="crowdLast"/>: the virtual table's crowd bet too — a last row
    /// of nobody's (<see cref="CrowdUid"/>), with no gate: the client flies one hidden chip for each gate whose total rose when the
    /// last row is of nobody it shows (XV:1404-1429), and a row with gates would fly them twice.
    /// </summary>
    public static JsonArray OthersBet(IReadOnlyList<long> gateTotals, IReadOnlyList<XocDiaClassicBettor> bettors, bool crowdLast = false)
    {
        ArgumentNullException.ThrowIfNull(bettors);
        var players = new JsonArray();
        foreach (var bettor in bettors)
        {
            ArgumentNullException.ThrowIfNull(bettor.DisplayName);
            if (bettor.Totals.Count == 0)
            {
                throw new ArgumentException("A bettor told holds something on a gate it bet on.", nameof(bettors));
            }

            players.Add(new JsonObject
            {
                ["uid"] = TableWire.Uid(bettor.PlayerId),
                ["dn"] = bettor.DisplayName,
                ["m"] = Int(Gold(bettor.Gold)),
                ["b"] = Stakes(bettor.Totals),
            });
        }

        if (crowdLast)
        {
            players.Add(new JsonObject { ["uid"] = CrowdUid, ["dn"] = string.Empty, ["m"] = Int(0), ["b"] = new JsonArray() });
        }

        return Extension(new JsonObject { ["cmd"] = Int(XocDiaClassicWire.OthersBet), ["ets"] = GateTotals(gateTotals), ["ps"] = players });
    }

    /// <summary>
    /// FINISH_GAME, the result and the payment in one (XV:847-860, 1188-1245):
    /// <list type="bullet">
    /// <item><c>rt</c> the white coins, 0 to 4: the client turns that many coins white, lights the gates it wins (showResult,
    ///   XV:1466-1487) and writes it in the soi cầu.</item>
    /// <item><c>ps</c> — 🔴 always, empty or not: without it the client only opens the bowl and pays nobody (XV:857) — each
    ///   player paid, found by display name, with its gold after the settlement (<c>m</c>) and <c>wm</c>, what the round gave it
    ///   back, its stake included: shown unsigned over a player whose chips fly back (BetGameEntry.ts:458, BetGamePlayerView.ts:
    ///   281-286). As Bầu Cua Classic's on the same client and Go88's Lộc Thú's PAY_MONEY, the one measure of the original's;
    ///   Tứ Linh's 908 tells the net.</item>
    /// <item><c>ew</c> winning gates, each with the uids of the players shown who bet on it (<c>wns</c>): their chips fly back to
    ///   them; a gate with none needs no entry.</item>
    /// </list>
    /// <c>dice</c>, <c>rmd5</c>, <c>rs</c> and <c>kes</c> are read and unused here: not sent.
    /// </summary>
    public static JsonArray FinishGame(int whiteCount, IReadOnlyList<XocDiaClassicPayee> payees, IReadOnlyList<XocDiaClassicWinningGate> winningGates)
    {
        ArgumentNullException.ThrowIfNull(payees);
        ArgumentNullException.ThrowIfNull(winningGates);

        var paid = new JsonArray();
        foreach (var payee in payees)
        {
            ArgumentNullException.ThrowIfNull(payee.DisplayName);
            paid.Add(new JsonObject
            {
                ["dn"] = payee.DisplayName,
                ["m"] = Int(Gold(payee.Gold)),
                ["wm"] = Int(Amount(payee.Returned, allowZero: true)),
            });
        }

        var gates = new JsonArray();
        foreach (var gate in winningGates)
        {
            var winners = new JsonArray();
            foreach (var playerId in gate.PlayerIds)
            {
                winners.Add(TableWire.Uid(playerId));
            }

            gates.Add(new JsonObject { ["eid"] = Int(Gate(gate.Gate)), ["wns"] = winners });
        }

        return Extension(new JsonObject
        {
            ["cmd"] = Int(XocDiaClassicWire.FinishGame),
            ["rt"] = Int(WhiteCount(whiteCount)),
            ["ps"] = paid,
            ["ew"] = gates,
        });
    }

    /// <summary>
    /// INGAME_USER_CHAT told (XV:613-616): the card tables' frame — <c>uid</c> the writer, <c>mgs</c> its line, shown in a
    /// bubble over the writer, its seat or the players' button.
    /// </summary>
    public static JsonArray Chat(long writerId, string line) => TableFrames.Chat(writerId, line);

    /// <summary>UPDATE_HIDDEN_USER_COUNT (XV:617-619, 686-689): the players at the table not listed; the client adds them to the count it shows.</summary>
    public static JsonArray HiddenPlayers(long count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return Extension(new JsonObject { ["cmd"] = Int(XocDiaClassicWire.HiddenUserCount), ["ruc"] = Int(count) });
    }

    /// <summary>INGAME_UPDATE_MONEY (XV:620-626): each player's gold set on its place — what a round refunded whole leaves it with.</summary>
    public static JsonArray MoneyUpdated(IReadOnlyList<XocDiaClassicGold> golds)
    {
        ArgumentNullException.ThrowIfNull(golds);
        var players = new JsonArray();
        foreach (var gold in golds)
        {
            players.Add(new JsonObject { ["uid"] = TableWire.Uid(gold.PlayerId), ["m"] = Int(Gold(gold.Gold)) });
        }

        return Extension(new JsonObject { ["cmd"] = Int(XocDiaClassicWire.UpdateMoney), ["ps"] = players });
    }

    /// <summary>
    /// ERROR_MESSAGE (XV:873-878): the card tables' frame — the client toasts <c>mgs</c>. 🔴 Never without <c>mgs</c>: the client
    /// reads its length.
    /// </summary>
    public static JsonArray Error(string message) => TableFrames.Error(message);

    /// <summary>The answer to a bet of nothing — "đặt lại" and "x2" send one per gate, 0 included: the one error the client does not toast.</summary>
    public static JsonArray InvalidBet() => TableFrames.Error(XocDiaClassicWire.InvalidBet);

    /// <summary>
    /// MESSAGE_INGAME with <c>t</c> 3 (XV:655-659, 1055): the client shows <c>message</c> in a dialog and leaves the table at the
    /// next START_GAME. For the game closing.
    /// </summary>
    public static JsonArray Closing(string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return Extension(new JsonObject { ["cmd"] = Int(XocDiaClassicWire.MessageInGame), ["message"] = message, ["t"] = Int(3) });
    }

    private static JsonArray Extension(JsonObject payload) => [Int(TableWire.ExtensionResponse), payload];

    private static JsonArray GateTotals(IReadOnlyList<long> totals)
    {
        ArgumentNullException.ThrowIfNull(totals);
        if (totals.Count != XocDiaClassicWire.Gates)
        {
            throw new ArgumentException("One total for each of the six gates, by eid.", nameof(totals));
        }

        var list = new JsonArray();
        for (var gate = 0; gate < totals.Count; gate++)
        {
            list.Add(new JsonObject { ["eid"] = Int(gate), ["v"] = Int(Amount(totals[gate], allowZero: true)) });
        }

        return list;
    }

    private static JsonArray Stakes(IReadOnlyList<XocDiaClassicStake> stakes)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        var list = new JsonArray();
        foreach (var stake in stakes)
        {
            list.Add(new JsonObject { ["eid"] = Int(Gate(stake.Gate)), ["v"] = Int(Amount(stake.Amount)) });
        }

        return list;
    }

    private static JsonArray Chips(IReadOnlyList<long> chips)
    {
        ArgumentNullException.ThrowIfNull(chips);
        if (chips.Count is < XocDiaClassicWire.FewestChips or > XocDiaClassicWire.ChipSlots)
        {
            throw new ArgumentException($"A table offers {XocDiaClassicWire.FewestChips} to {XocDiaClassicWire.ChipSlots} chips.", nameof(chips));
        }

        var list = new JsonArray();
        var below = 0L;
        foreach (var chip in chips)
        {
            if (chip <= below)
            {
                throw new ArgumentException("A table's chips rise, from above 0.", nameof(chips));
            }

            list.Add(Int(chip));
            below = chip;
        }

        return list;
    }

    private static int Gate(int gate) =>
        gate is >= 0 and < XocDiaClassicWire.Gates ? gate : throw new ArgumentOutOfRangeException(nameof(gate), gate, "A gate is 0 to 5.");

    private static int WhiteCount(int whiteCount) =>
        whiteCount is >= 0 and <= 4 ? whiteCount : throw new ArgumentOutOfRangeException(nameof(whiteCount), whiteCount, "A result is 0 to 4 white coins.");

    private static long Gold(long gold) =>
        gold >= 0 ? gold : throw new ArgumentOutOfRangeException(nameof(gold), gold, "Gold is never negative.");

    private static long Amount(long amount, bool allowZero = false) =>
        amount > 0 || (allowZero && amount == 0)
            ? amount
            : throw new ArgumentOutOfRangeException(nameof(amount), amount, allowZero ? "An amount is never negative." : "An amount is positive.");

    // Integers always as long: the codec writes a long in its smallest MessagePack form and as a JSON number.
    private static JsonValue Int(long value) => JsonValue.Create(value);
}
