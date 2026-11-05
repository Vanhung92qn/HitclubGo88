using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Protocol.Cc30;

namespace Platform.Protocol.Xeng;

/// <summary>
/// Xèng's names on the cc30 wire (docs/HOP-DONG-XENG.md §1–8), each as the client spells it. The frames' own names are the
/// framework's (<see cref="Cc30Wire"/>). Client sources are cited from <c>Client/assets/cc30-xeng-3985/_restored_scripts/</c>
/// (CFG = r000/Config3985.ts, GS = r000/GameState3985.ts, GW = r000/GameWriter3985.ts, GD = r009/GameDirector3985.ts, SRS =
/// r009/ShowResultState3985.ts, CB = r002/CompoBet3985.ts, TH = r001/TableHistory3985.ts) and <c>cc-common/_restored_scripts/</c>
/// (BGS = r023/BTGameState.ts, BGW = r025/BTGameWriter.ts).
/// </summary>
public static class XengWire
{
    /// <summary>The game's service id (CFG:38-41): every request names it. Not its gid, 404.</summary>
    public const string ServiceId = "3985";

    /// <summary>What the history popup sends as gameId (BTPopupHistory.ts:192-211).</summary>
    public const string HistoryGameId = "ktrng_" + ServiceId;

    /// <summary>The one table, numbered as Sicbo's, Baccarat's and Roulette's are (its service id and "000001").</summary>
    public const string TableId = ServiceId + "000001";

    /// <summary>
    /// Who the virtual table's crowd ("a") is settled as among a round's wins: no player's id (ids start at 1). Its wins fly to "a" with every other player who is
    /// not seated; it is nobody, so the JACKPOT board never names it (<see cref="XengFrames.JackpotWinners"/>).
    /// </summary>
    public const long CrowdBettor = 0;

    /// <summary>The channel of the game's room.</summary>
    public const string RoomChannel = "presence-" + ServiceId;

    /// <summary>The channel of the table: the client takes <c>tsu</c> only from a presence channel (GS:219, 232).</summary>
    public const string TableChannel = "presence-" + TableId;

    /// <summary>The seats (CFG:54): seat 1 is always the player, the six others follow <c>ps</c>.</summary>
    public const int SeatCount = 7;

    /// <summary>The bet boxes, 1 to 10 (CFG MAP_BET_BOX): Tài, Xỉu, then the eight pictures.</summary>
    public const int GateCount = 10;

    /// <summary>The ring's cells, 1 to 24 (GW:390-400 <c>s</c>).</summary>
    public const int RingCells = 24;

    /// <summary>The kinds of a ring cell, 1 to 19 (CFG MAP_RESULT_BOX: 18 JACKPOT, 19 LUCKY).</summary>
    public const int HighestKind = 19;

    /// <summary>The history strip's cells (TH:81-109).</summary>
    public const int RoadLength = 15;

    /// <summary>The most cells a result names: the stop, then up to three LUCKY picks (the history shows four icons, PH:200-210).</summary>
    public const int MostResultCells = 4;

    /// <summary>The score's side as the client codes it (CFG:88-92): 20 Xỉu (1–6), 21 the tie (7, both lose), 22 Tài (8–13).</summary>
    public const int SmallCode = 20;

    public const int TieCode = 21;

    public const int BigCode = 22;

    /// <summary><c>j</c>: "&lt;any&gt;:&lt;multiple&gt;" — the client prints what follows the colon (GD:450-454); mandatory: without it the table setup throws.</summary>
    public const string JackpotRate = "1:10";

    /// <summary>The top winners popup's call, under API_URL (BTConfig.ts:248).</summary>
    public const string TopWinnersPath = "action/" + ServiceId + "/getTopWinnersInfo";

    /// <summary>The table's players list, posted under API_URL (BTPopupListUser.ts:151-168).</summary>
    public const string TablePlayersPath = "action/" + ServiceId + "/getTablePlayers";

    /// <summary>The side code of a score of 1 to 13.</summary>
    public static int SideCodeOf(int score) => score switch
    {
        >= 1 and <= 6 => SmallCode,
        7 => TieCode,
        >= 8 and <= 13 => BigCode,
        _ => throw new ArgumentOutOfRangeException(nameof(score), score, "A score is 1 to 13."),
    };
}

/// <summary>One of the seven seats (and the player's own row): <c>externalId:displayName:avatar:money:…</c> (BTPlayerWriter.ts:83-88).</summary>
/// <param name="Money">Whole coins: written in hundredths, as the client multiplies by 100.</param>
public readonly record struct XengSeat(long PlayerId, string DisplayName, string Avatar, long Money);

/// <summary>A past round as the history strip draws it (TH:81-109): the score's side and the kind of the cell the light stopped on.</summary>
/// <param name="SideCode">20, 21 or 22 (<see cref="XengWire.SmallCode"/>…); 21 hides the Tài/Xỉu icon.</param>
/// <param name="Kind">1 to 19: LUCKY shows a four-leaf clover, JACKPOT a crown.</param>
public readonly record struct XengRoadCell(int SideCode, int Kind);

/// <summary>What a table says only when a player joins, catches up or a round begins: its rules, its ring and its recent past.</summary>
/// <param name="GateLimits">The ten limits, gate 1 first, whole coins (<c>mxa</c>, GS:374-389).</param>
/// <param name="BoxReturns">The ten boxes' "1 ăn N", gate 1 first (<c>gr</c>, CB:194-221).</param>
/// <param name="Chips">The chips, whole coins (<c>rob</c>).</param>
/// <param name="Ring">The 24 cells' kinds, cell 1 first (<c>s</c>).</param>
/// <param name="Road">The last settled rounds, NEWEST first, at most <see cref="XengWire.RoadLength"/> (<c>rh</c>).</param>
public sealed record XengTableFacts(
    IReadOnlyList<long> GateLimits,
    IReadOnlyList<int> BoxReturns,
    IReadOnlyList<long> Chips,
    IReadOnlyList<int> Ring,
    IReadOnlyList<XengRoadCell> Road);

/// <summary>
/// The table as a frame tells it: its phase as <c>cs</c>, its money per gate, its seven seats. It has no place for a result: the
/// light's stop goes out with phase 3 alone (<see cref="XengShown"/>, which only the phase 3 and 4 builders take).
/// </summary>
/// <param name="Version">Strictly increasing for every client (GS:234).</param>
/// <param name="Phase">0 to 4 (GameStatesConfig3985).</param>
/// <param name="PhaseEndMilliseconds">
/// The end of THIS phase. Phase 3's and phase 4's depend on the result (LUCKY's picks, JACKPOT's show) and are written at the
/// close: they must not go out before phase 3 (docs/THIET-KE-XENG.md §4.2).
/// </param>
/// <param name="GateTotals">Whole coins per gate: written in hundredths.</param>
public sealed record XengTableState(
    string TableId,
    long Version,
    long GameNumber,
    int PlayerCount,
    IReadOnlyList<XengSeat> Seats,
    int Phase,
    long PhaseStartsMilliseconds,
    long PhaseEndMilliseconds,
    IReadOnlyDictionary<int, long> GateTotals);

/// <summary>A player's own row in the round: its money and its stakes — no result, and no request numbers: Xèng's client sends none.</summary>
/// <param name="Version">Strictly increasing for the client that receives it (GS:177-178, 200-208).</param>
/// <param name="Stakes">Whole coins per gate the player holds in the round (<c>pbd</c>).</param>
public sealed record XengPlayerState(
    long Version,
    long GameNumber,
    string TableId,
    XengSeat Me,
    IReadOnlyDictionary<int, long> Stakes);

/// <summary>
/// What phase 3 reveals and phase 4 keeps (<c>r</c>, <c>gwr</c>): only the phase 3 and 4 builders take one, so no table, phase 0–2
/// <c>tsu</c>, <c>tbr</c>, <c>psu</c> or <c>cbr</c> can carry it.
/// </summary>
/// <param name="Score">1 to 13.</param>
/// <param name="Cells">Where the light stops, then LUCKY's picks in order: 1 to 4 cells of 1 to 24.</param>
/// <param name="WinningGates">Every gate the result pays (<c>gwr</c>); all ten on JACKPOT.</param>
/// <param name="IsJackpot">The light stopped on JACKPOT: phase 4's rows say <c>js</c>, and the client lights no box (GD:449).</param>
/// <param name="RestCell">Where the light stands as it starts (<c>p</c>): the cell the previous round ended on, 1 when there was none.</param>
public sealed record XengShown(int Score, IReadOnlyList<int> Cells, IReadOnlyList<int> WinningGates, bool IsJackpot, int RestCell);

/// <summary>What one player staked on one gate of a round, and what it got back: 0 lost, more than the stake on a win.</summary>
public readonly record struct XengGateWin(int Gate, long Stake, long Returned)
{
    public long Net => Returned - Stake;
}

/// <summary>One player's gates in a finished round, each with its stake and its return.</summary>
public sealed record XengPlayerWins(long PlayerId, string DisplayName, IReadOnlyList<XengGateWin> Gates)
{
    public long Staked => Gates.Sum(gate => gate.Stake);

    public long Returned => Gates.Sum(gate => gate.Returned);
}

/// <summary>What a finished round paid, every player's, as each player's <c>pfe</c> tells it (docs/HOP-DONG-XENG.md §5.6).</summary>
/// <param name="Seated">The seated players, in seat order (their wins fly to their seats).</param>
/// <param name="Players">Every player who held a bet at the close.</param>
public sealed record XengRoundWins(IReadOnlyList<long> Seated, IReadOnlyDictionary<long, XengPlayerWins> Players);

/// <summary>
/// The bets placed since the table's last <c>tbr</c>, as its <c>lbd</c> tells them: a seated player's under its id, everybody else's
/// summed under "a" (BW:23-67).
/// </summary>
public sealed record XengNewBets(IReadOnlyList<XengPlayerBets> Seated, IReadOnlyDictionary<int, long> Others)
{
    public static readonly XengNewBets None = new([], new Dictionary<int, long>());

    public bool IsEmpty => Seated.Count == 0 && Others.Count == 0;
}

/// <summary>One player's money per gate, whole coins.</summary>
public sealed record XengPlayerBets(long PlayerId, IReadOnlyDictionary<int, long> Gates);

/// <summary>
/// The payload (<c>da</c>) of each Xèng message, every key spelled as the client reads it before GS:449-466 renames it (the SHORT
/// names: <c>v</c>, <c>tId</c>, <c>tbd</c>, <c>lbd</c>, <c>cp</c>, <c>gwr</c>, <c>pbd</c>, <c>ttb</c>, <c>tbr</c>, <c>pwr</c>).
/// Money: whole coins in, hundredths written wherever the client multiplies by 100 (<c>tbd</c>, <c>pbd</c>, <c>lbd</c>, <c>brs</c>,
/// <c>tbr</c>, <c>prd</c>, <c>pwr</c>, <c>jpn</c>; a seat's money in <c>ps</c>, <c>pi</c>, <c>psm</c>), whole coins where it does not
/// (<c>mxa</c>, <c>rob</c>, <c>ttb</c>, <c>mn</c>, <c>wam</c>, <c>tam</c>). Stakes are multiples of 1,000 coins and every return a
/// whole multiple of its stake, so every stake-derived hundredths figure is a whole number and the client's <c>100 * Number(…)</c>
/// exact — one that is not is refused (<see cref="Hundredths"/>); a seat's money is any number of coins (<see cref="Balance"/>).
/// </summary>
/// <remarks>
/// 🔴 Xèng's client extends BTGameState itself, not BTGameStateTable as Baccarat's and Roulette's do (docs/HOP-DONG-XENG.md §3):
/// no request numbers (<c>idx</c>), <c>cbr</c> names ONE command id that the client matches whole (GS:169-186), and the result
/// rides the TABLE's <c>tsu</c> of phase 3 (GW:318-326) — there is no <c>pse</c>. A result is a <see cref="XengShown"/>, and
/// only the phase 3 and 4 builders take one.
/// </remarks>
public static class XengFrames
{
    /// <summary>"#" + the game number on six digits at least, as the rules page draws it ("#006604", help_info_Xeng_1.png).</summary>
    public static string GameNumber(long gn) =>
        gn >= 1 ? "#" + gn.ToString("000000", CultureInfo.InvariantCulture) : throw new ArgumentOutOfRangeException(nameof(gn), gn, "A game number is 1 or more.");

    /// <summary>
    /// A balance as hundredths, shortest form (as Baccarat's): 105_940 → "1059.4". A seat's money is any whole number of coins — a
    /// Tài Xỉu payout after rake is not a multiple of 100 — and it is only shown.
    /// </summary>
    public static string Balance(long coins) =>
        (coins / 100m).ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>
    /// A stake or a return as hundredths: 1_000 → "10". Xèng's are multiples of 1,000 coins, so a whole number of hundredths; one that
    /// is not is refused — the bug is upstream.
    /// </summary>
    public static string Hundredths(long coins) =>
        coins % 100 == 0
            ? (coins / 100).ToString(CultureInfo.InvariantCulture)
            : throw new ArgumentException($"{coins} coins are no whole number of hundredths: the client's 100 * Number(…) would not give them back.", nameof(coins));

    /// <summary><c>cs</c>: "phase:starts:end", epoch milliseconds (GS:362-373).</summary>
    public static string Cs(int phase, long startsMilliseconds, long endMilliseconds) =>
        phase is >= 0 and <= 4
            ? string.Create(CultureInfo.InvariantCulture, $"{phase}:{startsMilliseconds}:{endMilliseconds}")
            : throw new ArgumentOutOfRangeException(nameof(phase), phase, "A phase is 0 to 4 (GameStatesConfig3985).");

    /// <summary>"gate:hundredths,…" by ascending gate, zero amounts left out (<c>tbd</c>, <c>pbd</c>).</summary>
    public static string GateAmounts(IReadOnlyDictionary<int, long> coins)
    {
        ArgumentNullException.ThrowIfNull(coins);
        return string.Join(',', coins.Where(p => p.Value != 0).OrderBy(p => p.Key)
            .Select(p => string.Create(CultureInfo.InvariantCulture, $"{Gate(p.Key)}:{Hundredths(p.Value)}")));
    }

    /// <summary>The seats: "id:name:avatar:hundredths:" each (the empty fifth field is the rank).</summary>
    public static string Seats(IEnumerable<XengSeat> seats)
    {
        ArgumentNullException.ThrowIfNull(seats);
        return string.Join(',', seats.Select(seat => SeatText(seat) + ":"));
    }

    /// <summary>
    /// The player's own row: "id:name:avatar:hundredths:0:" — its fifth field is read whole as <c>uenv</c> (GS:437-442), 0 as every
    /// cc30 game sends it.
    /// </summary>
    public static string PlayerInfo(XengSeat me) => SeatText(me) + ":0:";

    /// <summary>
    /// <c>gr</c>: "gate|1:N,…", gate 1 first — the box prints "1:N" as "xN" (Betitem3985.ts:106-108). All ten: a box without one
    /// keeps a blank rate.
    /// </summary>
    public static string BoxRates(IReadOnlyList<int> returns)
    {
        ArgumentNullException.ThrowIfNull(returns);
        RequireAllGates(returns.Count, nameof(returns));
        return string.Join(',', returns.Select((rate, i) => rate > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{i + 1}|1:{rate}")
            : throw new ArgumentOutOfRangeException(nameof(returns), rate, "A box's return is above 0.")));
    }

    /// <summary>
    /// <c>mxa</c>: "gate:limit,…" in whole coins, gate 1 first (GS:374-389). All ten: the client builds its gates from it and refuses
    /// to bet one it lacks ("Cannot found BettingGate", bt-betting-gate-manager.ts:51-52); without it no gate exists at all.
    /// </summary>
    public static string GateLimits(IReadOnlyList<long> limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        RequireAllGates(limits.Count, nameof(limits));
        return string.Join(',', limits.Select((limit, i) => limit > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{i + 1}:{limit}")
            : throw new ArgumentOutOfRangeException(nameof(limits), limit, "A gate's limit is above 0.")));
    }

    /// <summary><c>s</c>: the ring, "cell:kind,…" for the 24 cells, cell 1 first (GW:390-400; RS:196-210).</summary>
    public static string Ring(IReadOnlyList<int> kinds)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        if (kinds.Count != XengWire.RingCells || kinds.Any(kind => kind is < 1 or > XengWire.HighestKind))
        {
            throw new ArgumentException("The ring is 24 cells, each of a kind 1 to 19.", nameof(kinds));
        }

        return string.Join(',', kinds.Select((kind, i) => string.Create(CultureInfo.InvariantCulture, $"{i + 1}:{kind}")));
    }

    /// <summary><c>rh</c>: "side:kind,…" NEWEST first — the client reverses it and lights the last one (TH:81-109, 132).</summary>
    public static string Road(IReadOnlyList<XengRoadCell> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        if (newestFirst.Count > XengWire.RoadLength)
        {
            throw new ArgumentException($"The history strip holds {XengWire.RoadLength} rounds.", nameof(newestFirst));
        }

        return string.Join(',', newestFirst.Select(cell =>
            cell.SideCode is XengWire.SmallCode or XengWire.TieCode or XengWire.BigCode && cell.Kind is >= 1 and <= XengWire.HighestKind
                ? string.Create(CultureInfo.InvariantCulture, $"{cell.SideCode}:{cell.Kind}")
                : throw new ArgumentException($"A history cell is a side 20–22 and a kind 1–19 ({cell.SideCode}:{cell.Kind}).", nameof(newestFirst))));
    }

    /// <summary>
    /// <c>r</c>: "score|side:cell,cell,…" — the stop, then LUCKY's picks in order (GW:373-388; RS:282-293, 411-437). Never before
    /// phase 3: only the phase 3 and 4 builders call it.
    /// </summary>
    public static string Result(XengShown shown)
    {
        Check(shown);
        return string.Create(CultureInfo.InvariantCulture, $"{shown.Score}|{XengWire.SideCodeOf(shown.Score)}:")
            + string.Join(',', shown.Cells.Select(cell => cell.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary><c>gwr</c>: the winning gates, ascending, "," between; all ten on JACKPOT (FS:182-187).</summary>
    public static string WinningGates(XengShown shown)
    {
        Check(shown);
        return string.Join(',', shown.WinningGates.Order().Select(gate => gate.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// <c>brs</c>: the recipient's own boxes that won, "gate:net hundredths:w", ascending — the box shows "+net" (CB:237-253). A
    /// losing box is left out: the client shows nothing for it.
    /// </summary>
    public static string BoxResults(XengShown shown, XengPlayerWins? own)
    {
        var winning = WinningSet(shown);
        return own is null
            ? string.Empty
            : string.Join(',', Won(own, winning).Select(gate => string.Create(CultureInfo.InvariantCulture, $"{gate.Gate}:{Hundredths(gate.Net)}:w")));
    }

    /// <summary>
    /// <c>tbr</c> of <c>pfe</c>: each winning gate's NET payout over the whole table, "gate:hundredths,…" — the chips that fly from
    /// the house into the box (FS:92-101).
    /// </summary>
    public static string TableNet(XengShown shown, XengRoundWins wins)
    {
        var winning = WinningSet(shown);
        ArgumentNullException.ThrowIfNull(wins);
        var net = new SortedDictionary<int, long>();
        foreach (var gate in wins.Players.Values.SelectMany(player => Won(player, winning)))
        {
            net[gate.Gate] = net.GetValueOrDefault(gate.Gate) + gate.Net;
        }

        return string.Join(',', net.Where(p => p.Value > 0).Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Key}:{Hundredths(p.Value)}")));
    }

    /// <summary>
    /// <c>prd</c>: what flies from the boxes to each seat, "id:gate|gross;…", then to everybody else ("a:gate|gross;…"), then to the
    /// recipient — always last, even empty (FS:103-123). GROSS: the stake with its win; the client clears every chip of the table
    /// first, so a stake that is not listed here vanishes instead of coming home.
    /// </summary>
    public static string Payouts(XengShown shown, XengRoundWins wins, long recipientId)
    {
        var winning = WinningSet(shown);
        var (seated, others, own) = Parties(wins, recipientId);
        var prd = seated
            .Where(player => Won(player, winning).Any())
            .Select(player => player.PlayerId.ToString(CultureInfo.InvariantCulture) + ":" + Returns(Won(player, winning)))
            .ToList();
        var crowd = new SortedDictionary<int, long>();
        foreach (var gate in others.SelectMany(player => Won(player, winning)))
        {
            crowd[gate.Gate] = crowd.GetValueOrDefault(gate.Gate) + gate.Returned;
        }

        if (crowd.Count > 0)
        {
            prd.Add("a:" + string.Join(';', crowd.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Key}|{Hundredths(p.Value)}"))));
        }

        prd.Add(recipientId.ToString(CultureInfo.InvariantCulture) + ":" + (own is null ? string.Empty : Returns(Won(own, winning))));
        return string.Join(',', prd);

        static string Returns(IEnumerable<XengGateWin> gates) =>
            string.Join(';', gates.Select(g => string.Create(CultureInfo.InvariantCulture, $"{g.Gate}|{Hundredths(g.Returned)}")));
    }

    /// <summary>
    /// <c>pwr</c>: each seat's win, "id:gross" in hundredths; then everybody else's under "a"; then the recipient's own whenever it
    /// bet — the client skips its own id in the list but builds its own line ("+wam") only from a <c>pwr</c> that is not empty
    /// (BGW:152-181). Xèng gives nothing back on a loss: there is no second figure.
    /// </summary>
    public static string PlayerWins(XengShown shown, XengRoundWins wins, long recipientId)
    {
        var winning = WinningSet(shown);
        var (seated, others, own) = Parties(wins, recipientId);
        var pwr = new List<string>();
        foreach (var player in seated)
        {
            var won = Won(player, winning).Sum(gate => gate.Returned);
            if (won > 0)
            {
                pwr.Add(player.PlayerId.ToString(CultureInfo.InvariantCulture) + ":" + Hundredths(won));
            }
        }

        var crowdWon = others.SelectMany(player => Won(player, winning)).Sum(gate => gate.Returned);
        if (crowdWon > 0)
        {
            pwr.Add("a:" + Hundredths(crowdWon));
        }

        if (own is not null && own.Gates.Any(gate => gate.Stake > 0))
        {
            pwr.Add(recipientId.ToString(CultureInfo.InvariantCulture) + ":" + Hundredths(Won(own, winning).Sum(gate => gate.Returned)));
        }

        return string.Join(',', pwr);
    }

    /// <summary>
    /// <c>jpn</c>: a JACKPOT round's winners, "id:name:won hundredths,…|count" (GW:416-437): the names board shows them, and the
    /// recipient's own win rolls in its JACKPOT effect (<c>wam</c>, JP:65-90). Empty outside a JACKPOT round. The virtual table's crowd
    /// (<see cref="XengWire.CrowdBettor"/>) is nobody: never on the board.
    /// </summary>
    public static string JackpotWinners(XengShown shown, XengRoundWins wins)
    {
        var winning = WinningSet(shown);
        ArgumentNullException.ThrowIfNull(wins);
        if (!shown.IsJackpot)
        {
            return string.Empty;
        }

        var winners = wins.Players.Values
            .Where(player => player.PlayerId != XengWire.CrowdBettor)
            .Select(player => (player, won: Won(player, winning).Sum(gate => gate.Returned)))
            .Where(pair => pair.won > 0)
            .OrderByDescending(pair => pair.won)
            .ThenBy(pair => pair.player.PlayerId)
            .ToList();
        return string.Join(',', winners.Select(pair => string.Create(
                   CultureInfo.InvariantCulture,
                   $"{pair.player.PlayerId}:{NameOnTheWire(pair.player.DisplayName)}:{Hundredths(pair.won)}")))
               + "|" + winners.Count.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The table, as a join or a catch-up gives it (<c>nlr</c>, <c>mst</c>; GW:101-230): its state, its rules, its ring, its chips,
    /// its history — and, from phase 3 on, the result (<see cref="WithShown"/>). A table in phase 3 or 4 without its result is
    /// refused: the client would draw an empty light and its finish would throw.
    /// </summary>
    public static JsonObject Table(XengTableState state, XengTableFacts facts, XengShown? shown)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var table = TableUpdate(state, shown);
        WriteRules(table, facts);
        table["rob"] = string.Join(',', facts.Chips.Select(chip => chip > 0
            ? chip.ToString(CultureInfo.InvariantCulture)
            : throw new ArgumentOutOfRangeException(nameof(facts), chip, "A chip is above 0.")));
        table["gr"] = BoxRates(facts.BoxReturns);
        table["s"] = Ring(facts.Ring);
        table["j"] = XengWire.JackpotRate;
        return table;
    }

    /// <summary>
    /// <c>tsu</c> of a new round's phase 0: the table with its limits and its history. The client clears the round on the new game
    /// number, puts the light back (GW:357-359), and rebuilds its gates from <c>mxa</c> (GS:374) — so a phase 0 without them is
    /// refused.
    /// </summary>
    public static JsonObject NewRound(XengTableState state, XengTableFacts facts)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(facts);
        if (state.Phase != 0)
        {
            throw new ArgumentException("A new round is told in phase 0.", nameof(state));
        }

        var table = TableUpdate(state, null);
        WriteRules(table, facts);
        return table;
    }

    /// <summary>
    /// <c>tsu</c>: the table entered a phase ({tId, v, gn, cp, ps, cs, tbd}, GS:209-245; GW:282-347). Phase 3 and 4 carry the result
    /// — <c>r</c>, with <c>p</c> in phase 3 and <c>gwr</c> in phase 4 — and only they may: <paramref name="shown"/> is required
    /// there and refused before.
    /// </summary>
    public static JsonObject TableUpdate(XengTableState state, XengShown? shown)
    {
        ArgumentNullException.ThrowIfNull(state);
        _ = Cs(state.Phase, state.PhaseStartsMilliseconds, state.PhaseEndMilliseconds);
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
        return WithShown(table, state.Phase, shown);
    }

    /// <summary>
    /// <c>tbr</c>: the table while it takes bets ({tId, v, gn, tbd, lbd, psm}, BW:23-67) — its money per gate, the bets placed since
    /// the last one, and the seated players' money "id:hundredths,…". <paramref name="version"/> may not move by more than one from
    /// the last <c>tbr</c> a client got this round (GS:193-194): count it per client.
    /// </summary>
    public static JsonObject TableBetting(
        string tableId,
        long version,
        long gameNumber,
        IReadOnlyDictionary<int, long> gateTotals,
        XengNewBets newBets,
        IReadOnlyList<XengSeat> seats)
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
            ["psm"] = string.Join(',', seats.Select(seat => string.Create(CultureInfo.InvariantCulture, $"{seat.PlayerId}:{Balance(seat.Money)}"))),
        };
    }

    /// <summary><c>psu</c>: the seats or the count changed ({v, ps, cp}).</summary>
    public static JsonObject PlayerList(long version, IReadOnlyList<XengSeat> seats, int playerCount) => new()
    {
        ["v"] = version,
        ["ps"] = Seats(seats),
        ["cp"] = playerCount,
    };

    /// <summary>
    /// The player's own row: {v, gn, tId, pi, mn}; <c>pbd</c> and <c>ttb</c> once it holds stakes (GW:113-117, 144-153). No
    /// <c>cs</c>, no <c>idx</c>, and nothing of the result.
    /// </summary>
    public static JsonObject Player(XengPlayerState player)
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

        return row;
    }

    /// <summary>
    /// The player's row for a join or catch-up in phase 4: its row with the phase's <c>cs</c> and the wins as <c>pfe</c> gives them —
    /// the catch-up replays the finish from it when the game number is its own (GW:267-270, 485-591).
    /// </summary>
    public static JsonObject PlayerInFinish(XengPlayerState player, long startsMilliseconds, long endMilliseconds, XengShown shown, XengRoundWins wins)
    {
        var row = Player(player);
        row["cs"] = Cs(4, startsMilliseconds, endMilliseconds);
        WriteWins(row, shown, wins, player.Me.PlayerId);
        return row;
    }

    /// <summary>
    /// <c>nlr</c>: the join's answer — the player's row under its user id, the table under its id, keyed as BGS:538-569 reads them,
    /// with <c>cId</c> the join's command id.
    /// </summary>
    public static JsonObject JoinResult(string userId, XengPlayerState player, JsonObject row, JsonObject table, string commandId)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(table);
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
            ["groupId"] = XengWire.ServiceId,
            ["serviceId"] = XengWire.ServiceId,
            ["gc"] = XengWire.RoomChannel,
            ["cId"] = commandId,
        };
    }

    /// <summary><c>mst</c>: the answer to <c>glt</c> — player and table as a join gives them, with both <c>cId</c> and <c>commandId</c>.</summary>
    public static JsonObject MultiState(string userId, string tableId, JsonObject row, JsonObject table, string commandId)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);
        ArgumentException.ThrowIfNullOrEmpty(tableId);
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(table);
        return new JsonObject
        {
            [userId] = row,
            [tableId] = table,
            ["cId"] = commandId,
            ["commandId"] = commandId,
        };
    }

    /// <summary>
    /// <c>cbr</c>: the bet of ONE command id is in — the player's row with <c>cId</c> that command id (GS:169-186). 🔴 The client looks
    /// <c>cId</c> up WHOLE among its pending commands (GS:173-175): two ids joined with ";" match none, and both stay pending until
    /// betting closes. One frame per command.
    /// </summary>
    public static JsonObject BetResult(XengPlayerState player, string commandId)
    {
        ArgumentException.ThrowIfNullOrEmpty(commandId);
        if (commandId.Contains(';', StringComparison.Ordinal))
        {
            throw new ArgumentException("A cbr names one command id: the client matches cId whole.", nameof(commandId));
        }

        var row = Player(player);
        row["cId"] = commandId;
        return row;
    }

    /// <summary>
    /// <c>pfe</c>: phase 4, private, after the settlement ({cs, v, gn, tId, gwr, brs, pwr, tbr, prd, wam, tam, ttb?, jpn?, js?}; GW:485-591;
    /// FS:68-187). The client takes it only with the table's <c>gn</c> and a higher <c>v</c> (GS:200-208). The recipient's own:
    /// <c>wam</c> what its winning gates returned, <c>tam</c> 0 (Xèng gives nothing back), whole coins.
    /// </summary>
    public static JsonObject Finish(
        long version,
        long gameNumber,
        string tableId,
        long startsMilliseconds,
        long endMilliseconds,
        XengShown shown,
        XengRoundWins wins,
        long recipientId)
    {
        var finish = new JsonObject
        {
            ["cs"] = Cs(4, startsMilliseconds, endMilliseconds),
            ["v"] = version,
            ["gn"] = GameNumber(gameNumber),
            ["tId"] = tableId,
        };
        WriteWins(finish, shown, wins, recipientId);
        return finish;
    }

    /// <summary><c>ep</c> (<see cref="Cc30Frames.Error"/>).</summary>
    public static JsonArray Error(string code, string? commandId) => Cc30Frames.Error(code, commandId);

    /// <summary>The wallet (<see cref="Cc30Frames.Wallet"/>).</summary>
    public static JsonObject Wallet(long amount, long version, long readAtMilliseconds, string? commandId = null) =>
        Cc30Frames.Wallet(amount, version, readAtMilliseconds, commandId);

    /// <summary>The result's fields of a phase 3 or 4 table: <c>r</c>, then <c>p</c> in phase 3 and <c>gwr</c> in phase 4; nothing before.</summary>
    private static JsonObject WithShown(JsonObject table, int phase, XengShown? shown)
    {
        if (phase < 3)
        {
            return shown is null
                ? table
                : throw new ArgumentException($"A phase {phase} table carries no result: the light's stop goes out with phase 3.", nameof(shown));
        }

        if (shown is null)
        {
            throw new ArgumentException($"A phase {phase} table carries its result: without r the client draws no light and its finish throws.", nameof(shown));
        }

        table["r"] = Result(shown);
        if (phase == 3)
        {
            table["p"] = shown.RestCell;
        }
        else
        {
            table["gwr"] = WinningGates(shown);
        }

        return table;
    }

    /// <summary>The rules a table repeats on a join and on each new round: <c>mxa</c> and the history strip.</summary>
    private static void WriteRules(JsonObject table, XengTableFacts facts)
    {
        table["mxa"] = GateLimits(facts.GateLimits);
        table["rh"] = Road(facts.Road);
    }

    /// <summary>The finish's fields, as <c>pfe</c> and the phase-4 row carry them.</summary>
    private static void WriteWins(JsonObject frame, XengShown shown, XengRoundWins wins, long recipientId)
    {
        var winning = WinningSet(shown);
        ArgumentNullException.ThrowIfNull(wins);
        var own = wins.Players.GetValueOrDefault(recipientId);
        frame["gwr"] = WinningGates(shown);
        frame["brs"] = BoxResults(shown, own);
        frame["pwr"] = PlayerWins(shown, wins, recipientId);
        frame["tbr"] = TableNet(shown, wins);
        frame["prd"] = Payouts(shown, wins, recipientId);
        frame["wam"] = own is null ? 0 : Won(own, winning).Sum(gate => gate.Returned);
        frame["tam"] = 0;
        if (own is not null && own.Staked > 0)
        {
            frame["ttb"] = own.Staked;
        }

        if (shown.IsJackpot)
        {
            frame["jpn"] = JackpotWinners(shown, wins);
            frame["js"] = 1;
        }
    }

    private static string SeatText(XengSeat seat) =>
        string.Create(CultureInfo.InvariantCulture, $"{seat.PlayerId}:{NameOnTheWire(seat.DisplayName)}:{NameOnTheWire(seat.Avatar)}:{Balance(seat.Money)}");

    /// <summary>A name inside a "a:b:c,…" field: its own separators would cut it, so they are left out.</summary>
    private static string NameOnTheWire(string text) =>
        string.Concat((text ?? string.Empty).Where(c => c is not (':' or ',' or '|' or ';')));

    private static IEnumerable<XengGateWin> Won(XengPlayerWins player, HashSet<int> winning) =>
        player.Gates.Where(gate => winning.Contains(gate.Gate) && gate.Returned > 0).OrderBy(gate => gate.Gate);

    private static (List<XengPlayerWins> Seated, List<XengPlayerWins> Others, XengPlayerWins? Own) Parties(XengRoundWins wins, long recipientId)
    {
        ArgumentNullException.ThrowIfNull(wins);
        var seatedIds = wins.Seated.ToHashSet();
        var seated = wins.Seated.Where(id => id != recipientId && wins.Players.ContainsKey(id)).Select(id => wins.Players[id]).ToList();
        var others = wins.Players.Values.Where(player => player.PlayerId != recipientId && !seatedIds.Contains(player.PlayerId)).OrderBy(player => player.PlayerId).ToList();
        return (seated, others, wins.Players.GetValueOrDefault(recipientId));
    }

    private static HashSet<int> WinningSet(XengShown shown)
    {
        Check(shown);
        return [.. shown.WinningGates];
    }

    private static void Check(XengShown shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        _ = XengWire.SideCodeOf(shown.Score);
        if (shown.Cells.Count is < 1 or > XengWire.MostResultCells || shown.Cells.Any(cell => cell is < 1 or > XengWire.RingCells))
        {
            throw new ArgumentException("A result names 1 to 4 cells of 1 to 24.", nameof(shown));
        }

        if (shown.WinningGates.Any(gate => gate is < 1 or > XengWire.GateCount) || shown.WinningGates.Distinct().Count() != shown.WinningGates.Count)
        {
            throw new ArgumentException("A result's winning gates are distinct gates 1 to 10.", nameof(shown));
        }

        if (shown.IsJackpot && shown.WinningGates.Count != XengWire.GateCount)
        {
            throw new ArgumentException("JACKPOT wins every gate.", nameof(shown));
        }

        if (shown.RestCell is < 1 or > XengWire.RingCells)
        {
            throw new ArgumentException("The light rests on a cell 1 to 24.", nameof(shown));
        }
    }

    private static int Gate(int gate) =>
        gate is >= 1 and <= XengWire.GateCount ? gate : throw new ArgumentOutOfRangeException(nameof(gate), gate, "A gate is 1 to 10.");

    private static void RequireAllGates(int count, string name)
    {
        if (count != XengWire.GateCount)
        {
            throw new ArgumentException($"All ten gates, gate 1 first ({count} given).", name);
        }
    }
}
