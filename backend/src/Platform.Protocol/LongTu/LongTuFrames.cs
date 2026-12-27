using System.Globalization;
using System.Text.Json.Nodes;

namespace Platform.Protocol.LongTu;

/// <summary>
/// Long Tu's frames, <c>[5,{cmd,…}]</c>, each spelled as the generation-B client reads it (docs/cong/go88/HOP-DONG-LONG-TU.md §6; LTC =
/// T595/LongTuController.ts, LTD = …/LongTuData.ts, LTS = …/LongTuStatisticDataProcessor.ts, LTPL = …/LongTuTotalPlayerList.ts, LTE =
/// …/LongTuEntryButton.ts — Hitclub's the same lines). Every name is written out — no naming policy: <c>gS</c>, <c>rmT</c>, <c>tFB</c>,
/// <c>tFD</c>, <c>tRmT</c>, <c>oC</c>, <c>bSC</c>, <c>rSC</c>, <c>cB</c>, <c>pBs</c>, <c>bSBId</c>, <c>rSBId</c>, <c>bSBOdd</c>,
/// <c>rSBOdd</c>, <c>bs</c>, <c>ps</c>, <c>tPs</c>, <c>tTU</c>, <c>wS</c>, <c>bSS</c>, <c>rSS</c>, <c>ews</c>, <c>htr</c>, <c>cH</c>,
/// <c>tfS</c> are case-exact. <c>sid</c>, <c>eid</c>, <c>gS</c>, the times and the money are numbers; <c>uid</c> is a string; an odds is a
/// decimal of at most two places, which the client prints straight through (LTE:66).
/// <para>
/// 🔴 A frame of a round still in play carries the cards TURNED OVER and nothing else: the fourth card of a side, the result, the round's
/// string and the key go out in 15006 and in the snapshot of a settled round, never before (contract §7).
/// </para>
/// </summary>
public static class LongTuFrames
{
    /// <summary>The avatars the client's atlas holds: Avatar0..Avatar59 (as Tam Hoa's and Bầu Cua Bonus's).</summary>
    public const int AtlasAvatars = 60;

    /// <summary>
    /// 15000, the table as it stands for one zone (§6.1; LTC:291-368). Waiting (<see cref="LongTuPhase.Waiting"/>): no cards, no quotes,
    /// an empty <c>md5</c>. Betting (<see cref="LongTuPhase.Betting"/>): the cards turned over, the quotes of the turns gone by
    /// (<c>pBs</c>), the running turn's (<c>cB</c>) and the round's <c>md5</c>. Its result shown
    /// (<see cref="LongTuPhase.Result"/>): all four cards a side, all three turns in <c>pBs</c>, <c>rs</c>, and what the zone's player got.
    /// <c>p</c>, <c>bs</c>, <c>ps</c>, <c>tPs</c>, <c>tTU</c>, <c>htr</c> and <c>cH</c> always — the client reads them unchecked.
    /// </summary>
    public static JsonArray Snapshot(LongTuSnapshot table)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentOutOfRangeException.ThrowIfNegative(table.RemainingMilliseconds);
        ArgumentOutOfRangeException.ThrowIfNegative(table.TurnRemainingMilliseconds);
        var body = new JsonObject
        {
            ["cmd"] = Int(LongTuWire.Subscribe),
            ["sid"] = Int(table.Sid),
            ["gS"] = Int((long)table.Phase),
            ["rmT"] = Int(table.RemainingMilliseconds),
            ["tFB"] = Int(LongTuWire.BettingMilliseconds),
            ["tFD"] = Int(LongTuWire.DenyMilliseconds),
            ["tRmT"] = Int(table.TurnRemainingMilliseconds),
        };

        if (table.Phase != LongTuPhase.Waiting)
        {
            body["oC"] = Cards(table.Shown ?? throw new ArgumentException("A round in play shows its cards.", nameof(table)));
        }

        // The turns gone by, in their order: all three once the round is settled, the running turn's own never among them.
        var past = new JsonArray();
        foreach (var quote in table.Past)
        {
            past.Add(Quote(quote));
        }

        body["pBs"] = past;
        if (table.Phase == LongTuPhase.Betting)
        {
            body["cB"] = Quote(table.Running ?? throw new ArgumentException("A betting table quotes its turn.", nameof(table)));
            body["md5"] = table.Md5 ?? throw new ArgumentException("A betting table shows its round's hash.", nameof(table));
        }
        else if (table.Phase == LongTuPhase.Waiting)
        {
            // The client reads md5 unchecked and shows it beside "SHA256:" (LTC:364): an empty string between rounds.
            body["md5"] = string.Empty;
        }

        body["bs"] = Cells(table.Stakes, table.Own);
        body["ps"] = SeatBets(table.SeatBets);
        body["tPs"] = Seats(table.Seats);
        body["tTU"] = Int(table.AtTable);
        body["p"] = Own(table.Own, table.OwnResult);
        if (table.Phase == LongTuPhase.Result)
        {
            body["rs"] = ResultOf(table.Result ?? throw new ArgumentException("A table in its result phase shows the result.", nameof(table)));
        }

        var history = new JsonArray();
        foreach (var round in table.History)
        {
            history.Add(new JsonObject
            {
                ["sid"] = Int(round.Sid),
                ["wS"] = Int(round.Result),
                ["bSC"] = Scores(round.BlueScores),
                ["rSC"] = Scores(round.RedScores),
            });
        }

        body["htr"] = history;
        body["cH"] = ChatLines(table.Chat);
        return Frame(body);
    }

    /// <summary>
    /// 15002, to the bettor alone (§6.2; LTC:744-767): every cell with the player's own total on it after the bet (<c>b</c>) and the
    /// table's (<c>v</c>). The client takes the difference with what it holds to fly the chips, so these are running totals, not steps.
    /// </summary>
    public static JsonArray OwnBets(IReadOnlyList<long> own, IReadOnlyList<long> stakes) =>
        Frame(new JsonObject { ["cmd"] = Int(LongTuWire.Bet), ["bs"] = Cells(stakes, own) });

    /// <summary>
    /// 15005: a round opens, committed to <paramref name="md5"/> — the first card of each side is on the table and the first turn takes
    /// bets (§6.4; LTC:414-428).
    /// </summary>
    public static JsonArray Start(long sid, string md5, LongTuCards shown, LongTuQuote running)
    {
        ArgumentException.ThrowIfNullOrEmpty(md5);
        return Frame(new JsonObject
        {
            ["cmd"] = Int(LongTuWire.Start),
            ["sid"] = Int(sid),
            ["md5"] = md5,
            ["oC"] = Cards(shown),
            ["cB"] = Quote(running),
        });
    }

    /// <summary>15024: the next turn — one more card on each side, and the cells of the turn now taking bets (§6.4; LTC:531-536).</summary>
    public static JsonArray NextTurn(LongTuCards shown, LongTuQuote running) =>
        Frame(new JsonObject { ["cmd"] = Int(LongTuWire.NextTurn), ["oC"] = Cards(shown), ["cB"] = Quote(running) });

    /// <summary>
    /// 15007, the table's betting as it stands (§6.3; LTC:547-600): every cell's total, the players' bets by player — the receiver's own
    /// among them, which is how the client works out what is not its own (LTC:558-570) — and who is at the table.
    /// <para>
    /// 🔴 Its <c>bs</c> carries NO <c>b</c>. The client ADDS the <c>b</c> of a 15007 to what it already holds on the cell
    /// (<c>addCurrentBet</c>, GameLiveEntryButton:108-111), so a running total there would count a player's own stake again every second;
    /// a player learns its own totals from the 15002 it gets back (<c>setCurrentBet</c>-like, LTC:744-767) and from the table.
    /// </para>
    /// </summary>
    public static JsonArray UpdateBetting(
        IReadOnlyList<long> stakes, IReadOnlyList<LongTuSeatBets> seatBets, IReadOnlyList<LongTuSeat> seats, int atTable) =>
        Frame(new JsonObject
        {
            ["cmd"] = Int(LongTuWire.UpdateBetting),
            ["bs"] = Totals(stakes),
            ["ps"] = SeatBets(seatBets),
            ["tPs"] = Seats(seats),
            ["tTU"] = Int(atTable),
        });

    /// <summary>
    /// 15006, to one zone once the round is paid (§6.5; LTC:601-733): all four cards of each side — the client turns the fourth over
    /// itself —, who won with both totals and the round's string, and what the zone's player got back, stake included, with the cells that
    /// won. 🔴 Only ever built from a SETTLED round.
    /// </summary>
    public static JsonArray End(long sid, LongTuCards shown, LongTuResult result, LongTuOwnResult own)
    {
        ArgumentNullException.ThrowIfNull(own);
        return Frame(new JsonObject
        {
            ["cmd"] = Int(LongTuWire.End),
            ["sid"] = Int(sid),
            ["oC"] = Cards(shown),
            ["rs"] = ResultOf(result),
            ["p"] = new JsonObject { ["wm"] = Int(own.Returned), ["ews"] = Winning(own.WinningCells) },
        });
    }

    /// <summary>15022: the table waits, <paramref name="untilMilliseconds"/> until the next round opens (§6.4; LTC:781-790).</summary>
    public static JsonArray Waiting(long untilMilliseconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(untilMilliseconds);
        return Frame(new JsonObject { ["cmd"] = Int(LongTuWire.Waiting), ["tfS"] = Int(untilMilliseconds) });
    }

    /// <summary>15020: who is at the table now (§6.8; LTC:285-290).</summary>
    public static JsonArray Seats(IReadOnlyList<LongTuSeat> seats, int atTable) =>
        Frame(new JsonObject { ["cmd"] = Int(LongTuWire.Seats), ["tPs"] = Seats(seats), ["tTU"] = Int(atTable) });

    /// <summary>15021: the client shows <paramref name="message"/> and goes back to the lobby (§6.8; LTC:791-795).</summary>
    public static JsonArray Kick(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return Frame(new JsonObject { ["cmd"] = Int(LongTuWire.Kick), ["msg"] = message });
    }

    /// <summary>
    /// 15016, the players at the table, to the asker alone and the asker among them (§6.7; LTC:389-401, LTPL): the client says "nobody is
    /// here" when the list holds one or none, so it always carries the asker.
    /// </summary>
    public static JsonArray Players(IReadOnlyList<LongTuSeat> players)
    {
        ArgumentNullException.ThrowIfNull(players);
        var ps = new JsonArray();
        foreach (var player in players)
        {
            ps.Add(new JsonObject { ["dn"] = player.DisplayName, ["m"] = Int(player.Gold), ["a"] = Avatar(player.AvatarId) });
        }

        return Frame(new JsonObject { ["cmd"] = Int(LongTuWire.Players), ["ps"] = ps });
    }

    /// <summary>15008, a line of the table's chat, told to everyone listening — its writer too (§6.6; LTC:369-385).</summary>
    public static JsonArray Chat(LongTuChatShown line) => Frame(ChatLine(line));

    /// <summary>The error frame, <c>[5,{cmd:1, mgs}]</c>: the minigame socket's popup (§6.9).</summary>
    public static JsonArray Error(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return Frame(new JsonObject { ["cmd"] = Int(LongTuWire.Error), ["mgs"] = message });
    }

    /// <summary>"Avatar{n−1}" of avatar id n (1..<see cref="AtlasAvatars"/>), the frame name of the client's atlas; else "Avatar0".</summary>
    public static string Avatar(int avatarId) =>
        "Avatar" + (avatarId is >= 1 and <= AtlasAvatars ? avatarId - 1 : 0).ToString(CultureInfo.InvariantCulture);

    /// <summary><c>oC</c>: the cards each side has turned over, in the order they were turned (<c>bSC</c>, <c>rSC</c>; LTC:440-470).</summary>
    private static JsonObject Cards(LongTuCards shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return new JsonObject { ["bSC"] = Codes(shown.Blue), ["rSC"] = Codes(shown.Red) };
    }

    private static JsonArray Codes(IReadOnlyList<int> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        var list = new JsonArray();
        foreach (var card in cards)
        {
            if (card is < 0 or > 51)
            {
                throw new ArgumentOutOfRangeException(nameof(cards), card, "A card code is 0 to 51.");
            }

            list.Add(Int(card));
        }

        return list;
    }

    /// <summary>
    /// A turn's two cells: each its <c>eid</c> and its odds, or −1 and 0 when the round takes nothing on it (contract §2). Public because
    /// the bet history's <c>bDs</c> carries the very same object, with its turn beside it (contract §10).
    /// </summary>
    public static JsonObject Quote(LongTuQuote quote)
    {
        ArgumentNullException.ThrowIfNull(quote);
        return new JsonObject
        {
            ["bSBId"] = Int(Eid(quote.Turn, LongTuWire.Blue, quote.BlueHundredths)),
            ["rSBId"] = Int(Eid(quote.Turn, LongTuWire.Red, quote.RedHundredths)),
            ["bSBOdd"] = Odds(quote.BlueHundredths),
            ["rSBOdd"] = Odds(quote.RedHundredths),
        };
    }

    private static int Eid(int turn, int side, int oddsHundredths) =>
        oddsHundredths > 0 ? LongTuWire.EidOf(turn, side) : LongTuWire.ClosedEid;

    /// <summary>
    /// An odds as the client prints it: <c>toString()</c> of a number (LTE:66), so hundredths as a decimal of at most two places — a
    /// JavaScript number, the nearest double to the exact hundredths (as Tam Hoa's <c>od</c>). 0 on a closed cell.
    /// </summary>
    private static JsonValue Odds(int hundredths)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(hundredths);
        return JsonValue.Create((double)((decimal)hundredths / 100));
    }

    /// <summary><c>bs</c> of a 15007: each of the six cells with the table's stake on it alone, no <c>b</c> (LTC:580-588).</summary>
    private static JsonArray Totals(IReadOnlyList<long> stakes)
    {
        var bs = new JsonArray();
        for (var turn = 0; turn < LongTuWire.Turns; turn++)
        {
            foreach (var side in new[] { LongTuWire.Blue, LongTuWire.Red })
            {
                bs.Add(new JsonObject
                {
                    ["eid"] = Int(LongTuWire.EidOf(turn, side)),
                    ["v"] = Int(At(stakes, CellAt(turn, side), nameof(stakes))),
                });
            }
        }

        return bs;
    }

    /// <summary><c>bs</c>: each of the six cells with the table's stake on it and the receiver's own (LTC:316-344).</summary>
    private static JsonArray Cells(IReadOnlyList<long> stakes, IReadOnlyList<long> own)
    {
        var bs = new JsonArray();
        for (var turn = 0; turn < LongTuWire.Turns; turn++)
        {
            foreach (var side in new[] { LongTuWire.Blue, LongTuWire.Red })
            {
                var cell = CellAt(turn, side);
                bs.Add(new JsonObject
                {
                    ["eid"] = Int(LongTuWire.EidOf(turn, side)),
                    ["v"] = Int(At(stakes, cell, nameof(stakes))),
                    ["b"] = Int(At(own, cell, nameof(own))),
                });
            }
        }

        return bs;
    }

    /// <summary><c>p</c>: the receiver's own stakes this round, and what the round gave back once it is settled (LTC:350-362).</summary>
    private static JsonObject Own(IReadOnlyList<long> own, LongTuOwnResult? result)
    {
        var b = new JsonArray();
        for (var turn = 0; turn < LongTuWire.Turns; turn++)
        {
            foreach (var side in new[] { LongTuWire.Blue, LongTuWire.Red })
            {
                b.Add(new JsonObject
                {
                    ["eid"] = Int(LongTuWire.EidOf(turn, side)),
                    ["v"] = Int(At(own, CellAt(turn, side), nameof(own))),
                });
            }
        }

        var got = result ?? LongTuOwnResult.Nothing;
        return new JsonObject { ["b"] = b, ["wm"] = Int(got.Returned), ["ews"] = Winning(got.WinningCells) };
    }

    /// <summary><c>ews</c>: the cells that won — the three of the winning side —, empty on a draw (LTEC:47).</summary>
    private static JsonArray Winning(IReadOnlyList<int> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var list = new JsonArray();
        foreach (var eid in cells)
        {
            list.Add(Int(eid));
        }

        return list;
    }

    /// <summary><c>rs</c>: who won, both totals and the round's string (§6.5).</summary>
    private static JsonObject ResultOf(LongTuResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return new JsonObject
        {
            ["wS"] = Int(result.Result),
            ["bSS"] = Int(result.BlueScore),
            ["rSS"] = Int(result.RedScore),
            ["t"] = result.Text,
        };
    }

    /// <summary><c>ps</c>: what each seated player has on the cells (LTC:316-344).</summary>
    private static JsonArray SeatBets(IReadOnlyList<LongTuSeatBets> seatBets)
    {
        ArgumentNullException.ThrowIfNull(seatBets);
        var ps = new JsonArray();
        foreach (var seat in seatBets)
        {
            var b = new JsonArray();
            foreach (var stake in seat.Bets)
            {
                b.Add(new JsonObject { ["eid"] = Int(stake.Eid), ["v"] = Int(stake.Amount) });
            }

            ps.Add(new JsonObject { ["uid"] = Uid(seat.PlayerId), ["b"] = b });
        }

        return ps;
    }

    /// <summary><c>tPs</c>: who is at the table (<c>GbTablePlayerJoinRoomManager</c>).</summary>
    private static JsonArray Seats(IReadOnlyList<LongTuSeat> seats)
    {
        ArgumentNullException.ThrowIfNull(seats);
        var list = new JsonArray();
        foreach (var seat in seats)
        {
            list.Add(new JsonObject
            {
                ["uid"] = Uid(seat.PlayerId),
                ["dn"] = seat.DisplayName,
                ["m"] = Int(seat.Gold),
                ["a"] = Avatar(seat.AvatarId),
            });
        }

        return list;
    }

    /// <summary>A side's four cards as the road draws them: their scores (LTS:24-44).</summary>
    private static JsonArray Scores(IReadOnlyList<int> scores)
    {
        ArgumentNullException.ThrowIfNull(scores);
        var list = new JsonArray();
        foreach (var score in scores)
        {
            list.Add(Int(score));
        }

        return list;
    }

    private static JsonArray ChatLines(IReadOnlyList<LongTuChatShown> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var list = new JsonArray();
        foreach (var line in lines)
        {
            list.Add(ChatLine(line));
        }

        return list;
    }

    /// <summary>
    /// A chat line as LTC:369-385 reads it: <c>c</c> 0 a player's line, with <c>fu</c> its name — the client colours its own by comparing
    /// the name — and anything else a line of the house, shown red with no name.
    /// </summary>
    private static JsonObject ChatLine(LongTuChatShown line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return new JsonObject
        {
            ["cmd"] = Int(LongTuWire.Chat),
            ["c"] = Int(line.FromTheHouse ? 1 : 0),
            ["uid"] = Uid(line.PlayerId),
            ["fu"] = line.DisplayName,
            ["mgs"] = line.Text,
        };
    }

    private static int CellAt(int turn, int side) => (turn * 2) + (side == LongTuWire.Blue ? 0 : 1);

    private static long At(IReadOnlyList<long> byCell, int cell, string name)
    {
        ArgumentNullException.ThrowIfNull(byCell, name);
        return byCell.Count == LongTuWire.Turns * 2
            ? byCell[cell]
            : throw new ArgumentException("One amount for each of the six cells, turn 0 blue first.", name);
    }

    private static string Uid(long playerId) => playerId.ToString(CultureInfo.InvariantCulture);

    private static JsonArray Frame(JsonObject body) => [Int(5), body];

    private static JsonValue Int(long value) => JsonValue.Create(value);
}

/// <summary>
/// <c>gS</c> (LTD:5-10): waiting for the next round, betting, or the result shown. <c>STOPPED</c> (4) is the client's own and we never
/// send it (contract §4).
/// </summary>
public enum LongTuPhase
{
    Waiting = 1,
    Betting = 2,
    Result = 3,
}

/// <summary>The cards each side has turned over, in the order they were turned: card codes 0..51 (<c>oC</c>).</summary>
public sealed record LongTuCards(IReadOnlyList<int> Blue, IReadOnlyList<int> Red);

/// <summary>One turn's two cells as the client prices them: its turn (0..2) and each side's odds in hundredths, 0 for a closed cell.</summary>
public sealed record LongTuQuote(int Turn, int BlueHundredths, int RedHundredths);

/// <summary>A paid round of the table's road (<c>htr</c>): its number, who won, and each side's four cards as SCORES (LTS:24-44).</summary>
public sealed record LongTuPast(long Sid, int Result, IReadOnlyList<int> BlueScores, IReadOnlyList<int> RedScores);

/// <summary>A chat line as the table shows it: a player's, or the house's (shown red, LTC:369-385).</summary>
public sealed record LongTuChatShown(long PlayerId, string DisplayName, string Text, bool FromTheHouse = false);

/// <summary>A player at the table: its name, its gold and its avatar id.</summary>
public sealed record LongTuSeat(long PlayerId, string DisplayName, long Gold, int AvatarId);

/// <summary>One stake of a seated player, by the cell's <c>eid</c>.</summary>
public readonly record struct LongTuCellStake(int Eid, long Amount);

/// <summary>What a seated player holds on the cells this round (<c>ps</c>).</summary>
public sealed record LongTuSeatBets(long PlayerId, IReadOnlyList<LongTuCellStake> Bets);

/// <summary>
/// A settled round's result, the same for every zone (<c>rs</c>).
/// </summary>
/// <param name="Result">Who won: 1 blue, 2 red, 3 a draw (<c>wS</c>).</param>
/// <param name="BlueScore">Blue's four cards together (<c>bSS</c>).</param>
/// <param name="RedScore">Red's (<c>rSS</c>).</param>
/// <param name="Text">The round's string, <c>#sid{blue|red}key</c> (<c>t</c>; contract §7).</param>
public sealed record LongTuResult(int Result, int BlueScore, int RedScore, string Text);

/// <summary>What one zone's player got back from a settled round, stake included (<c>p.wm</c>), and the cells that won (<c>p.ews</c>).</summary>
public sealed record LongTuOwnResult(long Returned, IReadOnlyList<int> WinningCells)
{
    /// <summary>A player with nothing to show: <c>{wm: 0, ews: []}</c>.</summary>
    public static LongTuOwnResult Nothing { get; } = new(0, []);
}

/// <param name="Sid">The round's number.</param>
/// <param name="Phase">What the client shows (<c>gS</c>).</param>
/// <param name="RemainingMilliseconds">
/// <c>rmT</c>: until betting closes while betting, until the round ends while its result shows, until the next round opens while waiting.
/// </param>
/// <param name="TurnRemainingMilliseconds"><c>tRmT</c>: what is left of the running turn; 0 but while betting.</param>
/// <param name="Md5">The round's hash while betting; null in the other phases, where an empty string goes out.</param>
/// <param name="Shown">The cards turned over; null while waiting.</param>
/// <param name="Past">The quotes of the turns gone by, in their order; all three once the round is settled.</param>
/// <param name="Running">The running turn's quotes; null but while betting.</param>
/// <param name="Stakes">The table's stake on each of the six cells, turn 0 blue first.</param>
/// <param name="Own">The zone's player's stakes on each of the six cells.</param>
/// <param name="SeatBets">What the seated players hold on the cells.</param>
/// <param name="Seats">Who is at the table.</param>
/// <param name="AtTable">How many are at the table (<c>tTU</c>); the client shows one less.</param>
/// <param name="OwnResult">What the zone's player got back, in the result phase.</param>
/// <param name="Result">The settled round, in the result phase only.</param>
/// <param name="History">The paid rounds shown, oldest first; empty before the first.</param>
/// <param name="Chat">The table's last lines.</param>
public sealed record LongTuSnapshot(
    long Sid,
    LongTuPhase Phase,
    long RemainingMilliseconds,
    long TurnRemainingMilliseconds,
    string? Md5,
    LongTuCards? Shown,
    IReadOnlyList<LongTuQuote> Past,
    LongTuQuote? Running,
    IReadOnlyList<long> Stakes,
    IReadOnlyList<long> Own,
    IReadOnlyList<LongTuSeatBets> SeatBets,
    IReadOnlyList<LongTuSeat> Seats,
    int AtTable,
    LongTuOwnResult? OwnResult,
    LongTuResult? Result,
    IReadOnlyList<LongTuPast> History,
    IReadOnlyList<LongTuChatShown> Chat);
