using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Protocol.Cc30;

namespace Platform.Protocol.Keno;

/// <summary>
/// Keno's names on the cc30 wire (docs/HOP-DONG-KENO.md §1–7), each as the client spells it. The frames' own names are the framework's
/// (<see cref="Cc30Wire"/>). Client sources are cited from <c>Client/assets/cc30-keno-3995/_restored_scripts/</c> (CFG = r000/Config3995.ts,
/// GW = r000/GameWriter3995.ts, GS = r000/GameState3995.ts, PHI = r009/PopupHistory3995.ts) and <c>cc-common/_restored_scripts/</c>
/// (BGS = r023/BTGameState.ts).
/// </summary>
public static class KenoWire
{
    /// <summary>The game's service id (CFG:34-37, <c>gameID = "3995"</c>): every request names it.</summary>
    public const string ServiceId = "3995";

    /// <summary>What the history and statistics popups send as gameId — and the jackpot history as serviceId: "ktrng_" + GAME_ID (PHI:302).</summary>
    public const string HistoryGameId = "ktrng_" + ServiceId;

    /// <summary>The one table, numbered as Sicbo's is (its service id and "000001").</summary>
    public const string TableId = ServiceId + "000001";

    /// <summary>The channel of the game's room (BGS:665: PRESENCE_CHANNEL_PREFIX + serviceId).</summary>
    public const string RoomChannel = "presence-" + ServiceId;

    /// <summary>The channel of the table.</summary>
    public const string TableChannel = "presence-" + TableId;

    /// <summary>The seats (the framework's MAX_SEAT, which Keno keeps: docs/HOP-DONG-KENO.md §1).</summary>
    public const int SeatCount = 7;

    /// <summary>The side gates, 1 to 20 (CFG MAP_BET_BOX).</summary>
    public const int GateCount = 20;

    /// <summary><c>mxa</c>'s 21st key: the limit on the tickets of one set of numbers (betting-gate-manager3995.ts:131-153).</summary>
    public const int TicketKey = 21;

    /// <summary>How many past rounds the table's road shows (<c>rh</c>; TableHistory3995.ts:78-133): a thirteenth throws.</summary>
    public const int RoadLength = 12;

    /// <summary>The bet-number request: a ticket order (GS:153-178).</summary>
    public const string BuyTickets = "bet-number-request";

    /// <summary>The statistics popup's call, under API_URL — Roulette's path too: routed by its gameId (docs/HOP-DONG-KENO.md §7.3).</summary>
    public const string StatisticPath = "history/getStatisticHistoryFull";

    /// <summary>The jackpot history popup's call, under API_URL — Roulette's path too: routed by its serviceId (§7.4).</summary>
    public const string JackpotHistoryPath = "jackpothistory/rng";

    /// <summary>The names a pop's notice (<c>jpp</c>) and a history row (<c>pl</c>) list: the core's (JackpotStore.WinnersShown).</summary>
    public const int JackpotWinnersShown = 25;

    /// <summary>The history's rows a page (Config3995.ts DEFAULT_JP_NUMBER_ITEM: a fifth row is an error, PJ:198-206).</summary>
    public const int JackpotHistoryPage = 4;

    /// <summary>The history's <c>jpType</c>: GRAND is the eight-number jackpot, MAJOR the six (Config3995.ts:119-121; PJ:255-259).</summary>
    public static string JackpotType(int tier) => tier switch
    {
        6 => "MAJOR",
        8 => "GRAND",
        _ => throw new ArgumentOutOfRangeException(nameof(tier), tier, "Keno's jackpots are of six and of eight numbers."),
    };

    /// <summary>The top winners popup's call, under API_URL (§7.5).</summary>
    public const string TopWinnersPath = "action/" + ServiceId + "/getTopWinnersInfo";

    /// <summary>The table's players list, posted under API_URL (§7.6).</summary>
    public const string TablePlayersPath = "action/" + ServiceId + "/getTablePlayers";

    /// <summary>The saved sets of numbers, posted under API_URL (CFG:142-145; §7.7).</summary>
    public const string SavedNumbersPath = "action/" + ServiceId + "/getSaveNumbers";
}

/// <summary>One of the seven seats (and the player's own row): <c>externalId:displayName:avatar:money:…</c> (PlayerWriter, docs/HOP-DONG-KENO.md §5).</summary>
/// <param name="Money">Whole coins: written in hundredths, as the client multiplies by 100.</param>
public readonly record struct KenoSeat(long PlayerId, string DisplayName, string Avatar, long Money);

/// <summary>A ticket a player holds in the round: its number, its numbers rising, its price in whole coins (a multiple of 1,000).</summary>
public sealed record KenoTicket(int Index, IReadOnlyList<int> Numbers, long Amount);

/// <summary>One line of the ticket table: a ticket of <see cref="Numbers"/> numbers, <see cref="Hits"/> of them drawn, returns <see cref="ReturnHundredths"/> hundredths of its stake.</summary>
public readonly record struct KenoTicketRate(int Numbers, int Hits, int ReturnHundredths);

/// <summary>
/// One of the two "soi số" boxes (<c>hn</c>): the round's tickets of six or of eight numbers, and the numbers picked most among them, in
/// three bands — each band one of the three colour pictures (docs/HOP-DONG-KENO.md §5; Games.Keno.TicketBoard).
/// </summary>
public sealed record KenoTicketBoardLine(int Tier, int Tickets, IReadOnlyList<IReadOnlyList<int>> Bands);

/// <summary>A settled round as the table shows the PAST: its ten balls in the order they fell, their total, its Tài 1 / Xỉu 2 / 205 3 code.</summary>
public sealed record KenoPastRound(IReadOnlyList<int> Balls, int Total, int TaiXiuCode);

/// <summary>What a table says only when a player joins, catches up or a round begins: its rules and its recent past.</summary>
/// <param name="GateLimits">The twenty limits, gate 1 first, whole coins (<c>mxa</c> 1..20).</param>
/// <param name="TicketLimit">The limit on the tickets of one set of numbers, whole coins (<c>mxa</c> 21).</param>
/// <param name="GateReturns">The twenty listed returns ("1 ăn N"), gate 1 first, in hundredths (<c>gr</c>).</param>
/// <param name="TicketRates">The eighteen lines of the ticket table, in the order the client fills them (<c>er</c>).</param>
/// <param name="Chips">The side gates' chips, whole coins (<c>rob</c>; written in thousands).</param>
/// <param name="TicketSteps">The ticket panel's steps, whole coins (<c>ron</c>; written in thousands).</param>
/// <param name="Road">The last settled rounds' Tài 1 / Xỉu 2 / 205 3 codes, NEWEST first, at most <see cref="KenoWire.RoadLength"/> (<c>rh</c>).</param>
/// <param name="Last">The last settled round (<c>lhr</c>, <c>lrb</c>); null before the first.</param>
/// <param name="Hot">The balls drawn most lately (<c>hc</c>, its first half).</param>
/// <param name="Cold">The balls drawn least lately (<c>hc</c>, its second half).</param>
public sealed record KenoTableFacts(
    IReadOnlyList<long> GateLimits,
    long TicketLimit,
    IReadOnlyList<int> GateReturns,
    IReadOnlyList<KenoTicketRate> TicketRates,
    IReadOnlyList<long> Chips,
    IReadOnlyList<long> TicketSteps,
    IReadOnlyList<int> Road,
    KenoPastRound? Last,
    IReadOnlyList<int> Hot,
    IReadOnlyList<int> Cold);

/// <summary>
/// The table as a frame tells it: its phase as <c>cs</c>, its money per side gate, its seven seats. It has no place for a result: the balls,
/// the winning gates and the wins go out in the phase-3 and phase-4 frames alone, from <see cref="KenoReveal"/> and <see cref="KenoRoundWins"/>.
/// </summary>
/// <param name="Version">Strictly increasing for every client (BTGameStateTable.ts:209-224).</param>
/// <param name="GateTotals">Whole coins per side gate: written in hundredths. Tickets are on no gate.</param>
/// <param name="Jackpots">The two jackpots' meters (<c>ja</c>), while they run; null: no meter.</param>
public sealed record KenoTableState(
    string TableId,
    long Version,
    long GameNumber,
    int PlayerCount,
    IReadOnlyList<KenoSeat> Seats,
    int Phase,
    long PhaseStartsMilliseconds,
    long PhaseEndMilliseconds,
    IReadOnlyDictionary<int, long> GateTotals,
    KenoJackpotMeters? Jackpots = null);

/// <summary>A player's own row in the round: its money, its side stakes, its numbering, its tickets — no result.</summary>
/// <param name="Version">Strictly increasing for the client that receives it (BTGameStateTable.ts:248-263; GS:226-227).</param>
/// <param name="Stakes">Whole coins per side gate the player holds in the round (<c>pbd</c>).</param>
/// <param name="Index"><c>curIdx</c> of <c>idx</c> "curIdx:lastIdx" (BTGameStateTable.ts:488-495).</param>
/// <param name="LastIndex"><c>lastIdx</c>: every request numbered at or below it is answered (BTGameStateTable.ts:423-441).</param>
/// <param name="Tickets">Every ticket the player holds in the round (<c>bn</c>), by index.</param>
public sealed record KenoPlayerState(
    long Version,
    long GameNumber,
    string TableId,
    KenoSeat Me,
    IReadOnlyDictionary<int, long> Stakes,
    long Index,
    long LastIndex,
    IReadOnlyList<KenoTicket> Tickets);

/// <summary>
/// What phase 3 reveals: the ten balls in the order they fall, their total and code, the gates they win, the balls that make a gate sure
/// on the way, and the previous round's balls the tray gives back first. Only the phase-3 and phase-4 builders take it — the host builds one
/// from a round whose reveal time has come (docs/THIET-KE-KENO.md §4.8).
/// </summary>
/// <param name="Balls">The ten balls in the order they fall (<c>br</c>).</param>
/// <param name="WinningGates">Every side gate the balls win, whether anyone bet on it or not (<c>gwr</c>).</param>
/// <param name="SureWins">For each ball that makes gates sure as it falls, those gates (<c>sw</c>), in the order the balls fall.</param>
/// <param name="PreviousBalls">The previous round's balls in the order the tray holds them, rising (<c>lbr</c>); empty when there was none.</param>
public sealed record KenoReveal(
    IReadOnlyList<int> Balls,
    int Total,
    int TaiXiuCode,
    IReadOnlyList<int> WinningGates,
    IReadOnlyList<KenoSureWin> SureWins,
    IReadOnlyList<int> PreviousBalls);

/// <summary>A ball and the gates its fall makes sure (<c>sw</c>).</summary>
public sealed record KenoSureWin(int Ball, IReadOnlyList<int> Gates);

/// <summary>What one player staked on one side gate of a round, and what it got back: 0 lost, more on a win (no gate gives the stake back).</summary>
public readonly record struct KenoGateWin(int Gate, long Stake, long Returned)
{
    public long Net => Returned - Stake;
}

/// <summary>
/// What one ticket hit and got back: <see cref="Matched"/> its numbers that fell (rising), <see cref="Threshold"/> the fewest hits that pay a
/// ticket of its size — the client lights a ticket at that many and shows "near win" one before (GW:1160-1176). <see cref="Jackpot"/>: the tier
/// (6, 8) of the jackpot the ticket won, every number of it drawn — only in a round that popped that tier (docs/THIET-KE-KENO.md §4.15).
/// </summary>
public sealed record KenoTicketWin(int Index, IReadOnlyList<int> Matched, int Threshold, long Stake, long Returned, int? Jackpot = null)
{
    public long Net => Returned - Stake;
}

/// <summary>One player's round: its side gates and its tickets, each with its stake and its return.</summary>
public sealed record KenoPlayerWins(long PlayerId, IReadOnlyList<KenoGateWin> Gates, IReadOnlyList<KenoTicketWin> Tickets)
{
    /// <summary>Everything the round gave back to the player, side gates and tickets (<c>wam</c>, <c>pwr</c>).</summary>
    public long Returned => Gates.Sum(gate => gate.Returned) + Tickets.Sum(ticket => ticket.Returned);

    /// <summary>Everything the player staked in the round.</summary>
    public long Staked => Gates.Sum(gate => gate.Stake) + Tickets.Sum(ticket => ticket.Stake);
}

/// <summary>The two jackpots' meters as <c>ja</c> tells them, whole coins: the client shows them as they come (GD:631-636, 765-772).</summary>
public sealed record KenoJackpotMeters(long Six, long Eight);

/// <summary>A name a popped jackpot was shared to, as the frames tell it: its share in whole coins and the numbers of the ticket it won with.</summary>
public sealed record KenoJackpotWinner(long PlayerId, string DisplayName, string Avatar, long Won, IReadOnlyList<int> Numbers);

/// <summary>
/// A round's popped jackpot as <c>pfe</c> tells it (docs/HOP-DONG-KENO.md §9): its <see cref="Tier"/> (6, 8); <see cref="Shown"/> the names the
/// notice lists, the largest share first (<see cref="KenoWire.JackpotWinnersShown"/> at most); <see cref="Players"/> every real player's share, by id —
/// each told its own (<c>jpw</c>, <c>jpn</c>), however many share.
/// </summary>
public sealed record KenoJackpotPop(int Tier, IReadOnlyList<KenoJackpotWinner> Shown, IReadOnlyDictionary<long, KenoJackpotWinner> Players);

/// <summary>What phase 4 tells of the jackpots: the meters after the round (<c>ja</c>), and its pop, if it popped.</summary>
public sealed record KenoJackpotShown(KenoJackpotMeters? Meters, KenoJackpotPop? Pop);

/// <summary>What a finished round paid, every player's, as each player's <c>pfe</c> tells it.</summary>
/// <param name="Seated">The seated players, in seat order (their wins fly to their seats).</param>
/// <param name="Players">Every player who bet or bought in the round.</param>
public sealed record KenoRoundWins(IReadOnlyList<long> Seated, IReadOnlyDictionary<long, KenoPlayerWins> Players);

/// <summary>
/// The bets placed since the table's last <c>tbr</c>, as its <c>lbd</c> tells them: a seated player's under its id, everybody else's summed
/// under "a" (BetWriter, as Sicbo's). Side gates only.
/// </summary>
public sealed record KenoNewBets(IReadOnlyList<KenoPlayerBets> Seated, IReadOnlyDictionary<int, long> Others)
{
    public static readonly KenoNewBets None = new([], new Dictionary<int, long>());

    public bool IsEmpty => Seated.Count == 0 && Others.Count == 0;
}

/// <summary>One player's money per side gate, whole coins.</summary>
public sealed record KenoPlayerBets(long PlayerId, IReadOnlyDictionary<int, long> Gates);

/// <summary>
/// The payload (<c>da</c>) of each Keno message, every key spelled as the client reads it before GameState3995.ts:81-99 renames it (the SHORT
/// names, as Baccarat's: <c>tbd</c>, <c>lbd</c>, <c>cp</c>, <c>gwr</c>, <c>pbd</c>, <c>ttb</c>, <c>tbr</c>, <c>pwr</c>, <c>v</c>, <c>tId</c>) and the
/// game's own as it reads them (<c>bn</c>, <c>bnw</c>, <c>br</c>, <c>sw</c>, <c>nrs</c>, <c>hn</c>, <c>er</c>, <c>ron</c>, <c>lhr</c>, <c>lrb</c>,
/// <c>lbr</c>, <c>nwr</c>, <c>hc</c>, <c>rh</c>). Money: whole coins in; hundredths written wherever the client multiplies by 100, with up to two
/// decimals (a 1,000 stake at 1.95 returns 1,950 coins: "19.5"); thousands for <c>rob</c> and <c>ron</c>; whole coins for <c>ttb</c>, <c>mn</c>,
/// <c>wam</c>, <c>tam</c>, <c>mxa</c>. A ticket's price in <c>bn</c> goes through the client's parseInt (GS:206): it must be whole hundreds.
/// </summary>
/// <remarks>
/// The result — <c>br</c>, <c>gwr</c>, <c>bnw</c>, <c>nwr</c>, <c>sw</c>, <c>lbr</c>, the wins — is a <see cref="KenoReveal"/> / <see cref="KenoRoundWins"/>,
/// and only the phase-3 and phase-4 builders take one: no table, <c>tsu</c>, <c>tbr</c>, <c>psu</c>, <c>cbr</c> or phase 0–2 row can carry it
/// (docs/THIET-KE-KENO.md §4.8: the balls leave the database no sooner than phase 3).
/// </remarks>
public static class KenoFrames
{
    /// <summary>"#" + the game number, as players see it.</summary>
    public static string GameNumber(long gn) => "#" + gn.ToString(CultureInfo.InvariantCulture);

    /// <summary>Whole coins as hundredths, shortest form: 1_950 → "19.5", 1_000 → "10", 1_957 → "19.57".</summary>
    public static string Hundredths(long coins) =>
        (coins / 100m).ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Whole coins as hundreds for a field the client reads with parseInt (a ticket's price in <c>bn</c>, GS:206): whole hundreds or it throws.</summary>
    public static string WholeHundreds(long coins) =>
        coins % 100 == 0
            ? (coins / 100).ToString(CultureInfo.InvariantCulture)
            : throw new ArgumentOutOfRangeException(nameof(coins), coins, "The client reads this amount with parseInt: it must be whole hundreds.");

    /// <summary>Whole coins as thousands (<c>rob</c>, <c>ron</c>: the writer multiplies by 1,000, GW:1064-1068): whole thousands or it throws.</summary>
    public static string Thousands(long coins) =>
        coins > 0 && coins % 1_000 == 0
            ? (coins / 1_000).ToString(CultureInfo.InvariantCulture)
            : throw new ArgumentOutOfRangeException(nameof(coins), coins, "A chip or a step is a whole number of thousands above 0.");

    /// <summary><c>cs</c>: "phase:starts:end", epoch milliseconds (BGS:1803-1813).</summary>
    public static string Cs(int phase, long startsMilliseconds, long endMilliseconds) =>
        string.Create(CultureInfo.InvariantCulture, $"{phase}:{startsMilliseconds}:{endMilliseconds}");

    /// <summary>"gate:hundredths,…" by ascending gate, zero amounts left out (<c>tbd</c>, <c>pbd</c>, <c>lbd</c>).</summary>
    public static string GateAmounts(IReadOnlyDictionary<int, long> coins)
    {
        ArgumentNullException.ThrowIfNull(coins);
        return string.Join(',', coins.Where(p => p.Value != 0).OrderBy(p => p.Key)
            .Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Key}:{Hundredths(p.Value)}")));
    }

    /// <summary>The seats: "id:name:avatar:hundredths:" each (the empty fifth field is the rank).</summary>
    public static string Seats(IEnumerable<KenoSeat> seats)
    {
        ArgumentNullException.ThrowIfNull(seats);
        return string.Join(',', seats.Select(seat => SeatText(seat) + ":"));
    }

    /// <summary>The player's own row: "id:name:avatar:hundredths:0:" (the 0 is uenv, BGS:1839-1846).</summary>
    public static string PlayerInfo(KenoSeat me) => SeatText(me) + ":0:";

    /// <summary>A return in hundredths as the client prints it after "1 ăn " and after "x": 195 → "1.95", 7_800 → "78".</summary>
    public static string Rate(int returnHundredths) =>
        returnHundredths > 0
            ? (returnHundredths / 100m).ToString("0.##", CultureInfo.InvariantCulture)
            : throw new ArgumentOutOfRangeException(nameof(returnHundredths), returnHundredths, "A listed return is above 0.");

    /// <summary><c>gr</c>: "gate|1:N,…", gate 1 first — the client splits on "|" then on ":" (BTGameWriter.ts:140-150). All twenty.</summary>
    public static string GateRates(IReadOnlyList<int> returns)
    {
        ArgumentNullException.ThrowIfNull(returns);
        RequireTwenty(returns.Count, nameof(returns));
        return string.Join(',', returns.Select((rate, i) => string.Create(CultureInfo.InvariantCulture, $"{i + 1}|1:{Rate(rate)}")));
    }

    /// <summary>
    /// <c>er</c>: "numbers|hits:multiple;hits:multiple,…" — one group per ticket size, in the order the lines come (GW:1070-1090 builds
    /// {numbers: {hits: "x" + multiple}}). All eighteen lines: a line missing leaves the client's rules popup half empty.
    /// </summary>
    public static string TicketRates(IReadOnlyList<KenoTicketRate> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count != 18)
        {
            throw new ArgumentException($"The ticket table has eighteen lines, not {lines.Count}.", nameof(lines));
        }

        return string.Join(',', lines
            .GroupBy(line => line.Numbers)
            .Select(group => string.Create(CultureInfo.InvariantCulture, $"{group.Key}|")
                             + string.Join(';', group.Select(line => string.Create(CultureInfo.InvariantCulture, $"{line.Hits}:{Rate(line.ReturnHundredths)}")))));
    }

    /// <summary>
    /// <c>mxa</c>: "gate:limit,…" in whole coins, gates 1 to 20 then 21 for the tickets of one set of numbers (GW:809-820; BGS:1814-1823). All
    /// twenty-one: the client keys its gates by it, and a gate it lacks throws when bet (bt-betting-gate-manager.ts:51-52).
    /// </summary>
    public static string GateLimits(IReadOnlyList<long> limits, long ticketLimit)
    {
        ArgumentNullException.ThrowIfNull(limits);
        RequireTwenty(limits.Count, nameof(limits));
        return string.Join(',', limits.Append(ticketLimit).Select((limit, i) => limit > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{i + 1}:{limit}")
            : throw new ArgumentOutOfRangeException(nameof(limits), limit, "A limit is above 0.")));
    }

    /// <summary><c>rob</c> or <c>ron</c>: chips or steps, thousands, "," between (GW:1064-1068).</summary>
    public static string ThousandsList(IReadOnlyList<long> coins)
    {
        ArgumentNullException.ThrowIfNull(coins);
        return string.Join(',', coins.Select(Thousands));
    }

    /// <summary><c>hc</c>: "hot,…|cold,…" (GW:1015-1025): balls, plain decimals.</summary>
    public static string HotAndCold(IReadOnlyList<int> hot, IReadOnlyList<int> cold)
    {
        ArgumentNullException.ThrowIfNull(hot);
        ArgumentNullException.ThrowIfNull(cold);
        return BallList(hot) + "|" + BallList(cold);
    }

    /// <summary><c>rh</c>: the road, codes "1,2,3", NEWEST first, at most twelve (GW:186-188, 509-512; TableHistory3995.ts:78-133).</summary>
    public static string Road(IReadOnlyList<int> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        if (newestFirst.Count > KenoWire.RoadLength || newestFirst.Any(code => code is < 1 or > 3))
        {
            throw new ArgumentException("The road is at most twelve codes of 1, 2 or 3.", nameof(newestFirst));
        }

        return string.Join(',', newestFirst.Select(code => code.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// <c>lhr</c>: the last round, "b1,…,b10:total:code" with its balls RISING — as the rules image shows a past result; the tray and the
    /// statistics read them in this order (GW:157-167, 523-541).
    /// </summary>
    public static string LastResult(KenoPastRound last)
    {
        ArgumentNullException.ThrowIfNull(last);
        RequireTen(last.Balls, nameof(last));
        return string.Create(CultureInfo.InvariantCulture, $"{BallList(last.Balls.Order().ToList())}:{last.Total}:{last.TaiXiuCode}");
    }

    /// <summary><c>lrb</c>: the same ten balls in the order they fell — each flies to the tray's cell with the same text (LastResultPanel3995.ts:72-97).</summary>
    public static string LastBalls(KenoPastRound last)
    {
        ArgumentNullException.ThrowIfNull(last);
        RequireTen(last.Balls, nameof(last));
        return BallList(last.Balls);
    }

    /// <summary><c>bn</c>: the player's tickets, "index|n1,n2,…|hundreds;…", by index (GW:882-898; GS:202-217): the price through parseInt.</summary>
    public static string Tickets(IReadOnlyList<KenoTicket> tickets)
    {
        ArgumentNullException.ThrowIfNull(tickets);
        return string.Join(';', tickets.OrderBy(ticket => ticket.Index).Select(ticket =>
            string.Create(CultureInfo.InvariantCulture, $"{ticket.Index}|{BallList(ticket.Numbers)}|{WholeHundreds(ticket.Amount)}")));
    }

    /// <summary>
    /// <c>hn</c>: "tier:tickets:band0;band1;band2|…" — each band the numbers of one colour picture, "," between (GW:1027-1051). Both
    /// boxes, six then eight.
    /// </summary>
    public static string TicketBoard(IReadOnlyList<KenoTicketBoardLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return string.Join('|', lines.Select(line =>
            string.Create(CultureInfo.InvariantCulture, $"{line.Tier}:{line.Tickets}:") + string.Join(';', line.Bands.Select(BallList))));
    }

    /// <summary><c>br</c>: the ten balls in the order they FALL, then the total and the code, "b1,…,b10:total:code" (GW:1106-1118; RL:195-226).</summary>
    public static string BallResult(KenoReveal reveal)
    {
        Check(reveal);
        return string.Create(CultureInfo.InvariantCulture, $"{BallList(reveal.Balls)}:{reveal.Total}:{reveal.TaiXiuCode}");
    }

    /// <summary><c>gwr</c>: the winning side gates, ascending, "," between.</summary>
    public static string WinningGates(KenoReveal reveal)
    {
        Check(reveal);
        return string.Join(',', reveal.WinningGates.Order().Select(gate => gate.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// <c>sw</c>: "ball|gate;gate,…" — as that ball falls, those gates light up sure (GW:1197-1207). Every entry carries its "|": the client
    /// splits it without a check, and an entry without one throws away the whole frame.
    /// </summary>
    public static string SureWins(KenoReveal reveal)
    {
        Check(reveal);
        return string.Join(',', reveal.SureWins.Where(mark => mark.Gates.Count > 0).Select(mark =>
            string.Create(CultureInfo.InvariantCulture, $"{mark.Ball}|") + string.Join(';', mark.Gates.Select(gate => gate.ToString(CultureInfo.InvariantCulture)))));
    }

    /// <summary><c>lbr</c>: the previous round's balls as the tray holds them (the order of <c>lhr</c>), "," between (RL:337-375).</summary>
    public static string PreviousBalls(KenoReveal reveal)
    {
        Check(reveal);
        return BallList(reveal.PreviousBalls);
    }

    /// <summary>
    /// <c>bnw</c>: every ticket of the recipient, "index|matched,…|threshold;…" — the matched list is the ticket's numbers that fell, the third
    /// field the fewest hits that pay (GW:1160-1176; GTI:449-540). Every ticket, a blank one too: its "near win" needs its threshold.
    /// </summary>
    public static string TicketHits(KenoPlayerWins? own)
    {
        if (own is null)
        {
            return string.Empty;
        }

        return string.Join(';', own.Tickets.OrderBy(ticket => ticket.Index).Select(ticket =>
            string.Create(CultureInfo.InvariantCulture, $"{ticket.Index}|{BallList(ticket.Matched)}|{ticket.Threshold}")));
    }

    /// <summary><c>jpd</c>: the recipient's tickets that won a jackpot, "index:tier,…" — the jackpot's animation on each (GW:1178-1191; RL:186-188).</summary>
    public static string JackpotTickets(KenoPlayerWins? own) =>
        own is null
            ? string.Empty
            : string.Join(',', own.Tickets.Where(ticket => ticket.Jackpot is not null).OrderBy(ticket => ticket.Index)
                .Select(ticket => string.Create(CultureInfo.InvariantCulture, $"{ticket.Index}:{ticket.Jackpot}")));

    /// <summary><c>ja</c>: the two meters, "6:coins,8:coins", whole coins (GW:1092-1104).</summary>
    public static string JackpotMeters(KenoJackpotMeters meters)
    {
        ArgumentNullException.ThrowIfNull(meters);
        return string.Create(CultureInfo.InvariantCulture, $"6:{meters.Six},8:{meters.Eight}");
    }

    /// <summary>
    /// <c>jpw</c>: the recipient's share of the pop, "tier:hundredths" — the client adds up the amounts (GW:93-110) for the jackpot screen and adds them to
    /// its own line (GW:796-803); empty when it shares nothing.
    /// </summary>
    public static string JackpotWon(KenoJackpotPop pop, long recipientId)
    {
        ArgumentNullException.ThrowIfNull(pop);
        return pop.Players.TryGetValue(recipientId, out var mine)
            ? string.Create(CultureInfo.InvariantCulture, $"{pop.Tier}:{ExactHundredths(mine.Won)}")
            : string.Empty;
    }

    /// <summary><c>jpn</c>: the numbers of the ticket the recipient won with, "n1,…" — the jackpot screen prints them (GW:697-707).</summary>
    public static string JackpotNumbers(KenoJackpotPop pop, long recipientId)
    {
        ArgumentNullException.ThrowIfNull(pop);
        return pop.Players.TryGetValue(recipientId, out var mine) ? BallList(mine.Numbers) : string.Empty;
    }

    /// <summary>
    /// <c>jpp</c>: who the pop was shared to, "tier|name:hundredths:avatar;…" (GW:1120-1144; JackpotNotice3995.ts:97-132: the first one or two on
    /// large cards, from three on small ones and the rest scrolling). A name's ":", ";", "," and "|" would split it: each is a space.
    /// </summary>
    public static string JackpotWinners(KenoJackpotPop pop)
    {
        ArgumentNullException.ThrowIfNull(pop);
        return pop.Tier.ToString(CultureInfo.InvariantCulture) + "|" + string.Join(';', pop.Shown.Select(winner =>
            $"{Plain(winner.DisplayName)}:{ExactHundredths(winner.Won)}:{winner.Avatar}"));

        static string Plain(string name) => name.Replace(':', ' ').Replace(';', ' ').Replace(',', ' ').Replace('|', ' ');
    }

    /// <summary>
    /// Whole coins in hundredths that the client multiplies back EXACTLY: it takes 100 × Number(text) and floors it (BTCommons.ts convertNumberToK), and
    /// 100 × 525840.07 is 52584006.99999999 in a double. A text that would come back a coin short gets a last digit far below a hundredth, the shortest
    /// that brings it back (the same doubles as JavaScript's: .NET parses and multiplies by IEEE 754 as it does).
    /// </summary>
    public static string ExactHundredths(long coins)
    {
        var text = Hundredths(coins);
        if (Floored(text) == coins)
        {
            return text;
        }

        for (var zeros = 6; zeros >= 0; zeros--)
        {
            var nudged = text + new string('0', zeros) + "1";
            if (Floored(nudged) == coins)
            {
                return nudged;
            }
        }

        throw new InvalidOperationException($"{coins} coins cannot be written in hundredths the client reads back.");

        static long Floored(string hundredths) => (long)Math.Floor(100 * double.Parse(hundredths, NumberStyles.Float, CultureInfo.InvariantCulture));
    }

    /// <summary><c>nwr</c>: the recipient's tickets that pay something, by index, "," between (GW:1193-1195).</summary>
    public static string WinningTickets(KenoPlayerWins? own) =>
        own is null
            ? string.Empty
            : string.Join(',', own.Tickets.Where(ticket => ticket.Returned > 0).OrderBy(ticket => ticket.Index)
                .Select(ticket => ticket.Index.ToString(CultureInfo.InvariantCulture)));

    /// <summary><c>brs</c>: the recipient's side gates that won, "gate:net hundredths:w", ascending (GW:720-744): "+net" on the box.</summary>
    public static string BoxResults(KenoPlayerWins? own) =>
        own is null
            ? string.Empty
            : string.Join(',', own.Gates.Where(gate => gate.Returned > 0).OrderBy(gate => gate.Gate)
                .Select(gate => string.Create(CultureInfo.InvariantCulture, $"{gate.Gate}:{Hundredths(gate.Net)}:w")));

    /// <summary><c>nrs</c>: the recipient's tickets that pay, "index:net hundredths,…" (GW:1146-1158): "+net" on the ticket.</summary>
    public static string TicketResults(KenoPlayerWins? own) =>
        own is null
            ? string.Empty
            : string.Join(',', own.Tickets.Where(ticket => ticket.Returned > 0).OrderBy(ticket => ticket.Index)
                .Select(ticket => string.Create(CultureInfo.InvariantCulture, $"{ticket.Index}:{Hundredths(ticket.Net)}")));

    /// <summary>
    /// <c>tbr</c> of <c>pfe</c>: each winning side gate's NET payout over the whole table, "gate:hundredths,…" — the chips that fly from the
    /// dealer into the box (FS:97-102), as Sicbo's. Tickets are on no box.
    /// </summary>
    public static string TableNet(KenoRoundWins wins)
    {
        ArgumentNullException.ThrowIfNull(wins);
        var net = new SortedDictionary<int, long>();
        foreach (var gate in wins.Players.Values.SelectMany(player => player.Gates).Where(gate => gate.Returned > 0))
        {
            net[gate.Gate] = net.GetValueOrDefault(gate.Gate) + gate.Net;
        }

        return string.Join(',', net.Where(p => p.Value > 0).Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Key}:{Hundredths(p.Value)}")));
    }

    /// <summary>
    /// <c>prd</c>: what flies from the boxes to each seat, "id:gate|gross;…", then to everybody else ("a:gate|gross;…"), then to the recipient —
    /// always last, even empty (FS:103-123, as Sicbo's). Side gates only: the client skips the tickets' gate, and a ticket has no chips.
    /// </summary>
    public static string Payouts(KenoRoundWins wins, long recipientId)
    {
        var (seated, others, own) = Parties(wins, recipientId);
        var prd = seated
            .Where(player => player.Gates.Any(gate => gate.Returned > 0))
            .Select(player => player.PlayerId.ToString(CultureInfo.InvariantCulture) + ":" + Returns(player.Gates))
            .ToList();
        var crowd = new SortedDictionary<int, long>();
        foreach (var gate in others.SelectMany(player => player.Gates).Where(gate => gate.Returned > 0))
        {
            crowd[gate.Gate] = crowd.GetValueOrDefault(gate.Gate) + gate.Returned;
        }

        if (crowd.Count > 0)
        {
            prd.Add("a:" + string.Join(';', crowd.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Key}|{Hundredths(p.Value)}"))));
        }

        prd.Add(recipientId.ToString(CultureInfo.InvariantCulture) + ":" + (own is null ? string.Empty : Returns(own.Gates)));
        return string.Join(',', prd);

        static string Returns(IEnumerable<KenoGateWin> gates) =>
            string.Join(';', gates.Where(gate => gate.Returned > 0).OrderBy(gate => gate.Gate)
                .Select(gate => string.Create(CultureInfo.InvariantCulture, $"{gate.Gate}|{Hundredths(gate.Returned)}")));
    }

    /// <summary>
    /// <c>pwr</c>: each seat's win, "id:gross" in hundredths — everything its gates and tickets returned (GW:775-807). Then everybody else's
    /// under "a", then the recipient's own whenever it staked anything: the client skips its own id in the list but builds its own line
    /// ("+wam", the dealer's win or loss animation) only from a <c>pwr</c> that is not empty (as Baccarat's).
    /// </summary>
    public static string PlayerWins(KenoRoundWins wins, long recipientId)
    {
        var (seated, others, own) = Parties(wins, recipientId);
        var pwr = new List<string>();
        foreach (var player in seated.Where(player => player.Returned > 0))
        {
            pwr.Add(player.PlayerId.ToString(CultureInfo.InvariantCulture) + ":" + Hundredths(player.Returned));
        }

        var crowd = others.Sum(player => player.Returned);
        if (crowd > 0)
        {
            pwr.Add("a:" + Hundredths(crowd));
        }

        if (own is not null && own.Staked > 0)
        {
            pwr.Add(recipientId.ToString(CultureInfo.InvariantCulture) + ":" + Hundredths(own.Returned));
        }

        return string.Join(',', pwr);
    }

    /// <summary>The table, as a join or a catch-up gives it (nlr, mst): its state, its rules, its chips and steps, its past (GW:179-405).</summary>
    public static JsonObject Table(KenoTableState state, KenoTableFacts facts, IReadOnlyList<KenoTicketBoardLine> board)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var table = TableUpdate(state);
        table["rob"] = ThousandsList(facts.Chips);
        table["ron"] = ThousandsList(facts.TicketSteps);
        WriteRules(table, facts);
        WritePast(table, facts, board);
        return table;
    }

    /// <summary>
    /// <c>tsu</c> of a new round's phase 0: the table with its rules (the client applies them only when they change), the hot and cold balls
    /// (applied once a round), the road, the last result and the tray's balls — the client clears the round on the new game number
    /// (GW:457-552).
    /// </summary>
    public static JsonObject NewRound(KenoTableState state, KenoTableFacts facts, IReadOnlyList<KenoTicketBoardLine> board)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(facts);
        if (state.Phase != 0)
        {
            throw new ArgumentException("A new round is told in phase 0.", nameof(state));
        }

        var table = TableUpdate(state);
        WriteRules(table, facts);
        WritePast(table, facts, board);
        return table;
    }

    /// <summary><c>tsu</c>: the table entered a phase ({tId, v, gn, cp, ps, cs, tbd, st}, GW:457-552).</summary>
    public static JsonObject TableUpdate(KenoTableState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Phase is < 0 or > 4)
        {
            throw new ArgumentOutOfRangeException(nameof(state), state.Phase, "A table's phase is 0 to 4 (GS:43-71).");
        }

        return new JsonObject
        {
            ["tId"] = state.TableId,
            ["v"] = state.Version,
            ["gn"] = GameNumber(state.GameNumber),
            ["cp"] = state.PlayerCount,
            ["ps"] = Seats(state.Seats),
            ["cs"] = Cs(state.Phase, state.PhaseStartsMilliseconds, state.PhaseEndMilliseconds),
            ["tbd"] = GateAmounts(state.GateTotals),
            ["st"] = "t",
        }.With("ja", state.Jackpots is { } meters ? JackpotMeters(meters) : null);
    }

    /// <summary>
    /// <c>tbr</c>: the table while it takes bets ({lbd, tId, v, gn, tbd, psm, hn?}, BW:23-60) — its money per side gate, the bets placed since
    /// the last one, the seated players' money "id:hundredths,…", and the "soi số" boxes when the round's tickets changed them.
    /// <paramref name="version"/> may not move by more than one from the last <c>tbr</c> a client got this round (BTGameStateTable.ts:237-242).
    /// </summary>
    public static JsonObject TableBetting(
        string tableId,
        long version,
        long gameNumber,
        IReadOnlyDictionary<int, long> gateTotals,
        KenoNewBets newBets,
        IReadOnlyList<KenoSeat> seats,
        IReadOnlyList<KenoTicketBoardLine>? board = null)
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

        var frame = new JsonObject
        {
            ["lbd"] = lbd,
            ["tId"] = tableId,
            ["v"] = version,
            ["gn"] = GameNumber(gameNumber),
            ["tbd"] = GateAmounts(gateTotals),
            ["psm"] = string.Join(',', seats.Select(seat => string.Create(CultureInfo.InvariantCulture, $"{seat.PlayerId}:{Hundredths(seat.Money)}"))),
        };
        if (board is { Count: > 0 })
        {
            frame["hn"] = TicketBoard(board);
        }

        return frame;
    }

    /// <summary><c>psu</c>: the seats or the count changed ({v, ps, cp}).</summary>
    public static JsonObject PlayerList(long version, IReadOnlyList<KenoSeat> seats, int playerCount) => new()
    {
        ["v"] = version,
        ["ps"] = Seats(seats),
        ["cp"] = playerCount,
    };

    /// <summary>
    /// The player's own row in phases 0 to 2: {v, gn, tId, pi, st:"p", mn}; <c>pbd</c> once it holds side stakes, <c>ttb</c> once it staked
    /// anything (side gates and tickets: the total the table shows, GameDirector3995.ts:566-568), <c>idx</c> once it numbered a request,
    /// <c>bn</c> once it holds tickets (GW:233-260). No <c>cs</c>, and nothing of the result.
    /// </summary>
    public static JsonObject Player(KenoPlayerState player)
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
        }

        var staked = player.Stakes.Values.Sum() + player.Tickets.Sum(ticket => ticket.Amount);
        if (staked > 0)
        {
            row["ttb"] = staked;
        }

        if (player.Index > 0 || player.LastIndex > 0)
        {
            row["idx"] = string.Create(CultureInfo.InvariantCulture, $"{player.Index}:{player.LastIndex}");
        }

        if (player.Tickets.Count > 0)
        {
            row["bn"] = Tickets(player.Tickets);
        }

        return row;
    }

    /// <summary>
    /// The player's row for a join or catch-up in phase 3: its row with the phase's <c>cs</c> — the fall runs for its (nt − svt), read from
    /// the ROW (GW:261-281, 391-402) — and the result as <c>pse</c> gives it.
    /// </summary>
    public static JsonObject PlayerInShowResult(
        KenoPlayerState player, long startsMilliseconds, long endMilliseconds, KenoReveal reveal, KenoPlayerWins? own)
    {
        var row = Player(player);
        row["cs"] = Cs(3, startsMilliseconds, endMilliseconds);
        WriteReveal(row, reveal, own);
        return row;
    }

    /// <summary>
    /// The player's row for a join or catch-up in phase 4: the result as already shown, and the wins as <c>pfe</c> gives them (GW:282-325) — its share
    /// of a pop in its own line (<c>jpw</c>), the meters after the round (<c>ja</c>). The jackpot's screen and notice are <c>pfe</c>'s alone.
    /// </summary>
    public static JsonObject PlayerInFinish(
        KenoPlayerState player, long startsMilliseconds, long endMilliseconds, KenoReveal reveal, KenoRoundWins wins, KenoJackpotShown? jackpot = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(wins);
        var row = Player(player);
        WriteReveal(row, reveal, wins.Players.GetValueOrDefault(player.Me.PlayerId));
        row["cs"] = Cs(4, startsMilliseconds, endMilliseconds);
        WriteWins(row, wins, player.Me.PlayerId);
        if (jackpot?.Pop is { } pop && JackpotWon(pop, player.Me.PlayerId) is { Length: > 0 } won)
        {
            row["jpw"] = won;
        }

        if (jackpot?.Meters is { } meters)
        {
            row["ja"] = JackpotMeters(meters);
        }

        return row;
    }

    /// <summary>
    /// <c>nlr</c>: the join's answer — the player's row under its user id, the table under its id, keyed as BGS:538-569 reads them, with
    /// <c>cId</c> the join's command id. A table in phase 3 or 4 takes the row with the result, a table in phase 0 to 2 a row without it.
    /// </summary>
    public static JsonObject JoinResult(string userId, KenoPlayerState player, JsonObject row, JsonObject table, string commandId)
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
            ["groupId"] = KenoWire.ServiceId,
            ["serviceId"] = KenoWire.ServiceId,
            ["gc"] = KenoWire.RoomChannel,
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

    /// <summary>
    /// <c>cbr</c>: ONE command is in — the player's row (its side stakes and its tickets, replaced whole: GS:228) with <c>cId</c> that command's
    /// id exactly. The client matches <c>cId</c> whole against its waiting commands and never splits it on ";" (GS:223-224): one frame a command.
    /// </summary>
    public static JsonObject BetResult(KenoPlayerState player, string commandId)
    {
        ArgumentException.ThrowIfNullOrEmpty(commandId);
        if (commandId.Contains(';', StringComparison.Ordinal))
        {
            throw new ArgumentException("A Keno cbr answers one command: its id is matched whole (GS:223-224).", nameof(commandId));
        }

        var row = Player(player);
        row["cId"] = commandId;
        return row;
    }

    /// <summary>
    /// <c>pse</c>: the result, private, at the start of phase 3 ({cs, v, gn, br, gwr, bnw?, nwr?, sw?, lbr}; GW:670-696). The client shows it only
    /// with both <c>br</c> and <c>gwr</c> and lets the balls fall for (nt − svt): 21 s or more for the whole fall (SR:52).
    /// </summary>
    public static JsonObject ShowResult(long version, long gameNumber, long startsMilliseconds, long endMilliseconds, KenoReveal reveal, KenoPlayerWins? own)
    {
        var result = new JsonObject
        {
            ["cs"] = Cs(3, startsMilliseconds, endMilliseconds),
            ["v"] = version,
            ["gn"] = GameNumber(gameNumber),
        };
        WriteReveal(result, reveal, own);
        return result;
    }

    /// <summary>
    /// <c>pfe</c>: phase 4, private, after the settlement (GW:697-756; FS:49-152): the wins, and the result again for whoever missed
    /// <c>pse</c> (the client shows a result once, GW:670). The client takes it only with the table's <c>gn</c> and a higher <c>v</c>
    /// (BTGameStateTable.ts:358-363). The recipient's own: <c>wam</c> everything its gates and tickets returned, <c>tam</c> 0 — no gate gives a
    /// stake back. The jackpots (<paramref name="jackpot"/>, while they run): a pop's notice to everybody (<c>jpp</c>); the recipient's share and its
    /// ticket's numbers when it shares (<c>jpw</c> + <c>jpn</c>: the jackpot's screen needs both, GW:697-707); the meters after the round (<c>ja</c>).
    /// </summary>
    public static JsonObject Finish(
        long version,
        long gameNumber,
        string tableId,
        long startsMilliseconds,
        long endMilliseconds,
        KenoReveal reveal,
        KenoRoundWins wins,
        long recipientId,
        KenoJackpotShown? jackpot = null)
    {
        ArgumentNullException.ThrowIfNull(wins);
        var finish = new JsonObject
        {
            ["cs"] = Cs(4, startsMilliseconds, endMilliseconds),
            ["v"] = version,
            ["gn"] = GameNumber(gameNumber),
            ["tId"] = tableId,
        };
        WriteReveal(finish, reveal, wins.Players.GetValueOrDefault(recipientId));
        WriteWins(finish, wins, recipientId);
        if (jackpot?.Pop is { } pop)
        {
            if (JackpotWon(pop, recipientId) is { Length: > 0 } won)
            {
                finish["jpw"] = won;
                finish["jpn"] = JackpotNumbers(pop, recipientId);
            }

            finish["jpp"] = JackpotWinners(pop);
        }

        if (jackpot?.Meters is { } meters)
        {
            finish["ja"] = JackpotMeters(meters);
        }

        return finish;
    }

    /// <summary><c>ep</c> (<see cref="Cc30Frames.Error"/>).</summary>
    public static JsonArray Error(string code, string? commandId) => Cc30Frames.Error(code, commandId);

    /// <summary>The wallet (<see cref="Cc30Frames.Wallet"/>).</summary>
    public static JsonObject Wallet(long amount, long version, long readAtMilliseconds, string? commandId = null) =>
        Cc30Frames.Wallet(amount, version, readAtMilliseconds, commandId);

    /// <summary>The result's fields, as <c>pse</c>, <c>pfe</c> and the phase 3–4 rows carry them; the recipient's tickets' among them.</summary>
    private static void WriteReveal(JsonObject frame, KenoReveal reveal, KenoPlayerWins? own)
    {
        frame["br"] = BallResult(reveal);
        frame["gwr"] = WinningGates(reveal);
        if (TicketHits(own) is { Length: > 0 } hits)
        {
            frame["bnw"] = hits;
        }

        if (WinningTickets(own) is { Length: > 0 } winning)
        {
            frame["nwr"] = winning;
        }

        if (JackpotTickets(own) is { Length: > 0 } jackpots)
        {
            frame["jpd"] = jackpots;
        }

        if (SureWins(reveal) is { Length: > 0 } sure)
        {
            frame["sw"] = sure;
        }

        // The tray is empty before the first settled round: nothing flies back to the cage.
        if (reveal.PreviousBalls.Count > 0)
        {
            frame["lbr"] = PreviousBalls(reveal);
        }
    }

    /// <summary>The wins' fields, as <c>pfe</c> and the phase-4 row carry them.</summary>
    private static void WriteWins(JsonObject frame, KenoRoundWins wins, long recipientId)
    {
        var own = wins.Players.GetValueOrDefault(recipientId);
        frame["brs"] = BoxResults(own);
        if (TicketResults(own) is { Length: > 0 } tickets)
        {
            frame["nrs"] = tickets;
        }

        frame["pwr"] = PlayerWins(wins, recipientId);
        frame["tbr"] = TableNet(wins);
        frame["prd"] = Payouts(wins, recipientId);
        frame["wam"] = own?.Returned ?? 0;
        frame["tam"] = 0;
    }

    /// <summary><c>mxa</c>, <c>gr</c>, <c>er</c>: the limits and the rates.</summary>
    private static void WriteRules(JsonObject table, KenoTableFacts facts)
    {
        table["mxa"] = GateLimits(facts.GateLimits, facts.TicketLimit);
        table["gr"] = GateRates(facts.GateReturns);
        table["er"] = TicketRates(facts.TicketRates);
    }

    /// <summary><c>hc</c>, <c>rh</c>, <c>lhr</c>, <c>lrb</c>, <c>hn</c>: the table's past and the round's ticket boxes.</summary>
    private static void WritePast(JsonObject table, KenoTableFacts facts, IReadOnlyList<KenoTicketBoardLine> board)
    {
        ArgumentNullException.ThrowIfNull(board);
        if (facts.Hot.Count > 0 && facts.Cold.Count > 0)
        {
            table["hc"] = HotAndCold(facts.Hot, facts.Cold);
        }

        if (facts.Road.Count > 0)
        {
            table["rh"] = Road(facts.Road);
        }

        if (facts.Last is { } last)
        {
            table["lhr"] = LastResult(last);
            table["lrb"] = LastBalls(last);
        }

        if (board.Count > 0)
        {
            table["hn"] = TicketBoard(board);
        }
    }

    /// <summary>
    /// A phase-3 or phase-4 table goes with a row that carries the result, and a phase 0–2 table never does: a row with <c>br</c> shows the
    /// result whatever the phase (GW:261-281, 391-402) — in phase 0–2 that is the balls before their time.
    /// </summary>
    private static void RequireResultWhereShown(JsonObject row, JsonObject table)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(table);
        var cs = table["cs"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : string.Empty;
        var shown = cs.StartsWith("3:", StringComparison.Ordinal) || cs.StartsWith("4:", StringComparison.Ordinal);
        if (shown != row.ContainsKey("br"))
        {
            throw new ArgumentException(
                shown ? "A table in phase 3 or 4 goes with a row that carries the result." : "A table in phase 0 to 2 goes with no result.",
                nameof(row));
        }

        if (table.ContainsKey("br") || table.ContainsKey("bnw") || table.ContainsKey("sw"))
        {
            throw new ArgumentException("The table's row never carries the result: the player's row does.", nameof(table));
        }
    }

    private static (List<KenoPlayerWins> Seated, List<KenoPlayerWins> Others, KenoPlayerWins? Own) Parties(KenoRoundWins wins, long recipientId)
    {
        ArgumentNullException.ThrowIfNull(wins);
        var seatedIds = wins.Seated.Where(id => id != recipientId).ToHashSet();
        var seated = wins.Seated.Where(id => id != recipientId && wins.Players.ContainsKey(id)).Select(id => wins.Players[id]).ToList();
        var others = wins.Players.Values.Where(player => player.PlayerId != recipientId && !seatedIds.Contains(player.PlayerId)).ToList();
        return (seated, others, wins.Players.GetValueOrDefault(recipientId));
    }

    private static void Check(KenoReveal reveal)
    {
        ArgumentNullException.ThrowIfNull(reveal);
        RequireTen(reveal.Balls, nameof(reveal));
        if (reveal.PreviousBalls.Count is not (0 or 10))
        {
            throw new ArgumentException("The tray holds the previous round's ten balls, or none.", nameof(reveal));
        }
    }

    private static void RequireTen(IReadOnlyList<int> balls, string name)
    {
        if (balls.Count != 10 || balls.Distinct().Count() != 10 || balls.Any(ball => ball is < 1 or > 40))
        {
            throw new ArgumentException("A round is ten different balls of 1 to 40.", name);
        }
    }

    private static void RequireTwenty(int count, string name)
    {
        if (count != KenoWire.GateCount)
        {
            throw new ArgumentException($"One value for each of the {KenoWire.GateCount} side gates, gate 1 first.", name);
        }
    }

    /// <summary>The frame with <paramref name="key"/> set when <paramref name="value"/> is not null.</summary>
    private static JsonObject With(this JsonObject frame, string key, string? value)
    {
        if (value is not null)
        {
            frame[key] = value;
        }

        return frame;
    }

    /// <summary>Balls, plain decimals — the client compares them as strings ("5" is not "05") — "," between.</summary>
    private static string BallList(IEnumerable<int> balls) => string.Join(',', balls.Select(ball => ball.ToString(CultureInfo.InvariantCulture)));

    private static string SeatText(KenoSeat seat) =>
        string.Create(CultureInfo.InvariantCulture, $"{seat.PlayerId}:{seat.DisplayName}:{seat.Avatar}:{Hundredths(seat.Money)}");
}
