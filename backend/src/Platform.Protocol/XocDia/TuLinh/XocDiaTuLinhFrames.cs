using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Protocol.Dual;
using Platform.Protocol.Jackpot;

namespace Platform.Protocol.XocDia.TuLinh;

/// <summary>A room on the table list: its plugin, how many are in it, and its jackpot (read in Hoàng Kim Long only).</summary>
public readonly record struct XocDiaTuLinhTableItem(string Plugin, long Users, long Jackpot);

/// <summary>One chip: an amount on a gate (eid).</summary>
public readonly record struct XocDiaTuLinhChip(int Eid, long Amount);

/// <summary>
/// A player as a room's snapshot lists them (202 <c>ps</c>): <c>uid</c> and <c>dn</c> as the lobby gave them to the client —
/// it finds itself by both (GV:1739, 2193) — its money, its avatar URL, and while a round plays its chips in it.
/// </summary>
public sealed record XocDiaTuLinhShownPlayer(string Uid, string DisplayName, long Money, string Avatar, IReadOnlyList<XocDiaTuLinhChip> Chips);

/// <summary>A bettor's new chips (901 <c>ps</c>), with its money after them.</summary>
public sealed record XocDiaTuLinhBettor(string Uid, string DisplayName, long Money, IReadOnlyList<XocDiaTuLinhChip> Chips);

/// <summary>A player's line of 908 <c>ps</c>: found by its display name (GV:1669-1670), its money now, what it won.</summary>
public readonly record struct XocDiaTuLinhPayout(string DisplayName, long Money, long Won);

/// <summary>A winning gate and the players paid on it, by uid (908 <c>ew</c>; ChipEntry pays by uid, BetEntry.ts:371).</summary>
public sealed record XocDiaTuLinhGateWinners(int Eid, IReadOnlyList<string> Uids);

/// <summary>
/// One row of a player's bet history (1954, GV:871-944): the round's number, when it opened, the stake on each gate, the net
/// won (negative for a loss, 0 when refunded or in play), and the result (white coins) — only once the round is settled.
/// </summary>
public sealed record XocDiaTuLinhHistoryItem(long Session, long OpenedAtMilliseconds, IReadOnlyList<XocDiaTuLinhChip> Gates, long Won, bool Refunded, bool InPlay, int? Result);

/// <summary>A room's snapshot (202), as one socket is told it when it joins or has fallen behind.</summary>
/// <param name="GateTotals">One per gate the room shows — six, or seven with Sấp Đôi: the client takes seven for its Sấp Đôi layout (GV:703).</param>
/// <param name="Md5">The round's commitment while its result is hidden (title "MD5"); null in a room that shows none.</param>
/// <param name="Reveal">Once the plate is open: what was hashed (<c>keyR|key</c>) and its title (<c>keyR</c>).</param>
/// <param name="Playing">Betting is open: the client counts <see cref="RemainingMilliseconds"/> down and takes bets.</param>
/// <param name="History">The room's results (rt), oldest first: the trend (GV:1700-1706); its last is "the last result".</param>
/// <param name="HiddenUsers">The room's people not in <see cref="Players"/> (<c>ruc</c>).</param>
/// <param name="Dice">
/// Hoàng Kim Long's slot machine as it last stopped — its four faces — told while no round takes bets (the client stops the
/// slots on them without their effects, GV:795-811); null elsewhere, and while one does (the slots spin, GV:1814-1824).
/// </param>
public sealed record XocDiaTuLinhTableInfo(
    IReadOnlyList<long> GateTotals,
    string? Md5,
    (string Hashed, string Title)? Reveal,
    bool Playing,
    long RemainingMilliseconds,
    IReadOnlyList<int> History,
    IReadOnlyList<XocDiaTuLinhShownPlayer> Players,
    long HiddenUsers,
    IReadOnlyList<int>? Dice = null);

/// <summary>A name a popped jackpot was shared to, as the jackpot's history shows it (XocDiaTuLinhJackpotHistoryView.ts:115-127).</summary>
public sealed record XocDiaTuLinhJackpotWinner(string DisplayName, long BetAmount, long Won);

/// <summary>
/// One pop of the jackpot in its history (1963): what popped, when (milliseconds since the epoch — the client's
/// <c>new Date(timestamp)</c>), the slot machine's four faces, and the names it was shared to, the largest share first.
/// </summary>
public sealed record XocDiaTuLinhJackpotItem(long Amount, long TimestampMilliseconds, IReadOnlyList<int> Results, IReadOnlyList<XocDiaTuLinhJackpotWinner> Winners);

/// <summary>
/// Xóc Đĩa Tứ Linh's frames (docs/HOP-DONG-XOC-DIA.md §5), each <c>[5, {cmd, …, gid: 14}]</c> through
/// <see cref="DualFrames.Extension"/> — the one place a Dual frame's gid is written. Every field the client reads is here
/// and nothing it does not read; a field it requires is never left out (§5.0). Client sources: GV =
/// xocdiatulinh/_restored_scripts/r001/XocDiaTuLinhGameView.ts, MD5 = …/XocDiaTuLinhMd5Loader.ts.
/// </summary>
public static class XocDiaTuLinhFrames
{
    /// <summary>
    /// 1950 to the table list: the four rooms (TableListViewTuLinh.ts:148-176). Told apart from a room's answer by
    /// <c>plugins</c> alone (GV:530); every room present, each with its count (<c>rmC</c>.toString(), TableItemViewTuLinh.ts:64).
    /// </summary>
    public static JsonArray TableList(IReadOnlyList<XocDiaTuLinhTableItem> rooms)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        var plugins = new JsonArray();
        foreach (var room in rooms)
        {
            plugins.Add(new JsonObject { ["pN"] = room.Plugin, ["rmC"] = Int(room.Users), ["jA"] = Int(room.Jackpot) });
        }

        return Frame(new JsonObject { ["cmd"] = Int(DualWire.Subscribe), ["plugins"] = plugins });
    }

    /// <summary>1950 to a room: the client leaves the table list for the room (GV:538-550). No <c>plugins</c> — with it, it is a table list.</summary>
    public static JsonArray Joined() => Frame(new JsonObject { ["cmd"] = Int(DualWire.Subscribe) });

    /// <summary>
    /// 100, the player as the lobby's USER_INFO tells it (ServerFrames.UserInfo: <c>As</c> its two balances, <c>id</c>, <c>dn</c>,
    /// <c>uid</c> its id as text, <c>ph</c>, <c>a</c> its avatar, <c>vba</c>), told after the table list: the only thing that has
    /// Tứ Linh's table list show the player's name, money and avatar (GV:629-655, TableListViewTuLinh.ts:98-107). 🔴 Never
    /// <c>lr</c> nor <c>lg</c>: either closes the game (GV:630-632) — and DualSocket hands the frame to every Dual game open
    /// (DualSocket.ts:107; Bầu Cua's sets the same name, money and avatar from it, BauCuaController.ts:839-856). <c>ph</c> is the same
    /// masked number as the lobby's cmd 100 (<paramref name="ph"/>, already masked by the caller; "" for none).
    /// </summary>
    public static JsonArray UserInfo(long playerId, string displayName, long gold, long safe, string avatar, string ph = "") =>
        Frame(new JsonObject
        {
            ["cmd"] = Int(XocDiaTuLinhWire.UserInfo),
            ["As"] = new JsonObject { ["gold"] = Int(gold), ["safe"] = Int(safe) },
            ["id"] = Int(playerId),
            ["dn"] = displayName,
            ["uid"] = playerId.ToString(CultureInfo.InvariantCulture),
            ["ph"] = ph,
            ["a"] = avatar,
            ["vba"] = Int(0),
        });

    /// <summary>202, the room as it stands (GV:701-823).</summary>
    public static JsonArray TableInfo(XocDiaTuLinhTableInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        var body = new JsonObject { ["cmd"] = Int(DualWire.JoinTableInfo), ["ets"] = Gates(info.GateTotals) };
        if (info.Reveal is { } reveal)
        {
            // Shown as the text after the first "|", under the title rs; copied as "rs|key" — what was hashed (MD5:62-83).
            body["rmd5"] = reveal.Hashed;
            body["rs"] = reveal.Title;
        }
        else if (info.Md5 is { } md5)
        {
            body["md5"] = md5;
        }

        body["gS"] = Int(info.Playing ? XocDiaTuLinhWire.Playing : XocDiaTuLinhWire.Waiting);
        body["rmT"] = Int(info.Playing ? info.RemainingMilliseconds : 0);
        body["gr"] = new JsonArray([.. info.History.Select(rt => (JsonNode)Int(rt))]);
        var players = new JsonArray();
        foreach (var player in info.Players)
        {
            players.Add(new JsonObject
            {
                ["uid"] = player.Uid,
                ["dn"] = player.DisplayName,
                ["m"] = Int(player.Money),
                ["a"] = player.Avatar,
                // Required while a round plays (GV:1873, outside any try); an empty array otherwise.
                ["b"] = Chips(player.Chips, "v"),
            });
        }

        body["ps"] = players;
        body["ruc"] = Int(info.HiddenUsers);
        body["coins"] = new JsonArray([.. XocDiaTuLinhWire.Chips.Select(chip => (JsonNode)Int(chip))]);
        if (info.Dice is { } dice)
        {
            body["dice"] = Dice(dice);
        }

        return Frame(body);
    }

    /// <summary>
    /// 900, the bettor's own chip taken (GV:952-966): the amount added and its money after it. <c>teb</c> 0: the client sets a
    /// gate's total only from a positive one (GV:2263-2265), and the next 901 tells the totals within half a second — never a
    /// total from before another host's bets.
    /// </summary>
    public static JsonArray SelfBet(int eid, long added, long money) =>
        Frame(new JsonObject { ["cmd"] = Int(XocDiaTuLinhWire.SelfBet), ["eid"] = Int(eid), ["b"] = Int(added), ["m"] = Int(money), ["teb"] = Int(0) });

    /// <summary>1953, a re-bet taken: its money after, and what it added on each gate (GV:1599-1611).</summary>
    public static JsonArray BetMulti(long money, IReadOnlyList<XocDiaTuLinhChip> added) =>
        Frame(new JsonObject { ["cmd"] = Int(DualWire.BetMulti), ["m"] = Int(money), ["bs"] = Chips(added, "b") });

    /// <summary>901: each bettor's new chips — one chip per element (GV:2350-2354) — and every gate's total.</summary>
    public static JsonArray OthersBet(IReadOnlyList<XocDiaTuLinhBettor> bettors, IReadOnlyList<long> gateTotals)
    {
        ArgumentNullException.ThrowIfNull(bettors);
        var players = new JsonArray();
        foreach (var bettor in bettors)
        {
            players.Add(new JsonObject
            {
                ["uid"] = bettor.Uid,
                ["dn"] = bettor.DisplayName,
                ["m"] = Int(bettor.Money),
                ["b"] = Chips(bettor.Chips, "v"),
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(XocDiaTuLinhWire.OthersBet), ["ps"] = players, ["ets"] = Gates(gateTotals) });
    }

    /// <summary>904: a round opens, with its commitment in a room that shows MD5 (shown 3 s later, GV:993-995).</summary>
    public static JsonArray StartGame(string? md5)
    {
        var body = new JsonObject { ["cmd"] = Int(XocDiaTuLinhWire.StartGame) };
        if (md5 is not null)
        {
            body["md5"] = md5;
        }

        return Frame(body);
    }

    /// <summary>
    /// 907 without <c>ps</c> (the client's openResult, GV:1023-1024): the result (rt, the white coins) and, in a room that
    /// shows MD5, what was hashed — the only frame that reveals it. <paramref name="dice"/>: in Hoàng Kim Long while its jackpot
    /// runs, the slot machine's four faces, which the client stops the slots on (GV:1640-1645); without them it stops the slots
    /// where they are.
    /// </summary>
    public static JsonArray FinishGame(int whiteCount, (string Hashed, string Title)? reveal, IReadOnlyList<int>? dice = null)
    {
        var body = new JsonObject { ["cmd"] = Int(XocDiaTuLinhWire.FinishGame), ["rt"] = Int(whiteCount) };
        if (reveal is { } shown)
        {
            body["rmd5"] = shown.Hashed;
            body["rs"] = shown.Title;
        }

        if (dice is not null)
        {
            body["dice"] = Dice(dice);
        }

        return Frame(body);
    }

    /// <summary>
    /// 207, the jackpot's amount (<see cref="JackpotFrames.MeterOf"/>): Hoàng Kim Long's counter (GV:599-602, 1548-1556) — told
    /// after each round's payout, and with the hidden users (the client never asks for it).
    /// </summary>
    public static JsonArray JackpotAmount(long amount) => Frame(JackpotFrames.MeterOf(amount));

    /// <summary>
    /// 206, the jackpot popped (<see cref="JackpotFrames.PopOf"/>; GV:591-598, 1557-1583): the pool after it (<c>ba</c>, its seed
    /// again) and each name's share by uid (<c>wns:[{uid, mX}]</c>) — told after the round's payout, which sets every seat's win
    /// before (GV:1676-1677): the share then shows as the seat's win. It moves no money.
    /// </summary>
    public static JsonArray JackpotPopped(long amount, IReadOnlyList<JackpotWinnerShown> winners) => Frame(JackpotFrames.PopOf(amount, winners));

    /// <summary>908: each player's money and win (by display name), and each winning gate's winners (by uid) — GV:1665-1695.</summary>
    public static JsonArray PayMoney(int whiteCount, IReadOnlyList<XocDiaTuLinhPayout> players, IReadOnlyList<XocDiaTuLinhGateWinners> winners)
    {
        ArgumentNullException.ThrowIfNull(players);
        ArgumentNullException.ThrowIfNull(winners);
        var paid = new JsonArray();
        foreach (var player in players)
        {
            paid.Add(new JsonObject { ["dn"] = player.DisplayName, ["m"] = Int(player.Money), ["wm"] = Int(player.Won) });
        }

        var gates = new JsonArray();
        foreach (var gate in winners)
        {
            gates.Add(new JsonObject { ["eid"] = Int(gate.Eid), ["wns"] = new JsonArray([.. gate.Uids.Select(uid => (JsonNode)uid)]) });
        }

        return Frame(new JsonObject { ["cmd"] = Int(XocDiaTuLinhWire.PayMoney), ["rt"] = Int(whiteCount), ["ps"] = paid, ["ew"] = gates });
    }

    /// <summary>
    /// 1954, a page of the player's history in the room: <c>st</c> 0 shows "waiting for the result" (GV:886-887), <c>gS</c> 2
    /// "(Đã Huỷ)" (XocDiaTuLinhBetHistoryItemView.ts:57-58), <c>rs</c> the result — never sent of a round not settled.
    /// </summary>
    public static JsonArray BetHistory(IReadOnlyList<XocDiaTuLinhHistoryItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var rows = new JsonArray();
        foreach (var item in items)
        {
            var row = new JsonObject
            {
                ["sid"] = Int(item.Session),
                ["et"] = Int(item.OpenedAtMilliseconds),
                ["bs"] = Chips(item.Gates, "v"),
                ["wm"] = Int(item.Won),
                ["gS"] = Int(item.Refunded ? 2 : 0),
                ["st"] = Int(item.InPlay ? 0 : 1),
            };
            if (item.Result is { } result)
            {
                row["rs"] = Int(result);
            }

            rows.Add(row);
        }

        return Frame(new JsonObject { ["cmd"] = Int(DualWire.BetHistory), ["items"] = rows, ["count"] = Int(items.Count) });
    }

    /// <summary>1960, the room's ranking (XocDiaTuLinhBetRankView.ts:35-60): rank from 1, the name under <c>dN</c> (capital N, required), the amount.</summary>
    public static JsonArray Rank(IReadOnlyList<(string DisplayName, long Amount)> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var ranked = new JsonArray();
        for (var index = 0; index < rows.Count; index++)
        {
            ranked.Add(new JsonObject { ["r"] = Int(index + 1), ["dN"] = rows[index].DisplayName, ["m"] = Int(rows[index].Amount) });
        }

        return Frame(new JsonObject { ["cmd"] = Int(DualWire.FetchTop), ["d"] = ranked });
    }

    /// <summary>1963, the jackpot's history with nothing in it: a room without the jackpot, or none run. Answered all the same: a spinner waits for it.</summary>
    public static JsonArray JackpotHistory() => JackpotHistory([], 0);

    /// <summary>
    /// 1963, a page of the jackpot's history (XocDiaTuLinhJackpotHistoryView.ts:105-140): each pop's names (<c>jackpotWin</c>,
    /// <c>displayName</c>, <c>betAmount</c>), its amount, its time and the slot machine's faces (<c>results</c>, 1 to 6: the
    /// client shows face − 1 of its dice sprites), and how many pops there are — five a page (<c>count</c> ÷ 5 pages).
    /// </summary>
    public static JsonArray JackpotHistory(IReadOnlyList<XocDiaTuLinhJackpotItem> items, long count)
    {
        ArgumentNullException.ThrowIfNull(items);
        var rows = new JsonArray();
        foreach (var item in items)
        {
            var winners = new JsonArray();
            foreach (var winner in item.Winners)
            {
                winners.Add(new JsonObject { ["jackpotWin"] = Int(winner.Won), ["displayName"] = winner.DisplayName, ["betAmount"] = Int(winner.BetAmount) });
            }

            rows.Add(new JsonObject
            {
                ["winners"] = winners,
                ["jackpotAmount"] = Int(item.Amount),
                ["timestamp"] = Int(item.TimestampMilliseconds),
                ["results"] = new JsonArray([.. item.Results.Select(face => (JsonNode)Int(face))]),
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(DualWire.JackpotHistory), ["items"] = rows, ["count"] = Int(count) });
    }

    /// <summary>303, players to invite: none — inviting is off in the client. Answered all the same: a spinner waits for it.</summary>
    public static JsonArray PlayersToInvite() => Frame(new JsonObject { ["cmd"] = Int(XocDiaTuLinhWire.PlayersToInvite), ["us"] = new JsonArray() });

    /// <summary>1106, a page of the room's players (GV:565-590): money, name, uid, avatar, and the id the client reads and leaves.</summary>
    public static JsonArray RoomPlayers(IReadOnlyList<XocDiaTuLinhShownPlayer> players)
    {
        ArgumentNullException.ThrowIfNull(players);
        var page = new JsonArray();
        foreach (var player in players)
        {
            page.Add(new JsonObject { ["m"] = Int(player.Money), ["dn"] = player.DisplayName, ["uid"] = player.Uid, ["a"] = player.Avatar, ["id"] = player.Uid });
        }

        return Frame(new JsonObject { ["cmd"] = Int(XocDiaTuLinhWire.RoomPlayers), ["ps"] = page });
    }

    /// <summary>200 <c>t</c> 1: <paramref name="player"/> comes into the room's list — the client sorts it in by its money (GV:827-856).</summary>
    public static JsonArray PlayerJoined(XocDiaTuLinhShownPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return Frame(new JsonObject
        {
            ["cmd"] = Int(XocDiaTuLinhWire.JoinOrLeave),
            ["t"] = Int(1),
            ["p"] = new JsonObject { ["uid"] = player.Uid, ["dn"] = player.DisplayName, ["m"] = Int(player.Money), ["a"] = player.Avatar },
        });
    }

    /// <summary>200 <c>t</c> 2: the player of <paramref name="uid"/> leaves the room's list (GV:858-863).</summary>
    public static JsonArray PlayerLeft(string uid) =>
        Frame(new JsonObject { ["cmd"] = Int(XocDiaTuLinhWire.JoinOrLeave), ["t"] = Int(2), ["p"] = new JsonObject { ["uid"] = uid } });

    /// <summary>1105: the room's people not in the list (GV:267-270).</summary>
    public static JsonArray HiddenUsers(long count) =>
        Frame(new JsonObject { ["cmd"] = Int(XocDiaTuLinhWire.HiddenUsers), ["ruc"] = Int(count) });

    /// <summary>102, a chat line: its writer by uid — the client finds the seat by it, or shows it over the room's hidden players.</summary>
    public static JsonArray Chat(string uid, string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return Frame(new JsonObject { ["cmd"] = Int(XocDiaTuLinhWire.Chat), ["uid"] = uid, ["mgs"] = message });
    }

    /// <summary>cmd 1 with the words to show: DualSocket hands it to every game it carries (docs/HOP-DONG-DUAL.md §1).</summary>
    public static JsonArray Error(string message) => DualFrames.Error(XocDiaTuLinhWire.GameId, message);

    private static JsonArray Frame(JsonObject body) => DualFrames.Extension(XocDiaTuLinhWire.GameId, body);

    private static JsonArray Gates(IReadOnlyList<long> totals)
    {
        ArgumentNullException.ThrowIfNull(totals);
        var gates = new JsonArray();
        for (var eid = 0; eid < totals.Count; eid++)
        {
            gates.Add(new JsonObject { ["eid"] = Int(eid), ["v"] = Int(totals[eid]) });
        }

        return gates;
    }

    // The slot machine's four faces, d1 to d4, each 1 to 6 (GV:797-803, 1015-1020: what XiNgauItem names its sprite by).
    private static JsonObject Dice(IReadOnlyList<int> dice)
    {
        if (dice.Count != 4 || dice.Any(face => face is < 1 or > 6))
        {
            throw new ArgumentException("The slot machine has four dice, each a face of 1 to 6.", nameof(dice));
        }

        return new JsonObject { ["d1"] = Int(dice[0]), ["d2"] = Int(dice[1]), ["d3"] = Int(dice[2]), ["d4"] = Int(dice[3]) };
    }

    private static JsonArray Chips(IReadOnlyList<XocDiaTuLinhChip> chips, string amountKey)
    {
        ArgumentNullException.ThrowIfNull(chips);
        var array = new JsonArray();
        foreach (var chip in chips)
        {
            array.Add(new JsonObject { ["eid"] = Int(chip.Eid), [amountKey] = Int(chip.Amount) });
        }

        return array;
    }

    // Integers always as long: the codec writes a long in its smallest MessagePack form and as a JSON number.
    private static JsonValue Int(long value) => JsonValue.Create(value);
}
