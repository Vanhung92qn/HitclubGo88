using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Platform.Protocol.Sicbo;

/// <summary>Sicbo's names on the cc30 wire (docs/HOP-DONG-SICBO.md §4–5), each as the client spells it.</summary>
public static class SicboWire
{
    /// <summary>The game's service id (Config3979.ts:36): every request names it, every message carries it as <c>sid</c>.</summary>
    public const string ServiceId = "3979";

    /// <summary>The service of the wallet's state (live capture): <c>client-state-request</c> names it.</summary>
    public const string WalletServiceId = "wallet-service-id";

    /// <summary>The service of the chat (BTGameState.ts:1428-1453).</summary>
    public const string ChatServiceId = "chat-service";

    /// <summary>
    /// Between a chat line's writer and its text, "&lt;id&gt;:::&lt;text&gt;": the client writes its own id before every line
    /// it sends (ChatPopup3979.ts:418-425), and splits a line it is told at the first one (GameWriter3979.ts:429-450).
    /// </summary>
    public const string ChatIdSeparator = ":::";

    /// <summary>An emotion's text: "Emotion_" and its number, 1 to <see cref="TotalEmotions"/> (ChatPopup3979.ts:446-451, 375-416).</summary>
    public const string EmotionPrefix = "Emotion_";

    /// <summary>The client's emotions (Config3979.ts TOTAL_SMILEY).</summary>
    public const int TotalEmotions = 30;

    public const string Private = "private";
    public const string Presence = "presence";

    // Requests (BTKeyMapping.ts; BTGameState.ts:584-612, 1090, 1133, 1333-1343, 1428-1453).
    public const string JoinGame = "client-join-game-request";
    public const string Bet = "client-betting-request";
    public const string LeaveTable = "client-leave-table-request";
    public const string LatestState = "glt";
    public const string SendChat = "chat-message";
    public const string ReadChat = "get-chat-history";
    public const string StateRequest = "client-state-request";
    public const string ExtendToken = "exTkn";

    /// <summary>A renewed access token for the client, a plain event on "/" {token} (game-network.ts:1338-1345).</summary>
    public const string UpdateToken = "update-token";

    // Messages (BTKeyMapping.ts:11-83; BTGameStateTable.ts:87-94 for the table's short names).
    public const string JoinResult = "nlr";
    public const string TableState = "tsu";
    public const string TableBetting = "tbr";
    public const string PlayerList = "psu";
    public const string BetResult = "cbr";
    public const string ShowResult = "pse";
    public const string Finish = "pfe";
    public const string MultiState = "mst";
    public const string Error = "ep";
    public const string LeaveTableResult = "client-leave-table-result";

    /// <summary>Leaving the game (BTGameStateTable.ts:87-94 maps CLIENT_LEAVE_GAME_RESULT to it; live {groupId, serviceId, gc, cId}).</summary>
    public const string LeaveGameResult = "lg";
    public const string WalletUpdated = "wallet-updated";
    public const string StatePushed = "state-pushed";
    public const string ChatHistory = "chat-history";

    /// <summary>The channel of the game's room (BTGameState.ts:665): presence-3979; a table's is presence-&lt;table id&gt;.</summary>
    public const string RoomChannel = "presence-" + ServiceId;

    /// <summary>The client opens a channel as the namespace <c>/&lt;channel&gt;</c> with "presence" written "p" (game-network.ts:1535-1552).</summary>
    public static string NamespaceOf(string channel)
    {
        ArgumentException.ThrowIfNullOrEmpty(channel);
        return "/" + (channel.StartsWith("presence", StringComparison.Ordinal) ? "p" + channel["presence".Length..] : channel);
    }

    // Error codes (BTConfig.ts:60-90). Only the codes of BTGameStateTable.ts:295-297 make the client drop its pending bet.
    public const string BettingActionFailed = "0031";
    public const string ServerMaintain = "0099";
    public const string KickedPanic = "0034";

    /// <summary>The client leaves the game (BTGameStateTable.ts:178-183; live, when the login went elsewhere).</summary>
    public const string LoginGone = "0033";
}

/// <summary>One of the seven seats (and the player's own row): <c>externalId:displayName:avatar:money:…</c> (PlayerWriter3979.ts:22-31).</summary>
/// <param name="Money">Whole coins: written in hundredths, as the client multiplies by 100.</param>
public readonly record struct SicboSeat(long PlayerId, string DisplayName, string Avatar, long Money);

/// <summary>The last round's result as <c>lhr</c> carries it: <c>"d1,d2,d3:total:type"</c> (GameWriter3979.ts:134-149).</summary>
public readonly record struct SicboLastResult(int Die1, int Die2, int Die3, int ResultType);

/// <summary>The last bonus as <c>lbn</c> carries it: <c>"gate:multiplier|rounds ago"</c> (GameWriter3979.ts:151-159; live "31:10|5").</summary>
public readonly record struct SicboLastBonus(int Gate, int Multiplier, long RoundsAgo);

/// <summary>What a table says only when a player joins or catches up (nlr, mst): the rules of the table and its recent past.</summary>
/// <param name="GateLimits">The 52 limits, gate 1 first, whole coins (<c>mxa</c>, BTGameState.ts:1814-1823).</param>
/// <param name="GateRates">The 52 listed returns, gate 1 first (<c>gr</c> "1|1:2", BTGameWriter.ts:140-150).</param>
/// <param name="SingleFaceRates">The single-face gate's three returns (<c>er</c>, live "1:2,1:3,1:4").</param>
/// <param name="ResultHistory">The result types of the last rounds, oldest first (<c>rh</c>: 3 Tài, 4 Xỉu, 11 Bão).</param>
public sealed record SicboTableFacts(
    long MinimumStake,
    IReadOnlyList<long> GateLimits,
    IReadOnlyList<int> GateRates,
    IReadOnlyList<int> SingleFaceRates,
    IReadOnlyList<long> Chips,
    IReadOnlyList<int> ResultHistory,
    SicboLastResult? LastResult,
    SicboLastBonus? LastBonus);

/// <summary>The table as a frame tells it: its phase as <c>cs</c>, its money per gate, its seven seats.</summary>
/// <param name="Version">Strictly increasing for every client (BTGameStateTable.ts:209-224).</param>
/// <param name="GateTotals">Whole coins per gate: written in hundredths.</param>
/// <param name="Md5">The round's commitment — sent while the round is on (the live game sends it until the result).</param>
public sealed record SicboTableState(
    string TableId,
    long Version,
    long GameNumber,
    int PlayerCount,
    IReadOnlyList<SicboSeat> Seats,
    int Phase,
    long PhaseStartsMilliseconds,
    long PhaseEndMilliseconds,
    IReadOnlyDictionary<int, long> GateTotals,
    string? Md5);

/// <summary>A player's own row in the round (live nlr/mst {v, gn, tId, pi, st:"p", mn}; its stakes and numbering once it bet).</summary>
/// <param name="Version">Strictly increasing for the client that receives it (BTGameStateTable.ts:248-263).</param>
/// <param name="Stakes">Whole coins per gate the player holds in the round (<c>pbd</c>).</param>
/// <param name="Index">
/// <c>curIdx</c> of <c>idx</c> "curIdx:lastIdx": the client numbers its next request after it (BTGameStateTable.ts:488-495).
/// </param>
/// <param name="LastIndex">
/// <c>lastIdx</c>: every request numbered at or below it is answered — a pending one the client drops (BTGameStateTable.ts:423-441).
/// </param>
public sealed record SicboPlayerState(
    long Version,
    long GameNumber,
    string TableId,
    SicboSeat Me,
    IReadOnlyDictionary<int, long> Stakes,
    long Index,
    long LastIndex);

/// <summary>What one player staked on one gate of a round, and what it got back (0 when the gate lost).</summary>
public readonly record struct SicboGateWin(int Gate, long Stake, long Returned)
{
    public long Net => Returned - Stake;
}

/// <summary>One player's gates in a finished round, ascending, each with its stake and return.</summary>
public sealed record SicboPlayerWins(long PlayerId, IReadOnlyList<SicboGateWin> Gates)
{
    public long Returned => Gates.Sum(gate => gate.Returned);
}

/// <summary>What a finished round paid, as each player's <c>pfe</c> tells it (docs/HOP-DONG-SICBO.md §5.6).</summary>
/// <param name="WinningGates">Every gate the dice won, ascending.</param>
/// <param name="TableNet">Each winning gate's payout over the whole table, net of its stakes: the field <c>tbr</c>.</param>
/// <param name="Seated">The seated players, in seat order (their wins go to their seats).</param>
/// <param name="Players">Every player who bet in the round.</param>
public sealed record SicboRoundWins(
    IReadOnlyList<int> WinningGates,
    IReadOnlyDictionary<int, long> TableNet,
    IReadOnlyList<long> Seated,
    IReadOnlyDictionary<long, SicboPlayerWins> Players)
{
    /// <summary>
    /// What bettors the table names nowhere got back on each winning gate, gross — a virtual crowd's, which bets under no id:
    /// told under "a" with every other player's who is not seated.
    /// </summary>
    public IReadOnlyDictionary<int, long> Crowd { get; init; } = new Dictionary<int, long>();
}

/// <summary>
/// The bets placed since the table's last <c>tbr</c>, as its <c>lbd</c> tells them (live
/// <c>[{"994158":"17:2000"},{"a":"1:4500,3:6140,…"}]</c>): a seated player's under its id — its chips fly from its seat —,
/// everybody else's summed under "a" — they fly from the crowd (BetWriter3979.ts:23-50).
/// </summary>
/// <param name="Seated">The seated players who bet since, in seat order, each with its new money per gate (whole coins).</param>
/// <param name="Others">Everybody else's new money per gate (whole coins).</param>
public sealed record SicboNewBets(IReadOnlyList<SicboPlayerBets> Seated, IReadOnlyDictionary<int, long> Others)
{
    public static readonly SicboNewBets None = new([], new Dictionary<int, long>());

    public bool IsEmpty => Seated.Count == 0 && Others.Count == 0;
}

/// <summary>One player's money per gate, whole coins.</summary>
public sealed record SicboPlayerBets(long PlayerId, IReadOnlyDictionary<int, long> Gates);

/// <summary>
/// The payload (<c>da</c>) of each Sicbo message, every key spelled as the client reads it, the shapes as the live game sent
/// them (docs/HOP-DONG-SICBO.md §5–6). Money: whole coins in, hundredths written wherever the client multiplies by 100
/// (packed strings: BTBetWriter.ts:229-245, BTGameWriter.ts:152-181, PlayerWriter3979.ts:26); whole coins where it does not
/// (<c>ttb</c>, <c>wam</c>, <c>tam</c>, <c>mn</c>: shown or compared as they come, BTGameWriter.ts:174-178).
/// </summary>
public static class SicboFrames
{
    /// <summary>"#" + the game number, as players see it (live "#2767574").</summary>
    public static string GameNumber(long gn) => "#" + gn.ToString(CultureInfo.InvariantCulture);

    /// <summary>Whole coins as hundredths, shortest form: 58_100_980 → "581009.8", 1_000 → "10".</summary>
    public static string Hundredths(long coins) =>
        (coins / 100m).ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary><c>cs</c>: "phase:starts:end", epoch milliseconds (BTGameState.ts:1803-1813).</summary>
    public static string Cs(int phase, long startsMilliseconds, long endMilliseconds) =>
        string.Create(CultureInfo.InvariantCulture, $"{phase}:{startsMilliseconds}:{endMilliseconds}");

    /// <summary>"gate:hundredths,…" by ascending gate, zero amounts left out (tbd, pbd).</summary>
    public static string GateAmounts(IReadOnlyDictionary<int, long> coins)
    {
        ArgumentNullException.ThrowIfNull(coins);
        return string.Join(',', coins.Where(p => p.Value != 0).OrderBy(p => p.Key)
            .Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Key}:{Hundredths(p.Value)}")));
    }

    /// <summary>The seven seats: "id:name:avatar:hundredths:" each (live ps; the empty fifth field is the rank).</summary>
    public static string Seats(IEnumerable<SicboSeat> seats)
    {
        ArgumentNullException.ThrowIfNull(seats);
        return string.Join(',', seats.Select(seat => SeatText(seat) + ":"));
    }

    /// <summary>The player's own row: "id:name:avatar:hundredths:0:" (live pi; the 0 is uenv, BTGameState.ts:1839-1846).</summary>
    public static string PlayerInfo(SicboSeat me) => SeatText(me) + ":0:";

    /// <summary>The table, as a join or a catch-up gives it (nlr, mst): its state, its rules, its chips and its recent past.</summary>
    public static JsonObject Table(SicboTableState state, SicboTableFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var table = TableUpdate(state);
        table["bam"] = facts.MinimumStake;
        table["rob"] = string.Join(',', facts.Chips.Select(chip => chip.ToString(CultureInfo.InvariantCulture)));
        WriteRules(table, facts);
        WriteHistory(table, facts);
        return table;
    }

    /// <summary>
    /// <c>tsu</c> of a new round's phase 0: the table with its rules and its recent past (live {…, er, gr, mxa, rh, lhr, lbn}).
    /// On a new game number the client clears the round and shows the history, the last result and the last bonus it
    /// carries (GameWriter3979.ts:353-420).
    /// </summary>
    public static JsonObject NewRound(SicboTableState state, SicboTableFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var table = TableUpdate(state);
        WriteRules(table, facts);
        WriteHistory(table, facts);
        return table;
    }

    /// <summary><c>tsu</c>: the table entered a phase (live {tId, v, gn, cp, ps, cs, tbd, st, md5?}; md5 only before the result).</summary>
    public static JsonObject TableUpdate(SicboTableState state)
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
            ["st"] = "t",
        };
        if (state.Md5 is { } md5)
        {
            table["md5"] = md5;
        }

        return table;
    }

    /// <summary>
    /// <c>tbr</c>: the table while it takes bets (live {lbd, tId, v, gn, tbd, psm}) — its money per gate, the bets placed
    /// since the last one (<see cref="SicboNewBets"/>), and the seated players' money, "id:hundredths,…": the client shows
    /// the ones that moved on their seats (BetWriter3979.ts:69-84; live lists the movers only, the same to it).
    /// <paramref name="version"/> may not move by more than one from the last <c>tbr</c> a client got this round
    /// (BTGameStateTable.ts:226-245): count it per client.
    /// </summary>
    public static JsonObject TableBetting(
        string tableId,
        long version,
        long gameNumber,
        IReadOnlyDictionary<int, long> gateTotals,
        SicboNewBets newBets,
        IReadOnlyList<SicboSeat> seats)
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

    /// <summary><c>psu</c>: the seats or the count changed (live {v, ps, cp}).</summary>
    public static JsonObject PlayerList(long version, IReadOnlyList<SicboSeat> seats, int playerCount) => new()
    {
        ["v"] = version,
        ["ps"] = Seats(seats),
        ["cp"] = playerCount,
    };

    /// <summary>
    /// The player's own row: live {v, gn, tId, pi, st:"p", mn}; <c>pbd</c> and <c>ttb</c> once it holds stakes, <c>idx</c> once
    /// it numbered a request. No <c>cs</c>: a row without one leaves the client's phase alone (BTGameWriter.ts:89-108).
    /// </summary>
    public static JsonObject Player(SicboPlayerState player)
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
    /// <c>nlr</c>: the join's answer — the player's row under its user id, the table under its id, keyed as BGS:538-569
    /// reads them, with <c>cId</c> the join's command id (BGS:604-611).
    /// </summary>
    public static JsonObject JoinResult(string userId, SicboPlayerState player, JsonObject row, JsonObject table, string commandId)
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
            ["groupId"] = SicboWire.ServiceId,
            ["serviceId"] = SicboWire.ServiceId,
            ["gc"] = SicboWire.RoomChannel,
            ["cId"] = commandId,
        };
    }

    /// <summary>
    /// <c>mst</c>: the answer to <c>glt</c> — player and table as a join gives them (BTGameStateTable.ts:367-411). The glt waits
    /// for an mst whose <c>commandId</c> is its own (BTGameState.ts:1097-1103) and the panic handler reads <c>cId</c>
    /// (BTGameStateTable.ts:399): both are written.
    /// </summary>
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

    /// <summary><c>cbr</c>: the bets of these command ids are in — the player's row with <c>cId</c> "a;b;…" (BTGameStateTable.ts:248-283).</summary>
    public static JsonObject BetResult(SicboPlayerState player, IReadOnlyCollection<string> commandIds)
    {
        ArgumentNullException.ThrowIfNull(commandIds);
        var row = Player(player);
        row["cId"] = string.Join(';', commandIds);
        return row;
    }

    /// <summary>
    /// <c>pse</c>: the result, private, at the start of phase 3 (live {cs, keyR, keyS, key, gwr, v, nw, gb?, dr}): the dice as
    /// "d1,d2,d3:total:type", every winning gate, the bonus, and the key that opens the MD5. With the bonus, the recipient's
    /// own return on its gate, <paramref name="bonusWin"/> coins, as <c>gbr</c> "gate:hundredths" (GameWriter3979.ts:120-132,
    /// 482): the banner of its bonus win plays only for a <c>gbr</c> (ShowResultState3979.ts:144-145) — so none for 0.
    /// </summary>
    public static JsonObject ShowResult(
        long version,
        int phase,
        long startsMilliseconds,
        long endMilliseconds,
        (int First, int Second, int Third) dice,
        int resultType,
        IReadOnlyList<int> winningGates,
        (int Gate, int Multiplier)? bonus,
        string keyR,
        string keyS,
        string key,
        long bonusWin = 0)
    {
        ArgumentNullException.ThrowIfNull(winningGates);
        var result = new JsonObject
        {
            ["cs"] = Cs(phase, startsMilliseconds, endMilliseconds),
            ["keyR"] = keyR,
            ["keyS"] = keyS,
            ["key"] = key,
            ["gwr"] = string.Join(',', winningGates.Select(g => g.ToString(CultureInfo.InvariantCulture))),
            ["v"] = version,
            ["nw"] = 0,
            ["dr"] = string.Create(
                CultureInfo.InvariantCulture,
                $"{dice.First},{dice.Second},{dice.Third}:{dice.First + dice.Second + dice.Third}:{resultType}"),
        };
        if (bonus is { } given)
        {
            result["gb"] = string.Create(CultureInfo.InvariantCulture, $"{given.Gate}:{given.Multiplier}");
            if (bonusWin > 0)
            {
                result["gbr"] = string.Create(CultureInfo.InvariantCulture, $"{given.Gate}:{Hundredths(bonusWin)}");
            }
        }

        return result;
    }

    /// <summary>
    /// <c>pfe</c>: phase 4, private, after the settlement (live {cs, tam, brs, wam, prd, gwr, tbr, v, gn, pwr, tId}). Measured on
    /// three live rounds (docs/HOP-DONG-SICBO.md §5.6): <c>tbr</c> is each winning gate's NET payout over the table;
    /// <c>prd</c> "seat:gate|gross;…,a:gate|gross;…,me:gate|gross;…" is what flies from the winning boxes to each seat, to
    /// the others ("a") and to the recipient, GROSS (stake × rate × bonus); <c>pwr</c> "seat:gross,…,a:gross" sums it per
    /// seat (FinishState3979.ts:47-104; BTGameWriter.ts:152-181) — all in hundredths. The recipient's own: <c>wam</c> its
    /// gross return in whole coins (shown beside the seats' <c>pwr</c>, BTGameWriter.ts:174-178), <c>brs</c> its winning
    /// boxes "gate:net hundredths:w" (CompoBet3979.ts:196-208: "+amount", "l" marks a loss).
    /// </summary>
    public static JsonObject Finish(
        long version,
        long gameNumber,
        string tableId,
        int phase,
        long startsMilliseconds,
        long endMilliseconds,
        SicboRoundWins wins,
        long recipientId)
    {
        ArgumentNullException.ThrowIfNull(wins);
        var own = wins.Players.GetValueOrDefault(recipientId);
        var ownWon = own?.Gates.Where(gate => gate.Returned > 0).ToList() ?? [];
        var seated = wins.Seated
            .Where(id => id != recipientId && wins.Players.TryGetValue(id, out var player) && player.Returned > 0)
            .Select(id => wins.Players[id])
            .ToList();
        var seatedIds = wins.Seated.ToHashSet();
        var others = new SortedDictionary<int, long>();
        foreach (var player in wins.Players.Values.Where(p => p.PlayerId != recipientId && !seatedIds.Contains(p.PlayerId)))
        {
            foreach (var gate in player.Gates.Where(g => g.Returned > 0))
            {
                others[gate.Gate] = others.GetValueOrDefault(gate.Gate) + gate.Returned;
            }
        }

        foreach (var (gate, returned) in wins.Crowd.Where(p => p.Value > 0))
        {
            others[gate] = others.GetValueOrDefault(gate) + returned;
        }

        var prd = seated.Select(player => string.Create(CultureInfo.InvariantCulture, $"{player.PlayerId}:{Returns(player.Gates)}")).ToList();
        if (others.Count > 0)
        {
            prd.Add("a:" + string.Join(';', others.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Key}|{Hundredths(p.Value)}"))));
        }

        prd.Add(string.Create(CultureInfo.InvariantCulture, $"{recipientId}:{Returns(ownWon)}"));
        var pwr = seated.Select(player => string.Create(CultureInfo.InvariantCulture, $"{player.PlayerId}:{Hundredths(player.Returned)}")).ToList();
        if (others.Count > 0)
        {
            pwr.Add("a:" + Hundredths(others.Values.Sum()));
        }

        // The recipient's own too, when it won: the client reads the others' entries and skips its own, but shows its own
        // "+amount" (wam) only with a pwr that is not empty (BTGameWriter.ts:151-177) — alone a winner, it never saw it.
        if (ownWon.Sum(win => win.Returned) is var ownReturned and > 0)
        {
            pwr.Add(string.Create(CultureInfo.InvariantCulture, $"{recipientId}:{Hundredths(ownReturned)}"));
        }

        return new JsonObject
        {
            ["cs"] = Cs(phase, startsMilliseconds, endMilliseconds),
            ["tam"] = 0,
            ["brs"] = string.Join(',', ownWon.Select(w => string.Create(CultureInfo.InvariantCulture, $"{w.Gate}:{Hundredths(w.Net)}:w"))),
            ["wam"] = ownWon.Sum(w => w.Returned),
            ["prd"] = string.Join(',', prd),
            ["gwr"] = string.Join(',', wins.WinningGates.Select(g => g.ToString(CultureInfo.InvariantCulture))),
            ["tbr"] = string.Join(',', wins.TableNet.Where(p => p.Value > 0).OrderBy(p => p.Key)
                .Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Key}:{Hundredths(p.Value)}"))),
            ["v"] = version,
            ["gn"] = GameNumber(gameNumber),
            ["pwr"] = string.Join(',', pwr),
            ["tId"] = tableId,
        };

        static string Returns(IEnumerable<SicboGateWin> gates) =>
            string.Join(';', gates.Where(g => g.Returned > 0).Select(g => string.Create(CultureInfo.InvariantCulture, $"{g.Gate}|{Hundredths(g.Returned)}")));
    }

    /// <summary>
    /// <c>ep</c>: an error, an array whose LAST element carries <c>code</c> and <c>commandId</c> (BTGameStateTable.ts:179-183,
    /// 299-322: the client splits commandId on ";").
    /// </summary>
    public static JsonArray Error(string code, string? commandId) =>
    [
        new JsonObject { ["code"] = code, ["commandId"] = commandId ?? string.Empty },
    ];

    /// <summary>The wallet as the live game pushes it (wallet-updated, state-pushed): main only, no promotion wallet.</summary>
    public static JsonObject Wallet(long amount, long version, long readAtMilliseconds, string? commandId = null)
    {
        var wallet = new JsonObject
        {
            ["amount"] = amount,
            ["availableAmount"] = amount,
            ["version"] = version,
            ["pAmt"] = 0,
            ["pAvaiAmt"] = 0,
            ["pVer"] = version,
            ["stateType"] = "wallet-type",
            ["rt"] = readAtMilliseconds,
        };
        if (commandId is not null)
        {
            wallet["commandId"] = commandId;
        }

        return wallet;
    }

    /// <summary><c>mxa</c>, <c>gr</c>, <c>er</c>: the limits and the rates (BTGameState.ts:1814-1823; BTGameWriter.ts:140-150).</summary>
    private static void WriteRules(JsonObject table, SicboTableFacts facts)
    {
        table["mxa"] = string.Join(',', facts.GateLimits.Select((limit, i) => string.Create(CultureInfo.InvariantCulture, $"{i + 1}:{limit}")));
        table["gr"] = string.Join(',', facts.GateRates.Select((rate, i) => string.Create(CultureInfo.InvariantCulture, $"{i + 1}|1:{rate}")));
        table["er"] = string.Join(',', facts.SingleFaceRates.Select(rate => string.Create(CultureInfo.InvariantCulture, $"1:{rate}")));
    }

    /// <summary><c>rh</c>, <c>lhr</c>, <c>lbn</c>: the recent results, the last one, the last bonus (GameWriter3979.ts:134-159, 391-418).</summary>
    private static void WriteHistory(JsonObject table, SicboTableFacts facts)
    {
        table["rh"] = string.Join(',', facts.ResultHistory.Select(type => type.ToString(CultureInfo.InvariantCulture)));
        if (facts.LastResult is { } last)
        {
            table["lhr"] = string.Create(
                CultureInfo.InvariantCulture,
                $"{last.Die1},{last.Die2},{last.Die3}:{last.Die1 + last.Die2 + last.Die3}:{last.ResultType}");
        }

        if (facts.LastBonus is { } bonus)
        {
            table["lbn"] = string.Create(CultureInfo.InvariantCulture, $"{bonus.Gate}:{bonus.Multiplier}|{bonus.RoundsAgo}");
        }
    }

    private static string SeatText(SicboSeat seat)
    {
        // ':' and ',' separate the fields and the seats: a name holding one would shift every field after it.
        var name = new StringBuilder(seat.DisplayName).Replace(':', ' ').Replace(',', ' ').ToString();
        return string.Create(CultureInfo.InvariantCulture, $"{seat.PlayerId}:{name}:{seat.Avatar}:{Hundredths(seat.Money)}");
    }
}
