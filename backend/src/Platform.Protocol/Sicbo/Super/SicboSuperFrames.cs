using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Protocol.Cc30;

namespace Platform.Protocol.Sicbo.Super;

/// <summary>
/// Sicbo Super's names on the cc30 socket (docs/cong/go88/HOP-DONG-SICBO-SUPER.md §1, §2, §11): its service id, the SHORT
/// key dialect it shares with Sicbo Tài Phú (<see cref="Cc30Wire"/>), and the limits its own bundle declares. Cited from
/// Client/hitclub/assets/ (go88 is the same file): CFG = subgames/ktek_rng_3932/scripts/T439/Config3932.js,
/// BCFG = subgames/ktek_rng_3932/scripts/T424/BTBaseConfig3932.js, TBL = scripts/T418/BTGameStateTable3932.js,
/// GS = scripts/T452/gameState3932.js (the FINAL class, the one globalNetworkV3.js:54 builds).
/// </summary>
public static class SicboSuperWire
{
    /// <summary>The service id every request names and every message carries as <c>sid</c> (CFG:19, BCFG:90).</summary>
    public const string ServiceId = "3932";

    /// <summary>What the REST history calls the game (BTPopupController3932.js:145).</summary>
    public const string HistoryGameKey = "ktrng_" + ServiceId;

    // The dialect is the short-name one, unchanged: TBL:131-139 overrides only four names, and all four are already
    // Cc30Wire's (ep, mst, lg, pfe). Named here so a reader of this version sees the whole set in one place.
    public const string JoinGame = Cc30Wire.JoinGame;
    public const string Bet = Cc30Wire.Bet;
    public const string LeaveTable = Cc30Wire.LeaveTable;
    public const string LatestState = Cc30Wire.LatestState;
    public const string SendChat = Cc30Wire.SendChat;
    public const string ReadChat = Cc30Wire.ReadChat;
    public const string JoinResult = Cc30Wire.JoinResult;
    public const string TableState = Cc30Wire.TableState;
    public const string TableBetting = Cc30Wire.TableBetting;
    public const string PlayerList = Cc30Wire.PlayerList;
    public const string BetResult = Cc30Wire.BetResult;
    public const string ShowResult = Cc30Wire.ShowResult;
    public const string Finish = Cc30Wire.Finish;
    public const string MultiState = Cc30Wire.MultiState;
    public const string Error = Cc30Wire.Error;
    public const string LeaveTableResult = Cc30Wire.LeaveTableResult;
    public const string LeaveGameResult = Cc30Wire.LeaveGameResult;
    public const string WalletUpdated = Cc30Wire.WalletUpdated;
    public const string StatePushed = Cc30Wire.StatePushed;
    public const string ChatHistory = Cc30Wire.ChatHistory;
    public const string Private = Cc30Wire.Private;
    public const string Presence = Cc30Wire.Presence;
    public const string WalletServiceId = Cc30Wire.WalletServiceId;
    public const string ChatServiceId = Cc30Wire.ChatServiceId;
    public const string ChatIdSeparator = Cc30Wire.ChatIdSeparator;
    public const string EmotionPrefix = Cc30Wire.EmotionPrefix;

    public const string BettingActionFailed = Cc30Wire.BettingActionFailed;
    public const string ServerMaintain = Cc30Wire.ServerMaintain;
    public const string KickedPanic = Cc30Wire.KickedPanic;
    public const string LoginGone = Cc30Wire.LoginGone;

    /// <summary>The game's room channel; the one table's is <c>presence-&lt;table id&gt;</c> (TBL:158).</summary>
    public const string RoomChannel = "presence-" + ServiceId;

    /// <summary>Opened beside the table's and dropped with it (TBL:164).</summary>
    public const string NotifyChannel = "presence-" + ServiceId + "-notify";

    /// <summary>The one table of this version: no table lobby (BTGameState3932.js:419-422 isLobbyMode() is false).</summary>
    public const string TableId = ServiceId + "000001";

    /// <summary>Its channel as the client opens it: /p-&lt;table id&gt;.</summary>
    public static readonly string TableNamespace = Cc30Wire.NamespaceOf("presence-" + TableId);

    /// <summary>
    /// 🔴 The chat rides the table's own channel: this bundle's <c>isSupportFilterChatByLanguage()</c> is false
    /// (BTGameState3932.js:379-382) and the final class does not override it, so TBL:160-163 opens no
    /// <c>presence-&lt;table id&gt;-&lt;language&gt;</c> beside it. Rồng Hổ 3919 is the other way round — do not copy its channel.
    /// </summary>
    public const bool ChatHasItsOwnChannel = false;

    /// <summary>BCFG:203 MAX_SEAT: seven shown seats, as the whole family.</summary>
    public const int SeatCount = 7;

    /// <summary>
    /// <c>gv</c> of the join frame: the client hands it to <c>gameDataStore.setBEVersion</c> and shows it
    /// (GameDirector3932.js:176, :214-215). Nothing reads it back, so it is the bundle's own VERSION (BCFG:89).
    /// </summary>
    public const string GameVersion = "1.0.0";

    /// <summary>
    /// 🔴 The chat's numbers come from CFG:181-187 <c>CHAT_CONFIG</c>, the only one anything reads
    /// (ChatPopup3932.js:350, :355, :377; GameDirector3932.js:66, :68) — NOT from BCFG:136-139, which declares a second
    /// set nobody opens.
    /// </summary>
    public const int ChatHistoryKept = 40;

    /// <summary>CFG:183 CHAT_DELAY_IN_SECONDS: the client waits this long between its own lines.</summary>
    public static readonly TimeSpan ChatEvery = TimeSpan.FromSeconds(3);

    /// <summary>CFG:184 TOTAL_SMILEY: the client draws <c>Emotion_1</c>…<c>Emotion_14</c> and knows no other.</summary>
    public const int TotalEmotions = 14;

    /// <summary>CFG:182 MIN_CHAT: under this balance the client will not even send a line.</summary>
    public const long ChatLeastBalance = 20_000;

    /// <summary>
    /// GS:140-143 getTimeStopBetting: the client locks its own hands this long BEFORE <c>nt</c> of the betting phase. The
    /// server still refuses a bet after <c>nt</c> — this is the shown brake, not the real one.
    /// </summary>
    public static readonly TimeSpan BettingLockedBeforeEnd = TimeSpan.FromMilliseconds(3_000);

    /// <summary>
    /// 🔴 TBL:949-968: on entering a phase the client arms a timer of <c>nt − svt + 1000</c> ms and panics if no <c>tsu</c>
    /// carrying the next phase arrives. The phase-changing frame has to go out within a second of <c>nt</c>.
    /// </summary>
    public static readonly TimeSpan PhaseChangeGrace = TimeSpan.FromMilliseconds(1_000);

    public static string NamespaceOf(string channel) => Cc30Wire.NamespaceOf(channel);
}

/// <summary>
/// One gate Tụ Phú Quý raised, as <c>gb</c> carries it: <c>gateType:normalPayout:payout:bonusType</c>
/// (GameWriter3932.js:298-319). Platform.Protocol references no other project (Platform.Architecture.Tests holds it to
/// that), so <c>Games.Sicbo.RaisedGate</c> cannot be named here; a test holds the two shapes to each other.
/// </summary>
/// <param name="Badge">1 none, 2 doubled, 3 tripled — <c>Games.Sicbo.GateBonusBadge</c>.</param>
public readonly record struct SicboSuperRaisedGate(int Gate, int NormalPayout, int Payout, int Badge);

/// <summary>
/// Sicbo Super's frames, each field spelled as its bundle reads it.
/// <para>
/// 🔴 Money is WHOLE COINS everywhere. GS:168-177 <c>_setForeignCurrency</c> forces both of the client's multipliers to 1
/// and overwrites the two the join frame declares, before GameWriter3932.js:659-663 ever reads them — so no scaling a
/// server asks for takes effect, and none is wanted. This is the one place Super parts from Tài Phú 407, which writes
/// hundredths.
/// </para>
/// <para>
/// The plural names below (<c>tbds</c>, <c>pbds</c>, <c>cps</c>, <c>gwrs</c>, <c>pwrs</c>, <c>ttbam</c>, <c>tbrs</c>,
/// <c>lbds</c>) are the names the client reads. GS:145-167 would also RENAME the short ones (<c>tbd</c>, <c>pbd</c>, …) into
/// them, so either spelling arrives — we write the plural, which passes through untouched.
/// </para>
/// </summary>
public static class SicboSuperFrames
{
    /// <summary>
    /// The round as the client prints it, unchanged: <c>updateMatchID</c> puts the field straight into the label
    /// (GameDirector3932.js:567-572), and the scene's placeholder is "#12345678" (R3932L.fire, node matchID).
    /// 🔴 The table's and the player's must match to the character: TBL:377, :405, :535 compare them, and a <c>tbr</c>
    /// whose <c>gn</c> differs sends the client into panic mode (TBL:377-383).
    /// </summary>
    public static string GameNumber(long round) => "#" + round.ToString("D8", CultureInfo.InvariantCulture);

    /// <summary>Whole coins, plainly (see the class note: the client's multipliers are 1).</summary>
    public static string Coins(long coins) => coins.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// "gate:coins,…" by ascending gate, a gate with nothing on it left out (<c>tbds</c>, <c>pbds</c>, <c>tbrs</c>;
    /// GameWriter3932.js:216-246, and :1453 reads <c>tbrs</c> with the same parser as <c>tbds</c>). A third field, the
    /// number of players on the gate, is optional and not written.
    /// </summary>
    public static string GateAmounts(IReadOnlyDictionary<int, long> coins)
    {
        ArgumentNullException.ThrowIfNull(coins);
        return string.Join(',', coins.Where(gate => gate.Value != 0).OrderBy(gate => gate.Key)
            .Select(gate => string.Create(CultureInfo.InvariantCulture, $"{gate.Key}:{Coins(gate.Value)}")));
    }

    /// <summary>
    /// One shown seat: "externalId:displayName:avatar:coins" — exactly four fields (GameWriter3932.js:132-141
    /// <c>_parsePlayerByStr</c>). The name and the avatar are cleaned: a ":" or a "," in one would shift every field after it.
    /// </summary>
    public static string SeatText(Cc30TableSeat seat) => string.Create(
        CultureInfo.InvariantCulture,
        $"{seat.PlayerId}:{KtekTableFrames.Clean(seat.DisplayName)}:{KtekTableFrames.Clean(seat.Avatar)}:{seat.Money}");

    /// <summary>
    /// <c>ps</c>: the shown seats, ",". The context player takes seat 1 and the rest 2, 3, … in the order written
    /// (GameWriter3932.js:329-345), so the order is the seat order.
    /// </summary>
    public static string Seats(IEnumerable<Cc30TableSeat> seats)
    {
        ArgumentNullException.ThrowIfNull(seats);
        return string.Join(',', seats.Select(SeatText));
    }

    /// <summary>
    /// 🔴 <c>pi</c>: SEVEN fields, "externalId:displayName:avatar:coins:0:0:0". Two layers count them differently
    /// (contract §6.2): TBL:1007-1013 reads field 6 as the wallet type, TBL:1014-1022 then SPLICES field 4 away, and
    /// BTGameState.js:2177-2193 reads field 4 of what is left — field 5 of the original — as <c>uenv</c>.
    /// <c>uenv</c> must be 0, or BTDirector.js:742-745 leaves <c>isNoLobbyMode</c> false and
    /// BTSettingButton3932.js:49-50 draws the lobby menu, which has no way out of the table. Tài Phú's six-field row
    /// has no <c>uenv</c> and cannot be reused.
    /// </summary>
    public static string PlayerInfo(Cc30TableSeat me) => SeatText(me) + ":0:0:0";

    /// <summary>"externalId:coins,…": the seated players' money after they bet (<c>psm</c>, GameWriter3932.js:429-440).</summary>
    public static string SeatMoney(IEnumerable<Cc30TableSeat> seats)
    {
        ArgumentNullException.ThrowIfNull(seats);
        return string.Join(',', seats.Select(seat => string.Create(CultureInfo.InvariantCulture, $"{seat.PlayerId}:{seat.Money}")));
    }

    /// <summary>"d1,d2,d3:total:type" (<c>dr</c>, <c>lhr</c>; GameWriter3932.js:279-297, :441-455).</summary>
    public static string Result(SicboLastResult result) => string.Create(
        CultureInfo.InvariantCulture,
        $"{result.Die1},{result.Die2},{result.Die3}:{result.Die1 + result.Die2 + result.Die3}:{result.ResultType}");

    /// <summary>"gate,…": the gates the dice won (<c>gwrs</c>, <c>gbw</c>; GameWriter3932.js:1541-1551).</summary>
    public static string Gates(IEnumerable<int> gates)
    {
        ArgumentNullException.ThrowIfNull(gates);
        return string.Join(',', gates.Select(gate => gate.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// <c>gb</c>: the gates Tụ Phú Quý raised, "gate:normal:payout:badge,…" (GameWriter3932.js:298-319). It rides the
    /// PLAYER frame and the join frame only — never <c>tsu</c> (contract §7), which is what lets it be told after the
    /// close has committed.
    /// </summary>
    public static string RaisedGates(IEnumerable<SicboSuperRaisedGate> raised)
    {
        ArgumentNullException.ThrowIfNull(raised);
        return string.Join(',', raised.Select(gate => string.Create(
            CultureInfo.InvariantCulture, $"{gate.Gate}:{gate.NormalPayout}:{gate.Payout}:{gate.Badge}")));
    }

    /// <summary>"gate:limit,…", gate 1 first, whole coins (<c>mxa</c>, GameWriter3932.js:1604-1616).</summary>
    public static string GateLimits(IReadOnlyList<long> limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        return string.Join(',', limits.Select((limit, index) =>
            string.Create(CultureInfo.InvariantCulture, $"{index + 1}:{limit}")));
    }

    /// <summary>
    /// 🔴 "gate:rate,…" — NOT Tài Phú's "gate|1:rate". The client keeps the left half as the gate id and strips every
    /// character but digits and "." from the right (<c>gr</c>, GameWriter3932.js:456-473).
    /// </summary>
    public static string GateRates(IReadOnlyList<int> rates)
    {
        ArgumentNullException.ThrowIfNull(rates);
        return string.Join(',', rates.Select((pays, index) =>
            string.Create(CultureInfo.InvariantCulture, $"{index + 1}:{pays}")));
    }

    /// <summary>
    /// <c>er</c>: what one face pays on one, two and three dice. The client THROWS the left half away and takes the three
    /// by position (GameWriter3932.js:474-485); the die count is written there so a capture reads plainly.
    /// </summary>
    public static string SingleFaceRates(IReadOnlyList<int> rates)
    {
        ArgumentNullException.ThrowIfNull(rates);
        if (rates.Count != 3)
        {
            throw new ArgumentException("The single-face rates are three: one, two and three dice.", nameof(rates));
        }

        return string.Join(',', rates.Select((pays, index) =>
            string.Create(CultureInfo.InvariantCulture, $"{index + 1}:{pays}")));
    }

    /// <summary>
    /// <c>rh</c>: the result types of the last rounds, oldest first, plain numbers (GameWriter3932.js:1618-1628). Unlike
    /// Dragon's there is no ";" tail: the panel beside the board reads <c>lhr</c>.
    /// </summary>
    public static string ResultHistory(IEnumerable<int> types) => Gates(types);

    /// <summary>The chips, smallest first (<c>rob</c>, GameWriter3932.js:688-693).</summary>
    public static string Chips(IEnumerable<long> chips)
    {
        ArgumentNullException.ThrowIfNull(chips);
        return string.Join(',', chips.Select(chip => chip.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// The secret half of the commitment as the wire carries it. The client shows and copies
    /// <c>key[0..keyI] + keyR + key[keyI..]</c> (MD53932.js:125-146) and verifies nothing; with
    /// <see cref="KeyInsertAt"/> 0 that string is <c>keyR + "|" + key</c> — exactly what the family's constraint hashed
    /// (Games.Sicbo.Commitment.Md5Of).
    /// </summary>
    public static string WireKey(string resultKey)
    {
        ArgumentNullException.ThrowIfNull(resultKey);
        return KeySeparator + resultKey;
    }

    /// <summary>What the family joins the two halves with — Games.Sicbo.Commitment.Separator, repeated because this project references no game's rules.</summary>
    public const string KeySeparator = "|";

    /// <summary>
    /// <c>keyI</c>, the place the client splices <c>keyR</c> into <c>key</c>. It has to be 0: the hashed string starts with
    /// <c>keyR</c>, so nothing of the key may stand in front of it.
    /// </summary>
    public const int KeyInsertAt = 0;
}

/// <summary>
/// The frames themselves. Shapes from docs/cong/go88/HOP-DONG-SICBO-SUPER.md §6–§10; the data records are the family's
/// (<see cref="SicboTableState"/>, <see cref="SicboTableFacts"/>, <see cref="SicboPlayerState"/>,
/// <see cref="SicboRoundWins"/>), only the writing is this version's.
/// </summary>
public static class SicboSuperTable
{
    /// <summary>
    /// <c>tsu</c>: the table entered a phase. 🔴 <c>version</c> must be strictly above the last the client took, or the
    /// frame is dropped (TBL:971-988) and the phase timer of §4.1 runs out into a panic. <c>svt</c> rides the envelope and
    /// <c>clt</c> is the client's own clock: neither belongs in the data.
    /// </summary>
    public static JsonObject Update(SicboTableState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var table = new JsonObject
        {
            ["tableId"] = state.TableId,
            ["version"] = state.Version,
            ["gn"] = SicboSuperFrames.GameNumber(state.GameNumber),
            ["cps"] = state.PlayerCount,
            ["ps"] = SicboSuperFrames.Seats(state.Seats),
            ["cs"] = state.Phase,
            ["st"] = state.PhaseStartsMilliseconds,
            ["nt"] = state.PhaseEndMilliseconds,
            ["tbds"] = SicboSuperFrames.GateAmounts(state.GateTotals),
        };
        if (state.Md5 is { } md5)
        {
            table["md5"] = md5;
        }

        return table;
    }

    /// <summary>
    /// <c>tsu</c> of a new round's phase 0: the table with its rules and its recent past. 🔴 <c>mxa</c> has to be here —
    /// GS:339-342 only rebuilds the gates' ceilings for a round whose frame carries it, so without it last round's
    /// ceilings stay in the client.
    /// </summary>
    public static JsonObject NewRound(SicboTableState state, SicboTableFacts facts)
    {
        var table = Update(state);
        WriteRules(table, facts);
        WriteHistory(table, facts);
        return table;
    }

    /// <summary>The table as a join or a catch-up gives it (<c>nlr</c>, <c>mst</c>): the phase, the rules, the chips, the past.</summary>
    public static JsonObject Joined(SicboTableState state, SicboTableFacts facts, string gameVersion)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var table = Update(state);
        // Both are 1 and the client would force them to 1 anyway (GS:168-177): written so a capture shows the shape.
        table["tableAmountMultiplier"] = 1;
        table["playerAmountMultiplier"] = 1;
        table["gv"] = gameVersion;
        table["bam"] = facts.MinimumStake;
        table["rob"] = SicboSuperFrames.Chips(facts.Chips);
        WriteRules(table, facts);
        WriteHistory(table, facts);
        return table;
    }

    /// <summary>
    /// <c>tbr</c>: the table while it takes bets — its money per gate, the bets placed since the last one, and the seated
    /// players' money after them. 🔴 Two brakes (TBL:368-394): <paramref name="gameNumber"/> has to equal the table's to
    /// the character, and <paramref name="version"/> may not stand more than one above the last <c>tbr</c> of this betting
    /// phase. Count it separately from the table's version and reset it at every betting phase.
    /// </summary>
    public static JsonObject Betting(
        string tableId,
        long version,
        long gameNumber,
        IReadOnlyDictionary<int, long> gateTotals,
        SicboNewBets newBets,
        IReadOnlyList<Cc30TableSeat> seats)
    {
        ArgumentNullException.ThrowIfNull(newBets);
        ArgumentNullException.ThrowIfNull(seats);
        var lbds = new JsonArray();
        foreach (var bettor in newBets.Seated)
        {
            lbds.Add(new JsonObject
            {
                [bettor.PlayerId.ToString(CultureInfo.InvariantCulture)] = SicboSuperFrames.GateAmounts(bettor.Gates),
            });
        }

        // Everybody the table seats nowhere, under "a": the client finds no player for that key and flies the chips from
        // the crowd, exactly as it does for a bettor who holds no seat (GameWriter3932.js:1216-1222).
        if (newBets.Others.Count > 0)
        {
            lbds.Add(new JsonObject { [CrowdKey] = SicboSuperFrames.GateAmounts(newBets.Others) });
        }

        return new JsonObject
        {
            ["tableId"] = tableId,
            ["version"] = version,
            ["gn"] = SicboSuperFrames.GameNumber(gameNumber),
            ["tbds"] = SicboSuperFrames.GateAmounts(gateTotals),
            ["psm"] = SicboSuperFrames.SeatMoney(seats),
            ["lbds"] = lbds,
            ["ps"] = SicboSuperFrames.Seats(seats),
        };
    }

    /// <summary>
    /// <c>psu</c>: who left and who came, not the whole list (GameWriter3932.js:1330-1382). <c>ps</c> is read only at the
    /// finish, and the whole frame is read only when <c>le</c> is there, so a frame with nothing to say is not sent.
    /// </summary>
    public static JsonObject PlayerList(
        long version,
        IReadOnlyList<long> left,
        IReadOnlyList<Cc30TableSeat> joined,
        int playerCount,
        int phase,
        IReadOnlyList<Cc30TableSeat> seats)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(joined);
        ArgumentNullException.ThrowIfNull(seats);
        var last = new JsonObject { ["cps"] = playerCount };
        if (left.Count > 0)
        {
            last["lps"] = string.Join(',', left.Select(id => id.ToString(CultureInfo.InvariantCulture)));
        }

        if (joined.Count > 0)
        {
            last["jps"] = SicboSuperFrames.Seats(joined);
        }

        return new JsonObject
        {
            ["version"] = version,
            ["le"] = last,
            ["cs"] = phase,
            ["ps"] = SicboSuperFrames.Seats(seats),
        };
    }

    /// <summary>The key a bet of nobody the table seats rides under, in <c>lbds</c>.</summary>
    private const string CrowdKey = "a";

    /// <summary><c>mxa</c>, <c>gr</c>, <c>er</c>: the ceilings and the rates (GameWriter3932.js:456-485, :1604-1616).</summary>
    private static void WriteRules(JsonObject table, SicboTableFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        table["mxa"] = SicboSuperFrames.GateLimits(facts.GateLimits);
        table["gr"] = SicboSuperFrames.GateRates(facts.GateRates);
        table["er"] = SicboSuperFrames.SingleFaceRates(facts.SingleFaceRates);
    }

    /// <summary><c>rh</c>, <c>lhr</c>: the recent result types and the last result in full.</summary>
    private static void WriteHistory(JsonObject table, SicboTableFacts facts)
    {
        table["rh"] = SicboSuperFrames.ResultHistory(facts.ResultHistory);
        if (facts.LastResult is { } last)
        {
            table["lhr"] = SicboSuperFrames.Result(last);
        }
    }
}

/// <summary>
/// What a round reveals, told on the PLAYER frames only (<c>pse</c>, <c>pfe</c>, and the join frame mid-round): the dice,
/// the gates they won, the gates Tụ Phú Quý raised, and the two halves of the commitment. 🔴 Tụ Phú Quý rides no
/// <c>tsu</c> (contract §7) — which is what lets the server tell it only after the close has committed.
/// </summary>
/// <param name="KeyR">
/// The round's STORED visible half, not the dice the board shows: an admin lever may have steered those, and the hash
/// was taken over what was stored. Null, with <paramref name="Key"/>, for a round that published no commitment.
/// </param>
/// <param name="Key">The round's stored key; <see cref="SicboSuperFrames.WireKey"/> puts the separator in front of it.</param>
public sealed record SicboSuperReveal(
    SicboLastResult Dice,
    IReadOnlyList<int> WinningGates,
    IReadOnlyList<SicboSuperRaisedGate> RaisedGates,
    string? KeyR,
    string? Key);

/// <summary>The player's own frames: its row, the join, the catch-up, the bet's answer, the reveal and the finish.</summary>
public static class SicboSuperPlayer
{
    /// <summary>
    /// The player's own row (the join's <c>playerData</c>, and <c>cbr</c>'s body): <c>pi</c> with its seven fields,
    /// <c>mn</c> the wallet TBL:992-995 remembers, <c>pbds</c> and <c>ttbam</c> once it holds stakes, <c>idx</c>
    /// "curIdx:lastIdx" once it numbered a request (TBL:999-1005). No <c>cs</c>: a row without one leaves the client's
    /// phase alone (GameWriter3932.js:1413-1417).
    /// </summary>
    public static JsonObject Row(SicboPlayerState player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var row = new JsonObject
        {
            ["version"] = player.Version,
            ["gn"] = SicboSuperFrames.GameNumber(player.GameNumber),
            ["tbId"] = player.TableId,
            ["pi"] = SicboSuperFrames.PlayerInfo(player.Me),
            ["mn"] = player.Me.Money,
        };
        if (player.Stakes.Values.Any(amount => amount != 0))
        {
            row["pbds"] = SicboSuperFrames.GateAmounts(player.Stakes);
            row["ttbam"] = player.Stakes.Values.Sum();
        }

        if (player.Index > 0 || player.LastIndex > 0)
        {
            row["idx"] = string.Create(CultureInfo.InvariantCulture, $"{player.Index}:{player.LastIndex}");
        }

        return row;
    }

    /// <summary>
    /// <c>nlr</c>: the join's answer, keyed as BTGameState3932.js:505-520 reads it — <c>extendData.tableId</c> first, then
    /// the row under the user id and the table under the table id. 🔴 Either missing and the client panics (:516-518).
    /// A join in mid-round carries the whole player frame, Tụ Phú Quý included (GameWriter3932.js:812-814).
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
                    ["dn"] = KtekTableFrames.Clean(player.Me.DisplayName),
                    ["mn"] = player.Me.Money,
                    ["av"] = KtekTableFrames.Clean(player.Me.Avatar),
                    ["eui"] = player.Me.PlayerId.ToString(CultureInfo.InvariantCulture),
                    ["env"] = 0,
                },
            },
            [userId] = row,
            [player.TableId] = table,
            ["groupId"] = SicboSuperWire.ServiceId,
            ["serviceId"] = SicboSuperWire.ServiceId,
            ["gc"] = SicboSuperWire.RoomChannel,
            ["cId"] = commandId,
        };
    }

    /// <summary>
    /// <c>mst</c>: the answer to <c>glt</c>, player and table as a join gives them (GS:209-233). The panic handler reads
    /// <c>cId</c> and the waiting <c>glt</c> reads <c>commandId</c>: both are written.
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

    /// <summary>
    /// <c>cbr</c>: these bets are in — the player's row with <c>cId</c> "a;b;…". 🔴 The client takes it only while its
    /// <c>gn</c> equals the table's and its <c>version</c> stands above the row it holds (TBL:398-421).
    /// </summary>
    public static JsonObject BetResult(SicboPlayerState player, IReadOnlyCollection<string> commandIds)
    {
        ArgumentNullException.ThrowIfNull(commandIds);
        var row = Row(player);
        row["cId"] = string.Join(';', commandIds);
        return row;
    }

    /// <summary>
    /// <c>pse</c>: the reveal, private, at the start of phase 3 — the dice, the winning gates, the gates Tụ Phú Quý
    /// raised, and the commitment's two halves. The client shows the dice as soon as it has <c>dr</c> AND <c>gwrs</c>
    /// (GameWriter3932.js:1439-1446); it builds no win table before phase 4.
    /// </summary>
    public static JsonObject ShowResult(SicboPlayerState player, int phase, long startsMilliseconds, long endMilliseconds, SicboSuperReveal reveal)
    {
        var row = Row(player);
        Merge(row, Revealed(phase, startsMilliseconds, endMilliseconds, reveal));
        return row;
    }

    /// <summary>
    /// The reveal's own fields, without the player's row: what a join or a catch-up in phase 3 or 4 adds to the row it
    /// already built (the client reads them from the player frame, GameWriter3932.js:1384-1446).
    /// </summary>
    public static JsonObject Revealed(int phase, long startsMilliseconds, long endMilliseconds, SicboSuperReveal reveal)
    {
        ArgumentNullException.ThrowIfNull(reveal);
        var fields = new JsonObject
        {
            ["cs"] = phase,
            ["st"] = startsMilliseconds,
            ["nt"] = endMilliseconds,
            ["dr"] = SicboSuperFrames.Result(reveal.Dice),
            ["gwrs"] = SicboSuperFrames.Gates(reveal.WinningGates),
        };
        if (reveal is { KeyR: { } keyR, Key: { } key })
        {
            // All three or none: the client splices only when none of them is null (MD53932.js:129-135).
            fields["keyR"] = keyR;
            fields["keyI"] = SicboSuperFrames.KeyInsertAt;
            fields["key"] = SicboSuperFrames.WireKey(key);
        }

        if (reveal.RaisedGates.Count > 0)
        {
            fields["gb"] = SicboSuperFrames.RaisedGates(reveal.RaisedGates);
            fields["gbw"] = SicboSuperFrames.Gates(reveal.WinningGates);
        }

        return fields;
    }

    /// <summary>Copies <paramref name="fields"/> into <paramref name="row"/>, each node cloned: a JsonNode has one parent.</summary>
    public static void Merge(JsonObject row, JsonObject fields)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(fields);
        foreach (var (key, value) in fields)
        {
            row[key] = value?.DeepClone();
        }
    }

    /// <summary>
    /// <c>pfe</c>: phase 4, private, after the settlement has committed. On top of the reveal it carries the win table,
    /// which the client builds only here (GameWriter3932.js:1446-1472): <c>brs</c> the recipient's own winning boxes
    /// "gate:win:typeWin" (CompoBet3932.js:131-155 prints "+win" on the box in the skin <c>typeWin</c> picks),
    /// <c>wam</c> its gross return, <c>pwrs</c> "id:gross" for everyone ELSE (the client drops the recipient's own entry
    /// and uses <c>wam</c>, GameWriter3932.js:247-278), <c>prd</c> "id:gate|gross;…" what flies from each winning box,
    /// <c>tbrs</c> each winning gate's net over the table, <c>owb</c> the other players who won a raised gate.
    /// 🔴 <c>pdb</c> and a non-zero <c>typeWin</c> are NOT written: the client holds no threshold for BIG_WIN / MEGA_WIN
    /// (GameDefine3932.js:322-325, :514-533) — that is a server decision and is still open (contract §13.6).
    /// </summary>
    public static JsonObject Finish(
        SicboPlayerState player,
        int phase,
        long startsMilliseconds,
        long endMilliseconds,
        SicboSuperReveal reveal,
        SicboRoundWins wins,
        IReadOnlyList<long> raisedGateWinners)
    {
        ArgumentNullException.ThrowIfNull(wins);
        ArgumentNullException.ThrowIfNull(raisedGateWinners);
        var row = ShowResult(player, phase, startsMilliseconds, endMilliseconds, reveal);
        Merge(row, Won(player.Me.PlayerId, wins, raisedGateWinners));
        return row;
    }

    /// <summary>
    /// The win table's own fields, without the player's row (see <see cref="Finish"/> for what each is). A join or a
    /// catch-up in phase 4 adds them to the row it already built.
    /// </summary>
    public static JsonObject Won(long recipientId, SicboRoundWins wins, IReadOnlyList<long> raisedGateWinners)
    {
        ArgumentNullException.ThrowIfNull(wins);
        ArgumentNullException.ThrowIfNull(raisedGateWinners);
        var row = new JsonObject();
        var own = wins.Players.GetValueOrDefault(recipientId);
        var ownWon = own?.Gates.Where(gate => gate.Returned > 0).ToList() ?? [];
        var others = wins.Seated
            .Where(id => id != recipientId && wins.Players.TryGetValue(id, out var seated) && seated.Returned > 0)
            .Select(id => wins.Players[id])
            .ToList();

        row["brs"] = string.Join(',', ownWon.Select(win => string.Create(
            CultureInfo.InvariantCulture, $"{win.Gate}:{win.Net}:{PlainWin}")));
        row["wam"] = ownWon.Sum(win => win.Returned);
        row["pwrs"] = string.Join(',', others.Select(other => string.Create(
            CultureInfo.InvariantCulture, $"{other.PlayerId}:{other.Returned}")));
        var details = others.Select(other => string.Create(
            CultureInfo.InvariantCulture, $"{other.PlayerId}:{Returns(other.Gates)}")).ToList();
        if (ownWon.Count > 0)
        {
            details.Add(string.Create(CultureInfo.InvariantCulture, $"{recipientId}:{Returns(ownWon)}"));
        }

        row["prd"] = string.Join(',', details);
        row["tbrs"] = SicboSuperFrames.GateAmounts(wins.TableNet.Where(gate => gate.Value > 0)
            .ToDictionary(gate => gate.Key, gate => gate.Value));
        if (raisedGateWinners.Count > 0)
        {
            row["owb"] = string.Join(',', raisedGateWinners.Where(id => id != recipientId)
                .Select(id => id.ToString(CultureInfo.InvariantCulture)));
        }

        return row;

        static string Returns(IEnumerable<SicboGateWin> gates) => string.Join(';', gates
            .Where(gate => gate.Returned > 0)
            .Select(gate => string.Create(CultureInfo.InvariantCulture, $"{gate.Gate}|{gate.Returned}")));
    }

    /// <summary><c>ep</c> (<see cref="Cc30Frames.Error"/>).</summary>
    public static JsonArray Error(string code, string? commandId) => Cc30Frames.Error(code, commandId);

    /// <summary>The wallet (<see cref="Cc30Frames.Wallet"/>).</summary>
    public static JsonObject Wallet(long amount, long version, long readAtMilliseconds, string? commandId = null) =>
        Cc30Frames.Wallet(amount, version, readAtMilliseconds, commandId);

    /// <summary>
    /// The <c>typeWin</c> every winning box is written with for now: anything but 1 or 2 draws the plain label
    /// (GameDefine3932.js:514-533 getSkinMainWinTable). 1 is BIG_WIN's skin and 2 MEGA_WIN's; the thresholds are a
    /// server decision nobody has made (contract §13.6).
    /// </summary>
    private const int PlainWin = 0;

}
