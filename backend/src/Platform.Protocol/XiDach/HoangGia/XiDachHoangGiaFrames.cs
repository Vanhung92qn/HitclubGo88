using System.Globalization;
using System.Text.Json.Nodes;

namespace Platform.Protocol.XiDach.HoangGia;

/// <summary>
/// Xì Hoàng Gia's names on the cc30 wire (docs/HOP-DONG-XI-HOANG-GIA.md §3–6), each as the client spells it. Client sources are cited from
/// <c>Client/assets/cc30-xi-hoang-gia-3966/_restored_scripts/r000/</c> — CFG = Config3966.ts, GS = GameState3966.ts, EN =
/// EventNetwork3966.ts, PUB = GameWriterPublicTable3966.ts, PRV = GameWriterPrivateTable3966.ts — and <c>cc-common/_restored_scripts/</c>
/// (BGS = r023/BTGameState.ts, BBS = r023/BTBonusGameState.ts). The game inherits the LOBBY state of the framework (GS:30): its table speaks
/// in private <c>state-updated</c> frames, one viewer's whole state each, never in the table frames of Sicbo or Kim Tài.
/// </summary>
public static class XiDachHoangGiaWire
{
    /// <summary>CFG:50, <c>gameID = "3966"</c>: every request names it.</summary>
    public const string ServiceId = "3966";

    /// <summary>What the history popup sends as gameId: "ktrng_" + the game id.</summary>
    public const string HistoryGameId = "ktrng_" + ServiceId;

    /// <summary>The top winners popup's call, under API_URL.</summary>
    public const string TopWinnersPath = "action/" + ServiceId + "/getTopWinnersInfo";

    /// <summary>The lobby's channel in lobby mode (BGS:665-666): where <c>lu</c> goes.</summary>
    public const string LobbyChannel = "presence-" + ServiceId + "-lobby";

    /// <summary>The room's channel and its notices' (GS:615-621), opened in the lobby beside the lobby's.</summary>
    public const string RoomChannel = "presence-" + ServiceId;

    public const string NotifyChannel = "presence-" + ServiceId + "-notify";

    /// <summary>A table's channel (GS:657-661, BBS:291-293): "presence-" and its id.</summary>
    public static string TableChannel(string tableId) => "presence-" + tableId;

    /// <summary>A table's id on the wire: the service id and its number on six digits, as Sicbo's and Kim Tài's "…000001".</summary>
    public static string TableId(long table)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(table);
        return ServiceId + table.ToString("D6", CultureInfo.InvariantCulture);
    }

    /// <summary>The table a wire id names; false for one this server never gave.</summary>
    public static bool TryParseTableId(string? wire, out long table)
    {
        table = 0;
        return wire is { Length: >= 10 and <= 22 }
               && wire.StartsWith(ServiceId, StringComparison.Ordinal)
               && wire.AsSpan(ServiceId.Length).IndexOfAnyExceptInRange('0', '9') < 0
               && long.TryParse(wire.AsSpan(ServiceId.Length), NumberStyles.None, CultureInfo.InvariantCulture, out table)
               && table > 0
               && TableId(table) == wire;
    }

    // Requests the game's own (EN:11-26; BGS:584-612 for the framework's: Cc30Wire.JoinGame, Bet, LeaveTable, LatestState).
    public const string JoinTable = "client-join-table-with-id-request";
    public const string QuickPlay = "cqpr";
    public const string PlayAgain = "pag";
    public const string WalletInfo = "uwi";
    public const string JoinSolo = "join-private-table";
    public const string SideBet = "client-sidebetting-request";
    public const string SoloBet = "private-betting";
    public const string SoloSideBet = "private-sidebetting";
    public const string ConfirmBet = "confirm-bet";
    public const string NextGame = "private-next-game";
    public const string Draw = "client-draw-card-request";
    public const string SoloDraw = "private-draw-card";
    public const string Stand = "client-stop-draw-card-request";
    public const string SetAutoDraw = "client-setting-auto-draw-card-request";

    // Messages: the framework's long names, and the six the game maps (GS:63-72); the solo answers (EN:28-40).
    public const string JoinGameResult = "client-join-game-result";
    public const string StateUpdated = "state-updated";
    public const string JoinTableResult = "jtr";
    public const string LeaveTableResult = "ltb";
    public const string LeaveGameResult = "lg";
    public const string RoomUpdate = "lu";
    public const string MultiState = "mst";
    public const string Error = "ep";
    public const string QuickPlayResult = "qpr";
    public const string SoloBetResult = "pbt";
    public const string SoloSideBetResult = "psb";
    public const string ConfirmBetResult = "cb";
    public const string SoloDrawResult = "pdc";
    public const string SoloStandResult = "psd";
    public const string SoloPair = "dph";
    public const string SoloPairAll = "dpa";
    public const string SettingResult = "ust";
    public const string TurnUpdate = "ptu";
    public const string DealerDraw = "pdd";
    public const string NextGameResult = "png";

    // What a player may do now, ac (CFG:394-403): sent as an array — a string would match "dc" inside "sdc" (GS:734-740).
    public const string MayBet = "bt";
    public const string MaySideBet = "sbt";
    public const string MayDraw = "dc";
    public const string MayStand = "sdc";
    public const string MayLeave = "ltb";
    public const string MayJoinSolo = "jpt";
    public const string MayConfirmBet = "cb";
    public const string MayNextGame = "png";

    // The round's phases, cs (GS:74-122; GameStatesConfig3966.ts).
    public const int PhaseStart = 0;
    public const int PhaseBetting = 4;
    public const int PhaseEndBetting = 5;
    public const int PhaseDeal = 6;
    public const int PhaseDraw = 7;
    public const int PhaseHost = 8;
    public const int PhaseResult = 9;
    public const int PhaseFinish = 10;
    public const int PhaseEnd = 11;

    /// <summary>The dealer's id on a line (CFG:355 DEALER_EUI).</summary>
    public const string DealerId = "-1";

    /// <summary>The table types of <c>pt</c> on a table (TableTypeConfig3966.ts): a NUMBER, compared strictly (GS:757-808).</summary>
    public const int PublicTable = 0;

    public const int SoloTable = 1;

    // A hand's strength (CFG:217-226 CARD_STRENGTH).
    public const string Blackjack = "BLACKJACK";
    public const string DoubleAces = "DOUBLE_ACES";
    public const string FiveCards = "FIVE_CARD";
    public const string Busted = "BUSTED";
    public const string OverPoint = "OVER_POINT";
    public const string LowerPoint = "LOWER_POINT";
    public const string Point = "POINT";

    // A hand's result (CFG:227-240 MAP_CARD_RESULT).
    public const string WinDouble = "2";
    public const string Win = "1";
    public const string Tie = "0";
    public const string Lose = "-1";
    public const string LoseDouble = "-2";

    // Errors (CFG:54-60 extendErrorCodeID; BTConfig.ts for the framework's).
    public const string BetFailed = "0031";
    public const string WalletTooLow = "0026";
    public const string NotEnoughToPlay = "0035";
    public const string BettingOver = "fe0030";
    public const string AutoDrawn = "0039";
    public const string KeepForDoubleLoss = "DO_NOT_ENOUGH_MONEY_TO_LOSE_X2";
    public const string CrossNeedsMain = "DO_NOT_REBET_CROSS_BET";
    public const string SentAway = "0027";
    public const string TableNotThere = "0012";
    public const string Maintenance = "0099";

    /// <summary>An error whose <c>metaData.msg</c> the client shows as it is (DIR:185-256): "the table is full".</summary>
    public const string Message = "2021";

    /// <summary>The default chips (CFG:310-311 CHIPS.all_rob): the first is the least bet.</summary>
    public const string Chips = "1000,5000,10000,50000,100000,500000,1000000,2000000,5000000,10000000,50000000";
}

/// <summary>
/// A hand as a frame shows it — the hand part of a player's line (<c>pi</c>, <c>ps</c>) and of a solo hand (<c>cr</c>, <c>dcr</c>). What a
/// viewer may not know is not in it: no card <see cref="Codes"/> before the hand is shown to that viewer (the client turns face up any
/// code it holds, PUB:1284, CM:676-688), no score, strength or result (docs/HOP-DONG-XI-HOANG-GIA.md §8).
/// </summary>
/// <param name="Codes">Empty (face down, the client deals <see cref="NumOfCards"/> backs) or every card's code, never part of them.</param>
/// <param name="Score">"0" for none; "low/high" while an ace counts two ways (CardScore3966.ts:56-69).</param>
/// <param name="Strength">One of <see cref="XiDachHoangGiaWire.Point"/>…, or null for none.</param>
/// <param name="WinLose">One of <see cref="XiDachHoangGiaWire.Win"/>…, or null before the hand's result shows.</param>
public sealed record XiDachHoangGiaWireHand(int NumOfCards, IReadOnlyList<string> Codes, bool IsStand, bool IsShowCards, string Score, string? Strength, string? WinLose, long WonAmount)
{
    /// <summary>No hand: the line of a player who has none this round.</summary>
    public static readonly XiDachHoangGiaWireHand None = new(0, [], false, false, "0", null, null, 0);

    public void Validate()
    {
        if (NumOfCards is < 0 or > 5 || (Codes.Count != 0 && Codes.Count != NumOfCards) || Codes.Any(code => code is not { Length: 2 }))
        {
            throw new InvalidOperationException($"A hand of {NumOfCards} cards cannot show the codes [{string.Join(';', Codes)}]: none or all of them.");
        }

        if (Score.Length == 0 || HasSeparator(Score) || HasSeparator(Strength) || HasSeparator(WinLose))
        {
            throw new InvalidOperationException("A hand's score, strength and result are plain words.");
        }
    }

    private static bool HasSeparator(string? text) => text is not null && text.AsSpan().IndexOfAny(":,;|") >= 0;
}

/// <summary>
/// A player's line, <c>pi</c> or one entry of <c>ps</c>: sixteen fields joined by ":" (PUB:216-236, 1278-1304) — externalId, name,
/// avatar, the unused seat, displayMoney, isReady, isHost, betAmount, isStand, numOfCards, cards ";", isShowCards, score, strength,
/// winLose, wonAmount. The dealer's line has no bet (PUB:1107-1121 throws on one).
/// </summary>
/// <param name="BetAmount">The confirmed main stake; null on the dealer's line.</param>
public sealed record XiDachHoangGiaLine(string ExternalId, string DisplayName, string Avatar, long DisplayMoney, bool IsReady, long? BetAmount, XiDachHoangGiaWireHand Hand)
{
    public string ToWire()
    {
        Hand.Validate();
        if (ExternalId.Length == 0 || ExternalId.AsSpan().IndexOfAny(":,;|") >= 0)
        {
            throw new InvalidOperationException($"A line's id \"{ExternalId}\" is a plain word.");
        }

        return string.Join(
            ':',
            ExternalId,
            XiDachHoangGiaFrames.Clean(DisplayName),
            XiDachHoangGiaFrames.Clean(Avatar),
            string.Empty,
            Number(DisplayMoney),
            IsReady ? "1" : "0",
            "0",
            BetAmount is { } bet ? Number(bet) : string.Empty,
            Hand.IsStand ? "1" : "0",
            Number(Hand.NumOfCards),
            string.Join(';', Hand.Codes),
            Hand.IsShowCards ? "1" : "0",
            Hand.Score,
            Hand.Strength ?? string.Empty,
            Hand.WinLose ?? string.Empty,
            Number(Hand.WonAmount));
    }

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A public table on the lobby's list (<c>tl</c>, DIR:114-135): its stake, what it takes to sit, its seats.</summary>
public readonly record struct XiDachHoangGiaListedTable(string TableId, long Stake, long Entry, int Seated, int Capacity);

/// <summary>
/// The lobby's room (<c>data["3966"]</c> of <c>client-join-game-result</c>, <c>ltb</c> and <c>mst</c>; GS:201-226, DIR:157-183): the list, the
/// "play again" and "quick play" buttons as LEVELS — stake and entry in hundreds — the solo table's frame in thousands, the auto-draw
/// setting. A button with no level is hidden.
/// </summary>
/// <param name="Replay">The level of the table last sat at (<c>rh</c>), or none.</param>
/// <param name="QuickPlay">The highest level the wallet can sit at (<c>qp</c>), or none.</param>
/// <param name="Solo">The solo table's least and most main stake (<c>pt</c>).</param>
/// <param name="AutoDraw">The player's <c>adc</c> (<see cref="XiDachHoangGiaFrames.AutoDraw"/>).</param>
public sealed record XiDachHoangGiaRoom(IReadOnlyList<XiDachHoangGiaListedTable> Tables, XiDachHoangGiaLevel? Replay, XiDachHoangGiaLevel? QuickPlay, XiDachHoangGiaLevel Solo, string AutoDraw);

/// <summary>A level: a stake and what goes with it (the entry, or the solo table's most).</summary>
public readonly record struct XiDachHoangGiaLevel(long Stake, long Other);

/// <summary>
/// The table part of <c>jtr</c> and <c>mst</c> (GS:742-811, PUB:541-606): its id and number, its type, its limits and its chips.
/// </summary>
/// <param name="SideMost">The most a side or cross bet takes: the client gives every side gate one limit (GS:768-779, 793-805).</param>
public sealed record XiDachHoangGiaTableInfo(string TableId, long Number, bool Solo, int Capacity, long Stake, long MainMost, long SideMost, int Players);

/// <summary>A solo hand, <c>cr</c> (PRV:436-465): its number (0 middle, 1 left, 2 right), its confirmed main stake, what a frame shows of it.</summary>
public sealed record XiDachHoangGiaSoloHand(int HandNo, long BetAmount, XiDachHoangGiaWireHand Hand);

/// <summary>A solo hand's side bet on the wire (<c>psb</c>, <c>pac</c>, <c>ppb</c>): gate 1 the dealer's pair, 2 the hand's own pair.</summary>
public readonly record struct XiDachHoangGiaSoloSide(int HandNo, int Gate, long Amount);

/// <summary>A solo hand's side bet result (<c>ppb</c>, PRV:710-739): won or lost, and the amount shown.</summary>
public readonly record struct XiDachHoangGiaSoloSideResult(int HandNo, int Gate, bool Won, long Amount);

/// <summary>
/// A solo table's state as its one player sees it — the whole state, every frame (PRV:136-225): the phase, the player's own line, its
/// hands, the dealer's hand, the bets, what may be bet and done, the turn, and what the client plays out of <c>le</c>.
/// </summary>
/// <param name="Mains">Each hand's confirmed main stake (<c>pmb</c>, PRV:493-512), from the first bet on — the hands themselves come with the deal.</param>
/// <param name="Turn">The hand whose turn it is and its clock (<c>cpl</c>), or none.</param>
/// <param name="Checked">The hands the dealer has checked one by one (<c>ph</c>, PRV:405-420, 912-914).</param>
/// <param name="Bettable">What may be bet (<c>pac</c>, PRV:983-996): each hand open to a main bet and its side gates.</param>
/// <param name="BettingClock">The betting countdown (<c>bcs</c>, PRV:1002-1022): start and end, equal when it waits for "Bắt đầu".</param>
/// <param name="Winnings">At the end, what came back to each hand that won or tied (<c>wpi</c>, PRV:865-882).</param>
/// <param name="Events">What just happened (<c>le</c>): the client reads it once and forgets it.</param>
public sealed record XiDachHoangGiaSoloState(
    long Version,
    string TableId,
    long GameNumber,
    int Phase,
    long PhaseStarts,
    long PhaseEnds,
    XiDachHoangGiaLine Me,
    IReadOnlyList<string> Actions,
    IReadOnlyList<XiDachHoangGiaSoloHand> Hands,
    XiDachHoangGiaWireHand? Dealer,
    IReadOnlyList<(int HandNo, long Amount)> Mains,
    IReadOnlyList<XiDachHoangGiaSoloSide> Sides,
    IReadOnlyList<XiDachHoangGiaSoloSideResult> SideResults,
    (int HandNo, long Starts, long Ends)? Turn,
    IReadOnlyList<int> Checked,
    IReadOnlyList<(int HandNo, IReadOnlyList<int> Gates)> Bettable,
    (long Starts, long Ends)? BettingClock,
    IReadOnlyList<(int HandNo, long Amount)>? Winnings,
    string AutoDraw,
    bool LowMoney,
    JsonObject? Events);

/// <summary>A side bet at a public table (<c>pbds</c>, <c>tbds</c>; PUB:1123-1164): gate 1 the dealer's pair, 2 the player's own pair.</summary>
public readonly record struct XiDachHoangGiaSide(int Gate, long Amount);

/// <summary>A side bet's result (<c>pbrs</c>, <c>tbrs</c>; PUB:960-1044): won or lost, and what a win shows (fifteen times the stake).</summary>
public readonly record struct XiDachHoangGiaSideResult(int Gate, bool Won, long Amount);

/// <summary>
/// A cross bet on another player's pair, by its target (<c>psc</c>, <c>ob</c>, <c>otb</c>, PUB:941-958, 1213-1251): the target's id, the gate
/// (2, a pair), the amount. In <c>psc</c> — who may be crossed — only the target is read (GameDirector3966.ts:244-257).
/// </summary>
public readonly record struct XiDachHoangGiaCross(string Target, int Gate, long Amount);

/// <summary>A cross bet's result (<c>or</c>, <c>otr</c>; PUB:990-1070): its target, gate, won or lost, and what a win shows.</summary>
public readonly record struct XiDachHoangGiaCrossResult(string Target, int Gate, bool Won, long Amount);

/// <summary>
/// A public table's state as one seat sees it — the whole state, every frame (PUB:1781-1829): the phase, its own line, the others' lines and
/// the dealer's last, its bets and everyone's, who may be crossed, the results, what may be done, and what the client plays out of
/// <c>le</c>. Nothing of another player's or the dealer's cards before they are shown is in it: the lines are built so.
/// </summary>
/// <param name="Others">The other players' lines, then the dealer's (<see cref="XiDachHoangGiaWire.DealerId"/>).</param>
/// <param name="OthersSides">Each other player's side bets (<c>tbds</c>).</param>
/// <param name="Crossable">The players with a main stake, who may be crossed (<c>psc</c>).</param>
/// <param name="MyCrosses">The viewer's cross bets (<c>ob</c>).</param>
/// <param name="OthersCrosses">The others' cross bets, by target (<c>otb</c>).</param>
/// <param name="OthersSideResults">The others' side bet results shown so far (<c>tbrs</c>).</param>
/// <param name="OthersCrossResults">The others' cross bet results shown so far, by bettor (<c>otr</c>).</param>
/// <param name="Winners">At the end, who won what (<c>ws</c>, PUB:1558-1571).</param>
public sealed record XiDachHoangGiaPublicState(
    long Version,
    string TableId,
    long GameNumber,
    int Phase,
    long PhaseStarts,
    long PhaseEnds,
    XiDachHoangGiaLine Me,
    IReadOnlyList<XiDachHoangGiaLine> Others,
    IReadOnlyList<string> Actions,
    IReadOnlyList<XiDachHoangGiaSide> MySides,
    IReadOnlyList<(string Player, IReadOnlyList<XiDachHoangGiaSide> Sides)> OthersSides,
    IReadOnlyList<XiDachHoangGiaCross> Crossable,
    IReadOnlyList<XiDachHoangGiaCross> MyCrosses,
    IReadOnlyList<XiDachHoangGiaCross> OthersCrosses,
    IReadOnlyList<XiDachHoangGiaSideResult> MySideResults,
    IReadOnlyList<(string Player, IReadOnlyList<XiDachHoangGiaSideResult> Results)> OthersSideResults,
    IReadOnlyList<XiDachHoangGiaCrossResult> MyCrossResults,
    IReadOnlyList<(string Player, IReadOnlyList<XiDachHoangGiaCrossResult> Results)> OthersCrossResults,
    IReadOnlyList<(string Player, long Amount)>? Winners,
    string AutoDraw,
    bool LowMoney,
    JsonObject? Events);

/// <summary>Xì Hoàng Gia's frames, each as the client reads it.</summary>
public static class XiDachHoangGiaFrames
{
    /// <summary>"#" + the game number, as players see it.</summary>
    public static string GameNumber(long gn) => "#" + gn.ToString(CultureInfo.InvariantCulture);

    /// <summary>A phase on the wire, "phase:start:end" in the server's epoch milliseconds (GS:750-755, 816-822).</summary>
    public static string Phase(int phase, long starts, long ends) =>
        string.Create(CultureInfo.InvariantCulture, $"{phase}:{starts}:{ends}");

    /// <summary>
    /// A name or an avatar inside a field of a line: the line's separators replaced by a space (":" between fields, "," between lines,
    /// ";" between cards, "|" inside a field).
    /// </summary>
    public static string Clean(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : string.Create(text.Length, text, static (span, value) =>
        {
            for (var index = 0; index < value.Length; index++)
            {
                span[index] = value[index] is ':' or ',' or ';' or '|' ? ' ' : value[index];
            }
        });

    /// <summary>
    /// <c>adc</c> (PUB:1624-1645): "1:16" on, "0:16" off at 16. The client reads "" as off at 16; it is never sent so that a player's
    /// own setting always shows.
    /// </summary>
    public static string AutoDraw(bool enabled, int score) =>
        string.Create(CultureInfo.InvariantCulture, $"{(enabled ? 1 : 0)}:{score}");

    /// <summary>The lobby's room as <c>data["3966"]</c> holds it, and as the root of a join result repeats it (GS:201-226).</summary>
    public static JsonObject Room(XiDachHoangGiaRoom room)
    {
        ArgumentNullException.ThrowIfNull(room);
        var json = new JsonObject
        {
            ["tl"] = string.Join(',', room.Tables.Select(t => string.Create(CultureInfo.InvariantCulture, $"{t.TableId}:{t.Stake}:{t.Entry}:{t.Seated}:{t.Capacity}"))),
        };
        AddLevels(json, room);
        return json;
    }

    /// <summary>
    /// <c>client-join-game-result</c> (BGS:538-569; GS:201-226; DIR:157-183): the room under the service id, its buttons at the root as
    /// well — the client reads them twice and the root wins — and the player as the table knows it (<c>mdu</c>: name, avatar, its id at
    /// the table, money). <paramref name="seated"/>: the player sits at a table — it goes straight there, its state and the table's beside.
    /// </summary>
    public static JsonObject JoinGameResult(XiDachHoangGiaRoom room, string userId, string displayName, string avatar, long money, (string TableId, JsonObject Player, JsonObject Table)? seated, string? commandId)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentException.ThrowIfNullOrEmpty(userId);
        var userInfo = new JsonObject
        {
            ["mdu"] = new JsonObject { ["dn"] = Clean(displayName), ["av"] = Clean(avatar), ["eui"] = userId, ["mn"] = money },
        };
        var json = new JsonObject { [XiDachHoangGiaWire.ServiceId] = Room(room), ["userInfo"] = userInfo };
        AddLevels(json, room);
        if (seated is { } at)
        {
            userInfo["tableId"] = at.TableId;
            json[userId] = at.Player;
            json[at.TableId] = at.Table;
        }

        AddCommand(json, commandId);
        return json;
    }

    /// <summary><c>lu</c> on the lobby's channel: the room under <c>data["3966"].data</c> (BBS:78-83) — only its list is read again.</summary>
    public static JsonObject RoomUpdate(XiDachHoangGiaRoom room) =>
        new() { [XiDachHoangGiaWire.ServiceId] = new JsonObject { ["data"] = Room(room) } };

    /// <summary><c>qpr</c> (GS:1236-1259): the quick play button's level, answering <c>uwi</c>.</summary>
    public static JsonObject QuickPlay(XiDachHoangGiaLevel? level, string? commandId)
    {
        var json = new JsonObject { ["qp"] = Level(level) };
        AddCommand(json, commandId);
        return json;
    }

    /// <summary>
    /// <c>jtr</c> (GS:625-647): the table under its id as <c>groupId</c>, the player under its user id — both or the client panics — and
    /// the command answered as <c>cId</c>.
    /// </summary>
    public static JsonObject JoinTableResult(string userId, string tableId, JsonObject player, JsonObject table, string? commandId)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);
        ArgumentException.ThrowIfNullOrEmpty(tableId);
        var json = new JsonObject { ["groupId"] = tableId, [userId] = player, [tableId] = table };
        AddCommand(json, commandId);
        return json;
    }

    /// <summary>
    /// <c>mst</c> answering <c>glt</c> (GS:1139-1198): at a table, the player under its user id with <c>tbId</c> and the table under that id;
    /// in the lobby, the room under the service id.
    /// </summary>
    public static JsonObject MultiState(string userId, XiDachHoangGiaRoom room, (string TableId, JsonObject Player, JsonObject Table)? seated, string? commandId)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);
        JsonObject json;
        if (seated is { } at)
        {
            at.Player["tbId"] = at.TableId;
            json = new JsonObject { [userId] = at.Player, [at.TableId] = at.Table };
        }
        else
        {
            json = new JsonObject { [XiDachHoangGiaWire.ServiceId] = Room(room) };
            AddLevels(json, room);
        }

        AddCommand(json, commandId);
        return json;
    }

    /// <summary><c>ltb</c> (BBS:184-195; GS:228-246): back to the lobby, the room under the service id.</summary>
    public static JsonObject LeaveTable(XiDachHoangGiaRoom room, string? commandId)
    {
        var json = new JsonObject { [XiDachHoangGiaWire.ServiceId] = Room(room) };
        AddLevels(json, room);
        AddCommand(json, commandId);
        return json;
    }

    /// <summary><c>lg</c>: out of the game.</summary>
    public static JsonObject LeaveGame(string? commandId)
    {
        var json = new JsonObject { ["serviceId"] = XiDachHoangGiaWire.ServiceId };
        AddCommand(json, commandId);
        return json;
    }

    /// <summary>
    /// <c>ep</c> (DIR:185-256): an array whose LAST element the client reads — its code, the command it answers, and for
    /// <see cref="XiDachHoangGiaWire.Message"/> the words shown.
    /// </summary>
    public static JsonArray Error(string code, string? commandId, string? message = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(code);
        var error = new JsonObject { ["code"] = code, ["commandId"] = commandId ?? string.Empty, ["cId"] = commandId ?? string.Empty };
        if (message is not null)
        {
            error["metaData"] = new JsonObject { ["msg"] = message };
        }

        return [error];
    }

    /// <summary>The table as <c>jtr</c> and <c>mst</c> carry it (GS:742-811, PUB:541-606).</summary>
    public static JsonObject Table(XiDachHoangGiaTableInfo table, int phase, long starts, long ends)
    {
        ArgumentNullException.ThrowIfNull(table);
        return new JsonObject
        {
            ["tableId"] = table.TableId,
            ["tId"] = table.TableId,
            ["pt"] = table.Solo ? XiDachHoangGiaWire.SoloTable : XiDachHoangGiaWire.PublicTable,
            ["tbi"] = string.Create(
                CultureInfo.InvariantCulture,
                $"{table.TableId}:{table.Number}:{table.Capacity}:{table.Stake}:{table.MainMost}:{table.MainMost}"),

            // id 1 the dealer's pair, id 2 a hand's pair — both needed, or the client cannot find the gate (BettingGateManager3966.ts:53-67).
            ["mxa"] = string.Create(CultureInfo.InvariantCulture, $"1:{table.SideMost},2:{table.SideMost}"),
            ["cs"] = Phase(phase, starts, ends),
            ["cps"] = table.Players,
            ["rob"] = XiDachHoangGiaWire.Chips,
        };
    }

    /// <summary>
    /// A solo table's whole state for its player (PRV:136-225, 608-696): <c>state-updated</c>, <c>jtr</c>'s player, and every solo event
    /// (<c>pbt</c>, <c>psb</c>, <c>cb</c>, <c>pdc</c>, <c>png</c>…) — the client reads them all as this, keeping the event's name only.
    /// </summary>
    public static JsonObject SoloState(XiDachHoangGiaSoloState state, string? commandId)
    {
        ArgumentNullException.ThrowIfNull(state);
        var json = new JsonObject
        {
            ["v"] = state.Version,
            ["tableId"] = state.TableId,
            ["tbId"] = state.TableId,
            ["pt"] = XiDachHoangGiaWire.SoloTable,
            ["gn"] = GameNumber(state.GameNumber),
            ["cs"] = Phase(state.Phase, state.PhaseStarts, state.PhaseEnds),
            ["pi"] = state.Me.ToWire(),
            ["ac"] = new JsonArray([.. state.Actions.Select(action => (JsonNode?)JsonValue.Create(action))]),
            ["adc"] = state.AutoDraw,
            ["rob"] = XiDachHoangGiaWire.Chips,
        };
        if (state.Hands.Count > 0)
        {
            json["cr"] = string.Join(';', state.Hands.Select(hand => $"{hand.HandNo}|{SoloHand(hand.Hand, hand.BetAmount)}"));
        }

        if (state.Dealer is { } dealer)
        {
            json["dcr"] = SoloHand(dealer, null);
        }

        if (state.Mains.Count > 0)
        {
            json["pmb"] = string.Join(',', state.Mains.Select(main => string.Create(CultureInfo.InvariantCulture, $"{main.HandNo}:{main.Amount}")));
        }

        if (state.Sides.Count > 0)
        {
            json["psb"] = string.Join(
                ';',
                state.Sides.GroupBy(side => side.HandNo).OrderBy(hand => hand.Key).Select(hand =>
                    string.Create(CultureInfo.InvariantCulture, $"{hand.Key}|{string.Join(',', hand.Select(side => string.Create(CultureInfo.InvariantCulture, $"{side.Gate}:{side.Amount}")))}")));
        }

        if (state.SideResults.Count > 0)
        {
            json["ppb"] = string.Join(
                ';',
                state.SideResults.GroupBy(side => side.HandNo).OrderBy(hand => hand.Key).Select(hand =>
                    string.Create(CultureInfo.InvariantCulture, $"{hand.Key}|{string.Join(',', hand.Select(side => string.Create(CultureInfo.InvariantCulture, $"{side.Gate}:{(side.Won ? "w" : "l")}:{side.Amount}")))}")));
        }

        if (state.Turn is { } turn)
        {
            json["cpl"] = string.Create(CultureInfo.InvariantCulture, $"{turn.HandNo}:{turn.Starts}:{turn.Ends}");
        }

        if (state.Checked.Count > 0)
        {
            json["ph"] = string.Join(',', state.Checked.Select(hand => hand.ToString(CultureInfo.InvariantCulture)));
        }

        json["pac"] = string.Join(
            ';',
            state.Bettable.Select(open => string.Create(CultureInfo.InvariantCulture, $"{open.HandNo}|{string.Join(',', open.Gates.Select(gate => gate.ToString(CultureInfo.InvariantCulture)))}")));
        if (state.BettingClock is { } clock)
        {
            json["bcs"] = string.Create(CultureInfo.InvariantCulture, $"{clock.Starts}:{clock.Ends}");
        }

        if (state.Winnings is { } winnings)
        {
            json["wpi"] = string.Join(',', winnings.Select(won => string.Create(CultureInfo.InvariantCulture, $"{won.HandNo}:{won.Amount}")));
        }

        if (state.LowMoney)
        {
            json["nAMM"] = 1;
        }

        if (state.Events is { Count: > 0 } events)
        {
            json["le"] = events;
        }

        AddCommand(json, commandId);
        return json;
    }

    /// <summary>
    /// A public table's state for one seat (PUB:1781-1829): <c>state-updated</c> and <c>jtr</c>'s player. The bet and result fields in their
    /// long names, as the client's reader converts the short ones before reading (BBS:364-384); each written only when it has something.
    /// </summary>
    public static JsonObject PublicState(XiDachHoangGiaPublicState state, string? commandId)
    {
        ArgumentNullException.ThrowIfNull(state);
        var json = new JsonObject
        {
            ["v"] = state.Version,
            ["tableId"] = state.TableId,
            ["tbId"] = state.TableId,
            ["pt"] = XiDachHoangGiaWire.PublicTable,
            ["gn"] = GameNumber(state.GameNumber),
            ["cs"] = Phase(state.Phase, state.PhaseStarts, state.PhaseEnds),
            ["pi"] = state.Me.ToWire(),
            ["ps"] = string.Join(',', state.Others.Select(line => line.ToWire())),
            ["ac"] = new JsonArray([.. state.Actions.Select(action => (JsonNode?)JsonValue.Create(action))]),
            ["adc"] = state.AutoDraw,
            ["rob"] = XiDachHoangGiaWire.Chips,
        };
        Put(json, "pbds", string.Join(';', state.MySides.Select(Side)));
        Put(json, "tbds", string.Join(',', state.OthersSides.Where(other => other.Sides.Count > 0).Select(other => $"{other.Player}:{string.Join(';', other.Sides.Select(Side))}")));
        Put(json, "psc", string.Join(',', state.Crossable.Select(Cross)));
        Put(json, "ob", string.Join(',', state.MyCrosses.Select(Cross)));
        Put(json, "otb", string.Join(',', state.OthersCrosses.Select(Cross)));
        Put(json, "pbrs", string.Join(';', state.MySideResults.Select(SideResult)));
        Put(json, "tbrs", string.Join(',', state.OthersSideResults.Where(other => other.Results.Count > 0).Select(other => $"{other.Player}:{string.Join(';', other.Results.Select(SideResult))}")));
        Put(json, "or", string.Join(',', state.MyCrossResults.Select(result => string.Create(CultureInfo.InvariantCulture, $"{result.Target}:{result.Gate}|{result.Amount}|{(result.Won ? "w" : "l")}"))));
        Put(json, "otr", string.Join(',', state.OthersCrossResults.Where(other => other.Results.Count > 0).Select(other =>
            $"{other.Player}:{string.Join('_', other.Results.Select(result => string.Create(CultureInfo.InvariantCulture, $"{result.Target}|{result.Gate};{(result.Won ? "w" : "l")};{result.Amount}")))}")));
        if (state.Winners is { } winners)
        {
            Put(json, "ws", string.Join(',', winners.Select(won => string.Create(CultureInfo.InvariantCulture, $"{won.Player}:{won.Amount}"))));
        }

        if (state.LowMoney)
        {
            json["nAMM"] = 1;
        }

        if (state.Events is { Count: > 0 } events)
        {
            json["le"] = events;
        }

        AddCommand(json, commandId);
        return json;
    }

    private static string Side(XiDachHoangGiaSide side) => string.Create(CultureInfo.InvariantCulture, $"{side.Gate}|{side.Amount}");

    private static string SideResult(XiDachHoangGiaSideResult result) =>
        string.Create(CultureInfo.InvariantCulture, $"{result.Gate}|{(result.Won ? "w" : "l")}|{result.Amount}");

    private static string Cross(XiDachHoangGiaCross cross) => string.Create(CultureInfo.InvariantCulture, $"{cross.Target}:{cross.Gate}|{cross.Amount}");

    private static void Put(JsonObject json, string name, string value)
    {
        if (value.Length > 0)
        {
            json[name] = value;
        }
    }

    /// <summary>
    /// A solo hand inside <c>cr</c> or <c>dcr</c> (PRV:436-465): the player's hands open with their stake, the dealer's without — then
    /// isStand, numOfCards, the cards joined by "," (not ";" as on a public line, PRV:467-470), isShowCards, score, strength, result, won.
    /// </summary>
    public static string SoloHand(XiDachHoangGiaWireHand hand, long? betAmount)
    {
        ArgumentNullException.ThrowIfNull(hand);
        hand.Validate();
        var fields = new List<string>(9);
        if (betAmount is { } bet)
        {
            fields.Add(bet.ToString(CultureInfo.InvariantCulture));
        }

        fields.Add(hand.IsStand ? "1" : "0");
        fields.Add(hand.NumOfCards.ToString(CultureInfo.InvariantCulture));
        fields.Add(string.Join(',', hand.Codes));
        fields.Add(hand.IsShowCards ? "1" : "0");
        fields.Add(hand.Score);
        fields.Add(hand.Strength ?? string.Empty);
        fields.Add(hand.WinLose ?? string.Empty);
        fields.Add(hand.WonAmount.ToString(CultureInfo.InvariantCulture));
        return string.Join(':', fields);
    }

    private static void AddLevels(JsonObject json, XiDachHoangGiaRoom room)
    {
        json["rh"] = Level(room.Replay);
        json["qp"] = Level(room.QuickPlay);
        json["pt"] = string.Create(CultureInfo.InvariantCulture, $"{room.Solo.Stake / 1_000}:{room.Solo.Other / 1_000}");
        json["adc"] = room.AutoDraw;
    }

    /// <summary>A level as "A:B": the stake and its other amount in hundreds (DIR:435-468); null hides the button.</summary>
    private static JsonValue? Level(XiDachHoangGiaLevel? level) =>
        level is { } at ? JsonValue.Create(string.Create(CultureInfo.InvariantCulture, $"{at.Stake / 100}:{at.Other / 100}")) : null;

    private static void AddCommand(JsonObject json, string? commandId)
    {
        if (commandId is not null)
        {
            json["cId"] = commandId;
            json["commandId"] = commandId;
        }
    }
}
