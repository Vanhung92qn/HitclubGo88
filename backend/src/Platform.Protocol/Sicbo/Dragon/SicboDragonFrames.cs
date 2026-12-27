using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Protocol.Cc30;

namespace Platform.Protocol.Sicbo.Dragon;

/// <summary>
/// Sicbo Dragon's names on the cc30 socket (docs/cong/go88/HOP-DONG-SICBO-DRAGON.md §1, §3, §8, §9): its service id, the
/// long-key dialect it shares with the other crowded Ktek table (<see cref="KtekTableWire"/>), and the codes and limits its
/// own bundle declares. Cited from Client/hitclub/assets/: CFG = scripts/T410/Config3998.js, GS = scripts/T412/gameState3998.js.
/// </summary>
public static class SicboDragonWire
{
    /// <summary>The service id every request names and every message carries as <c>sid</c> (CFG:7 GAME_ID).</summary>
    public const string ServiceId = "3998";

    /// <summary>What the REST history calls the game (Director3998.js:1226: "ktrng_" + GAME_ID).</summary>
    public const string HistoryGameKey = "ktrng_" + ServiceId;

    // The dialect's names, under the names this game's code uses.
    public const string JoinGame = KtekTableWire.JoinGame;
    public const string LatestState = KtekTableWire.LatestState;
    public const string Bet = KtekTableWire.Bet;
    public const string LeaveTable = KtekTableWire.LeaveTable;
    public const string SendChat = KtekTableWire.SendChat;
    public const string ReadChat = KtekTableWire.ReadChat;
    public const string JoinTableWithId = KtekTableWire.JoinTableWithId;
    public const string QuickJoinTable = KtekTableWire.QuickJoinTable;
    public const string JoinGameResult = KtekTableWire.JoinGameResult;
    public const string JoinGameDenied = KtekTableWire.JoinGameDenied;
    public const string JoinTableResult = KtekTableWire.JoinTableResult;
    public const string LeaveTableResult = KtekTableWire.LeaveTableResult;
    public const string StateUpdated = KtekTableWire.StateUpdated;
    public const string MultiState = KtekTableWire.MultiState;
    public const string Error = KtekTableWire.Error;
    public const string ChatMessage = KtekTableWire.ChatMessage;
    public const string ChatHistory = KtekTableWire.ChatHistory;
    public const string SystemChat = KtekTableWire.SystemChat;
    public const string Private = Cc30Wire.Private;
    public const string Presence = Cc30Wire.Presence;

    /// <summary>The lobby's channel: the table list is pushed here (GS:417, 433).</summary>
    public static string RoomChannel { get; } = KtekTableWire.RoomChannel(ServiceId);

    /// <summary>Opened beside the table's, and left with it (GS:461-463, 746-750).</summary>
    public static string NotifyChannel { get; } = KtekTableWire.NotifyChannel(ServiceId);

    public static string TableChannel(string tableId) => KtekTableWire.TableChannel(tableId);

    public static string NamespaceOf(string channel) => Cc30Wire.NamespaceOf(channel);

    public static string TableId(long table) => KtekTableWire.TableId(ServiceId, table);

    public static bool TryParseTableId(string? wire, out long table) => KtekTableWire.TryParseTableId(ServiceId, wire, out table);

    // The codes the client acts on (GS:605-624 for a bet, GS:742-761 for the rest). Any other code only shows words.

    /// <summary>A bet was not taken: the client gives the chips back to the hand that threw them (GS:608).</summary>
    public const string BettingActionFailed = Cc30Wire.BettingActionFailed;

    /// <summary>
    /// The other codes that give a bet's chips back (GS:608-609). They are the former operator's wallet refusals; this server
    /// uses <see cref="BettingActionFailed"/> for every refusal, and keeps these named so a reader knows they are not ours.
    /// </summary>
    public static readonly IReadOnlySet<string> BetRefusalCodes =
        new HashSet<string>(StringComparer.Ordinal) { BettingActionFailed, "W2001", "W2004", "W2008", "W2408", "W2500", "W29999" };

    /// <summary>The player is out of the table: the client drops both channels and shows the words (GS:746-750).</summary>
    public const string LeftTable = "0027";

    /// <summary>🔴 The EMPTY code is a real code here, read the same as <see cref="LeftTable"/> (GS:746). Never a missing field.</summary>
    public const string LeftTableQuietly = "";

    /// <summary>Maintenance: the client goes to its die mode (GS:752).</summary>
    public const string ServerMaintain = Cc30Wire.ServerMaintain;

    /// <summary>The login went elsewhere, or ended: the client shows the words and leaves the game (GS:754-757).</summary>
    public const string LoginGone = Cc30Wire.LoginGone;

    /// <summary>Kicked: read exactly as <see cref="LoginGone"/> by this bundle (GS:754).</summary>
    public const string KickedPanic = "0100";

    // Chat (CFG:299-302; §9 of the contract).
    public const string ChatServiceId = Cc30Wire.ChatServiceId;
    public const string ChatIdSeparator = Cc30Wire.ChatIdSeparator;
    public const string EmotionPrefix = Cc30Wire.EmotionPrefix;

    /// <summary>🔴 Twelve, not the thirty of the Sunwin bundles (CFG:302 TOTAL_SMILEY).</summary>
    public const int TotalEmotions = 12;

    /// <summary>CFG:301 LIMIT_CHAT_HISTORY.</summary>
    public const int ChatHistoryKept = 40;

    /// <summary>CFG:299 CHAT_DELAY_IN_SECONDS: the client waits this long between its own lines; the table holds writers to it too.</summary>
    public static readonly TimeSpan ChatEvery = TimeSpan.FromSeconds(5);

    /// <summary>CFG:300 LIMIT_CHAT_MONEY: under this the client will not even send a line.</summary>
    public const long ChatLeastBalance = 50_000;

    /// <summary>
    /// What the family's commitment joins its two halves with — <c>Games.Sicbo.Commitment.Separator</c>, repeated here because
    /// this project references no game's rules (Platform.Protocol.csproj). A test holds the two to each other
    /// (SicboDragonFramesTests). The client reads this character nowhere: it shows the halves and copies them joined
    /// (BTMD5.js:180), which is why the separator can ride in <see cref="SicboDragonFrames.WireKey"/>.
    /// </summary>
    public const string KeySeparator = "|";
}

/// <summary>
/// One shown seat of a Dragon table: the client splits the row on ":" and reads exactly four fields —
/// <c>displayName:avatar:money:eui</c> (playerHolder3998.js:124 builds its own row that way, playerItem3998.js:71-78 reads
/// t[0] t[1] t[2] t[3], and playerHolder3998.js:357-364 finds a row's player by t[3] and its wallet by t[2]).
/// </summary>
/// <param name="PlayerId">The eui: the player's id as the client knows it, all digits.</param>
/// <param name="Money">Whole coins — the client shows <c>Number(field)</c> with no scaling.</param>
public readonly record struct SicboDragonSeat(long PlayerId, string DisplayName, string Avatar, long Money);

/// <summary>
/// The paytable the server pushes, which the client holds none of: its own rules image prints an EMPTY table
/// (subgames/ktek_rng_3998/Sprites/Info_Sicbo.png) and fills it from these four fields (Director3998.js:414-437 fires
/// UPDATE_MAX_BET, UPDATE_GATE_RATE, UPDATE_GATE_EXTRA_RATE and UPDATE_PAYOUT_VERSION; scripts/T414/HelpPopupController3998.js:141-177
/// renders them). A frame may leave them out: the client keeps the last it was given (Director3998.js:415, 420, 427).
/// </summary>
/// <param name="GateLimits">The most one player may hold on each gate, gate 1 first, whole coins (<c>mxa</c>).</param>
/// <param name="GateRates">What each gate pays, gate 1 first: the <c>b</c> of the shown "1:b" (<c>gr</c>).</param>
/// <param name="SingleFaceRates">What one face pays on one, two and three dice (<c>er</c>).</param>
/// <param name="PayoutVersion">Shown as "Version: " + this (HelpPopupController3998.js:176).</param>
/// <param name="Chips">The chips the client lays out, smallest first (<c>rob</c>, GameLayer3998.js:75-76).</param>
public sealed record SicboDragonPaytable(
    IReadOnlyList<long> GateLimits,
    IReadOnlyList<int> GateRates,
    IReadOnlyList<int> SingleFaceRates,
    string PayoutVersion,
    IReadOnlyList<long> Chips);

/// <summary>The dice a round showed: <c>dr</c> "d1,d2,d3:total:type", type 3 Tài, 4 Xỉu, 11 Bão (CFG:178-182 TYPE_RESULT).</summary>
public readonly record struct SicboDragonResult(int Die1, int Die2, int Die3, int ResultType)
{
    public int Total => Die1 + Die2 + Die3;
}

/// <summary>
/// The commitment a round publishes, as the three labels of the MD5 box read it (BTMD5.js:133-197 — the client VERIFIES
/// nothing: it shows <see cref="Md5"/>, then shows the two halves and copies <c>KeyR + Key</c> joined with no separator of
/// its own). Contract §7.3: <c>KeyR</c> is "[d1-d2-d3]" and <c>Key</c> carries the separator, so the copied string is
/// exactly what the family's constraint hashed.
/// </summary>
public readonly record struct SicboDragonCommitment(string Md5, string? KeyR, string? Key)
{
    /// <summary>Before the reveal only the hash is told; the two halves come with the result.</summary>
    public bool Revealed => KeyR is not null && Key is not null;
}

/// <summary>
/// What a Dragon table frame says. Every field but the clock is optional on the wire — the client keeps what it last had —
/// but a frame that opens a phase carries the whole table, because a client may have joined one frame ago.
/// </summary>
/// <param name="Version">🔴 A table frame is taken only when its version is STRICTLY above the last (GS:767).</param>
/// <param name="GameNumber">The round, written "#" and seven digits (Center.prefab's matchingInfo placeholder "#0031768").</param>
/// <param name="Phase">0 start · 1 betting · 2 locked · 3 result · 4 finished (Director3998.js:395-410).</param>
/// <param name="Seated">The players the table SHOWS: six others at most, the prefab has user1..user6 beside myPlayer.</param>
/// <param name="PlayerCount">Everyone at the table; the client shows <c>PlayerCount − Seated.Count</c> standing (GameLayer3998.js:402-407).</param>
/// <param name="GateTotals">The table's money per gate, whole coins — written in hundredths.</param>
/// <param name="TopBettors">The biggest bettor of each gate, by display name (<c>tw</c>, GameLayer3998.js:374-390).</param>
/// <param name="ResultHistory">The last rounds' result types, oldest first (<c>rh</c> before the ";").</param>
public sealed record SicboDragonTable
{
    public required string TableId { get; init; }

    public required long Version { get; init; }

    public required long GameNumber { get; init; }

    public required int Phase { get; init; }

    public required long PhaseStartsMilliseconds { get; init; }

    public required long PhaseEndMilliseconds { get; init; }

    public required IReadOnlyList<SicboDragonSeat> Seated { get; init; }

    public required int PlayerCount { get; init; }

    public IReadOnlyDictionary<int, long>? GateTotals { get; init; }

    public IReadOnlyDictionary<int, string>? TopBettors { get; init; }

    public IReadOnlyList<int>? ResultHistory { get; init; }

    /// <summary>
    /// The newest result the table has SHOWN — this round's once it is out, the round before until then. It is what goes
    /// after the ";" of <c>rh</c>: a client that joins mid-round reads that half for the panel beside the board
    /// (GameLayer3998.js:551-559 takes split(";")[1] and prints its total and its type), so leaving it empty before the
    /// reveal painted "UNDEFINED / UNDEFINED" there for everyone who joined between two results.
    /// </summary>
    public SicboDragonResult? LastShownResult { get; init; }

    public SicboDragonResult? Result { get; init; }

    public IReadOnlyList<int>? WinningGates { get; init; }

    public SicboDragonPaytable? Paytable { get; init; }

    public SicboDragonCommitment? Commitment { get; init; }

    /// <summary>The bets placed since the last frame, each under its bettor's eui (<c>le.lbds</c>, GameLayer3998.js:450-473).</summary>
    public IReadOnlyList<SicboDragonBets>? NewBets { get; init; }
}

/// <summary>One bettor's new money per gate since the table's last frame, whole coins.</summary>
public sealed record SicboDragonBets(long PlayerId, IReadOnlyDictionary<int, long> Gates);

/// <summary>
/// A player's own frame. 🔴 At phase 4 it carries the whole finish — the clock, the dice, the winning gates and the money —
/// because the client renders the finish FROM THIS FRAME, not from the table's (gameState3998.js:671-697 emits FINISH_EVENT
/// with the player's state, Director3998.js:580-598 passes it to Layout3998.js:133-136, which reads nt and svt and hands it
/// to GameLayer3998.js:224-258 for st, dr, gwrs, pwrs, wam and brs).
/// </summary>
/// <param name="Version">🔴 Through <c>state-updated</c> the client needs STRICTLY above (GS:550-552); through
/// <c>multi-state-pushed</c>, at or above (GS:839). Count it per client, upward.</param>
/// <param name="GameNumber">Must equal the table frame's to the character: the client drops a frame whose <c>gn</c> differs (GS:547-549).</param>
/// <param name="Stakes">What the player holds on each gate this round, whole coins (<c>bds</c>).</param>
/// <param name="CommandId">The bet this frame answers: the client waits 3 s for its own command id here (GS:1228-1240).</param>
/// <param name="GateReturns">What each gate gave the player back, whole coins (<c>brs</c>).</param>
/// <param name="TableReturns">What every winner at the table got back, by eui, whole coins (<c>pwrs</c>).</param>
/// <param name="Won">The player's own return, whole coins — shown as it comes (<c>wam</c>, GameLayer3998.js:244-245).</param>
public sealed record SicboDragonPlayer
{
    public required long PlayerId { get; init; }

    public required long Version { get; init; }

    public required long GameNumber { get; init; }

    public required int Phase { get; init; }

    public required SicboDragonSeat Me { get; init; }

    public IReadOnlyDictionary<int, long>? Stakes { get; init; }

    public string? CommandId { get; init; }

    public long PhaseStartsMilliseconds { get; init; }

    public long PhaseEndMilliseconds { get; init; }

    public SicboDragonResult? Result { get; init; }

    public IReadOnlyList<int>? WinningGates { get; init; }

    public IReadOnlyDictionary<int, long>? GateReturns { get; init; }

    public IReadOnlyDictionary<long, long>? TableReturns { get; init; }

    public long Won { get; init; }
}

/// <summary>
/// Sicbo Dragon's frames, each field spelled as its bundle reads it. Money: whole coins in; written in HUNDREDTHS where the
/// client multiplies by 100 (<c>bds</c>, <c>brs</c>, <c>pwrs</c>) and whole where it does not (<c>mn</c>, the seats' wallet,
/// <c>wam</c>, <c>mxa</c>) — contract §3.3. The shapes an envelope puts these in are <see cref="KtekTableFrames"/>'s.
/// </summary>
public static class SicboDragonFrames
{
    /// <summary>The MD5 box is on for this game: <c>ek</c> 1 (Director3998.js:357, GameLayer3998.js:149).</summary>
    public const int Md5On = 1;

    /// <summary>
    /// The round number as the client prints it: "#" and seven digits (Center.prefab's matchingInfo placeholder "#0031768";
    /// CenterLayer3998.js:224-226 shows it unchanged). The table's and the player's must match to the character (GS:547-549).
    /// </summary>
    public static string GameNumber(long round) =>
        "#" + round.ToString("D7", CultureInfo.InvariantCulture);

    /// <summary>
    /// The wire's <c>key</c>, the secret half with the separator in front, so that the copy button's <c>keyR + key</c> —
    /// joined with nothing of the client's own (BTMD5.js:180) — is exactly the string the family's constraint hashed
    /// (contract §7.3). <paramref name="resultKey"/> is the round's stored key.
    /// </summary>
    public static string WireKey(string resultKey) => SicboDragonWire.KeySeparator + resultKey;

    /// <summary>
    /// The history popup's single <c>key</c>: the whole hashed string. It splits the field itself at exactly 7 characters —
    /// <c>slice(0, 7)</c> the result, <c>slice(7)</c> the key (HistoryPopup3998.js:551-559) — which is why this version's keyR
    /// is bracketed and so seven characters long (Games.Sicbo.Commitment.BracketedKeyRLength).
    /// </summary>
    public static string HistoryKey(string keyR, string resultKey)
    {
        ArgumentNullException.ThrowIfNull(keyR);
        return keyR + WireKey(resultKey);
    }

    /// <summary>
    /// Whole coins as hundredths, shortest form. 🔴 The player's own <c>bds</c> is re-read with <c>parseInt</c>
    /// (GS:1293-1299), which would cut a fraction, while the table's uses <c>Number</c> (GameLayer3998.js:367): every stake
    /// is a multiple of the 1,000-coin chips (CFG:33), so no hundredth is ever fractional.
    /// </summary>
    public static string Hundredths(long coins) => (coins / 100m).ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>"gate:hundredths,…" by ascending gate, a gate with nothing on it left out (<c>bds</c>, <c>brs</c>).</summary>
    public static string GateAmounts(IReadOnlyDictionary<int, long> coins)
    {
        ArgumentNullException.ThrowIfNull(coins);
        return string.Join(',', coins.Where(gate => gate.Value != 0).OrderBy(gate => gate.Key)
            .Select(gate => string.Create(CultureInfo.InvariantCulture, $"{gate.Key}:{Hundredths(gate.Value)}")));
    }

    /// <summary>"eui:hundredths,…" (<c>pwrs</c>, bettingBox3998.js:380-394); ascending by id, so two frames of one round read alike.</summary>
    public static string PlayerAmounts(IReadOnlyDictionary<long, long> coins)
    {
        ArgumentNullException.ThrowIfNull(coins);
        return string.Join(',', coins.Where(player => player.Value != 0).OrderBy(player => player.Key)
            .Select(player => string.Create(CultureInfo.InvariantCulture, $"{player.Key}:{Hundredths(player.Value)}")));
    }

    /// <summary>The shown seats: "name:avatar:coins:eui,…". Names and avatars are cleaned: a ":" in one would shift every field after it.</summary>
    public static string Seats(IEnumerable<SicboDragonSeat> seats)
    {
        ArgumentNullException.ThrowIfNull(seats);
        return string.Join(',', seats.Select(seat => string.Create(
            CultureInfo.InvariantCulture,
            $"{KtekTableFrames.Clean(seat.DisplayName)}:{KtekTableFrames.Clean(seat.Avatar)}:{seat.Money}:{seat.PlayerId}")));
    }

    /// <summary>"gate:name,…": the biggest bettor of each gate (<c>tw</c>, GameLayer3998.js:374-390 reads o[0] and o[1]).</summary>
    public static string TopBettors(IReadOnlyDictionary<int, string> byGate)
    {
        ArgumentNullException.ThrowIfNull(byGate);
        return string.Join(',', byGate.OrderBy(gate => gate.Key)
            .Select(gate => string.Create(CultureInfo.InvariantCulture, $"{gate.Key}:{KtekTableFrames.Clean(gate.Value)}")));
    }

    /// <summary>"d1,d2,d3:total:type" (<c>dr</c>, GameLayer3998.js:539-550).</summary>
    public static string Result(SicboDragonResult result) => string.Create(
        CultureInfo.InvariantCulture,
        $"{result.Die1},{result.Die2},{result.Die3}:{result.Total}:{result.ResultType}");

    /// <summary>
    /// <c>rh</c>: the result types of the last rounds, oldest first, then ";" and the whole <c>dr</c> of the newest result
    /// SHOWN (<see cref="SicboDragonTable.LastShownResult"/>) — the board reads the part before the ";" and the panel beside
    /// it the part after (GameLayer3998.js:551-559 takes split(";")[1], the only place a joining client reads that result).
    /// </summary>
    public static string ResultHistory(IReadOnlyList<int> types, SicboDragonResult? last)
    {
        ArgumentNullException.ThrowIfNull(types);
        return string.Join(',', types.Select(type => type.ToString(CultureInfo.InvariantCulture)))
               + ";" + (last is { } result ? Result(result) : string.Empty);
    }

    /// <summary>"gate,…": the gates the dice won (<c>gwrs</c>, bettingBox3998.js:167-180 reads the part before any ":").</summary>
    public static string WinningGates(IReadOnlyList<int> gates)
    {
        ArgumentNullException.ThrowIfNull(gates);
        return string.Join(',', gates.Select(gate => gate.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>"gate:coins,…", whole coins (<c>mxa</c>, ListGateMaxBetAmount3998.js:91-99 prints it through convertNumberToK).</summary>
    public static string GateLimits(IReadOnlyList<long> limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        return string.Join(',', limits.Select((limit, index) =>
            string.Create(CultureInfo.InvariantCulture, $"{index + 1}:{limit}")));
    }

    /// <summary>"gate:1:pays,…" — the popup shows "1:pays" (<c>gr</c>, HelpPopupController3998.js:155-170).</summary>
    public static string GateRates(IReadOnlyList<int> rates)
    {
        ArgumentNullException.ThrowIfNull(rates);
        return string.Join(',', rates.Select((pays, index) =>
            string.Create(CultureInfo.InvariantCulture, $"{index + 1}:1:{pays}")));
    }

    /// <summary>
    /// "dice:1:pays,…", one group per number of dice showing the face (<c>er</c>, bettingBox3998.js:102-108 reads exactly
    /// three groups and prints "1:pays KHI CÓ &lt;dice&gt; VIÊN").
    /// </summary>
    public static string SingleFaceRates(IReadOnlyList<int> rates)
    {
        ArgumentNullException.ThrowIfNull(rates);
        if (rates.Count != 3)
        {
            throw new ArgumentException("The single-face rates are three: one, two and three dice.", nameof(rates));
        }

        return string.Join(',', rates.Select((pays, index) =>
            string.Create(CultureInfo.InvariantCulture, $"{index + 1}:1:{pays}")));
    }

    /// <summary>The chips, smallest first (<c>rob</c>, GameLayer3998.js:75-76).</summary>
    public static string Chips(IReadOnlyList<long> chips)
    {
        ArgumentNullException.ThrowIfNull(chips);
        return string.Join(',', chips.Select(chip => chip.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// The table's frame. 🔴 <c>ps</c> is always written, even empty: the client splits it with no guard (GS:774, 797).
    /// 🔴 <c>le.jps</c> and <c>le.lps</c> are NOT written: the client deletes them and works out who came and went by
    /// comparing <c>ps</c> with the ids it remembers (GS:769-795).
    /// </summary>
    public static JsonObject Table(SicboDragonTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var json = new JsonObject
        {
            ["tableId"] = table.TableId,
            ["version"] = table.Version,
            ["gn"] = GameNumber(table.GameNumber),
            ["cs"] = table.Phase,
            ["st"] = table.PhaseStartsMilliseconds,
            ["nt"] = table.PhaseEndMilliseconds,
            ["ps"] = Seats(table.Seated),
            ["cps"] = table.PlayerCount,
            ["ek"] = Md5On,
        };
        if (table.GateTotals is { } totals)
        {
            json["bds"] = GateAmounts(totals);
        }

        if (table.TopBettors is { Count: > 0 } top)
        {
            json["tw"] = TopBettors(top);
        }

        // Nothing shown yet (a table opening on an empty game): no rh at all. An rh whose tail is empty is worse than none —
        // the client splits it anyway and prints "undefined / undefined" in the panel beside the board (GL:551-559).
        if (table.ResultHistory is { Count: > 0 } history)
        {
            json["rh"] = ResultHistory(history, table.Result ?? table.LastShownResult);
        }

        if (table.Result is { } result)
        {
            json["dr"] = Result(result);
        }

        if (table.WinningGates is { Count: > 0 } winning)
        {
            json["gwrs"] = WinningGates(winning);
        }

        WritePaytable(json, table.Paytable);
        WriteCommitment(json, table.Commitment);
        WriteLastEvent(json, table);
        return json;
    }

    /// <summary>
    /// The player's own frame. At phase 4 it carries the finish — the clock, the dice and the money — because that is where
    /// the client reads them (see <see cref="SicboDragonPlayer"/>).
    /// </summary>
    public static JsonObject Player(SicboDragonPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var json = new JsonObject
        {
            ["version"] = player.Version,
            ["gn"] = GameNumber(player.GameNumber),
            ["cs"] = player.Phase,
            ["eui"] = player.PlayerId.ToString(CultureInfo.InvariantCulture),
            ["dn"] = KtekTableFrames.Clean(player.Me.DisplayName),
            ["avatar"] = KtekTableFrames.Clean(player.Me.Avatar),
            ["mn"] = player.Me.Money,
        };
        if (player.Stakes is { } stakes && stakes.Values.Any(amount => amount != 0))
        {
            json["bds"] = GateAmounts(stakes);
        }

        if (player.PhaseStartsMilliseconds > 0)
        {
            json["st"] = player.PhaseStartsMilliseconds;
            json["nt"] = player.PhaseEndMilliseconds;
        }

        if (player.Result is { } result)
        {
            json["dr"] = Result(result);
        }

        if (player.WinningGates is { Count: > 0 } winning)
        {
            json["gwrs"] = WinningGates(winning);
        }

        if (player.GateReturns is { Count: > 0 } returns)
        {
            json["brs"] = GateAmounts(returns);
        }

        if (player.TableReturns is { Count: > 0 } paid)
        {
            json["pwrs"] = PlayerAmounts(paid);
        }

        if (player.Won != 0)
        {
            json["wam"] = player.Won;
        }

        KtekTableFrames.AddCommand(json, player.CommandId);
        return json;
    }

    private static void WritePaytable(JsonObject json, SicboDragonPaytable? paytable)
    {
        if (paytable is null)
        {
            return;
        }

        json["mxa"] = GateLimits(paytable.GateLimits);
        json["gr"] = GateRates(paytable.GateRates);
        json["er"] = SingleFaceRates(paytable.SingleFaceRates);
        json["pov"] = paytable.PayoutVersion;
        json["rob"] = Chips(paytable.Chips);
    }

    private static void WriteCommitment(JsonObject json, SicboDragonCommitment? commitment)
    {
        if (commitment is not { } commit)
        {
            return;
        }

        json["md5"] = commit.Md5;
        if (commit is { KeyR: { } keyR, Key: { } key })
        {
            json["keyR"] = keyR;
            json["key"] = key;
        }
    }

    private static void WriteLastEvent(JsonObject json, SicboDragonTable table)
    {
        var bets = table.NewBets;
        var hasBets = bets is { Count: > 0 };
        if (!hasBets && table.Result is null)
        {
            return;
        }

        var last = new JsonObject();
        if (hasBets)
        {
            var list = new JsonArray();
            foreach (var bettor in bets!)
            {
                list.Add(new JsonObject
                {
                    [bettor.PlayerId.ToString(CultureInfo.InvariantCulture)] = GateAmounts(bettor.Gates),
                });
            }

            last["lbds"] = list;
        }

        if (table.Result is { } result)
        {
            last["dr"] = Result(result);
        }

        json["le"] = last;
    }
}
