using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Platform.Protocol.Cc30;

namespace Platform.Protocol.Baccarat;

/// <summary>
/// Baccarat Kim Tài's names on the cc30 wire (docs/HOP-DONG-BACCARAT.md §2–5), each as the client spells it. The frames'
/// own names are the framework's (<see cref="Cc30Wire"/>). Client sources are cited from
/// <c>Client/assets/cc30-bacc-kimtai-3971/_restored_scripts/</c> (CFG = r000/Config3971.ts, GW = r000/GameWriter3971.ts,
/// PH = r009/PopupHistory3971.ts, PA = r006/PopupAnalytic3971.ts) and <c>cc-common/_restored_scripts/</c> (BGS =
/// r023/BTGameState.ts).
/// </summary>
public static class BaccaratWire
{
    /// <summary>The game's service id (CFG:35-38, <c>gameID = "3971"</c>): every request names it.</summary>
    public const string ServiceId = "3971";

    /// <summary>What the history popups send as gameId: "ktrng_" + GAME_ID (PH:372, PA:163).</summary>
    public const string HistoryGameId = "ktrng_" + ServiceId;

    /// <summary>The one table, numbered as Sicbo's is (its service id and "000001").</summary>
    public const string TableId = ServiceId + "000001";

    /// <summary>The channel of the game's room (BGS:665: PRESENCE_CHANNEL_PREFIX + serviceId).</summary>
    public const string RoomChannel = "presence-" + ServiceId;

    /// <summary>The channel of the table.</summary>
    public const string TableChannel = "presence-" + TableId;

    /// <summary>
    /// <c>feav</c>, the "backend version" the client picks its states by (GW:109-111; GameDirector3971.ts:473, 598): 1 is the
    /// mode with the MD5, the mini road (<c>rh2</c>) and the cards dealt face down in phase 0 (docs/THIET-KE-BACCARAT.md §10.Q5).
    /// </summary>
    public const int BackendVersion = 1;

    /// <summary>The seats (CFG:54 MAX_SEAT).</summary>
    public const int SeatCount = 7;

    /// <summary>The gates, 1 to 5: Player, Banker, Tie, Player pair, Banker pair (CFG:55-61 BET_IDS).</summary>
    public const int GateCount = 5;

    /// <summary>The unit a gate's return is counted in: 10,000 = the stake once (as Games.Baccarat.Paytable.Unit).</summary>
    public const int RateUnit = 10_000;

    public const int PlayerGate = 1;
    public const int BankerGate = 2;
    public const int TieGate = 3;
    public const int PlayerPairGate = 4;
    public const int BankerPairGate = 5;

    /// <summary>The statistics popup's call, under API_URL (CFG:243); the client sends no token with it (PA:159-171).</summary>
    public const string StatisticPath = "history/getStatisticBaccarat";

    /// <summary>The top winners popup's call, under API_URL (CFG:246).</summary>
    public const string TopWinnersPath = "action/" + ServiceId + "/getTopWinnersInfo";

    /// <summary>The table's players list, posted under API_URL (CFG:247).</summary>
    public const string TablePlayersPath = "action/" + ServiceId + "/getTablePlayers";
}

/// <summary>One of the seven seats (and the player's own row): <c>externalId:displayName:avatar:money:…</c> (PlayerWriter3971.ts:22-30).</summary>
/// <param name="Money">Whole coins: written in hundredths, as the client multiplies by 100.</param>
public readonly record struct BaccaratSeat(long PlayerId, string DisplayName, string Avatar, long Money);

/// <summary>
/// One finished round as the roads draw it — the mini road's <c>rh2</c> and the statistics popup's <c>results[]</c>. A PAST
/// round's outcome only: nothing here can carry the cards or the key of the round being played.
/// </summary>
/// <param name="Winner">1 Player, 2 Banker, 3 Tie.</param>
/// <param name="Natural">A hand counted 8 or 9 on two cards (<c>natr</c>).</param>
/// <param name="PlayerPoints">The Player's final points, 0 to 9.</param>
/// <param name="BankerPoints">The Banker's final points, 0 to 9.</param>
public readonly record struct BaccaratRoadResult(int Winner, bool PlayerPair, bool BankerPair, bool Natural, int PlayerPoints, int BankerPoints);

/// <summary>What a table says only when a player joins, catches up or a round begins: its rules and its recent past.</summary>
/// <param name="GateLimits">The five limits, gate 1 first, whole coins (<c>mxa</c>, BGS:1814-1823).</param>
/// <param name="GateReturns">The five listed returns ("1 ăn N"), gate 1 first, in <see cref="BaccaratWire.RateUnit"/>ths (<c>gr</c>).</param>
/// <param name="Chips">The chips, whole coins (<c>rob</c>; the first is the least bet, GW:104).</param>
/// <param name="Road">The last finished rounds, NEWEST first (<c>rh2</c>).</param>
public sealed record BaccaratTableFacts(
    IReadOnlyList<long> GateLimits,
    IReadOnlyList<int> GateReturns,
    IReadOnlyList<long> Chips,
    IReadOnlyList<BaccaratRoadResult> Road);

/// <summary>
/// The table as a frame tells it: its phase as <c>cs</c>, its money per gate, its seven seats. It has no place for a result:
/// the cards, the key and the winning gates go out in the phase-3 and phase-4 frames alone.
/// </summary>
/// <param name="Version">Strictly increasing for every client (BTGameStateTable.ts:209-224).</param>
/// <param name="PhaseEndMilliseconds">
/// The end of THIS phase. Phase 2's ends at the reveal, fixed when the round opened; phase 3's depends on the number of
/// cards and must not go out before phase 3 (docs/THIET-KE-BACCARAT.md §4.2).
/// </param>
/// <param name="GateTotals">Whole coins per gate: written in hundredths.</param>
/// <param name="Md5">The round's commitment: published from phase 0 on (GW:457-462).</param>
public sealed record BaccaratTableState(
    string TableId,
    long Version,
    long GameNumber,
    int PlayerCount,
    IReadOnlyList<BaccaratSeat> Seats,
    int Phase,
    long PhaseStartsMilliseconds,
    long PhaseEndMilliseconds,
    IReadOnlyDictionary<int, long> GateTotals,
    string? Md5);

/// <summary>A player's own row in the round: its money, its stakes and its numbering — no result (as Sicbo's row).</summary>
/// <param name="Version">Strictly increasing for the client that receives it (BTGameStateTable.ts:248-263).</param>
/// <param name="Stakes">Whole coins per gate the player holds in the round (<c>pbd</c>).</param>
/// <param name="Index"><c>curIdx</c> of <c>idx</c> "curIdx:lastIdx" (BTGameStateTable.ts:488-495).</param>
/// <param name="LastIndex"><c>lastIdx</c>: every request numbered at or below it is answered (BTGameStateTable.ts:423-441).</param>
public sealed record BaccaratPlayerState(
    long Version,
    long GameNumber,
    string TableId,
    BaccaratSeat Me,
    IReadOnlyDictionary<int, long> Stakes,
    long Index,
    long LastIndex);

/// <summary>One hand as the client shows it: its cards in the order they were dealt, its points on two cards and at the end.</summary>
/// <param name="Cards">Two or three card numbers, 0 to 51: suit × 13 + rank − 1 (docs/HOP-DONG-BACCARAT.md §6).</param>
/// <param name="TwoCardPoints">The points of the first two cards, shown before a third card (SR2:155-161).</param>
/// <param name="Points">The final points: the client tells the winner by them (GW:647).</param>
public sealed record BaccaratHand(IReadOnlyList<int> Cards, int TwoCardPoints, int Points);

/// <summary>
/// What phase 3 reveals: both hands, the gates they win, and the key that opens the MD5 shown since phase 0. Only the
/// phase-3 and phase-4 builders take it (<see cref="BaccaratFrames.ShowResult"/>, <see cref="BaccaratFrames.Finish"/>,
/// <see cref="BaccaratFrames.PlayerInShowResult"/>, <see cref="BaccaratFrames.PlayerInFinish"/>).
/// </summary>
/// <param name="WinningGates">The gates the coup wins: the winner's (Tie on a tie) and each pair there is (Games.Baccarat.Gates.Winning).</param>
/// <param name="KeyR">The result string written into the key (Games.Baccarat.Commitment.KeyROf): the MD5 was taken over it.</param>
/// <param name="KeyIndex">The client's <c>keyI</c>: <c>keyR</c> goes into the key after its character at this index.</param>
public sealed record BaccaratReveal(
    BaccaratHand Player,
    BaccaratHand Banker,
    IReadOnlyList<int> WinningGates,
    string KeyR,
    string Key,
    int KeyIndex);

/// <summary>What one player staked on one gate of a round, and what it got back: 0 lost, the stake back on a tie, more on a win.</summary>
public readonly record struct BaccaratGateWin(int Gate, long Stake, long Returned)
{
    public long Net => Returned - Stake;
}

/// <summary>One player's gates in a finished round, each with its stake and its return.</summary>
public sealed record BaccaratPlayerWins(long PlayerId, IReadOnlyList<BaccaratGateWin> Gates);

/// <summary>What a finished round paid, every player's, as each player's <c>pfe</c> tells it (docs/HOP-DONG-BACCARAT.md §5.7).</summary>
/// <param name="Seated">The seated players, in seat order (their wins fly to their seats).</param>
/// <param name="Players">Every player who bet in the round.</param>
public sealed record BaccaratRoundWins(IReadOnlyList<long> Seated, IReadOnlyDictionary<long, BaccaratPlayerWins> Players);

/// <summary>
/// The bets placed since the table's last <c>tbr</c>, as its <c>lbd</c> tells them: a seated player's under its id, everybody
/// else's summed under "a" (BetWriter3971.ts:35-55, as Sicbo's).
/// </summary>
public sealed record BaccaratNewBets(IReadOnlyList<BaccaratPlayerBets> Seated, IReadOnlyDictionary<int, long> Others)
{
    public static readonly BaccaratNewBets None = new([], new Dictionary<int, long>());

    public bool IsEmpty => Seated.Count == 0 && Others.Count == 0;
}

/// <summary>One player's money per gate, whole coins.</summary>
public sealed record BaccaratPlayerBets(long PlayerId, IReadOnlyDictionary<int, long> Gates);

/// <summary>
/// The payload (<c>da</c>) of each Baccarat message, every key spelled as the client reads it before GameState3971.ts:62-80
/// renames it (the SHORT names: <c>tbd</c>, <c>lbd</c>, <c>cp</c>, <c>gwr</c>, <c>pbd</c>, <c>ttb</c>, <c>tbr</c>, <c>pwr</c>,
/// <c>v</c>, <c>tId</c>). Money: whole coins in, hundredths written wherever the client multiplies by 100, whole coins where
/// it does not (<c>ttb</c>, <c>mn</c>, <c>wam</c>, <c>tam</c>). Stakes are multiples of 1,000 coins and every return a
/// multiple of 50 (the Banker's 0.95), so every hundredths figure is a multiple of 0.5 and <c>100 * Number(…)</c> is exact.
/// </summary>
/// <remarks>
/// The result — cards, <c>cr</c>, <c>gwr</c>, <c>sr</c>, <c>key</c>, <c>keyI</c>, <c>keyR</c>, the wins — is a
/// <see cref="BaccaratReveal"/> / <see cref="BaccaratRoundWins"/>, and only the phase-3 and phase-4 builders take one: no table,
/// <c>tsu</c>, <c>tbr</c>, <c>psu</c>, <c>cbr</c> or phase 0–2 row can carry it.
/// </remarks>
public static class BaccaratFrames
{
    /// <summary>"#" + the game number, as players see it.</summary>
    public static string GameNumber(long gn) => "#" + gn.ToString(CultureInfo.InvariantCulture);

    /// <summary>Whole coins as hundredths, shortest form: 1_950 → "19.5", 1_000 → "10".</summary>
    public static string Hundredths(long coins) =>
        (coins / 100m).ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary><c>cs</c>: "phase:starts:end", epoch milliseconds (BGS:1803-1813).</summary>
    public static string Cs(int phase, long startsMilliseconds, long endMilliseconds) =>
        string.Create(CultureInfo.InvariantCulture, $"{phase}:{startsMilliseconds}:{endMilliseconds}");

    /// <summary>"gate:hundredths,…" by ascending gate, zero amounts left out (tbd, pbd).</summary>
    public static string GateAmounts(IReadOnlyDictionary<int, long> coins)
    {
        ArgumentNullException.ThrowIfNull(coins);
        return string.Join(',', coins.Where(p => p.Value != 0).OrderBy(p => p.Key)
            .Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Key}:{Hundredths(p.Value)}")));
    }

    /// <summary>The seats: "id:name:avatar:hundredths:" each (PlayerWriter3971.ts:22-30; the empty fifth field is the rank).</summary>
    public static string Seats(IEnumerable<BaccaratSeat> seats)
    {
        ArgumentNullException.ThrowIfNull(seats);
        return string.Join(',', seats.Select(seat => SeatText(seat) + ":"));
    }

    /// <summary>The player's own row: "id:name:avatar:hundredths:0:" (the 0 is uenv, BGS:1839-1846).</summary>
    public static string PlayerInfo(BaccaratSeat me) => SeatText(me) + ":0:";

    /// <summary>
    /// A return as the client prints it after "1 ăn " (DynamicPayout3971.ts:57-63) and in its box (BTBetItem.ts:95-97): the
    /// number itself, a point for a fraction — 20,000 → "2", 19,500 → "1.95".
    /// </summary>
    public static string Rate(int returnInUnits) =>
        returnInUnits > 0
            ? (returnInUnits / (decimal)BaccaratWire.RateUnit).ToString("0.####", CultureInfo.InvariantCulture)
            : throw new ArgumentOutOfRangeException(nameof(returnInUnits), returnInUnits, "A listed return is above 0.");

    /// <summary>
    /// <c>gr</c>: "gate|1:N,…", gate 1 first — the client splits on "|" then on ":" (BTGameWriter.ts:140-150,
    /// DynamicPayout3971.ts:57-63). All five: a box without one keeps a blank rate.
    /// </summary>
    public static string GateRates(IReadOnlyList<int> returns)
    {
        ArgumentNullException.ThrowIfNull(returns);
        RequireFive(returns.Count, nameof(returns));
        return string.Join(',', returns.Select((rate, i) => string.Create(CultureInfo.InvariantCulture, $"{i + 1}|1:{Rate(rate)}")));
    }

    /// <summary>
    /// <c>mxa</c>: "gate:limit,…" in whole coins, gate 1 first (GW:585-613; BGS:1814-1823). All five: the client keys its gates
    /// by it, and betting a gate it lacks throws (bt-betting-gate-manager.ts:51-52).
    /// </summary>
    public static string GateLimits(IReadOnlyList<long> limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        RequireFive(limits.Count, nameof(limits));
        return string.Join(',', limits.Select((limit, i) => limit > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{i + 1}:{limit}")
            : throw new ArgumentOutOfRangeException(nameof(limits), limit, "A gate's limit is above 0.")));
    }

    /// <summary>
    /// <c>rh2</c>, the mini road: "rs|bankerPair;playerPair,…" NEWEST first — the client reverses it (GW:685-709) — a pair "1",
    /// none "0" (BigRoadMiniItem3971.ts:72-83 shows a pair for anything but "0"), then "-side:count" for the running streak
    /// (<see cref="Streak"/>; ChainResults3971.ts:57-66: side 1 the Player, anything else the Banker), left out when there is none.
    /// </summary>
    public static string Road(IReadOnlyList<BaccaratRoadResult> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        var road = string.Join(',', newestFirst.Select(result =>
        {
            Check(result);
            return string.Create(CultureInfo.InvariantCulture, $"{result.Winner}|{Flag(result.BankerPair)};{Flag(result.PlayerPair)}");
        }));
        return Streak(newestFirst) is { } streak
            ? string.Create(CultureInfo.InvariantCulture, $"{road}-{streak.Side}:{streak.Count}")
            : road;
    }

    /// <summary>
    /// The running streak — the latest side that won and how many rounds in a row it has (the mini road's chain and the
    /// statistics' <c>latestGate</c>/<c>countLatestGate</c>): ties neither count nor break it, as the big road draws them in
    /// the column they fall in (AnalyticMini3971.ts:65-69). None while no round but ties has been played.
    /// </summary>
    public static (int Side, int Count)? Streak(IReadOnlyList<BaccaratRoadResult> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        var side = 0;
        var count = 0;
        foreach (var result in newestFirst.Where(result => result.Winner != BaccaratWire.TieGate))
        {
            if (side == 0)
            {
                side = result.Winner;
            }
            else if (result.Winner != side)
            {
                break;
            }

            count++;
        }

        return side == 0 ? null : (side, count);
    }

    /// <summary>
    /// <c>cr</c>: "p1;p2[;p3]:twoCardPoints:points,b1;b2[;b3]:twoCardPoints:points" — the Player's hand first, the Banker's after
    /// the comma (GW:615-651): the first two cards are opened, then the third, and the winner is told by the final points.
    /// The final points are always written: without them the client compares nothing and shows a tie (GW:621, 647).
    /// </summary>
    public static string CardResult(BaccaratReveal reveal)
    {
        Check(reveal);
        return HandText(reveal.Player) + "," + HandText(reveal.Banker);
    }

    /// <summary><c>gwr</c>: the winning gates, ascending, "," between (GW:203, 625-634).</summary>
    public static string WinningGates(BaccaratReveal reveal)
    {
        Check(reveal);
        return string.Join(',', reveal.WinningGates.Order().Select(gate => gate.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// <c>sr</c>: the gates already won on the first two cards of each hand — the pairs, "4", "5" or "4,5": the client lights
    /// their boxes as it opens those cards (GW:209-211; SR2:69, 150-173). Empty when there is no pair.
    /// </summary>
    public static string SureWins(BaccaratReveal reveal)
    {
        Check(reveal);
        return string.Join(',', reveal.WinningGates.Order()
            .Where(gate => gate is BaccaratWire.PlayerPairGate or BaccaratWire.BankerPairGate)
            .Select(gate => gate.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// <c>brs</c>: the recipient's own boxes that gave something back, "gate:net hundredths:w", ascending (GW:248-261):
    /// "+net" on a win, and on a net of 0 — a Player or Banker stake given back on a tie — "hoàn" (CompoBet3971.ts:200-218).
    /// </summary>
    public static string BoxResults(BaccaratReveal reveal, BaccaratPlayerWins? own)
    {
        var winning = WinningSet(reveal);
        if (own is null)
        {
            return string.Empty;
        }

        return string.Join(',', Paid(own, winning).Select(gate =>
            string.Create(CultureInfo.InvariantCulture, $"{gate.Gate}:{Hundredths(gate.Net)}:w")));
    }

    /// <summary>
    /// <c>tbr</c> of <c>pfe</c>: each winning gate's NET payout over the whole table, "gate:hundredths,…" — the chips that fly
    /// from the dealer into the box (FinishState3971_v2.ts:108-117), as Sicbo's. A stake given back on a tie wins nothing.
    /// </summary>
    public static string TableNet(BaccaratReveal reveal, BaccaratRoundWins wins)
    {
        var winning = WinningSet(reveal);
        ArgumentNullException.ThrowIfNull(wins);
        var net = new SortedDictionary<int, long>();
        foreach (var player in wins.Players.Values)
        {
            foreach (var gate in Paid(player, winning).Where(gate => winning.Contains(gate.Gate)))
            {
                net[gate.Gate] = net.GetValueOrDefault(gate.Gate) + gate.Net;
            }
        }

        return string.Join(',', net.Where(p => p.Value > 0)
            .Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Key}:{Hundredths(p.Value)}")));
    }

    /// <summary>
    /// <c>prd</c>: what flies from the boxes to each seat, "id:gate|gross;…", then to everybody else ("a:gate|gross;…"), then to
    /// the recipient — always last, even empty (FinishState3971_v2.ts:119-141, as Sicbo's). GROSS: the stake with its win, and a
    /// Player or Banker stake given back on a tie — the client clears every chip of the table first, so a stake that is not
    /// listed here vanishes instead of coming home.
    /// </summary>
    public static string Payouts(BaccaratReveal reveal, BaccaratRoundWins wins, long recipientId)
    {
        var winning = WinningSet(reveal);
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
            prd.Add("a:" + string.Join(';', crowd.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Key}|{Hundredths(p.Value)}"))));
        }

        prd.Add(recipientId.ToString(CultureInfo.InvariantCulture) + ":" + (own is null ? string.Empty : Returns(Paid(own, winning))));
        return string.Join(',', prd);

        static string Returns(IEnumerable<BaccaratGateWin> gates) =>
            string.Join(';', gates.Select(g => string.Create(CultureInfo.InvariantCulture, $"{g.Gate}|{Hundredths(g.Returned)}")));
    }

    /// <summary>
    /// <c>pwr</c>: each seat's win, "id:won[:given back]" in hundredths — <c>won</c> what its winning gates returned, gross;
    /// <c>given back</c> its Player and Banker stakes on a tie, written only when there are some (GW:653-683: the client shows
    /// "+won+given back", or "hoàn" alone). Then everybody else's under "a", then the recipient's own whenever it bet: the
    /// client skips its own id in the list but builds its own line — its "+wam", its "hoàn", the dealer's win or loss
    /// animation — only from a <c>pwr</c> that is not empty (GW:655, 675-680; FinishState3971_v2.ts:142-215).
    /// </summary>
    public static string PlayerWins(BaccaratReveal reveal, BaccaratRoundWins wins, long recipientId)
    {
        var winning = WinningSet(reveal);
        var (seated, others, own) = Parties(wins, recipientId);
        var pwr = new List<string>();
        foreach (var player in seated)
        {
            var (won, givenBack) = Split(player, winning);
            if (won + givenBack > 0)
            {
                pwr.Add(Entry(player.PlayerId.ToString(CultureInfo.InvariantCulture), won, givenBack));
            }
        }

        long crowdWon = 0, crowdGivenBack = 0;
        foreach (var player in others)
        {
            var (won, givenBack) = Split(player, winning);
            crowdWon += won;
            crowdGivenBack += givenBack;
        }

        if (crowdWon + crowdGivenBack > 0)
        {
            pwr.Add(Entry("a", crowdWon, crowdGivenBack));
        }

        if (own is not null && own.Gates.Any(gate => gate.Stake > 0))
        {
            var (won, givenBack) = Split(own, winning);
            pwr.Add(Entry(recipientId.ToString(CultureInfo.InvariantCulture), won, givenBack));
        }

        return string.Join(',', pwr);

        static string Entry(string who, long won, long givenBack) =>
            who + ":" + Hundredths(won) + (givenBack > 0 ? ":" + Hundredths(givenBack) : string.Empty);
    }

    /// <summary>The table, as a join or a catch-up gives it (nlr, mst): its state, its rules, its chips, its road (GW:50-138, 302-354).</summary>
    public static JsonObject Table(BaccaratTableState state, BaccaratTableFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var table = TableUpdate(state);
        table["rob"] = string.Join(',', facts.Chips.Select(chip => chip.ToString(CultureInfo.InvariantCulture)));
        WriteRules(table, facts);
        table["rh2"] = Road(facts.Road);
        table["feav"] = BaccaratWire.BackendVersion;
        return table;
    }

    /// <summary>
    /// <c>tsu</c> of a new round's phase 0: the table with its rules and its road. The client clears the round on the new game
    /// number and redraws its mini road from this frame's <c>rh2</c>; it deals the four cards face down for (nt − svt) and shows
    /// THIS frame's <c>md5</c> (GW:177-190, 457-489) — so a phase 0 without its MD5 is refused.
    /// </summary>
    public static JsonObject NewRound(BaccaratTableState state, BaccaratTableFacts facts)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(facts);
        if (state.Phase != 0 || string.IsNullOrEmpty(state.Md5))
        {
            throw new ArgumentException("A new round is told in phase 0, with its MD5.", nameof(state));
        }

        var table = TableUpdate(state);
        WriteRules(table, facts);
        table["rh2"] = Road(facts.Road);
        return table;
    }

    /// <summary><c>tsu</c>: the table entered a phase ({tId, v, gn, cp, ps, cs, tbd, st, md5?}, GW:424-462).</summary>
    public static JsonObject TableUpdate(BaccaratTableState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Phase is < 0 or > 4)
        {
            throw new ArgumentOutOfRangeException(nameof(state), state.Phase, "A table's phase is 0 to 4 (GameState3971.ts:208-235).");
        }

        var table = new JsonObject
        {
            ["tId"] = state.TableId,
            ["v"] = state.Version,
            ["gn"] = GameNumber(state.GameNumber),
            ["cp"] = state.PlayerCount,
            ["ps"] = Seats(state.Seats),
            ["cs"] = Cs(state.Phase, state.PhaseStartsMilliseconds, state.PhaseEndMilliseconds),
            ["tbd"] = GateAmounts(state.GateTotals),
            ["st"] = "t",
        };
        if (state.Md5 is { } md5)
        {
            table["md5"] = md5;
        }

        return table;
    }

    /// <summary>
    /// <c>tbr</c>: the table while it takes bets ({lbd, tId, v, gn, tbd, psm}, BetWriter3971.ts:23-83) — its money per gate, the
    /// bets placed since the last one, and the seated players' money "id:hundredths,…". <paramref name="version"/> may not move
    /// by more than one from the last <c>tbr</c> a client got this round (BTGameStateTable.ts:237-242): count it per client.
    /// </summary>
    public static JsonObject TableBetting(
        string tableId,
        long version,
        long gameNumber,
        IReadOnlyDictionary<int, long> gateTotals,
        BaccaratNewBets newBets,
        IReadOnlyList<BaccaratSeat> seats)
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
            ["psm"] = string.Join(',', seats.Select(seat => string.Create(CultureInfo.InvariantCulture, $"{seat.PlayerId}:{Hundredths(seat.Money)}"))),
        };
    }

    /// <summary><c>psu</c>: the seats or the count changed ({v, ps, cp}).</summary>
    public static JsonObject PlayerList(long version, IReadOnlyList<BaccaratSeat> seats, int playerCount) => new()
    {
        ["v"] = version,
        ["ps"] = Seats(seats),
        ["cp"] = playerCount,
    };

    /// <summary>
    /// The player's own row in phases 0 to 2: {v, gn, tId, pi, st:"p", mn}; <c>pbd</c> and <c>ttb</c> once it holds stakes
    /// (GW:63-87, 355-362), <c>idx</c> once it numbered a request. No <c>cs</c>, and nothing of the result.
    /// </summary>
    public static JsonObject Player(BaccaratPlayerState player)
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
    /// The player's row for a join or catch-up in phase 3: its row with the phase's <c>cs</c> — the animation runs for its
    /// (nt − svt), read from the ROW (GW:192-231) — and the result as <c>pse</c> gives it (GW:153, 401).
    /// </summary>
    public static JsonObject PlayerInShowResult(BaccaratPlayerState player, long startsMilliseconds, long endMilliseconds, BaccaratReveal reveal)
    {
        var row = Player(player);
        row["cs"] = Cs(3, startsMilliseconds, endMilliseconds);
        WriteReveal(row, reveal);
        return row;
    }

    /// <summary>
    /// The player's row for a join or catch-up in phase 4: the cards shown as already opened (<c>cr</c>, <c>gwr</c>, the key:
    /// GW:153-170, 401-418) and the wins as <c>pfe</c> gives them (GW:171, 419). The client reads the cards of a phase-4 row
    /// without a check: a phase-4 table without them throws (GameDirector3971.ts:737-750).
    /// </summary>
    public static JsonObject PlayerInFinish(
        BaccaratPlayerState player,
        long startsMilliseconds,
        long endMilliseconds,
        BaccaratReveal reveal,
        BaccaratRoundWins wins)
    {
        var row = Player(player);
        WriteReveal(row, reveal);
        row["cs"] = Cs(4, startsMilliseconds, endMilliseconds);
        WriteWins(row, reveal, wins, player.Me.PlayerId);
        return row;
    }

    /// <summary>
    /// <c>nlr</c>: the join's answer — the player's row under its user id, the table under its id, keyed as BGS:538-569 reads
    /// them, with <c>cId</c> the join's command id. A table in phase 3 or 4 takes the row with the result
    /// (<see cref="PlayerInShowResult"/>, <see cref="PlayerInFinish"/>), and a table in phase 0 to 2 a row without it.
    /// </summary>
    public static JsonObject JoinResult(string userId, BaccaratPlayerState player, JsonObject row, JsonObject table, string commandId)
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
            ["groupId"] = BaccaratWire.ServiceId,
            ["serviceId"] = BaccaratWire.ServiceId,
            ["gc"] = BaccaratWire.RoomChannel,
            ["cId"] = commandId,
        };
    }

    /// <summary>
    /// <c>mst</c>: the answer to <c>glt</c> — player and table as a join gives them (BTGameStateTable.ts:375-411), with both
    /// <c>cId</c> and <c>commandId</c>; the same rule for the result as <see cref="JoinResult"/>.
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

    /// <summary><c>cbr</c>: the bets of these command ids are in — the player's row with <c>cId</c> "a;b;…" (BTGameStateTable.ts:248-283).</summary>
    public static JsonObject BetResult(BaccaratPlayerState player, IReadOnlyCollection<string> commandIds)
    {
        ArgumentNullException.ThrowIfNull(commandIds);
        var row = Player(player);
        row["cId"] = string.Join(';', commandIds);
        return row;
    }

    /// <summary>
    /// <c>pse</c>: the result, private, at the start of phase 3 ({cs, v, gn, cr, gwr, sr?, key, keyI, keyR}; GW:192-231, 575).
    /// The client shows it only with both <c>cr</c> and <c>gwr</c> (GW:203), animates it for (nt − svt) — 5 / 8 / 11 s for 4 /
    /// 5 / 6 cards (SR2:43, 247-262) — and opens the MD5 with the key, <c>keyI</c> as a NUMBER: it computes
    /// <c>keyI + 1</c> (MD53971.ts:100-103).
    /// </summary>
    public static JsonObject ShowResult(long version, long gameNumber, long startsMilliseconds, long endMilliseconds, BaccaratReveal reveal)
    {
        var result = new JsonObject
        {
            ["cs"] = Cs(3, startsMilliseconds, endMilliseconds),
            ["v"] = version,
            ["gn"] = GameNumber(gameNumber),
        };
        WriteReveal(result, reveal);
        return result;
    }

    /// <summary>
    /// <c>pfe</c>: phase 4, private, after the settlement ({cs, tam, brs, wam, prd, gwr, tbr, v, gn, pwr, tId}; GW:233-281, 577;
    /// FinishState3971_v2.ts:58-215). The client takes it only with the table's <c>gn</c> and a higher <c>v</c>
    /// (BTGameStateTable.ts:362). The recipient's own: <c>wam</c> what its winning gates returned, <c>tam</c> its stakes given
    /// back on a tie, whole coins (GW:675-680).
    /// </summary>
    public static JsonObject Finish(
        long version,
        long gameNumber,
        string tableId,
        long startsMilliseconds,
        long endMilliseconds,
        BaccaratReveal reveal,
        BaccaratRoundWins wins,
        long recipientId)
    {
        var finish = new JsonObject
        {
            ["cs"] = Cs(4, startsMilliseconds, endMilliseconds),
            ["v"] = version,
            ["gn"] = GameNumber(gameNumber),
            ["tId"] = tableId,
            ["gwr"] = WinningGates(reveal),
        };
        WriteWins(finish, reveal, wins, recipientId);
        return finish;
    }

    /// <summary><c>ep</c> (<see cref="Cc30Frames.Error"/>).</summary>
    public static JsonArray Error(string code, string? commandId) => Cc30Frames.Error(code, commandId);

    /// <summary>The wallet (<see cref="Cc30Frames.Wallet"/>).</summary>
    public static JsonObject Wallet(long amount, long version, long readAtMilliseconds, string? commandId = null) =>
        Cc30Frames.Wallet(amount, version, readAtMilliseconds, commandId);

    /// <summary>The result's fields, as <c>pse</c> and the phase 3–4 rows carry them.</summary>
    private static void WriteReveal(JsonObject frame, BaccaratReveal reveal)
    {
        frame["cr"] = CardResult(reveal);
        frame["gwr"] = WinningGates(reveal);
        if (SureWins(reveal) is { Length: > 0 } sure)
        {
            frame["sr"] = sure;
        }

        frame["key"] = reveal.Key;
        frame["keyI"] = reveal.KeyIndex;
        frame["keyR"] = reveal.KeyR;
    }

    /// <summary>The wins' fields, as <c>pfe</c> and the phase-4 row carry them.</summary>
    private static void WriteWins(JsonObject frame, BaccaratReveal reveal, BaccaratRoundWins wins, long recipientId)
    {
        var winning = WinningSet(reveal);
        var own = wins.Players.GetValueOrDefault(recipientId);
        var (won, givenBack) = own is null ? (0L, 0L) : Split(own, winning);
        frame["brs"] = BoxResults(reveal, own);
        frame["pwr"] = PlayerWins(reveal, wins, recipientId);
        frame["tbr"] = TableNet(reveal, wins);
        frame["prd"] = Payouts(reveal, wins, recipientId);
        frame["wam"] = won;
        frame["tam"] = givenBack;
    }

    /// <summary><c>mxa</c>, <c>gr</c>: the limits and the rates. No <c>er</c>: Baccarat has no extra rate to show.</summary>
    private static void WriteRules(JsonObject table, BaccaratTableFacts facts)
    {
        table["mxa"] = GateLimits(facts.GateLimits);
        table["gr"] = GateRates(facts.GateReturns);
    }

    /// <summary>
    /// A phase-3 or phase-4 table goes with a row that carries the result, and a phase 0–2 table never does: the client would
    /// throw on the first (GameDirector3971.ts:737-750) and show the coup early on the second.
    /// </summary>
    private static void RequireResultWhereShown(JsonObject row, JsonObject table)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(table);
        var cs = table["cs"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : string.Empty;
        var shown = cs.StartsWith("3:", StringComparison.Ordinal) || cs.StartsWith("4:", StringComparison.Ordinal);
        var carries = row["cr"] is not null && row["gwr"] is not null;
        if (shown != carries)
        {
            throw new ArgumentException(
                shown
                    ? "A table in phase 3 or 4 is told with the player's row that carries the result."
                    : "A table before phase 3 is told with a row that carries no result.",
                nameof(row));
        }
    }

    /// <summary>The seated players (but the recipient), everybody else, and the recipient's own wins.</summary>
    private static (List<BaccaratPlayerWins> Seated, List<BaccaratPlayerWins> Others, BaccaratPlayerWins? Own) Parties(BaccaratRoundWins wins, long recipientId)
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

    /// <summary>A player's gates that gave something back, ascending — each checked against the round (<see cref="Gives"/>).</summary>
    private static IEnumerable<BaccaratGateWin> Paid(BaccaratPlayerWins player, HashSet<int> winning)
    {
        ArgumentNullException.ThrowIfNull(player);
        return player.Gates.Where(gate => Gives(gate, winning)).OrderBy(gate => gate.Gate);
    }

    /// <summary>What a player's winning gates returned, and its stakes given back on a tie.</summary>
    private static (long Won, long GivenBack) Split(BaccaratPlayerWins player, HashSet<int> winning)
    {
        long won = 0, givenBack = 0;
        foreach (var gate in Paid(player, winning))
        {
            if (winning.Contains(gate.Gate))
            {
                won += gate.Returned;
            }
            else
            {
                givenBack += gate.Returned;
            }
        }

        return (won, givenBack);
    }

    /// <summary>
    /// Whether a gate gave something back — and that what it gave is what the round allows: a winning gate more than its
    /// stake, a losing one nothing, a Player or Banker stake on a tie exactly itself. A narrator that says otherwise is wrong,
    /// and no frame is built from it.
    /// </summary>
    private static bool Gives(BaccaratGateWin gate, HashSet<int> winning)
    {
        RequireGate(gate.Gate, nameof(gate));
        if (gate.Stake < 0 || gate.Returned < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(gate), gate, "A stake and its return are not below 0.");
        }

        if (gate.Stake == 0)
        {
            if (gate.Returned != 0)
            {
                throw new ArgumentException($"Gate {gate.Gate} returned {gate.Returned} on no stake.", nameof(gate));
            }

            return false;
        }

        if (winning.Contains(gate.Gate))
        {
            if (gate.Returned <= gate.Stake)
            {
                throw new ArgumentException($"Winning gate {gate.Gate} returned {gate.Returned} on {gate.Stake}.", nameof(gate));
            }

            return true;
        }

        if (gate.Returned == 0)
        {
            return false;
        }

        var givenBack = winning.Contains(BaccaratWire.TieGate) && gate.Gate is BaccaratWire.PlayerGate or BaccaratWire.BankerGate;
        if (!givenBack || gate.Returned != gate.Stake)
        {
            throw new ArgumentException($"Gate {gate.Gate} did not win and returned {gate.Returned} on {gate.Stake}.", nameof(gate));
        }

        return true;
    }

    private static HashSet<int> WinningSet(BaccaratReveal reveal)
    {
        Check(reveal);
        return [.. reveal.WinningGates];
    }

    /// <summary>
    /// A reveal the client can show: two hands of two or three real cards whose points agree with the cards' count, the
    /// winning gates naming exactly the winner the points name (the client tells it by them, GW:647), and a key the index
    /// falls inside.
    /// </summary>
    private static void Check(BaccaratReveal reveal)
    {
        ArgumentNullException.ThrowIfNull(reveal);
        CheckHand(reveal.Player, nameof(reveal.Player));
        CheckHand(reveal.Banker, nameof(reveal.Banker));
        ArgumentNullException.ThrowIfNull(reveal.WinningGates);
        if (reveal.WinningGates.Distinct().Count() != reveal.WinningGates.Count)
        {
            throw new ArgumentException("A gate is listed once.", nameof(reveal));
        }

        foreach (var gate in reveal.WinningGates)
        {
            RequireGate(gate, nameof(reveal));
        }

        var winner = reveal.Player.Points > reveal.Banker.Points ? BaccaratWire.PlayerGate
            : reveal.Player.Points < reveal.Banker.Points ? BaccaratWire.BankerGate
            : BaccaratWire.TieGate;
        var named = reveal.WinningGates.Where(gate => gate <= BaccaratWire.TieGate).ToList();
        if (named.Count != 1 || named[0] != winner)
        {
            throw new ArgumentException($"The points name gate {winner} the winner; the winning gates say {string.Join(',', reveal.WinningGates)}.", nameof(reveal));
        }

        ArgumentException.ThrowIfNullOrEmpty(reveal.KeyR);
        ArgumentException.ThrowIfNullOrEmpty(reveal.Key);
        if (reveal.KeyIndex < 0 || reveal.KeyIndex >= reveal.Key.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(reveal), reveal.KeyIndex, "keyI names one of the key's characters.");
        }
    }

    private static void CheckHand(BaccaratHand hand, string name)
    {
        ArgumentNullException.ThrowIfNull(hand, name);
        ArgumentNullException.ThrowIfNull(hand.Cards, name);
        if (hand.Cards.Count is < 2 or > 3 || hand.Cards.Any(card => card is < 0 or > 51))
        {
            throw new ArgumentException("A hand is two or three cards, each 0 to 51.", name);
        }

        if (hand.TwoCardPoints is < 0 or > 9 || hand.Points is < 0 or > 9 || (hand.Cards.Count == 2 && hand.Points != hand.TwoCardPoints))
        {
            throw new ArgumentException("A hand counts 0 to 9, and a hand of two cards its two cards' points.", name);
        }
    }

    private static void Check(BaccaratRoadResult result)
    {
        var winner = result.PlayerPoints > result.BankerPoints ? BaccaratWire.PlayerGate
            : result.PlayerPoints < result.BankerPoints ? BaccaratWire.BankerGate
            : BaccaratWire.TieGate;
        if (result.PlayerPoints is < 0 or > 9 || result.BankerPoints is < 0 or > 9 || result.Winner != winner)
        {
            throw new ArgumentException($"A round won by {result.Winner} on {result.PlayerPoints} against {result.BankerPoints}.", nameof(result));
        }
    }

    private static void RequireGate(int gate, string name)
    {
        if (gate is < 1 or > BaccaratWire.GateCount)
        {
            throw new ArgumentOutOfRangeException(name, gate, "A gate is 1 to 5.");
        }
    }

    private static void RequireFive(int count, string name)
    {
        if (count != BaccaratWire.GateCount)
        {
            throw new ArgumentException($"One for each of the {BaccaratWire.GateCount} gates, gate 1 first.", name);
        }
    }

    private static string Flag(bool pair) => pair ? "1" : "0";

    private static string HandText(BaccaratHand hand) =>
        string.Join(';', hand.Cards.Select(card => card.ToString(CultureInfo.InvariantCulture)))
        + string.Create(CultureInfo.InvariantCulture, $":{hand.TwoCardPoints}:{hand.Points}");

    private static string SeatText(BaccaratSeat seat)
    {
        // ':' and ',' separate the fields and the seats: a name holding one would shift every field after it.
        var name = new StringBuilder(seat.DisplayName).Replace(':', ' ').Replace(',', ' ').ToString();
        return string.Create(CultureInfo.InvariantCulture, $"{seat.PlayerId}:{name}:{seat.Avatar}:{Hundredths(seat.Money)}");
    }
}
