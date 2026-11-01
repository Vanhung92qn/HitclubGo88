using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Platform.Protocol.Cc30;

namespace Platform.Protocol.Roulette;

/// <summary>
/// Roulette 3D's names on the cc30 wire (docs/HOP-DONG-ROULETTE.md §1–5), each as the client spells it. The frames' own names are
/// the framework's (<see cref="Cc30Wire"/>). Client sources are cited from
/// <c>Client/assets/cc30-roulette-3D-3959/_restored_scripts/</c> (CFG = r000/Config3959.ts, GS = r000/GameState3959.ts, GW =
/// r000/GameWriter3959.ts, BW = r000/BetWriter3959.ts, FS = r012/FinishState3959.ts) and <c>cc-common/_restored_scripts/</c>
/// (BGT = r023/BTGameStateTable.ts).
/// </summary>
public static class RouletteWire
{
    /// <summary>The game's service id (CFG:43): every request names it. Not its gid, 427.</summary>
    public const string ServiceId = "3959";

    /// <summary>What the history popups send as gameId.</summary>
    public const string HistoryGameId = "ktrng_" + ServiceId;

    /// <summary>The one table, numbered as Sicbo's and Baccarat's are (its service id and "000001").</summary>
    public const string TableId = ServiceId + "000001";

    /// <summary>The channel of the game's room.</summary>
    public const string RoomChannel = "presence-" + ServiceId;

    /// <summary>The channel of the table (GS:307).</summary>
    public const string TableChannel = "presence-" + TableId;

    /// <summary>The seats (CFG:79).</summary>
    public const int SeatCount = 7;

    /// <summary>The groups of gates <c>gg</c> lists, 1 to 10, in that order: the client takes the group's entry by position (GS:117).</summary>
    public const int GroupCount = 10;

    /// <summary>A wheel of one zero: 0 to 36 (GameDefine3959.ts:26, 1063).</summary>
    public const int HighestNumber = 36;

    /// <summary>The bar over the table shows this many results (the scene's <c>listPos</c> has 14 children).</summary>
    public const int RoadLength = 14;

    /// <summary>The client's request to take back all its bets of the round (GS:193-232).</summary>
    public const string CancelBet = "cancel-bet";

    /// <summary>The answer to <see cref="CancelBet"/>: private, once the money is back (GS:233-247).</summary>
    public const string CancelResult = "cbs";

    /// <summary>A cancel that moved nothing: "Huỷ cược thất bại" (ERROR_CANCEL_BET_FAIL, CFG:47-57).</summary>
    public const string CancelFailed = "0049";

    /// <summary>The cancel of a player who holds nothing: the one code that clears the client's pending cancel, with no toast (GS:260-266; Director3959.ts:292-298 toasts 0049 only).</summary>
    public const string NothingToCancel = "0039";

    /// <summary>The longest commandId a cancel keeps (ck_roulette_cancel_command, V190): the client's are far shorter, and a longer one is no cancel of the client's.</summary>
    public const int CancelCommandMaxLength = 128;

    /// <summary>The statistics popups' call, under API_URL (CFG:150); the client sends no token with it.</summary>
    public const string StatisticPath = "history/getStatisticHistoryFull";

    /// <summary>The top winners popup's call, under API_URL (CFG:153).</summary>
    public const string TopWinnersPath = "action/" + ServiceId + "/getTopWinnersInfo";

    /// <summary>The jackpot's history popup's call, under API_URL (CFG:155).</summary>
    public const string JackpotHistoryPath = "jackpothistory/rng";

    /// <summary>The table's players list, posted under API_URL (CFG:154).</summary>
    public const string TablePlayersPath = "action/" + ServiceId + "/getTablePlayers";
}

/// <summary>One of the seven seats (and the player's own row): <c>externalId:displayName:avatar:money:…</c> (PlayerWriter3959.ts:23-32).</summary>
/// <param name="Money">Whole coins: written in hundredths, as the client multiplies by 100.</param>
public readonly record struct RouletteSeat(long PlayerId, string DisplayName, string Avatar, long Money);

/// <summary>One group's line of <c>gg</c> (GW:527-553).</summary>
/// <param name="Group">1 to 10 (GameDefine3959.ts <c>gr</c>).</param>
/// <param name="Odds">N of "1:N": the win on one coin, the stake not counted.</param>
/// <param name="Limit">The most one player holds on one gate of the group, whole coins: written in millions.</param>
public readonly record struct RouletteGroupRule(int Group, int Odds, long Limit);

/// <summary>A finished round as the bar and the analytics draw it. A PAST round's: nothing here can carry the round being played.</summary>
/// <param name="Number">Where the ball landed, 0 to 36.</param>
/// <param name="BonusType">Not 0: the round's cell has the jackpot's frame (TableHistoryItem3959.ts:108-125).</param>
/// <param name="IsWinJackpot">Not 0: somebody won the jackpot that round.</param>
public readonly record struct RouletteRoadCell(int Number, int BonusType = 0, int IsWinJackpot = 0);

/// <summary>What a table says only when a player joins, catches up or a round begins: its rules and its recent past.</summary>
/// <param name="Groups">The ten groups, group 1 first (<c>gg</c>).</param>
/// <param name="Chips">The chips, whole coins (<c>rob</c>; the first is the least bet, GW:116).</param>
/// <param name="Road">The last finished rounds, NEWEST first, at most <see cref="RouletteWire.RoadLength"/> (<c>rh</c>, and its first is <c>lhr</c>).</param>
/// <param name="Hot">The numbers lit hot on the table (<c>hc</c>).</param>
/// <param name="Cold">The numbers lit cold on the table (<c>hc</c>).</param>
/// <param name="Jackpot">The pool's amount, whole coins (<c>ja</c>); null while the jackpot does not run.</param>
public sealed record RouletteTableFacts(
    IReadOnlyList<RouletteGroupRule> Groups,
    IReadOnlyList<long> Chips,
    IReadOnlyList<RouletteRoadCell> Road,
    IReadOnlyList<int> Hot,
    IReadOnlyList<int> Cold,
    long? Jackpot = null);

/// <summary>
/// The table as a frame tells it: its phase as <c>cs</c>, its money per gate, its seven seats. It has no place for a result: the
/// number goes out in phase 4's frames alone (<see cref="RouletteFrames.Finish"/>, <see cref="RouletteFrames.PlayerInFinish"/>).
/// </summary>
/// <param name="Version">Strictly increasing for every client (BTGameStateTable.ts:209-224).</param>
/// <param name="Phase">0, 1, 2 or 4: the client has no phase 3, and a <c>cs</c> of 3 throws (GS:39-62; BGT:108, 629).</param>
/// <param name="GateTotals">Whole coins per gate: written in thousands. A gate cancelled back to 0 stays in it (<see cref="RouletteFrames.TableAmounts"/>).</param>
public sealed record RouletteTableState(
    string TableId,
    long Version,
    long GameNumber,
    int PlayerCount,
    IReadOnlyList<RouletteSeat> Seats,
    int Phase,
    long PhaseStartsMilliseconds,
    long PhaseEndMilliseconds,
    IReadOnlyDictionary<int, long> GateTotals);

/// <summary>A player's own row in the round: its money, its stakes and its numbering — no result.</summary>
/// <param name="Version">Strictly increasing for the client that receives it (BTGameStateTable.ts:248-263; GS:242).</param>
/// <param name="Stakes">Whole coins per gate the player holds in the round (<c>pbd</c>).</param>
/// <param name="Index"><c>curIdx</c> of <c>idx</c> "curIdx:lastIdx" (BTGameStateTable.ts:666-673).</param>
/// <param name="LastIndex"><c>lastIdx</c>: every request numbered at or below it is answered.</param>
public sealed record RoulettePlayerState(
    long Version,
    long GameNumber,
    string TableId,
    RouletteSeat Me,
    IReadOnlyDictionary<int, long> Stakes,
    long Index,
    long LastIndex);

/// <summary>What one player staked on one gate of a round, and what it got back: 0 lost, more than the stake on a win.</summary>
public readonly record struct RouletteGateWin(int Gate, long Stake, long Returned)
{
    public long Net => Returned - Stake;
}

/// <summary>One player's gates in a finished round, each with its stake and its return.</summary>
public sealed record RoulettePlayerWins(long PlayerId, IReadOnlyList<RouletteGateWin> Gates);

/// <summary>
/// What phase 4 reveals, and only its builders take one (<see cref="RouletteFrames.Finish"/>,
/// <see cref="RouletteFrames.PlayerInFinish"/>): no table, <c>tsu</c>, <c>tbr</c>, <c>psu</c>, <c>cbr</c>, <c>cbs</c> or phase 0–2
/// row has a place for it.
/// </summary>
/// <param name="Number">Where the ball lands (<c>dr</c>): the number, not a gate id.</param>
/// <param name="WinningGates">Every gate the number wins (<c>gwr</c>): gate ids. The client derives the losing ones (GW:714-721).</param>
public sealed record RouletteResult(int Number, IReadOnlyList<int> WinningGates);

/// <summary>The jackpot's part of a round's phase 4 (docs/HOP-DONG-ROULETTE.md §9.2; GW:178-184, 206, 571-602): whole coins. No field for a player's own win: a jackpot never pops on a gate a wallet holds (<c>jpw</c> is never written).</summary>
/// <param name="Numbers">The numbers the Wealth God's gold lies on (<c>nw</c>): the client adds its own false ones and shuffles them.</param>
/// <param name="Pot">The meter as the ball is thrown (<c>ja</c>): the pool, or what popped when it did.</param>
/// <param name="Popped">What popped (<c>jp</c>): 0 for none, and the title stays dark.</param>
/// <param name="PotAfter">The meter once it popped (<c>jaw</c>): the pool's seed or more; 0 for none.</param>
public sealed record RouletteJackpotShown(IReadOnlyList<int> Numbers, long Pot, long Popped, long PotAfter);

/// <summary>What a finished round paid, every player's, as each player's <c>pfe</c> tells it (docs/HOP-DONG-ROULETTE.md §4.6).</summary>
/// <param name="Seated">The seated players, in seat order (their wins fly to their seats).</param>
/// <param name="Players">Every player who held a bet at the close.</param>
public sealed record RouletteRoundWins(IReadOnlyList<long> Seated, IReadOnlyDictionary<long, RoulettePlayerWins> Players);

/// <summary>
/// The bets placed since the table's last <c>tbr</c>, as its <c>lbd</c> tells them: a seated player's under its id, everybody else's
/// summed under "a" (BW:84-127).
/// </summary>
public sealed record RouletteNewBets(IReadOnlyList<RoulettePlayerBets> Seated, IReadOnlyDictionary<int, long> Others)
{
    public static readonly RouletteNewBets None = new([], new Dictionary<int, long>());

    public bool IsEmpty => Seated.Count == 0 && Others.Count == 0;
}

/// <summary>One player's money per gate, whole coins.</summary>
public sealed record RoulettePlayerBets(long PlayerId, IReadOnlyDictionary<int, long> Gates);

/// <summary>
/// The payload (<c>da</c>) of each Roulette message, every key spelled as the client reads it before GameState3959.ts:72-94 renames it
/// (the SHORT names: <c>tbd</c>, <c>lbd</c>, <c>cp</c>, <c>gwr</c>, <c>pbd</c>, <c>ttb</c>, <c>tbr</c>, <c>pwr</c>, <c>v</c>,
/// <c>tId</c>). 🔴 The money is NOT in Sicbo's and Baccarat's units (docs/HOP-DONG-ROULETTE.md §5): every builder here takes WHOLE
/// coins and writes each field in the unit the client multiplies it back with — thousands for the table's money (<c>tbd</c>,
/// <c>pbd</c>, <c>lbd</c>, <c>cbd</c>, <c>pbr</c>, <c>tbr</c>, <c>prd</c>, <c>pwr</c>, <c>rob</c>), millions for <c>gg</c>'s limits,
/// hundredths for a seat's money (<c>ps</c>, <c>pi</c>, <c>psm</c>), whole for <c>wam</c>, <c>mn</c>, <c>ttb</c>. An amount that is
/// not a multiple of its unit is refused: the client's <c>Number("0.3") * 1000</c> is not rounded (BW:134).
/// </summary>
/// <remarks>
/// A result is a <see cref="RouletteResult"/> and only phase 4's builders take one: <c>pfe</c> is the one frame of a live round
/// that carries it, built after the settlement has committed. A phase-4 row without <c>dr</c> or <c>cs</c> breaks the client's show
/// (FS:118-136, GW:210), and a table in phase 4 is refused without one.
/// </remarks>
public static class RouletteFrames
{
    private const long Thousand = 1_000;

    private const long Million = 1_000_000;

    /// <summary>"#" + the game number, as players see it (the client takes it off for REST, GS:292-295).</summary>
    public static string GameNumber(long gn) => "#" + gn.ToString(CultureInfo.InvariantCulture);

    /// <summary>Whole coins as thousands: 5_000 → "5". Anything else than a multiple of 1,000 is refused.</summary>
    public static string Thousands(long coins) =>
        coins % Thousand == 0
            ? (coins / Thousand).ToString(CultureInfo.InvariantCulture)
            : throw new ArgumentOutOfRangeException(nameof(coins), coins, "The table's money goes in thousands of coins on this client's wire.");

    /// <summary>Whole coins as hundredths, shortest form (a seat's money): 1_950 → "19.5", 1_000 → "10".</summary>
    public static string Hundredths(long coins) =>
        (coins / 100m).ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary><c>cs</c>: "phase:starts:end", epoch milliseconds. Phase 3 does not exist on this client (GS:39-62).</summary>
    public static string Cs(int phase, long startsMilliseconds, long endMilliseconds) =>
        phase is 0 or 1 or 2 or 4
            ? string.Create(CultureInfo.InvariantCulture, $"{phase}:{startsMilliseconds}:{endMilliseconds}")
            : throw new ArgumentOutOfRangeException(nameof(phase), phase, "A table's phase is 0, 1, 2 or 4 (GameState3959.ts:39-62).");

    /// <summary>"gate:thousands,…" by ascending gate, zero amounts left out: a player's own stakes (<c>pbd</c>), a cancel's (<c>cbd</c>), new bets (<c>lbd</c>).</summary>
    public static string GateAmounts(IReadOnlyDictionary<int, long> coins)
    {
        ArgumentNullException.ThrowIfNull(coins);
        return string.Join(',', coins.Where(p => p.Value != 0).OrderBy(p => p.Key).Select(Amount));
    }

    /// <summary>
    /// <c>tbd</c>: "gate:thousands,…" by ascending gate, 🔴 a gate at 0 INCLUDED: the client only assigns the gates it is told
    /// (BW:234-247), so a gate cancelled back to nothing keeps its old total unless it hears "39:0".
    /// </summary>
    public static string TableAmounts(IReadOnlyDictionary<int, long> coins)
    {
        ArgumentNullException.ThrowIfNull(coins);
        return string.Join(',', coins.OrderBy(p => p.Key).Select(Amount));
    }

    /// <summary>The seats: "id:name:avatar:hundredths:" each (PlayerWriter3959.ts:23-32; the empty fifth field is the rank).</summary>
    public static string Seats(IEnumerable<RouletteSeat> seats)
    {
        ArgumentNullException.ThrowIfNull(seats);
        return string.Join(',', seats.Select(seat => SeatText(seat) + ":"));
    }

    /// <summary>The player's own row: "id:name:avatar:hundredths:0:" (the 0 is uenv, BTGameState.ts:1839-1846).</summary>
    public static string PlayerInfo(RouletteSeat me) => SeatText(me) + ":0:";

    /// <summary>
    /// <c>gg</c>: "group:odds:limit in millions,…", all ten, group 1 first: the client takes a gate's line by position (GS:117; GW:534), and
    /// without this field at the first join it builds no gates and takes no bet (GS:108-125, 300-304).
    /// </summary>
    public static string GroupRules(IReadOnlyList<RouletteGroupRule> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        if (groups.Count != RouletteWire.GroupCount)
        {
            throw new ArgumentException($"One line for each of the {RouletteWire.GroupCount} groups.", nameof(groups));
        }

        return string.Join(',', groups.Select((rule, i) =>
        {
            if (rule.Group != i + 1 || rule.Odds <= 0 || rule.Limit <= 0 || rule.Limit % Million != 0)
            {
                throw new ArgumentException($"Line {i + 1} of gg: group {rule.Group}, odds {rule.Odds}, limit {rule.Limit}.", nameof(groups));
            }

            return string.Create(CultureInfo.InvariantCulture, $"{rule.Group}:{rule.Odds}:{rule.Limit / Million}");
        }));
    }

    /// <summary><c>rob</c>: the chips in thousands, "1,5,10,…" (GW:85-89).</summary>
    public static string Chips(IReadOnlyList<long> chips)
    {
        ArgumentNullException.ThrowIfNull(chips);
        return string.Join(',', chips.Select(Thousands));
    }

    /// <summary><c>hc</c>: "hot:hot:…,cold:cold:…", NUMBERS (GW:555-569; the client adds 1 for a gate id, CompoBet3959.ts:472-486).</summary>
    public static string HotAndCold(IReadOnlyList<int> hot, IReadOnlyList<int> cold)
    {
        ArgumentNullException.ThrowIfNull(hot);
        ArgumentNullException.ThrowIfNull(cold);
        return string.Join(':', hot.Select(Number)) + "," + string.Join(':', cold.Select(Number));
    }

    /// <summary><c>rh</c>: "number:bonusType:isWinJackpot,…" NEWEST first: the first cell lights up (GW:513-525).</summary>
    public static string Road(IReadOnlyList<RouletteRoadCell> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        return string.Join(',', newestFirst.Select(cell =>
            string.Create(CultureInfo.InvariantCulture, $"{Number(cell.Number)}:{cell.BonusType}:{cell.IsWinJackpot}")));
    }

    /// <summary><c>gwr</c>: the winning gates' ids, ascending, "," between (GW:188-190).</summary>
    public static string WinningGates(RouletteResult result)
    {
        Check(result);
        return string.Join(',', result.WinningGates.Order().Select(gate => gate.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// <c>pbr</c>: the recipient's own winning gates, "gate:gross thousands,…": the client takes its stake off to get the win (GW:627-641).
    /// Nothing for a recipient that won nothing.
    /// </summary>
    public static string OwnWins(RouletteResult result, RoulettePlayerWins? own)
    {
        var winning = WinningSet(result);
        return own is null
            ? string.Empty
            : string.Join(',', Paid(own, winning).Select(gate => gate.Gate.ToString(CultureInfo.InvariantCulture) + ":" + Thousands(gate.Returned)));
    }

    /// <summary>
    /// <c>tbr</c> of <c>pfe</c>: each winning gate's NET payout over the whole table, "gate:thousands,…": the chips that fly from the dealer
    /// into the box; the client splits the recipient's own part off by <c>pbr</c> (GW:643-667; FS:459-480). Not the event <c>tbr</c>.
    /// </summary>
    public static string TableNet(RouletteResult result, RouletteRoundWins wins)
    {
        var winning = WinningSet(result);
        ArgumentNullException.ThrowIfNull(wins);
        var net = new SortedDictionary<int, long>();
        foreach (var gate in wins.Players.Values.SelectMany(player => Paid(player, winning)))
        {
            net[gate.Gate] = net.GetValueOrDefault(gate.Gate) + gate.Net;
        }

        return string.Join(',', net.Select(p => p.Key.ToString(CultureInfo.InvariantCulture) + ":" + Thousands(p.Value)));
    }

    /// <summary>
    /// <c>prd</c>: what flies from the boxes to each seat, "id:gate|gross;…", then to everybody else ("a:gate|gross;…"), then to the
    /// recipient, always last, even empty (GW:669-691; FS:482-507). GROSS: the client clears every chip of the table first.
    /// </summary>
    public static string Payouts(RouletteResult result, RouletteRoundWins wins, long recipientId)
    {
        var winning = WinningSet(result);
        var (seated, others, own) = Parties(wins, recipientId);
        var prd = seated
            .Where(player => Paid(player, winning).Any())
            .Select(player => player.PlayerId.ToString(CultureInfo.InvariantCulture) + ":" + Returns(Paid(player, winning)))
            .ToList();
        var crowd = new SortedDictionary<int, long>();
        foreach (var gate in others.SelectMany(player => Paid(player, winning)))
        {
            crowd[gate.Gate] = crowd.GetValueOrDefault(gate.Gate) + gate.Returned;
        }

        if (crowd.Count > 0)
        {
            prd.Add("a:" + string.Join(';', crowd.Select(p => p.Key.ToString(CultureInfo.InvariantCulture) + "|" + Thousands(p.Value))));
        }

        prd.Add(recipientId.ToString(CultureInfo.InvariantCulture) + ":" + (own is null ? string.Empty : Returns(Paid(own, winning))));
        return string.Join(',', prd);

        static string Returns(IEnumerable<RouletteGateWin> gates) =>
            string.Join(';', gates.Select(gate => gate.Gate.ToString(CultureInfo.InvariantCulture) + "|" + Thousands(gate.Returned)));
    }

    /// <summary>
    /// <c>pwr</c>: each seat's win, "id:gross thousands,…", shown beside its seat (GW:693-712): the seated who won, the recipient's own
    /// left out (the client skips it, and tells its own by <c>wam</c>), everybody else too: it has no seat to show one at
    /// (PlayerManager3959.ts:82-90).
    /// </summary>
    public static string SeatWins(RouletteResult result, RouletteRoundWins wins, long recipientId)
    {
        var winning = WinningSet(result);
        var (seated, _, _) = Parties(wins, recipientId);
        return string.Join(',', seated
            .Select(player => (player.PlayerId, Won: Paid(player, winning).Sum(gate => gate.Returned)))
            .Where(player => player.Won > 0)
            .Select(player => player.PlayerId.ToString(CultureInfo.InvariantCulture) + ":" + Thousands(player.Won)));
    }

    /// <summary>The table, as a join or a catch-up gives it (nlr, mst): its state, its rules, its chips, its road (GW:67-168, 247-352).</summary>
    public static JsonObject Table(RouletteTableState state, RouletteTableFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var table = TableUpdate(state);
        table["rob"] = Chips(facts.Chips);
        WriteFacts(table, facts);
        if (facts.Road.Count > 0)
        {
            // A string, never the number: 0 would read as none (GW:129-131).
            table["lhr"] = Number(facts.Road[0].Number).ToString(CultureInfo.InvariantCulture);
        }

        return table;
    }

    /// <summary>
    /// <c>tsu</c> of a new round's phase 0, with its rules and its road: the client reads <c>hc</c> and <c>rh</c> in that phase only, and
    /// redraws its bar and its hot and cold numbers from them (GW:389-399).
    /// </summary>
    public static JsonObject NewRound(RouletteTableState state, RouletteTableFacts facts)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(facts);
        if (state.Phase != 0)
        {
            throw new ArgumentException("A new round is told in phase 0.", nameof(state));
        }

        var table = TableUpdate(state);
        WriteFacts(table, facts);
        return table;
    }

    /// <summary><c>tsu</c>: the table entered a phase ({tId, v, gn, cp, ps, cs, tbd, st}, GW:354-406).</summary>
    public static JsonObject TableUpdate(RouletteTableState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new JsonObject
        {
            ["tId"] = state.TableId,
            ["v"] = state.Version,
            ["gn"] = GameNumber(state.GameNumber),
            ["cp"] = state.PlayerCount,
            ["ps"] = Seats(state.Seats),
            ["cs"] = Cs(state.Phase, state.PhaseStartsMilliseconds, state.PhaseEndMilliseconds),
            ["tbd"] = TableAmounts(state.GateTotals),
            ["st"] = "t",
        };
    }

    /// <summary>
    /// <c>tbr</c>: the table while it takes bets ({lbd, tId, v, gn, tbd, psm}, BW:84-127): its money per gate, the bets placed since the
    /// last one, the seated players' money "id:hundredths,…". <paramref name="version"/> may not move by more than one from the last
    /// <c>tbr</c> a client got this round (BTGameStateTable.ts:237-242): count it per round.
    /// </summary>
    public static JsonObject TableBetting(
        string tableId,
        long version,
        long gameNumber,
        IReadOnlyDictionary<int, long> gateTotals,
        RouletteNewBets newBets,
        IReadOnlyList<RouletteSeat> seats)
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
            ["tbd"] = TableAmounts(gateTotals),
            ["psm"] = string.Join(',', seats.Select(seat => seat.PlayerId.ToString(CultureInfo.InvariantCulture) + ":" + Hundredths(seat.Money))),
        };
    }

    /// <summary><c>psu</c>: the seats or the count changed ({v, ps, cp}).</summary>
    public static JsonObject PlayerList(long version, IReadOnlyList<RouletteSeat> seats, int playerCount) => new()
    {
        ["v"] = version,
        ["ps"] = Seats(seats),
        ["cp"] = playerCount,
    };

    /// <summary>
    /// The player's own row in phases 0 to 2: {v, gn, tId, pi, st:"p", mn}; <c>pbd</c> and <c>ttb</c> once it holds stakes (GW:95-100),
    /// <c>idx</c> once it numbered a request. No <c>cs</c>, and nothing of the result.
    /// </summary>
    public static JsonObject Player(RoulettePlayerState player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var row = new JsonObject
        {
            ["v"] = player.Version,
            ["gn"] = GameNumber(player.GameNumber),
            ["tId"] = player.TableId,
            ["pi"] = PlayerInfo(player.Me),
            ["st"] = "p",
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
    /// The player's row for a join or catch-up in phase 4: its row with the phase's <c>cs</c> and the result as <c>pfe</c> gives it. 🔴 The
    /// client reads <c>dr</c> and <c>cs</c> of it unchecked (GW:165, 170-228, 350): without <c>dr</c> it spins to nothing.
    /// </summary>
    public static JsonObject PlayerInFinish(
        RoulettePlayerState player,
        long startsMilliseconds,
        long endMilliseconds,
        RouletteResult result,
        RouletteRoundWins wins,
        RouletteJackpotShown? jackpot = null)
    {
        var row = Player(player);
        row["cs"] = Cs(4, startsMilliseconds, endMilliseconds);
        WriteResult(row, result, wins, player.Me.PlayerId);
        WriteJackpot(row, jackpot);
        return row;
    }

    /// <summary>
    /// <c>nlr</c>: the join's answer — the player's row under its user id, the table under its id, with <c>cId</c> the join's command id. A
    /// table in phase 4 takes the row with the result (<see cref="PlayerInFinish"/>), a table before it a row without.
    /// </summary>
    public static JsonObject JoinResult(string userId, RoulettePlayerState player, JsonObject row, JsonObject table, string commandId)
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
            ["groupId"] = RouletteWire.ServiceId,
            ["serviceId"] = RouletteWire.ServiceId,
            ["gc"] = RouletteWire.RoomChannel,
            ["cId"] = commandId,
        };
    }

    /// <summary><c>mst</c>: the answer to <c>glt</c> — player and table as a join gives them, with both <c>cId</c> and <c>commandId</c>; the same rule for the result.</summary>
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

    /// <summary><c>cbr</c>: the bets of these command ids are in — the player's row with <c>cId</c> "a;b;…" (BTGameStateTable.ts:248-283).</summary>
    public static JsonObject BetResult(RoulettePlayerState player, IReadOnlyCollection<string> commandIds)
    {
        ArgumentNullException.ThrowIfNull(commandIds);
        var row = Player(player);
        row["cId"] = string.Join(';', commandIds);
        return row;
    }

    /// <summary>
    /// <c>cbs</c>: the bets are taken back, the money is back ({v, gn, cbd, ttb, cId, commandId}; GS:233-247, BW:176-206). The client takes it
    /// only under the game number being played, a higher <c>v</c> and EXACTLY the command it waits for — or it goes to panic.
    /// 🔴 <paramref name="cancelled"/> may not be empty: the client walks <c>cbd</c> unchecked (BW:181, 188); a cancel of nothing is a
    /// <c>0049</c>, not a <c>cbs</c>.
    /// </summary>
    /// <param name="cancelled">What came back, whole coins per gate.</param>
    /// <param name="remaining">What the player holds now, whole coins: written, so the client's total follows (BW:184-187).</param>
    public static JsonObject CancelResult(long version, long gameNumber, IReadOnlyDictionary<int, long> cancelled, long remaining, string commandId)
    {
        ArgumentNullException.ThrowIfNull(cancelled);
        ArgumentException.ThrowIfNullOrEmpty(commandId);
        var cbd = GateAmounts(cancelled);
        if (cbd.Length == 0)
        {
            throw new ArgumentException("A cbs names what it gave back: the client walks cbd unchecked.", nameof(cancelled));
        }

        return new JsonObject
        {
            ["v"] = version,
            ["gn"] = GameNumber(gameNumber),
            ["cbd"] = cbd,
            ["ttb"] = remaining,
            ["cId"] = commandId,
            ["commandId"] = commandId,
        };
    }

    /// <summary>
    /// <c>pfe</c>: phase 4, private, after the settlement ({cs, v, gn, tId, dr, gwr, pwr, pbr, tbr, prd, wam, mn?}; GW:170-245, 447-485). The client
    /// takes it only with the table's <c>gn</c> and a higher <c>v</c> (BTGameStateTable.ts:358-363), and runs the ball for (nt − svt).
    /// </summary>
    /// <param name="balance">
    /// The recipient's main balance after the settlement, when it was read: the client shows it less the win until the ball has landed
    /// (GW:230-245). Unread, it is left out, and the wallet shows the new balance when that arrives.
    /// </param>
    public static JsonObject Finish(
        long version,
        long gameNumber,
        string tableId,
        long startsMilliseconds,
        long endMilliseconds,
        RouletteResult result,
        RouletteRoundWins wins,
        long recipientId,
        long? balance = null,
        RouletteJackpotShown? jackpot = null)
    {
        var finish = new JsonObject
        {
            ["cs"] = Cs(4, startsMilliseconds, endMilliseconds),
            ["v"] = version,
            ["gn"] = GameNumber(gameNumber),
            ["tId"] = tableId,
        };
        WriteResult(finish, result, wins, recipientId);
        if (balance is { } money)
        {
            finish["mn"] = money;
        }

        WriteJackpot(finish, jackpot);
        return finish;
    }

    /// <summary><c>ep</c> (<see cref="Cc30Frames.Error"/>).</summary>
    public static JsonArray Error(string code, string? commandId) => Cc30Frames.Error(code, commandId);

    private static void WriteJackpot(JsonObject frame, RouletteJackpotShown? jackpot)
    {
        if (jackpot is null)
        {
            return;
        }

        frame["ja"] = jackpot.Pot;
        if (jackpot.Numbers.Count > 0)
        {
            frame["nw"] = string.Join(',', jackpot.Numbers.Select(number => Number(number).ToString(CultureInfo.InvariantCulture)));
        }

        if (jackpot.Popped > 0)
        {
            frame["jp"] = jackpot.Popped;
            frame["jaw"] = jackpot.PotAfter;
        }
    }

    private static void WriteFacts(JsonObject table, RouletteTableFacts facts)
    {
        table["gg"] = GroupRules(facts.Groups);
        if (facts.Jackpot is { } pool)
        {
            table["ja"] = pool;
        }

        if (facts.Hot.Count > 0 || facts.Cold.Count > 0)
        {
            table["hc"] = HotAndCold(facts.Hot, facts.Cold);
        }

        if (facts.Road.Count > 0)
        {
            table["rh"] = Road(facts.Road);
        }
    }

    /// <summary>The result's fields, as <c>pfe</c> and the phase-4 row carry them.</summary>
    private static void WriteResult(JsonObject frame, RouletteResult result, RouletteRoundWins wins, long recipientId)
    {
        var winning = WinningSet(result);
        var own = wins.Players.GetValueOrDefault(recipientId);
        frame["dr"] = result.Number;
        frame["gwr"] = WinningGates(result);
        frame["pwr"] = SeatWins(result, wins, recipientId);
        frame["pbr"] = OwnWins(result, own);
        frame["tbr"] = TableNet(result, wins);
        frame["prd"] = Payouts(result, wins, recipientId);
        frame["wam"] = own is null ? 0 : Paid(own, winning).Sum(gate => gate.Returned);
    }

    /// <summary>A table in phase 4 goes with a row that carries the result, and a table before it never does: the client would spin to nothing on the first and show the ball early on the second.</summary>
    private static void RequireResultWhereShown(JsonObject row, JsonObject table)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(table);
        var cs = table["cs"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : string.Empty;
        var shown = cs.StartsWith("4:", StringComparison.Ordinal);
        var carries = row["dr"] is not null && row["cs"] is not null;
        if (shown != carries)
        {
            throw new ArgumentException(
                shown
                    ? "A table in phase 4 is told with the player's row that carries the result."
                    : "A table before phase 4 is told with a row that carries no result.",
                nameof(row));
        }
    }

    /// <summary>The seated players (but the recipient), everybody else, and the recipient's own wins.</summary>
    private static (List<RoulettePlayerWins> Seated, List<RoulettePlayerWins> Others, RoulettePlayerWins? Own) Parties(RouletteRoundWins wins, long recipientId)
    {
        ArgumentNullException.ThrowIfNull(wins);
        var seatedIds = wins.Seated.ToHashSet();
        var seated = wins.Seated
            .Where(id => id != recipientId && wins.Players.ContainsKey(id))
            .Select(id => wins.Players[id])
            .ToList();
        var others = wins.Players.Values
            .Where(player => player.PlayerId != recipientId && !seatedIds.Contains(player.PlayerId))
            .OrderBy(player => player.PlayerId)
            .ToList();
        return (seated, others, wins.Players.GetValueOrDefault(recipientId));
    }

    /// <summary>A player's gates that won, ascending — each checked against the round (<see cref="Gives"/>).</summary>
    private static IEnumerable<RouletteGateWin> Paid(RoulettePlayerWins player, HashSet<int> winning)
    {
        ArgumentNullException.ThrowIfNull(player);
        return player.Gates.Where(gate => Gives(gate, winning)).OrderBy(gate => gate.Gate);
    }

    /// <summary>
    /// Whether a gate gave something back — and that what it gave is what the round allows: a winning gate more than its stake, a losing
    /// one nothing. A narrator that says otherwise is wrong, and no frame is built from it.
    /// </summary>
    private static bool Gives(RouletteGateWin gate, HashSet<int> winning)
    {
        if (gate.Stake < 0 || gate.Returned < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(gate), gate, "A stake and its return are not below 0.");
        }

        if (gate.Stake == 0)
        {
            return gate.Returned == 0 ? false : throw new ArgumentException($"Gate {gate.Gate} returned {gate.Returned} on no stake.", nameof(gate));
        }

        if (winning.Contains(gate.Gate))
        {
            return gate.Returned > gate.Stake ? true : throw new ArgumentException($"Winning gate {gate.Gate} returned {gate.Returned} on {gate.Stake}.", nameof(gate));
        }

        return gate.Returned == 0 ? false : throw new ArgumentException($"Gate {gate.Gate} did not win and returned {gate.Returned} on {gate.Stake}.", nameof(gate));
    }

    private static HashSet<int> WinningSet(RouletteResult result)
    {
        Check(result);
        return [.. result.WinningGates];
    }

    /// <summary>A result the client can show: a number of the wheel, whose own straight gate (the number + 1) is among the winning ones.</summary>
    private static void Check(RouletteResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(result.WinningGates);
        _ = Number(result.Number);
        if (result.WinningGates.Distinct().Count() != result.WinningGates.Count || !result.WinningGates.Contains(result.Number + 1))
        {
            throw new ArgumentException($"Number {result.Number} with winning gates {string.Join(',', result.WinningGates)}.", nameof(result));
        }
    }

    private static int Number(int number) =>
        number is >= 0 and <= RouletteWire.HighestNumber
            ? number
            : throw new ArgumentOutOfRangeException(nameof(number), number, "A number of the wheel is 0 to 36.");

    private static string Amount(KeyValuePair<int, long> gate) =>
        gate.Key.ToString(CultureInfo.InvariantCulture) + ":" + Thousands(gate.Value);

    private static string SeatText(RouletteSeat seat)
    {
        // ':' and ',' separate the fields and the seats: a name holding one would shift every field after it.
        var name = new StringBuilder(seat.DisplayName).Replace(':', ' ').Replace(',', ' ').ToString();
        return string.Create(CultureInfo.InvariantCulture, $"{seat.PlayerId}:{name}:{seat.Avatar}:{Hundredths(seat.Money)}");
    }
}
