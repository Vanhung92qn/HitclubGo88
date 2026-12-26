using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Protocol.Tables;

namespace Platform.Protocol.XocDia.SevenGates;

/// <summary>
/// The frames of the generation-B Xóc Đĩa's rooms (docs/cong/go88/HOP-DONG-XOC-DIA.md §4–§11), each spelled exactly as the client
/// reads it, each an Extension frame <c>[5, {cmd, …}]</c> with no gid (client sources as <see cref="XocDiaSevenGatesWire"/>'s).
/// Every name is written out — no naming policy: <c>gS</c>, <c>rmT</c>, <c>Mu</c>, <c>tTU</c>, <c>rsB</c>, <c>tC</c> are
/// case-exact. Where the client reads a card table's frame the same way — a table found (307, 308), a chat line (102), an error (1) —
/// the frame is the card tables' own (<see cref="TableFrames"/>). The MD5 only at the rooms that show it (Hổ, Sư, Phụng; §4.1):
/// <c>md5</c> in the 202 and the 904, <c>rs</c> in a 202 while the bowl is open, <c>rsmd5</c> in the 907. The jackpot only at the room
/// that shows one — Phụng, while "Hũ Phụng" runs ("Hũ Phụng"): <c>iJPG</c> and <c>jpa</c> in the 202, <c>jSRs</c> in a 202 while the bowl is
/// open, <c>jSRs</c>, <c>jPRId</c>, <c>iJP</c> and <c>ps[].jpa</c> in the 907, 917 after it, 916 answered. Never sent (§0 item 8, §12):
/// <c>ruc</c>, <c>ew[].wns</c>, 1105 — and no frame of a round carries its result, or its slot, before its 907.
/// </summary>
public static class XocDiaSevenGatesFrames
{
    /// <summary>
    /// QUICK_PLAY or CREATE_TABLE answered with a table (§2.2): the client joins <c>ri.rid</c> on the socket of <c>ri.sid</c> —
    /// <paramref name="serverId"/>, the asking socket's own. <c>ri.gid</c> is the client's 9, a number; <c>ri.Mu</c>, the table's
    /// <paramref name="seats"/>, it does not read.
    /// </summary>
    public static JsonArray TableFound(long command, long roomId, long stake, long seats, long serverId)
    {
        if (command is not (TableWire.QuickPlay or TableWire.CreateTable))
        {
            throw new ArgumentOutOfRangeException(nameof(command), command, "A table is the answer to 307 or 308.");
        }

        return TableFrames.TableFound(command, new TableTicket(roomId, serverId, XocDiaSevenGatesWire.GameId, Amount(stake), Seats(seats)));
    }

    /// <summary>
    /// INGAME_JOIN_TABLE_INFOS (XDC:376-467), the table as one socket joins it — the first turn of its watch, after the join's answer
    /// (§4). 🔴 The client reads <c>coins</c>, <c>tr</c> and, while it counts, <c>ps</c> without a check: always sent, arrays.
    /// <list type="bullet">
    /// <item><c>Mu</c> the table's seats: 9 at a players' table, its nine places; 1001 to 1004 at a house room, the "bàn chung" (XDC:377).</item>
    /// <item><c>md5</c> the newest round's, at a room that shows it — the client shows its MD5 box for a <c>md5</c> not empty, and counts
    ///   it from this frame alone (XDC:377) —; <c>rs</c> what hashes to it, only with the bowl open (XDC:434; §4.1, §12).</item>
    /// <item><c>gS</c> and <c>rmT</c> (ms): betting, the client counts down from <c>rmT</c>; else it waits.</item>
    /// <item><c>ps</c> each person listed with <c>b</c>, what it holds IN ALL this round — <c>[]</c> between rounds.</item>
    /// <item><c>b</c> the table's stake (the closing popup's, XDC:402) and <c>tTU</c> everyone in the room (XDC:404-406).</item>
    /// <item><c>tr</c> the soi cầu, booleans — <c>true</c> an even result (Chẵn), as the client writes its own (XDC:1216-1223) —
    ///   and <c>trd</c> the same rounds' white coins for the dragon's tail (XDC:1333-1337), oldest first.</item>
    /// <item><c>ets</c> the seven gates' totals; the client sets those above 0 (XDC:424-430).</item>
    /// <item><c>rsB</c> only while the last round's bowl is open (XDC:434-436): never while a round takes bets (§12).</item>
    /// <item><c>iJPG</c> <c>true</c> and <c>jpa</c> the meter at the room that shows a jackpot — the client shows its jackpot by them, from
    ///   this frame alone (XDC:377) —; <c>jSRs</c> the mini slot's cells there, only with the bowl open (XDC:437-446).</item>
    /// <item><c>cH</c> the room's last lines (<see cref="TableFrames.ChatHistory"/>): the client empties its chat box at this frame.</item>
    /// </list>
    /// </summary>
    public static JsonArray JoinTableInfo(XocDiaSevenGatesTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentOutOfRangeException.ThrowIfNegative(table.RemainingMilliseconds);
        ArgumentOutOfRangeException.ThrowIfNegative(table.People);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(table.Results.Count, XocDiaSevenGatesWire.ResultsShown);
        if (table.Phase == XocDiaSevenGatesPhase.Betting && table.Opened is not null)
        {
            throw new ArgumentException("A round that takes bets has its bowl shut: no rsB while it counts (§12).", nameof(table));
        }

        if (table.Reveal is not null && (table.Opened is null || table.Md5 is null))
        {
            throw new ArgumentException("rs only with its round's md5 and its bowl open: never before the 907 (§12).", nameof(table));
        }

        if (table.Cells is not null && (table.Opened is null || table.Jackpot is null))
        {
            throw new ArgumentException("jSRs only at a jackpot's room with its round's bowl open: never before the 907.", nameof(table));
        }

        var players = new JsonArray();
        foreach (var player in table.Players)
        {
            var row = Person(player.Person);
            row["b"] = Stakes(player.Bets);
            players.Add(row);
        }

        var evens = new JsonArray();
        var whites = new JsonArray();
        foreach (var whiteCount in table.Results)
        {
            evens.Add(JsonValue.Create(WhiteCount(whiteCount) % 2 == 0));
            whites.Add(Int(whiteCount));
        }

        var payload = new JsonObject
        {
            ["cmd"] = Int(TableWire.Snapshot),
            ["ets"] = GateTotals(table.GateTotals),
            ["gS"] = Int((long)table.Phase),
            ["rmT"] = Int(table.RemainingMilliseconds),
            ["Mu"] = Int(Seats(table.Seats)),
            ["ps"] = players,
            ["b"] = Int(Amount(table.Stake)),
            ["tTU"] = Int(table.People),
            ["coins"] = Chips(table.Chips),
            ["tr"] = evens,
            ["trd"] = whites,
        };
        if (table.Opened is { } opened)
        {
            payload["rsB"] = Int(WhiteCount(opened));
        }

        if (table.Md5 is { } md5)
        {
            payload["md5"] = Md5(md5);
        }

        if (table.Reveal is { } reveal)
        {
            payload["rs"] = Reveal(reveal);
        }

        if (table.Jackpot is { } pot)
        {
            payload["iJPG"] = true;
            payload["jpa"] = Int(Amount(pot, allowZero: true));
        }

        if (table.Cells is { } cells)
        {
            payload["jSRs"] = Cells(cells);
        }

        if (table.Chat is { Count: > 0 } chat)
        {
            payload["cH"] = TableFrames.ChatHistory(chat);
        }

        return Extension(payload);
    }

    /// <summary>INGAME_USER_LEAVE_AND_JOIN_TABLE, a person come (GameController.ts:236-237 → XDC:239-247): <c>p</c> as a list names it.</summary>
    public static JsonArray PlayerJoined(XocDiaSevenGatesPerson person) =>
        Extension(new JsonObject { ["cmd"] = Int(TableWire.SeatChange), ["t"] = Int(1), ["p"] = Person(person) });

    /// <summary>INGAME_USER_LEAVE_AND_JOIN_TABLE, a person gone (→ XDC:1077-1113): the client drops it by <c>p.uid</c>.</summary>
    public static JsonArray PlayerLeft(long playerId) =>
        Extension(new JsonObject { ["cmd"] = Int(TableWire.SeatChange), ["t"] = Int(2), ["p"] = new JsonObject { ["uid"] = TableWire.Uid(playerId) } });

    /// <summary>
    /// UPDATE_BATCH_PLAYER_IN_ROOM with no one in it (GameController.ts:239-254): only <c>tTU</c>, everyone in the room — the count the
    /// client shows past its seats. The generation-B client has no 1105 (§11).
    /// </summary>
    public static JsonArray PeopleCounted(long people)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(people);
        return Extension(new JsonObject { ["cmd"] = Int(XocDiaSevenGatesWire.PeopleChanged), ["ps"] = new JsonArray(), ["tTU"] = Int(people) });
    }

    /// <summary>
    /// START_GAME (XDC:522-574): the client clears the chips, shakes the bowl 3.3 s and counts the bets down; <c>md5</c>, the round's,
    /// at a room that shows it — the client writes it into its MD5 box (XDC:568), a box only a 202's <c>md5</c> shows. Nothing else is
    /// read that is sent.
    /// </summary>
    public static JsonArray StartGame(string? md5 = null)
    {
        var payload = new JsonObject { ["cmd"] = Int(XocDiaSevenGatesWire.StartGame) };
        if (md5 is not null)
        {
            payload["md5"] = Md5(md5);
        }

        return Extension(payload);
    }

    /// <summary>
    /// SELF_BET taken (XDC:866-884): <c>eid</c> the gate, <c>b</c> the chip just put down — added to the player's own on the gate —,
    /// <c>m</c> its gold after it, <c>teb</c> 0: the next 901 tells the gates' totals (§6.1).
    /// </summary>
    public static JsonArray SelfBet(int gate, long added, long gold) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(XocDiaSevenGatesWire.SelfBet),
            ["eid"] = Int(Gate(gate)),
            ["b"] = Int(Amount(added)),
            ["m"] = Int(Gold(gold)),
            ["teb"] = Int(0),
        });

    /// <summary>
    /// REBET taken — "đặt lại" or "đặt x2", one bet on several gates (XDC:1003-1018): <c>m</c> the player's gold after it, and for each
    /// gate <c>{eid, b, teb}</c>, <c>b</c> what was added there, <c>teb</c> 0 — the client takes each as a SELF_BET (§6.2).
    /// </summary>
    public static JsonArray Rebet(long gold, IReadOnlyList<XocDiaSevenGatesStake> added)
    {
        ArgumentNullException.ThrowIfNull(added);
        if (added.Count == 0)
        {
            throw new ArgumentException("A rebet taken adds to a gate at least.", nameof(added));
        }

        var gates = new JsonArray();
        foreach (var stake in added)
        {
            gates.Add(new JsonObject { ["eid"] = Int(Gate(stake.Gate)), ["b"] = Int(Amount(stake.Amount)), ["teb"] = Int(0) });
        }

        return Extension(new JsonObject { ["cmd"] = Int(XocDiaSevenGatesWire.Rebet), ["m"] = Int(Gold(gold)), ["ets"] = gates });
    }

    /// <summary>
    /// OTHERS_BET (XDC:1030-1076; §7): <c>ets</c> the seven gates' totals — the client flies an anonymous chip for a total's rise it
    /// has no chip for, so no crowd row is needed —; <c>ps</c> the bettors told (<see cref="XocDiaSevenGatesBettor"/>), by uid, with
    /// their gold — no <c>dn</c>, which the client does not read —; <c>tTU</c> everyone in the room.
    /// </summary>
    public static JsonArray OthersBet(IReadOnlyList<long> gateTotals, IReadOnlyList<XocDiaSevenGatesBettor> bettors, long people)
    {
        ArgumentNullException.ThrowIfNull(bettors);
        ArgumentOutOfRangeException.ThrowIfNegative(people);
        var players = new JsonArray();
        foreach (var bettor in bettors)
        {
            if (bettor.Totals.Count == 0)
            {
                throw new ArgumentException("A bettor told holds something on a gate it bet on.", nameof(bettors));
            }

            players.Add(new JsonObject { ["uid"] = TableWire.Uid(bettor.PlayerId), ["m"] = Int(Gold(bettor.Gold)), ["b"] = Stakes(bettor.Totals) });
        }

        return Extension(new JsonObject
        {
            ["cmd"] = Int(XocDiaSevenGatesWire.OthersBet),
            ["ets"] = GateTotals(gateTotals),
            ["ps"] = players,
            ["tTU"] = Int(people),
        });
    }

    /// <summary>
    /// FINISH_GAME, the result and the payment in one (XDC:575-667; §8):
    /// <list type="bullet">
    /// <item><c>rt</c> the white coins, 0 to 4.</item>
    /// <item><c>ps</c> — 🔴 always, the client reads its length unchecked — each player paid, found by 🔴 <c>uid</c>: its gold after the
    ///   settlement and <c>wm</c>, what the round gave it back, its stake included.</item>
    /// <item><c>ew</c> — always — every gate <c>rt</c> wins, bet on or not: the chips on a gate not listed fly to the house.</item>
    /// <item><c>rsmd5</c> what hashes to the round's MD5 — the coins and the key —, at a room that shows it (XDC:1231-1233; §4.1).</item>
    /// <item>At the room that shows a jackpot (<paramref name="slot"/>; XDC:641-662): <c>jSRs</c> the mini slot's four cells — 🔴 always there:
    ///   without them the client draws its own, past its five frames —, <c>jPRId</c> the gate a pop lit, or −1 (the reels stop, 3 s), and
    ///   <c>iJP</c> with a pop; each payee's share of it as its <c>jpa</c>, added to what the client shows it won (XDC:627-637).</item>
    /// </list>
    /// No <c>wns</c>, no 908.
    /// </summary>
    public static JsonArray FinishGame(
        int whiteCount, IReadOnlyList<XocDiaSevenGatesPayee> payees, IReadOnlyList<int> winningGates, string? reveal = null, XocDiaSevenGatesSlotShown? slot = null)
    {
        ArgumentNullException.ThrowIfNull(payees);
        ArgumentNullException.ThrowIfNull(winningGates);

        var paid = new JsonArray();
        foreach (var payee in payees)
        {
            var row = new JsonObject
            {
                ["uid"] = TableWire.Uid(payee.PlayerId),
                ["m"] = Int(Gold(payee.Gold)),
                ["wm"] = Int(Amount(payee.Returned, allowZero: true)),
            };
            if (payee.JackpotWon != 0)
            {
                if (slot?.PoppedGate is null)
                {
                    throw new ArgumentException("A share of a jackpot only in a round that popped it.", nameof(payees));
                }

                row["jpa"] = Int(Amount(payee.JackpotWon));
            }

            paid.Add(row);
        }

        var gates = new JsonArray();
        foreach (var gate in winningGates)
        {
            gates.Add(new JsonObject { ["eid"] = Int(Gate(gate)) });
        }

        var payload = new JsonObject
        {
            ["cmd"] = Int(XocDiaSevenGatesWire.FinishGame),
            ["rt"] = Int(WhiteCount(whiteCount)),
            ["ps"] = paid,
            ["ew"] = gates,
        };
        if (reveal is not null)
        {
            payload["rsmd5"] = Reveal(reveal);
        }

        if (slot is not null)
        {
            payload["jSRs"] = Cells(slot.Cells);
            payload["jPRId"] = Int(slot.PoppedGate is { } popped ? PopGate(popped) : -1);
            if (slot.PoppedGate is not null)
            {
                payload["iJP"] = true;
            }
        }

        return Extension(payload);
    }

    /// <summary>
    /// JACKPOT_UPDATED (XDC:220-230): <c>jpa</c> the meter. Told right after a round's 907 at the room that shows a jackpot: the client,
    /// in its finish, keeps it until the pop is played (XDC:222-223, :1751-1762).
    /// </summary>
    public static JsonArray JackpotUpdated(long pot) =>
        Extension(new JsonObject { ["cmd"] = Int(XocDiaSevenGatesWire.JackpotUpdated), ["jpa"] = Int(Amount(pot, allowZero: true)) });

    /// <summary>
    /// FETCH_JACKPOT_HISTORY answered (XDC:232-233 → PopupBauCuaLSHu.initXocDia, TableCellLSHXocDia.ts:33-75): <c>jpl</c> the pops, newest first,
    /// an array always — each with <c>jpName</c> its round as "#gn", <c>eid</c> the gate popped (the popup counts each gate's share of them,
    /// PopupBauCuaLSHu.ts:51-65), <c>jpa</c> the amount, <c>tfeg</c> its local time (🔴 read without a check), <c>ps</c> its shares
    /// (<c>dn</c>, <c>jpa</c>; the client sorts them).
    /// </summary>
    public static JsonArray JackpotHistory(IReadOnlyList<XocDiaSevenGatesPop> pops)
    {
        ArgumentNullException.ThrowIfNull(pops);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pops.Count, XocDiaSevenGatesWire.PopsShown);
        var list = new JsonArray();
        foreach (var pop in pops)
        {
            ArgumentNullException.ThrowIfNull(pop.Shares);
            var shares = new JsonArray();
            foreach (var share in pop.Shares)
            {
                ArgumentNullException.ThrowIfNull(share.DisplayName);
                shares.Add(new JsonObject { ["dn"] = share.DisplayName, ["jpa"] = Int(Amount(share.Won, allowZero: true)) });
            }

            list.Add(new JsonObject
            {
                ["jpName"] = "#" + pop.Gn.ToString(CultureInfo.InvariantCulture),
                ["eid"] = Int(PopGate(pop.Gate)),
                ["jpa"] = Int(Amount(pop.Amount, allowZero: true)),
                ["tfeg"] = pop.LocalTime.ToString(XocDiaSevenGatesWire.PopTimeFormat, CultureInfo.InvariantCulture),
                ["ps"] = shares,
            });
        }

        return Extension(new JsonObject { ["cmd"] = Int(XocDiaSevenGatesWire.JackpotHistory), ["jpl"] = list });
    }

    /// <summary>
    /// GET_LIST_PLAYER answered (XDC:217-219; PUM:161-197): a page of the room's people — <c>{uid, dn, m, a}</c> each — and <c>tC</c>,
    /// how many there are in all. 🔴 Both always: the open popup drops a frame without either. An empty page ends the list.
    /// </summary>
    public static JsonArray Players(IReadOnlyList<XocDiaSevenGatesPerson> page, long total)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentOutOfRangeException.ThrowIfNegative(total);
        var rows = new JsonArray();
        foreach (var person in page)
        {
            rows.Add(Person(person));
        }

        return Extension(new JsonObject { ["cmd"] = Int(XocDiaSevenGatesWire.PlayerList), ["ps"] = rows, ["tC"] = Int(total) });
    }

    /// <summary>
    /// BANK_CANT_START_GAME (XRH:43-45, :51-53): the client shows "Bàn Chơi Với Mức Cược {b} Đang Bảo Trì…" with the 202's <c>b</c>
    /// and leaves on OK — the game closed (§10). Sunwin's 7 <c>{message, t:3}</c> is a mail notice on this client.
    /// </summary>
    public static JsonArray TableClosed() => Extension(new JsonObject { ["cmd"] = Int(XocDiaSevenGatesWire.TableClosed) });

    /// <summary>
    /// INGAME_USER_CHAT told: the generation-B card tables' frame — <c>uid</c> the writer, <c>mgs</c> its line, <c>dn</c> the name the
    /// client writes it under in the chat log (GameController.ts processIngameUserChat; empty when the name could not be read, which the
    /// client shows as a line with no name).
    /// </summary>
    public static JsonArray Chat(long writerId, string line, string displayName) => TableFrames.Chat(writerId, line, displayName, TableWireKind.GenerationB);

    /// <summary>ERROR_MESSAGE: the card tables' frame — the client toasts <c>mgs</c>, never without it.</summary>
    public static JsonArray Error(string message) => TableFrames.Error(message);

    private static JsonArray Extension(JsonObject payload) => [Int(TableWire.ExtensionResponse), payload];

    private static JsonObject Person(XocDiaSevenGatesPerson person)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(person.DisplayName);
        ArgumentNullException.ThrowIfNull(person.AvatarUrl);
        return new JsonObject
        {
            ["uid"] = TableWire.Uid(person.PlayerId),
            ["dn"] = person.DisplayName,
            ["m"] = Int(Gold(person.Gold)),
            ["a"] = person.AvatarUrl,
        };
    }

    private static JsonArray GateTotals(IReadOnlyList<long> totals)
    {
        ArgumentNullException.ThrowIfNull(totals);
        if (totals.Count != XocDiaSevenGatesWire.Gates)
        {
            throw new ArgumentException("One total for each of the seven gates, by eid.", nameof(totals));
        }

        var list = new JsonArray();
        for (var gate = 0; gate < totals.Count; gate++)
        {
            list.Add(new JsonObject { ["eid"] = Int(gate), ["v"] = Int(Amount(totals[gate], allowZero: true)) });
        }

        return list;
    }

    private static JsonArray Stakes(IReadOnlyList<XocDiaSevenGatesStake> stakes)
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
        if (chips.Count == 0)
        {
            // An empty list the client fills with chips of its own (XDC:1116): a table names its own.
            throw new ArgumentException("A table offers its chips.", nameof(chips));
        }

        var list = new JsonArray();
        var below = 0L;
        foreach (var chip in chips)
        {
            if (chip <= below)
            {
                throw new ArgumentException("A table's chips rise, from above 0.", nameof(chips));
            }

            list.Add(Int(Amount(chip)));
            below = chip;
        }

        return list;
    }

    private static long Seats(long seats) =>
        seats == XocDiaSevenGatesWire.TableSeats
        || (seats >= XocDiaSevenGatesWire.HouseSeats(XocDiaSevenGatesHouse.Dragon) && seats <= XocDiaSevenGatesWire.HouseSeats(XocDiaSevenGatesHouse.Phoenix))
            ? seats
            : throw new ArgumentOutOfRangeException(nameof(seats), seats, "Mu is a table's 9 or a house room's 1001 to 1004.");

    // An MD5 as the family commits to it: 32 lowercase hex digits (Games.XocDia.Commitment.Md5Of).
    private static string Md5(string md5) =>
        md5.Length == 32 && md5.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'))
            ? md5
            : throw new ArgumentException("An MD5 is 32 lowercase hex digits.", nameof(md5));

    // What hashes to it: never empty — the client shows an empty one as no result (XDC:434, :1231).
    private static string Reveal(string reveal) =>
        !string.IsNullOrEmpty(reveal) ? reveal : throw new ArgumentException("A reveal is the coins and the key.", nameof(reveal));

    private static int Gate(int gate) =>
        gate is >= 0 and < XocDiaSevenGatesWire.Gates ? gate : throw new ArgumentOutOfRangeException(nameof(gate), gate, "A gate is 0 to 6.");

    // A gate a jackpot pops on: a bowl's own — 4 red, 3 red, 3 white, 4 white, two and two —, never Chẵn or Lẻ.
    private static int PopGate(int gate) =>
        gate is 0 or 1 or 3 or 4 or 6 ? gate : throw new ArgumentOutOfRangeException(nameof(gate), gate, "A jackpot pops on 0, 1, 3, 4 or 6.");

    // The mini slot's cells: four figures, 0 to 4 each (the five frames of each column).
    private static JsonArray Cells(IReadOnlyList<int> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (cells.Count != XocDiaSevenGatesWire.SlotCells)
        {
            throw new ArgumentException("The mini slot has four cells.", nameof(cells));
        }

        var list = new JsonArray();
        foreach (var cell in cells)
        {
            list.Add(Int(WhiteCount(cell)));
        }

        return list;
    }

    private static int WhiteCount(int whiteCount) =>
        whiteCount is >= 0 and <= 4 ? whiteCount : throw new ArgumentOutOfRangeException(nameof(whiteCount), whiteCount, "A result is 0 to 4 white coins.");

    private static long Gold(long gold) =>
        gold is >= 0 and <= MaxSafeInteger ? gold : throw new ArgumentOutOfRangeException(nameof(gold), gold, "Gold is 0 to 2^53 − 1.");

    private static long Amount(long amount, bool allowZero = false) =>
        (amount > 0 || (allowZero && amount == 0)) && amount <= MaxSafeInteger
            ? amount
            : throw new ArgumentOutOfRangeException(nameof(amount), amount, allowZero ? "An amount is 0 to 2^53 − 1." : "An amount is 1 to 2^53 − 1.");

    // The client is JavaScript: no amount past 2^53 − 1 (CLAUDE.md rule 13).
    private const long MaxSafeInteger = 9_007_199_254_740_991;

    // Integers always as long: the codec writes a long in its smallest MessagePack form and as a JSON number.
    private static JsonValue Int(long value) => JsonValue.Create(value);
}
