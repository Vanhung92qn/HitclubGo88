using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Platform.Protocol.Cc30;

namespace Platform.Protocol.RongHo.Ktek;

/// <summary>The cards a round showed, as <c>rg</c> carries them: "dragon:score,tiger:score,type" (GW:412-430).</summary>
/// <param name="DragonCard">The bundle's card number, suit-major and hearts-first (CFG:127-180 MAP_SKIN_CARD).</param>
/// <param name="ResultType">1 Dragon · 2 Tiger · 3 tie (GD:13-17).</param>
public readonly record struct RongHoKtekResult(int DragonCard, int DragonScore, int TigerCard, int TigerScore, int ResultType);

/// <summary>
/// The three fields that open a round's MD5 (GW:1605-1612 <c>_parseKeyMd5Data</c>): the client splices
/// <c>keyR</c> into <c>key</c> at <c>keyI</c> and shows the result for the player to hash themselves (contract §7).
/// </summary>
public readonly record struct RongHoKtekReveal(string Key, string KeyR, int KeyIndex);

/// <summary>
/// What a table says when a player joins, catches up, or a new round opens: the rules, the chips and the recent past.
/// </summary>
/// <param name="GateLimits">The 19 caps, gate 1 first, whole coins (<c>mxa</c>) — 🔴 the client takes its list of
/// BETTABLE GATES from this field and nowhere else (BGS:2388-2402), so every gate must be in it.</param>
/// <param name="GateRates">What each gate pays, gate 1 first, as the help popup prints it (<c>gr</c> "1|2", DP:21-29).</param>
/// <param name="ResultHistory">The last rounds' result types, 🔴 NEWEST FIRST (<c>rh</c>; GW:703-714 unshifts the new one).</param>
/// <param name="ServerVersion">Shown in the corner and nowhere else (<c>gv</c>, DIR:240-242).</param>
/// <param name="LastReveal">The round BEFORE this one's key, so its MD5 box can still be checked (<c>lMd5</c>, GW:828-842).</param>
public sealed record RongHoKtekTableFacts(
    IReadOnlyList<long> GateLimits,
    IReadOnlyList<string> GateRates,
    IReadOnlyList<long> Chips,
    IReadOnlyList<int> ResultHistory,
    string ServerVersion,
    RongHoKtekReveal? LastReveal);

/// <summary>The table as a frame tells it: its phase as <c>cs</c>, its money per gate, its seats.</summary>
/// <param name="Version">🔴 Strictly increasing for every client: a <c>tsu</c> at or below the last sends it into
/// panic mode (BGT:353-368).</param>
/// <param name="GateTotals">Whole coins per gate — 🔴 whole, not hundredths (contract §3.3).</param>
/// <param name="Md5">The round's commitment, published from phase 0 and kept until the key comes.</param>
public sealed record RongHoKtekTableState(
    string TableId,
    long Version,
    long GameNumber,
    int PlayerCount,
    IReadOnlyList<Cc30TableSeat> Seats,
    int Phase,
    long PhaseStartsMilliseconds,
    long PhaseEndMilliseconds,
    IReadOnlyDictionary<int, long> GateTotals,
    string? Md5);

/// <summary>A player's own row in the round.</summary>
/// <param name="Version">🔴 Strictly increasing for the client that gets it (BGT:524-526 for <c>pfe</c>).</param>
/// <param name="GameNumber">🔴 Must equal the table's: a <c>pfe</c> whose <c>gn</c> differs is dropped (GST:263).</param>
/// <param name="Stakes">Whole coins per gate the player holds in the round (<c>pbd</c>).</param>
/// <param name="Index"><c>curIdx</c> of <c>idx</c> "curIdx:lastIdx": the client numbers its next bet after it (BGT:800).</param>
/// <param name="LastIndex"><c>lastIdx</c>: every bet numbered at or below it is answered (BGT:998-1004).</param>
public sealed record RongHoKtekPlayerState(
    long Version,
    long GameNumber,
    string TableId,
    Cc30TableSeat Me,
    IReadOnlyDictionary<int, long> Stakes,
    long Index,
    long LastIndex);

/// <summary>What one player staked on one gate of a round, and what came back (0 when the gate lost).</summary>
/// <param name="Returned">Gross: the stake is in it. A tie gives a Dragon or Tiger gate half the stake back.</param>
public readonly record struct RongHoKtekGateWin(int Gate, long Stake, long Returned)
{
    public long Net => Returned - Stake;

    /// <summary>GD:39-43 WIN_TYPE: a return under the stake is a refund, over it a win, none a loss.</summary>
    public int WinType => Returned switch
    {
        0 => RongHoKtekWire.Lose,
        _ when Returned > Stake => RongHoKtekWire.Win,
        _ => RongHoKtekWire.Refund,
    };
}

/// <summary>One player's gates in a finished round, ascending, each with its stake and return.</summary>
public sealed record RongHoKtekPlayerWins(long PlayerId, IReadOnlyList<RongHoKtekGateWin> Gates)
{
    public long Returned => Gates.Sum(gate => gate.Returned);

    public long Won => Gates.Where(gate => gate.WinType == RongHoKtekWire.Win).Sum(gate => gate.Returned);

    public long Refunded => Gates.Where(gate => gate.WinType == RongHoKtekWire.Refund).Sum(gate => gate.Returned);
}

/// <summary>What a finished round showed and paid (contract §5.6).</summary>
/// <param name="WinningGates">Every gate that gave more than it took, ascending (<c>gwr</c>); the client works the losers
/// out as "every other gate" (GW:182-192), so a half-refunded main gate on a tie belongs in neither list.</param>
/// <param name="GateNet">What the dealer puts INTO each winning box, net of the stakes already in it (<c>tbr</c>,
/// SRS:110-112 <c>_actionReturnChipToWinBox</c>).</param>
/// <param name="Seated">The players the table shows, in seat order: only their ids are looked up (GW:226-247).</param>
/// <param name="Players">Every player who bet in the round, by id.</param>
public sealed record RongHoKtekRoundWins(
    RongHoKtekResult Result,
    IReadOnlyList<int> WinningGates,
    IReadOnlyDictionary<int, long> GateNet,
    IReadOnlyList<long> Seated,
    IReadOnlyDictionary<long, RongHoKtekPlayerWins> Players)
{
    /// <summary>
    /// What bettors the table names nowhere got back on each gate, gross — a virtual crowd's, which bets under no id.
    /// Told under "a" in <c>prd</c>, so its chips fly from the crowd and not from a seat (GW:1206-1213: a player the
    /// client does not know, or sitting past the last seat, becomes null).
    /// </summary>
    public IReadOnlyDictionary<int, long> Crowd { get; init; } = new Dictionary<int, long>();
}

/// <summary>
/// The bets placed since the table's last <c>tbr</c>, as its <c>lbd</c> tells them: an array of one-key objects, a seated
/// player's under its id — its chips fly from its seat — and everybody else's summed under "a" (GW:1191-1238).
/// </summary>
public sealed record RongHoKtekNewBets(IReadOnlyList<RongHoKtekPlayerBets> Seated, IReadOnlyDictionary<int, long> Others)
{
    public static readonly RongHoKtekNewBets None = new([], new Dictionary<int, long>());

    public bool IsEmpty => Seated.Count == 0 && Others.Count == 0;
}

/// <summary>One player's new money per gate, whole coins.</summary>
public sealed record RongHoKtekPlayerBets(long PlayerId, IReadOnlyDictionary<int, long> Gates);

/// <summary>
/// The payload (<c>da</c>) of each Rồng Hổ 3919 message, every key spelled as the client reads it
/// (docs/cong/go88/HOP-DONG-RONG-HO-3919.md §4–5).
/// <para>
/// 🔴 Money: WHOLE COINS in every field. GST:155-159 passes 1 to <c>_setForeignCurrency</c>, overriding the BT layer's
/// default of 100 (BGS:467), so this bundle's <c>_tableAmountMultiplier</c> and <c>_playerAmountMultiplier</c> are both 1
/// and nothing on the wire is in hundredths — unlike Sicbo 3979 and Baccarat 3971 (contract §3.3).
/// </para>
/// <para>
/// 🔴 No frame writes <c>svt</c>: the client reads the server's clock off the ENVELOPE (<c>da.svt</c>,
/// <see cref="Cc30ServerMessage.ServerTimeMilliseconds"/>) and copies it onto the frame itself (BGS:506-525, BGT:355-358,
/// 517-524). A frame that wrote its own would be overwritten anyway.
/// </para>
/// </summary>
public static class RongHoKtekFrames
{
    /// <summary>"#" + the round, as the client holds it and compares it (GW:112 splits it back on "#").</summary>
    public static string GameNumber(long round) => "#" + round.ToString(CultureInfo.InvariantCulture);

    /// <summary><c>cs</c>: "phase:starts:end", epoch milliseconds (BGS:2380-2387 splits it into cs, st and nt).</summary>
    public static string Cs(int phase, long startsMilliseconds, long endMilliseconds) =>
        string.Create(CultureInfo.InvariantCulture, $"{phase}:{startsMilliseconds}:{endMilliseconds}");

    /// <summary>"gate:coins,…" by ascending gate, a gate with nothing on it left out (<c>tbd</c>, <c>pbd</c>).</summary>
    public static string GateAmounts(IReadOnlyDictionary<int, long> coins)
    {
        ArgumentNullException.ThrowIfNull(coins);
        return string.Join(',', coins.Where(gate => gate.Value != 0).OrderBy(gate => gate.Key)
            .Select(gate => string.Create(CultureInfo.InvariantCulture, $"{gate.Key}:{gate.Value}")));
    }

    /// <summary>The seats: "id:name:avatar:coins,…" — the four fields GW:128-137 reads, in that order.</summary>
    public static string Seats(IEnumerable<Cc30TableSeat> seats)
    {
        ArgumentNullException.ThrowIfNull(seats);
        return string.Join(',', seats.Select(SeatText));
    }

    /// <summary>
    /// The player's own row (<c>pi</c>). 🔴 SEVEN fields, not the four of a seat: this bundle's table layer drops field 4
    /// before the BT layer reads the rest (BGT:1014-1020 <c>_reFormatUserData</c> splices index 4 out, then BGS:2419-2422
    /// takes index 4 of what is left as <c>uenv</c>, and BGT:1006-1008 took index 6 as the wallet type beforehand). So the
    /// wire's indexes are id, name, avatar, coins, DROPPED, uenv, wallet type.
    /// <para>
    /// 🔴 <c>uenv</c> must be 0. BTDirector3919.js:763-765 sets <c>isNoLobbyMode</c> to <c>uenv == 0</c>, and
    /// BTSettingButton3919.js:49-50, 99-103 picks the table menu from it: with a row of four fields the client reads
    /// <c>Number(undefined)</c>, takes the LOBBY menu, and the player has no button to leave the game — this game has no
    /// lobby (BGS:419-421 <c>isLobbyMode</c> returns false).
    /// </para>
    /// </summary>
    public static string PlayerInfo(Cc30TableSeat me) => SeatText(me) + ":0:0:0";

    /// <summary>The table, as a join or a catch-up gives it (<c>nlr</c>, <c>mst</c>): its state, its rules and its past.</summary>
    public static JsonObject Table(RongHoKtekTableState state, RongHoKtekTableFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var table = TableUpdate(state);
        WriteRules(table, facts);
        WriteHistory(table, facts, null);
        return table;
    }

    /// <summary>
    /// The table a join or a catch-up gets while a round SHOWS ITS RESULT: <see cref="Table"/> and the public half of that
    /// result as well. The client runs its finish script off the TABLE object for every client at that phase
    /// (GW:1036-1040 <c>if (s == c.SHOW_RESULT) _makeScriptFinishTable(t)</c>); only a player who bet renders from its own
    /// frame on top of it (GW:853 <c>s === c.SHOW_RESULT &amp;&amp; this.haveABet()</c>). That script reads <c>rg</c>,
    /// <c>gwrs</c>, <c>prd</c> and <c>pwrs</c> off the table object it was handed (GW:1472-1527) and, with none of them,
    /// passes <c>gateLose</c> = null to <c>hideFrameBetLose</c>, which walks <c>t.length</c> unguarded
    /// (CompoBet3919.js:173-178). The sequence then throws inside its own first action: the player never gets a betting box
    /// again and the watchdog resyncs for ever. 43 % of a round is this phase, so a join without this is a dead table
    /// nearly half the time.
    /// </summary>
    public static JsonObject TableShown(
        RongHoKtekTableState state,
        RongHoKtekTableFacts facts,
        RongHoKtekRoundWins wins,
        RongHoKtekReveal reveal)
    {
        ArgumentNullException.ThrowIfNull(wins);
        var table = Table(state, facts);
        WriteResult(table, wins, recipientId: null);
        WriteReveal(table, reveal);
        return table;
    }

    /// <summary>
    /// <c>tsu</c> of a new round's phase 0: the table with its rules, its past, and the result that just finished as
    /// <c>lhr</c> — the client unshifts that one onto the road itself (GW:716-731), so it must NOT be in
    /// <see cref="RongHoKtekTableFacts.ResultHistory"/> as well.
    /// </summary>
    public static JsonObject NewRound(RongHoKtekTableState state, RongHoKtekTableFacts facts, int? lastResultType)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var table = TableUpdate(state);
        WriteRules(table, facts);
        WriteHistory(table, facts, lastResultType);
        return table;
    }

    /// <summary><c>tsu</c>: the table entered a phase — {tId, v, gn, cp, ps, cs, tbd, md5?}.</summary>
    public static JsonObject TableUpdate(RongHoKtekTableState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var table = new JsonObject
        {
            ["tId"] = state.TableId,
            ["v"] = state.Version,
            ["gn"] = GameNumber(state.GameNumber),
            ["cp"] = state.PlayerCount,
            ["ps"] = Seats(state.Seats),
            ["cs"] = Cs(state.Phase, state.PhaseStartsMilliseconds, state.PhaseEndMilliseconds),
            ["tbd"] = GateAmounts(state.GateTotals),
        };
        if (state.Md5 is { } md5)
        {
            table["md5"] = md5;
        }

        return table;
    }

    /// <summary>
    /// <c>tsu</c> at phase 3, the PUBLIC half of the result: the cards, the winning gates, what the dealer pays into each
    /// box, where every chip flies, and the key. A player who bet renders the result from its own frame instead and takes
    /// only <c>ps</c> from this one (GW:1394-1408), so this is what everybody else sees.
    /// </summary>
    public static JsonObject TableResult(RongHoKtekTableState state, RongHoKtekRoundWins wins, RongHoKtekReveal reveal)
    {
        ArgumentNullException.ThrowIfNull(wins);
        var table = TableUpdate(state);
        WriteResult(table, wins, recipientId: null);
        WriteReveal(table, reveal);
        return table;
    }

    /// <summary>
    /// <c>tbr</c>: the table while it takes bets — {lbd, tId, v, gn, tbd, psm}. <c>psm</c> is "id:coins,…", the seated
    /// players' wallets (GW:330-340); the client shows the ones that moved. 🔴 <paramref name="version"/> may not move by
    /// more than one from the last <c>tbr</c> a client got this round, and <c>gn</c> must be the table's: either sends it
    /// into panic mode (BGT:373-392). Count the version per client.
    /// </summary>
    public static JsonObject TableBetting(
        string tableId,
        long version,
        long gameNumber,
        IReadOnlyDictionary<int, long> gateTotals,
        RongHoKtekNewBets newBets,
        IReadOnlyList<Cc30TableSeat> seats)
    {
        ArgumentNullException.ThrowIfNull(newBets);
        ArgumentNullException.ThrowIfNull(seats);
        var lbd = new JsonArray();
        foreach (var bettor in newBets.Seated)
        {
            lbd.Add(new JsonObject { [bettor.PlayerId.ToString(CultureInfo.InvariantCulture)] = GateAmounts(bettor.Gates) });
        }

        if (newBets.Others.Count > 0)
        {
            lbd.Add(new JsonObject { ["a"] = GateAmounts(newBets.Others) });
        }

        return new JsonObject
        {
            ["lbd"] = lbd,
            ["tId"] = tableId,
            ["v"] = version,
            ["gn"] = GameNumber(gameNumber),
            ["tbd"] = GateAmounts(gateTotals),
            ["psm"] = string.Join(',', seats.Select(seat =>
                string.Create(CultureInfo.InvariantCulture, $"{seat.PlayerId}:{seat.Money}"))),
        };
    }

    /// <summary><c>psu</c>: the seats or the head count changed (BGT:319-323).</summary>
    public static JsonObject PlayerList(long version, IReadOnlyList<Cc30TableSeat> seats, int playerCount)
    {
        ArgumentNullException.ThrowIfNull(seats);
        return new JsonObject
        {
            ["v"] = version,
            ["ps"] = Seats(seats),
            ["cp"] = playerCount,
        };
    }

    /// <summary>
    /// <c>psu</c> with <c>le</c>: who left and who came (GW:1320-1363). <c>lps</c> is "id,…" of the leavers — the client
    /// frees their seats — and <c>jps</c> whole seat rows for the newcomers, each given the first free seat.
    /// </summary>
    public static JsonObject PlayerListEvent(
        long version,
        IReadOnlyList<long> left,
        IReadOnlyList<Cc30TableSeat> joined,
        int playerCount)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(joined);
        var last = new JsonObject { ["cps"] = playerCount };
        if (left.Count > 0)
        {
            last["lps"] = string.Join(',', left.Select(id => id.ToString(CultureInfo.InvariantCulture)));
        }

        if (joined.Count > 0)
        {
            last["jps"] = Seats(joined);
        }

        return new JsonObject { ["v"] = version, ["le"] = last };
    }

    /// <summary>
    /// The player's own row: {v, gn, tId, pi, mn} — plus <c>pbd</c> and <c>ttb</c> once it holds stakes, and <c>idx</c>
    /// once it has numbered a bet. No <c>cs</c>: a row without one leaves the client's phase alone, and the join's row
    /// inherits the table's (BGS:521-524).
    /// </summary>
    public static JsonObject Player(RongHoKtekPlayerState player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var row = new JsonObject
        {
            ["v"] = player.Version,
            ["gn"] = GameNumber(player.GameNumber),
            ["tId"] = player.TableId,
            ["pi"] = PlayerInfo(player.Me),
            ["mn"] = player.Me.Money,
        };
        if (player.Stakes.Values.Any(amount => amount != 0))
        {
            row["pbd"] = GateAmounts(player.Stakes);
            row["ttb"] = player.Stakes.Values.Sum();
        }

        if (player.Index > 0 || player.LastIndex > 0)
        {
            row["idx"] = string.Create(CultureInfo.InvariantCulture, $"{player.Index}:{player.LastIndex}");
        }

        return row;
    }

    /// <summary>
    /// <c>nlr</c>: the join's answer — the player's row under its user id and the table under its id, flat, keyed as
    /// BGS:505-526 reads them. 🔴 Joining this game IS sitting at the table: the answer must carry both rows, because the
    /// client has no table list to fall back on (BGS:419-421) and a missing row sends it into panic mode (BGS:514-516).
    /// </summary>
    public static JsonObject JoinResult(
        string userId,
        RongHoKtekPlayerState player,
        JsonObject row,
        JsonObject table,
        string commandId)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);
        ArgumentNullException.ThrowIfNull(player);
        RequireResultWhereShown(row, table);
        return new JsonObject
        {
            ["userInfo"] = new JsonObject
            {
                ["tableId"] = player.TableId,
                ["mdu"] = new JsonObject
                {
                    ["dn"] = player.Me.DisplayName,
                    ["mn"] = player.Me.Money,
                    ["av"] = player.Me.Avatar,
                    ["eui"] = player.Me.PlayerId.ToString(CultureInfo.InvariantCulture),
                    ["env"] = 0,
                },
            },
            [userId] = row,
            [player.TableId] = table,
            ["groupId"] = RongHoKtekWire.ServiceId,
            ["serviceId"] = RongHoKtekWire.ServiceId,
            ["gc"] = RongHoKtekWire.NotifyChannel,
            ["cId"] = commandId,
        };
    }

    /// <summary>
    /// <c>mst</c>: the answer to <c>glt</c> — the same two rows (BGT:556-620). The <c>glt</c> waits for an <c>mst</c>
    /// whose <c>commandId</c> is its own and the panic handler reads <c>cId</c>: both are written.
    /// </summary>
    public static JsonObject MultiState(string userId, string tableId, JsonObject row, JsonObject table, string commandId)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);
        ArgumentException.ThrowIfNullOrEmpty(tableId);
        RequireResultWhereShown(row, table);
        return new JsonObject
        {
            [userId] = row,
            [tableId] = table,
            ["cId"] = commandId,
            ["commandId"] = commandId,
        };
    }

    /// <summary><c>cbr</c>: the bets of these command ids are in — the player's row with <c>cId</c> "a;b;…" (BGT:400-424).</summary>
    public static JsonObject BetResult(RongHoKtekPlayerState player, IReadOnlyCollection<string> commandIds)
    {
        ArgumentNullException.ThrowIfNull(commandIds);
        var row = Player(player);
        row["cId"] = string.Join(';', commandIds);
        return row;
    }

    /// <summary>
    /// <c>pse</c>: the result, private, at the start of phase 3, for a player who bet. It carries the player's row, the
    /// public result and 🔴 <c>pwr</c>, which the client uses as the flag that the finish has been rendered: without it
    /// the frame renders the finish AND lets the next one render it again (GW:1437-1442 guards on <c>_lastPwrs</c> alone).
    /// <paramref name="squeezeSide"/> is the side whose card the player may peel — 1 Dragon, 2 Tiger (GW:1534).
    /// </summary>
    public static JsonObject ShowResult(
        RongHoKtekPlayerState player,
        int phase,
        long startsMilliseconds,
        long endMilliseconds,
        RongHoKtekRoundWins wins,
        int squeezeSide,
        RongHoKtekReveal reveal)
    {
        ArgumentNullException.ThrowIfNull(wins);
        var row = Player(player);
        row["cs"] = Cs(phase, startsMilliseconds, endMilliseconds);
        row["sc"] = squeezeSide;
        WriteResult(row, wins, player.Me.PlayerId);
        WriteOwnResult(row, wins, player.Me.PlayerId);
        WriteReveal(row, reveal);
        return row;
    }

    /// <summary>
    /// <c>pfe</c>: the same, after the money has moved. 🔴 <c>mn</c> is the wallet AFTER the payout: the client subtracts
    /// <c>wam</c> and <c>tam</c> from it to find where the count-up should start (GST:263-279). Its <c>gn</c> must equal
    /// the table's and its <c>v</c> be above the last row the client took, or it is dropped (GST:263).
    /// </summary>
    public static JsonObject Finish(
        RongHoKtekPlayerState player,
        int phase,
        long startsMilliseconds,
        long endMilliseconds,
        RongHoKtekRoundWins wins,
        RongHoKtekReveal reveal)
    {
        ArgumentNullException.ThrowIfNull(wins);
        var row = Player(player);
        row["cs"] = Cs(phase, startsMilliseconds, endMilliseconds);
        WriteResult(row, wins, player.Me.PlayerId);
        WriteOwnResult(row, wins, player.Me.PlayerId);
        WriteReveal(row, reveal);
        return row;
    }

    /// <summary><c>ep</c> (<see cref="Cc30Frames.Error"/>).</summary>
    public static JsonArray Error(string code, string? commandId) => Cc30Frames.Error(code, commandId);

    /// <summary>The wallet (<see cref="Cc30Frames.Wallet"/>).</summary>
    public static JsonObject Wallet(long amount, long version, long readAtMilliseconds, string? commandId = null) =>
        Cc30Frames.Wallet(amount, version, readAtMilliseconds, commandId);

    /// <summary>
    /// A chat line as the table pushes it: {senderName, content, groupId, av} with the writer's id before its words
    /// (GW:1240-1265, GW:1608-1618). 🔴 The group carries the language — see <see cref="RongHoKtekWire.ChatGroup"/>.
    /// </summary>
    public static JsonObject Chat(string tableId, long senderId, string senderName, string avatar, string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(senderName);
        ArgumentNullException.ThrowIfNull(text);
        return new JsonObject
        {
            ["senderName"] = senderName,
            ["content"] = string.Create(
                CultureInfo.InvariantCulture,
                $"{senderId}{RongHoKtekWire.ChatIdSeparator}{text}"),
            ["groupId"] = RongHoKtekWire.ChatGroup(tableId),
            ["av"] = avatar,
        };
    }

    /// <summary><c>chat-history</c>: {listMessageChat: [...]}, oldest first, at most 40 (GW:1267-1286).</summary>
    public static JsonObject ChatHistory(IEnumerable<JsonObject> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var list = new JsonArray();
        foreach (var line in lines)
        {
            list.Add(line);
        }

        return new JsonObject { ["listMessageChat"] = list };
    }

    /// <summary><c>lg</c>: the player is out of the game, and the client goes back to the lobby (BGT:131-139, Cc30Wire.LeaveGameResult).</summary>
    public static JsonObject LeaveGameResult(string commandId) => new()
    {
        ["serviceId"] = RongHoKtekWire.ServiceId,
        ["gc"] = RongHoKtekWire.NotifyChannel,
        ["cId"] = commandId,
    };

    /// <summary><c>mxa</c>, <c>gr</c>, <c>rob</c>: the caps, the rates and the chips.</summary>
    private static void WriteRules(JsonObject table, RongHoKtekTableFacts facts)
    {
        table["mxa"] = string.Join(',', facts.GateLimits.Select((limit, index) =>
            string.Create(CultureInfo.InvariantCulture, $"{index + 1}:{limit}")));

        // 🔴 "gate|rate", NOT Baccarat's "gate:1:rate": GW:398-402 splits an entry on "|" and takes two fields.
        table["gr"] = string.Join(',', facts.GateRates.Select((rate, index) =>
            string.Create(CultureInfo.InvariantCulture, $"{index + 1}|{rate}")));
        table["rob"] = string.Join(',', facts.Chips.Select(chip => chip.ToString(CultureInfo.InvariantCulture)));
        table["gv"] = facts.ServerVersion;
    }

    /// <summary><c>rh</c>, <c>lhr</c>, <c>lMd5</c>: the road, the result just finished, and the key of the round before.</summary>
    private static void WriteHistory(JsonObject table, RongHoKtekTableFacts facts, int? lastResultType)
    {
        table["rh"] = string.Join(',', facts.ResultHistory.Select(type => type.ToString(CultureInfo.InvariantCulture)));
        if (lastResultType is { } last)
        {
            table["lhr"] = last.ToString(CultureInfo.InvariantCulture);
        }

        if (facts.LastReveal is { } reveal)
        {
            table["lMd5"] = new JsonObject
            {
                ["key"] = reveal.Key,
                ["keyR"] = reveal.KeyR,
                ["keyI"] = reveal.KeyIndex,
            };
        }
    }

    /// <summary>
    /// A join and a catch-up are refused unless BOTH the table and the player's row say what the phase says. The client
    /// builds its result sequence from the table object whenever <c>cs</c> opens with phase 3 (GW:1036-1040) and reads
    /// <c>gwrs</c> there without a check, so a table of that phase that names no winning gate throws inside the client
    /// (RongHoKtekFrames.TableShown); the row is held to the same rule because a bettor renders from it on top (GW:853).
    /// Before phase 3 neither may carry a result: the client would show the round that has not been drawn.
    /// </summary>
    private static void RequireResultWhereShown(JsonObject row, JsonObject table)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(table);
        var cs = table["cs"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : string.Empty;
        var shown = cs.StartsWith("3:", StringComparison.Ordinal);
        foreach (var (name, frame) in new[] { ("table", table), ("row", row) })
        {
            var carries = frame["rg"] is not null && frame["gwr"] is not null;
            if (shown != carries)
            {
                throw new ArgumentException(
                    shown
                        ? $"A table in phase 3 is told with a {name} that carries the result."
                        : $"A table before phase 3 is told with a {name} that carries no result.",
                    nameof(table));
            }
        }
    }

    /// <summary>
    /// <c>rg</c>, <c>gwr</c>, <c>tbr</c>, <c>prd</c>, <c>pwr</c>: the public half of the result. <paramref name="recipientId"/>
    /// is left out of <c>prd</c>, which the client skips for itself anyway (GW:440-442), and of <c>pwr</c>, which it reads
    /// as "what the OTHERS won" (GW:226-247).
    /// </summary>
    private static void WriteResult(JsonObject frame, RongHoKtekRoundWins wins, long? recipientId)
    {
        var result = wins.Result;
        frame["rg"] = string.Create(
            CultureInfo.InvariantCulture,
            $"{result.DragonCard}:{result.DragonScore},{result.TigerCard}:{result.TigerScore},{result.ResultType}");
        frame["gwr"] = string.Join(',', wins.WinningGates.Select(gate => gate.ToString(CultureInfo.InvariantCulture)));
        frame["tbr"] = string.Join(',', wins.GateNet.Where(gate => gate.Value != 0).OrderBy(gate => gate.Key)
            .Select(gate => string.Create(CultureInfo.InvariantCulture, $"{gate.Key}:{gate.Value}")));

        var seated = wins.Seated.ToHashSet();
        var crowd = new SortedDictionary<int, long>();
        foreach (var (gate, returned) in wins.Crowd.Where(entry => entry.Value > 0))
        {
            crowd[gate] = crowd.GetValueOrDefault(gate) + returned;
        }

        var flights = new List<string>();
        var wallets = new List<string>();
        foreach (var player in wins.Players.Values.OrderBy(player => player.PlayerId))
        {
            if (player.PlayerId == recipientId)
            {
                continue;
            }

            if (!seated.Contains(player.PlayerId))
            {
                // Nobody the table draws: its chips join the crowd's, which fly from the edge of the board.
                foreach (var gate in player.Gates.Where(gate => gate.Returned > 0))
                {
                    crowd[gate.Gate] = crowd.GetValueOrDefault(gate.Gate) + gate.Returned;
                }

                continue;
            }

            var won = player.Gates.Where(gate => gate.Returned > 0).ToList();
            if (won.Count == 0)
            {
                continue;
            }

            flights.Add(string.Create(CultureInfo.InvariantCulture, $"{player.PlayerId}:{Flight(won)}"));
            wallets.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{player.PlayerId}:{player.Returned}:{(player.Won > 0 ? RongHoKtekWire.Win : RongHoKtekWire.Refund)}"));
        }

        if (crowd.Count > 0)
        {
            flights.Add("a:" + string.Join(';', crowd.Select(gate =>
                string.Create(CultureInfo.InvariantCulture, $"{gate.Key}|{gate.Value}"))));
        }

        frame["prd"] = string.Join(',', flights);
        frame["pwr"] = string.Join(',', wallets);
    }

    /// <summary>
    /// <c>pbr</c>, <c>wam</c>, <c>tam</c>: the recipient's own boxes and its own money. <c>wam</c> is what it WON and
    /// <c>tam</c> what came back as a refund; the client adds them and calls the round a tie when only <c>tam</c> is
    /// there (GW:209-224).
    /// </summary>
    private static void WriteOwnResult(JsonObject frame, RongHoKtekRoundWins wins, long recipientId)
    {
        if (!wins.Players.TryGetValue(recipientId, out var own))
        {
            return;
        }

        var boxes = own.Gates.Where(gate => gate.Returned > 0).OrderBy(gate => gate.Gate).ToList();
        if (boxes.Count > 0)
        {
            frame["pbr"] = string.Join(',', boxes.Select(gate => string.Create(
                CultureInfo.InvariantCulture,
                $"{gate.Gate}:{gate.Returned}:{gate.WinType}")));
        }

        frame["wam"] = own.Won;
        frame["tam"] = own.Refunded;
    }

    /// <summary><c>key</c>, <c>keyR</c>, <c>keyI</c>: what opens this round's MD5 (GW:1605-1612).</summary>
    private static void WriteReveal(JsonObject frame, RongHoKtekReveal reveal)
    {
        frame["key"] = reveal.Key;
        frame["keyR"] = reveal.KeyR;
        frame["keyI"] = reveal.KeyIndex;
    }

    /// <summary>"gate|coins;gate|coins": where one player's chips fly, gross (GW:432-456).</summary>
    private static string Flight(IEnumerable<RongHoKtekGateWin> gates) =>
        string.Join(';', gates.OrderBy(gate => gate.Gate)
            .Select(gate => string.Create(CultureInfo.InvariantCulture, $"{gate.Gate}|{gate.Returned}")));

    private static string SeatText(Cc30TableSeat seat)
    {
        // ':' and ',' separate the fields and the seats: a name holding one would shift every field after it.
        var name = new StringBuilder(seat.DisplayName).Replace(':', ' ').Replace(',', ' ').ToString();
        return string.Create(CultureInfo.InvariantCulture, $"{seat.PlayerId}:{name}:{seat.Avatar}:{seat.Money}");
    }
}
