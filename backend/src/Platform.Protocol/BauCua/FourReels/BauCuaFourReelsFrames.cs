using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Protocol.Tables;

namespace Platform.Protocol.BauCua.FourReels;

/// <summary>
/// The generation-B Bầu Cua's frames (docs/cong/go88/HOP-DONG-BAU-CUA.md §4–§11), each spelled exactly as the client reads it, each
/// an Extension frame <c>[5, {cmd, …}]</c> with no gid (client sources as <see cref="BauCuaFourReelsWire"/>'s). Every name is
/// written out — no naming policy: <c>gS</c>, <c>rmT</c>, <c>tTU</c>, <c>jSRs</c>, <c>jpMS</c> are case-exact. Every animal goes
/// out as its generation-B <c>eid</c> (<see cref="BauCuaFourReelsWire.EidOf"/>): the callers speak the family's gates. Where the
/// client reads a card table's frame the same way — a chat line (102), an error (1), the seat taken away ([4]) — the frame is the
/// card tables' own (<see cref="TableFrames"/>). Never sent (§19 D5): 7, 1410, 1412, 1416, 1105, 1106, <c>ruc</c>, <c>htr</c>, 207,
/// 206, <c>ew[].wns</c> — and no frame of a round carries its dice or cells before its 1407 (§13).
/// </summary>
public static class BauCuaFourReelsFrames
{
    /// <summary>
    /// 202, the room as one socket joins it (BCC:464-516; §4). 🔴 The client reads <c>tr</c> and <c>ps[].dn</c> without a check:
    /// always sent. <c>ets</c> all six gates; <c>jSRs</c> only outside betting, the last finished round's cells; <c>jpa</c> only
    /// while the jackpot is on — the label stays 0 without it (§9.1). <c>cH</c> the room's last lines, always: the client empties its chat
    /// box at every 202 (GameController.ts:352-359).
    /// </summary>
    public static JsonArray JoinTableInfo(BauCuaFourReelsTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentOutOfRangeException.ThrowIfNegative(table.RemainingMilliseconds);
        ArgumentOutOfRangeException.ThrowIfNegative(table.People);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(table.Results.Count, BauCuaFourReelsWire.ResultsShown);
        if (table.Phase == BauCuaFourReelsPhase.Betting && table.Cells is not null)
        {
            throw new ArgumentException("A round that takes bets shows no cells: jSRs only outside betting (§13).", nameof(table));
        }

        var players = new JsonArray();
        foreach (var player in table.Players)
        {
            players.Add(new JsonObject
            {
                ["uid"] = TableWire.Uid(player.PlayerId),
                ["dn"] = player.DisplayName,
                ["m"] = Int(player.Gold),
                ["a"] = player.AvatarUrl,
                ["b"] = Stakes(player.Bets),
            });
        }

        var coins = new JsonArray();
        foreach (var chip in BauCuaFourReelsWire.Chips)
        {
            coins.Add(Int(chip));
        }

        var results = new JsonArray();
        foreach (var result in table.Results)
        {
            results.Add(Dice(result));
        }

        var payload = new JsonObject
        {
            ["cmd"] = Int(TableWire.Snapshot),
            ["gS"] = Int((long)table.Phase),
            ["rmT"] = Int(table.RemainingMilliseconds),
            ["ps"] = players,
            ["b"] = Int(BauCuaFourReelsWire.Stake),
            ["tTU"] = Int(table.People),
            ["coins"] = coins,
            ["ets"] = GateTotals(table.GateTotals),
            ["tr"] = results,
            ["cH"] = TableFrames.ChatHistory(table.Chat),
        };
        if (table.Cells is { } cells)
        {
            payload["jSRs"] = Cells(cells);
        }

        if (table.Pot is { } pot)
        {
            payload["jpa"] = Int(Amount(pot, allowZero: true));
        }

        return Extension(payload);
    }

    /// <summary>
    /// 200 with <c>t: 1</c>, somebody came into the room (GameController.ts:308-315 → BCC:523-547): <c>p</c> its uid, name, gold and
    /// avatar, as a row of 202 without bets. The client seats the richest at the next 1404.
    /// </summary>
    public static JsonArray PlayerJoined(long playerId, string displayName, long gold, string avatarUrl) =>
        TableFrames.SeatJoined(new JsonObject
        {
            ["uid"] = TableWire.Uid(playerId),
            ["dn"] = displayName,
            ["m"] = Int(Amount(gold, allowZero: true)),
            ["a"] = avatarUrl,
        });

    /// <summary>200 with <c>t: 2</c>, somebody left the room (GameController.ts:374-377).</summary>
    public static JsonArray PlayerLeft(long playerId) => TableFrames.SeatLeft(playerId);

    /// <summary>1404 (BCC:740-803; §5): the client clears the chips, shakes 3.3 s and counts the bets down. Nothing of the round.</summary>
    public static JsonArray StartGame() => Extension(new JsonObject { ["cmd"] = Int(BauCuaFourReelsWire.StartGame) });

    /// <summary>
    /// 1400 taken (BCC:324-331, 567-584; §6.1): <c>eid</c> the gate, <c>b</c> the chip just put down, <c>m</c> the player's gold
    /// after it, <c>teb</c> the gate's total — set when above 0; 0 leaves it to the next 1401.
    /// </summary>
    public static JsonArray SelfBet(int gate, long added, long gold, long gateTotal) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(BauCuaFourReelsWire.SelfBet),
            ["eid"] = Int(BauCuaFourReelsWire.EidOf(gate)),
            ["b"] = Int(Amount(added)),
            ["m"] = Int(Amount(gold, allowZero: true)),
            ["teb"] = Int(Amount(gateTotal, allowZero: true)),
        });

    /// <summary>
    /// 1409 taken (BCC:1211-1226; §6.2) — "đặt lại" or "x2", every gate of it taken together: <c>m</c> the gold after it, <c>ets</c>
    /// each gate with what was ADDED there (<c>b</c>) and <c>teb</c> 0 — the client draws each as one 1400.
    /// </summary>
    public static JsonArray Rebet(long gold, IReadOnlyList<BauCuaStake> added)
    {
        ArgumentNullException.ThrowIfNull(added);
        if (added.Count == 0)
        {
            throw new ArgumentException("A rebet taken added to at least one gate.", nameof(added));
        }

        var gates = new JsonArray();
        foreach (var stake in added)
        {
            gates.Add(new JsonObject
            {
                ["eid"] = Int(BauCuaFourReelsWire.EidOf(stake.Gate)),
                ["b"] = Int(Amount(stake.Amount)),
                ["teb"] = Int(0),
            });
        }

        return Extension(new JsonObject { ["cmd"] = Int(BauCuaFourReelsWire.Rebet), ["m"] = Int(Amount(gold, allowZero: true)), ["ets"] = gates });
    }

    /// <summary>
    /// 1401 (BCC:1235-1287; §7): <c>ets</c> each gate's total — all six —; <c>ps</c> the players whose bets are told, each with what
    /// it holds IN ALL on each gate it bet (the client flies the difference) and its gold after them; <c>tTU</c> everyone in the room.
    /// </summary>
    public static JsonArray OthersBet(IReadOnlyList<long> gateTotals, IReadOnlyList<BauCuaFourReelsBettor> bettors, long people)
    {
        ArgumentNullException.ThrowIfNull(bettors);
        ArgumentOutOfRangeException.ThrowIfNegative(people);
        var players = new JsonArray();
        foreach (var bettor in bettors)
        {
            players.Add(new JsonObject
            {
                ["uid"] = TableWire.Uid(bettor.PlayerId),
                ["m"] = Int(Amount(bettor.Gold, allowZero: true)),
                ["b"] = Stakes(bettor.Totals),
            });
        }

        return Extension(new JsonObject
        {
            ["cmd"] = Int(BauCuaFourReelsWire.OthersBet),
            ["ets"] = GateTotals(gateTotals),
            ["ps"] = players,
            ["tTU"] = Int(people),
        });
    }

    /// <summary>
    /// 1407, the result, the payments and the jackpot in one (BCC:844-946; §8, §9.1):
    /// <list type="bullet">
    /// <item><c>rt</c> the three dice, each an <c>eid</c>;</item>
    /// <item><c>ps</c> each player paid — 🔴 found by its uid — with its gold after the settlement (<c>m</c>) and what the round gave
    ///   it back, its stake included (<c>wm</c>); an array always;</item>
    /// <item><c>ew</c> the gates that won: each animal of <c>rt</c> once, no <c>wns</c>;</item>
    /// <item><c>jpl</c> one element always: <c>jpMS</c> the four cells, <c>jpf</c> the pop, <c>jpa</c> = <c>jpi</c> the pool after the
    ///   round, <c>jpl</c> the pop's shares (<c>un</c> the uid, <c>jpr</c> the share). 🔴 <c>jpa</c> is a number always: the client
    ///   subtracts it.</item>
    /// </list>
    /// </summary>
    public static JsonArray FinishGame(BauCuaDice dice, IReadOnlyList<BauCuaFourReelsPayee> payees, BauCuaFourReelsJackpot jackpot)
    {
        ArgumentNullException.ThrowIfNull(payees);
        ArgumentNullException.ThrowIfNull(jackpot);
        var paid = new JsonArray();
        foreach (var payee in payees)
        {
            paid.Add(new JsonObject
            {
                ["uid"] = TableWire.Uid(payee.PlayerId),
                ["m"] = Int(Amount(payee.Gold, allowZero: true)),
                ["wm"] = Int(Amount(payee.Returned, allowZero: true)),
            });
        }

        var won = new JsonArray();
        foreach (var gate in new[] { dice.Die1, dice.Die2, dice.Die3 }.Distinct())
        {
            won.Add(new JsonObject { ["eid"] = Int(BauCuaFourReelsWire.EidOf(gate)) });
        }

        var winners = new JsonArray();
        if (jackpot.Popped)
        {
            foreach (var winner in jackpot.Winners)
            {
                winners.Add(new JsonObject { ["un"] = TableWire.Uid(winner.PlayerId), ["jpr"] = Int(Amount(winner.Won, allowZero: true)) });
            }
        }

        var pot = Int(Amount(jackpot.Pot, allowZero: true));
        return Extension(new JsonObject
        {
            ["cmd"] = Int(BauCuaFourReelsWire.FinishGame),
            ["rt"] = Dice(dice),
            ["ps"] = paid,
            ["ew"] = won,
            ["jpl"] = new JsonArray(new JsonObject
            {
                ["jpMS"] = Cells(jackpot.Cells),
                ["jpf"] = jackpot.Popped,
                ["jpa"] = pot,
                ["jpi"] = Int(Amount(jackpot.Pot, allowZero: true)),
                ["jpl"] = winners,
            }),
        });
    }

    /// <summary>
    /// 1415 answered (BCC:370-372 → PopupBauCuaLSHu.ts:74-87, ILH:36-74; §10): <c>jpl</c> the pops, newest first, an array always —
    /// each with <c>id</c> its round's number as text, <c>eid</c> the gate popped, <c>jpa</c> the amount, <c>tfeg</c> its local time
    /// (🔴 read without a check), <c>ps</c> its shares (<c>dn</c>, <c>jpa</c>).
    /// </summary>
    public static JsonArray JackpotHistory(IReadOnlyList<BauCuaFourReelsPop> pops)
    {
        ArgumentNullException.ThrowIfNull(pops);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pops.Count, BauCuaFourReelsWire.PopsShown);
        var list = new JsonArray();
        foreach (var pop in pops)
        {
            var shares = new JsonArray();
            foreach (var share in pop.Shares)
            {
                shares.Add(new JsonObject { ["dn"] = share.DisplayName, ["jpa"] = Int(Amount(share.Won, allowZero: true)) });
            }

            list.Add(new JsonObject
            {
                ["id"] = pop.Gn.ToString(CultureInfo.InvariantCulture),
                ["eid"] = Int(BauCuaFourReelsWire.EidOf(pop.Gate)),
                ["jpa"] = Int(Amount(pop.Amount, allowZero: true)),
                ["tfeg"] = pop.LocalTime.ToString(BauCuaFourReelsWire.PopTimeFormat, CultureInfo.InvariantCulture),
                ["ps"] = shares,
            });
        }

        return Extension(new JsonObject { ["cmd"] = Int(BauCuaFourReelsWire.JackpotHistory), ["jpl"] = list });
    }

    /// <summary>102 (GameController.ts:219-225, 863-881): the line under its writer's uid, its name written beside it in the chat log.</summary>
    public static JsonArray Chat(long writerId, string line, string displayName) =>
        TableFrames.Chat(writerId, line, displayName, TableWireKind.GenerationB);

    /// <summary>1 (§12): the client toasts <c>mgs</c>. Never without it.</summary>
    public static JsonArray Error(string message) => TableFrames.Error(message);

    /// <summary>
    /// The room closed from the game's switch (§11): <c>[4, true, 2, 0, 0, words]</c> — the client shows the words, then the lobby
    /// (MainBauCuaViewModel.ts:54-69). Never 7 <c>{t:3}</c>: on this client it loads the mailbox.
    /// </summary>
    public static JsonArray Closed(string words) => TableFrames.SeatTaken(words, TableWireKind.GenerationB);

    private static JsonArray Extension(JsonObject payload) => [Int(TableWire.ExtensionResponse), payload];

    /// <summary>The six gates' totals by <c>eid</c>, 0 where nothing lies; <paramref name="byGate"/> is by family gate.</summary>
    private static JsonArray GateTotals(IReadOnlyList<long> byGate)
    {
        ArgumentNullException.ThrowIfNull(byGate);
        if (byGate.Count != 6)
        {
            throw new ArgumentException("One total for each of the six gates.", nameof(byGate));
        }

        var totals = new JsonArray();
        for (var eid = 0; eid < 6; eid++)
        {
            var gate = BauCuaFourReelsWire.GateOf(eid)!.Value;
            totals.Add(new JsonObject { ["eid"] = Int(eid), ["v"] = Int(Amount(byGate[gate], allowZero: true)) });
        }

        return totals;
    }

    private static JsonArray Stakes(IReadOnlyList<BauCuaStake> stakes)
    {
        var list = new JsonArray();
        foreach (var stake in stakes)
        {
            list.Add(new JsonObject { ["eid"] = Int(BauCuaFourReelsWire.EidOf(stake.Gate)), ["v"] = Int(Amount(stake.Amount)) });
        }

        return list;
    }

    private static JsonArray Dice(BauCuaDice dice) =>
        [Int(BauCuaFourReelsWire.EidOf(dice.Die1)), Int(BauCuaFourReelsWire.EidOf(dice.Die2)), Int(BauCuaFourReelsWire.EidOf(dice.Die3))];

    private static JsonArray Cells(IReadOnlyList<int> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (cells.Count != BauCuaFourReelsWire.Cells)
        {
            throw new ArgumentException("The mini slot has four cells.", nameof(cells));
        }

        var list = new JsonArray();
        foreach (var cell in cells)
        {
            list.Add(Int(BauCuaFourReelsWire.EidOf(cell)));
        }

        return list;
    }

    private static long Amount(long amount, bool allowZero = false) =>
        amount > 0 || (allowZero && amount == 0)
            ? amount
            : throw new ArgumentOutOfRangeException(nameof(amount), amount, allowZero ? "An amount is never negative." : "An amount is positive.");

    // Integers always as long: the codec writes a long in its smallest MessagePack form and as a JSON number.
    private static JsonValue Int(long value) => JsonValue.Create(value);
}
