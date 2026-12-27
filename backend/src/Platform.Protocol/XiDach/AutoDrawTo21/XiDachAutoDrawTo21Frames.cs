using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Protocol.Cc30;

namespace Platform.Protocol.XiDach.AutoDrawTo21;

/// <summary>
/// Xì Dách AutoDrawTo21's names on the cc30 wire — the generation-B Ktek bundle <c>ktek_rng_7994</c> (docs/cong/go88/HOP-DONG-XI-DACH.md), each as
/// the client spells it. Client sources are cited as the contract cites them: KNS = scripts/T205/ktNetworkGameState.js, GS =
/// scripts/T456/gameState7994.js, CFG = scripts/T456/config7994.js, and under subgames/ktek_rng_7994/scripts/: KI = T205/ktIndex.js, KPM =
/// T206/ktPublicModel.js, KT = T206/ktTable.js, PLY = T206/ktPlayer.js, GAME = T457/g7994Game.js, TBL = T457/g7994Table.js, CUR =
/// T457/g7994CurrentPlayer.js, FST = T458/g7994FinishState.js, HIS = T454/G7994DialogHistory.js, TOP = T454/G7994DialogTopWiner.js. The game
/// speaks the Ktek framework's frames: a command is answered by <c>state-update</c>, a table frame and a player
/// frame each count their own <c>version</c>, an error is <c>error-pushed</c>.
/// </summary>
public static class XiDachAutoDrawTo21Wire
{
    /// <summary>KNS:86-106, CFG:8: every request names it, every message of the game carries it as its <c>sid</c>.</summary>
    public const string ServiceId = "7994";

    /// <summary>What the history popup sends as gameId (HIS:190-209): "ktc_" + the game id.</summary>
    public const string HistoryGameId = "ktc_" + ServiceId;

    /// <summary>The top winners popup's call, under API_URL (TOP:86-100).</summary>
    public const string TopWinnersPath = "action/" + ServiceId + "/getTopWinnersInfo";

    /// <summary>A table's channel (KNS:1416-1420): "presence-" and its id — where the table's chat goes.</summary>
    public static string TableChannel(string tableId) => KtekTableWire.TableChannel(tableId);

    /// <summary>
    /// A table's id on the wire: the service id, "T", its number on six digits. It shares one key space with the player's user id and the
    /// service id in a join's answer (KNS:1311-1316, 1397-1425): the letter keeps it apart from every user id, all digits.
    /// </summary>
    public static string TableId(long table)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(table);
        return ServiceId + TablePrefix + table.ToString("D6", CultureInfo.InvariantCulture);
    }

    private const string TablePrefix = "T";

    /// <summary>The table a wire id names; false for one this server never gave.</summary>
    public static bool TryParseTableId(string? wire, out long table)
    {
        table = 0;
        const int head = 5;
        return wire is { Length: >= head + 6 and <= head + 18 }
               && wire.StartsWith(ServiceId + TablePrefix, StringComparison.Ordinal)
               && wire.AsSpan(head).IndexOfAnyExceptInRange('0', '9') < 0
               && long.TryParse(wire.AsSpan(head), NumberStyles.None, CultureInfo.InvariantCulture, out table)
               && table > 0
               && TableId(table) == wire;
    }

    // Requests the game's own (KNS:700-763, GS:150-209, 551-651; the framework's are Cc30Wire.JoinGame, Bet, LeaveTable, LatestState, SendChat).
    public const string JoinTable = KtekTableWire.JoinTableWithId;
    public const string QuickJoin = KtekTableWire.QuickJoinTable;
    public const string SideBet = "client-sidebetting-request";
    public const string Draw = "client-draw-card-request";
    public const string Stand = "client-stop-draw-card-request";
    public const string SetAutoDraw = "client-setting-auto-draw-card-request";

    // Messages (GN:375-381 maps none of these: each goes under its long name).
    public const string JoinGameResult = KtekTableWire.JoinGameResult;

    /// <summary>A state the server pushes: a table's or a player's (KNS:1074-1101).</summary>
    public const string StateUpdated = KtekTableWire.StateUpdated;

    /// <summary>A command's answer — no "d" (GS:170-172, 200-202, 574-576, 608-610, 642-644): it names the command it answers.</summary>
    public const string CommandAnswer = KtekTableWire.CommandAnswer;

    public const string MultiState = KtekTableWire.MultiState;
    public const string JoinTableResult = KtekTableWire.JoinTableResult;
    public const string LeaveTableResult = KtekTableWire.LeaveTableResult;
    public const string Error = KtekTableWire.Error;

    // A state's kind (KNS:1074-1101, 1440-1452).
    public const string TableState = KtekTableWire.TableState;
    public const string PlayerState = KtekTableWire.PlayerState;

    // What a player may do now, ac.cmds (GS:244-260): a string the client splits on ",".
    public const string MayLeave = "ltb";
    public const string MayBet = "bt";
    public const string MaySideBet = "sbt";
    public const string MayDraw = "dc";

    /// <summary>"Dằn": the stand button checks STAND_CARD, <c>sc</c> (CMD:569-578).</summary>
    public const string MayStand = "sc";

    // The round's phases, cs (GS:213-227).
    public const int PhaseStart = 0;
    public const int PhaseBetting = 4;
    public const int PhaseEndBetting = 5;
    public const int PhaseDeal = 6;
    public const int PhaseDraw = 7;
    public const int PhaseHost = 8;
    public const int PhaseResult = 9;
    public const int PhaseFinish = 10;
    public const int PhaseEnd = 11;

    /// <summary>The dealer's id on a line: the entry of <c>ps</c> with isHost 1 (KT:177-267), the same every round.</summary>
    public const string DealerId = "-1";

    /// <summary>The side gates (TBL:151-165, 192-240): 1 the dealer's pair, 2 the player's own pair — and a cross bet is on a pair, 2.</summary>
    public const int DealerPairGate = 1;

    public const int PlayerPairGate = 2;

    /// <summary>The cross gates by the target's seat (CUR:168-174): what <c>mxa</c> names beside 1 and 2, the client falling back on gate 1's.</summary>
    public static IReadOnlyList<int> CrossGates { get; } = [15, 16, 17, 18];

    // A hand's strength (PM:245-264; HIS:96-121).
    public const string Blackjack = "BLACKJACK";
    public const string DoubleAces = "DOUBLE_ACES";
    public const string FiveCards = "FIVE_CARD";
    public const string Busted = "BUSTED";
    public const string OverPoint = "OVER_POINT";
    public const string LowerPoint = "LOWER_POINT";
    public const string Point = "POINT";

    /// <summary>"Dằn": another player's hand that stood, its points unseen.</summary>
    public const string Stood = "STAND";

    // A hand's result, read by Number (PVM:375-404): what an empty field would read as, 0, is a tie — so a line has none before its result (W10).
    public const string WinDouble = "2";
    public const string Win = "1";
    public const string Tie = "0";
    public const string Lose = "-1";
    public const string LoseDouble = "-2";

    /// <summary>A side or cross bet's status (PM:113-116): the client compares "w" only.</summary>
    public const string Won = "w";

    public const string Lost = "l";

    // Errors (CFG:261-287): sent WITHOUT the "7994" prefix — the client strips it with replace (KI:264-272), and compares "0099" and "0033"
    // as they come when idle (KNS:1036-1047).
    public const string NotEnoughToSit = "0001";
    public const string AlreadySeated = "0002";
    public const string OverLimit = "0003";
    public const string TableNotThere = "0013";
    public const string StillPlaying = "0015";
    public const string TableFull = "0020";
    public const string KeepForDoubleLoss = "0026";
    public const string SentAway = "0027";
    public const string LoginGone = "0033";
    public const string NotEnoughToPlay = "0035";
    public const string AutoDrawn = "0039";
    public const string Maintenance = "0099";

    /// <summary>"Bị khoá" (KI:277-278, 392-410): the client shows its banned box, and its OK leaves the game.</summary>
    public const string Banned = "0100";

    /// <summary>The chips (CFG:12-13 CHIPS.rob): the first is the least bet.</summary>
    public const string Chips = "1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,50000000";
}

/// <summary>
/// A hand as a line shows it — fields 8 to 15 of <c>pi</c> / <c>ps</c>. What a viewer may not know is not in it (docs/cong/go88/HOP-DONG-XI-DACH.md
/// L7): no card <see cref="Codes"/>, no score, no strength, no result before the hand is shown to that viewer — the client writes any code
/// it holds onto a face-down card (PLY:209-216), and draws another player's score and strength without asking whether its cards show
/// (PVM:321-364).
/// </summary>
/// <param name="Codes">Empty (face down: the client deals <see cref="NumOfCards"/> backs) or every card's code, never part of them.</param>
/// <param name="Score">Empty for none; "low/high" while an ace counts two ways.</param>
/// <param name="WinLose">One of <see cref="XiDachAutoDrawTo21Wire.Win"/>…; null before the hand's result: its line is cut to 14 fields then.</param>
public sealed record XiDachAutoDrawTo21WireHand(int NumOfCards, IReadOnlyList<string> Codes, bool IsStand, bool IsShowCards, string Score, string? Strength, string? WinLose, long WonAmount)
{
    /// <summary>No hand: the line of a player who has none this round.</summary>
    public static readonly XiDachAutoDrawTo21WireHand None = new(0, [], false, false, string.Empty, null, null, 0);

    public void Validate()
    {
        if (NumOfCards is < 0 or > 5 || (Codes.Count != 0 && Codes.Count != NumOfCards) || Codes.Any(code => code is not { Length: 2 }))
        {
            throw new InvalidOperationException($"A hand of {NumOfCards} cards cannot show the codes [{string.Join(';', Codes)}]: none or all of them.");
        }

        if (XiDachAutoDrawTo21Frames.HasSeparator(Score) || XiDachAutoDrawTo21Frames.HasSeparator(Strength) || XiDachAutoDrawTo21Frames.HasSeparator(WinLose))
        {
            throw new InvalidOperationException("A hand's score, strength and result are plain words.");
        }

        if (WinLose is null && WonAmount != 0)
        {
            throw new InvalidOperationException("A hand without its result shows no amount won.");
        }
    }
}

/// <summary>
/// A line, <c>pi</c> or an entry of <c>ps</c> (GS:280-334): externalId, displayName, avatar, seatIndex (unread: the client seats everyone
/// itself, KT:86-110), money, isReady, isHost, betAmount, isStand, numOfCards, cards ";", isShowCards, score, strength — and, once the hand
/// has its result, winLose and wonAmount. Before it, the line stops at 14 fields: an empty winLose reads as a tie (PVM:375-404, W10).
/// </summary>
/// <param name="Money">0 keeps what the client holds (PLY:133-153).</param>
/// <param name="IsReady">A main stake in this round — the dealer's line always (GAME:342-375 deals only to those).</param>
/// <param name="BetAmount">The main TOTAL.</param>
public sealed record XiDachAutoDrawTo21Line(string ExternalId, string DisplayName, string Avatar, long Money, bool IsReady, bool IsHost, long BetAmount, XiDachAutoDrawTo21WireHand Hand)
{
    /// <summary>The fields of a line before its result.</summary>
    public const int FieldsBeforeResult = 14;

    public const int Fields = 16;

    public string ToWire()
    {
        Hand.Validate();
        if (ExternalId.Length == 0 || XiDachAutoDrawTo21Frames.HasSeparator(ExternalId))
        {
            throw new InvalidOperationException($"A line's id \"{ExternalId}\" is a plain word.");
        }

        var fields = new List<string>(Fields)
        {
            ExternalId,
            XiDachAutoDrawTo21Frames.Clean(DisplayName),
            XiDachAutoDrawTo21Frames.Clean(Avatar),
            string.Empty,
            Number(Money),
            IsReady ? "1" : "0",
            IsHost ? "1" : "0",
            Number(BetAmount),
            Hand.IsStand ? "1" : "0",
            Number(Hand.NumOfCards),
            string.Join(';', Hand.Codes),
            Hand.IsShowCards ? "1" : "0",
            Hand.Score,
            Hand.Strength ?? string.Empty,
        };
        if (Hand.WinLose is { } result)
        {
            fields.Add(result);
            fields.Add(Number(Hand.WonAmount));
        }

        return string.Join(':', fields);
    }

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// A table of the lobby's list (<c>tl</c>, KI:673-689): seven fields — its id, stake, what it takes to sit, its seats taken and its seats (both
/// counting the dealer's: the client shows "taken/seats" and calls it full at equal, RL:42-161), 0 for "no password" (the bundle has no
/// password box), and an empty last field, which the client reads as its default background (RD:28-58).
/// </summary>
public readonly record struct XiDachAutoDrawTo21ListedTable(string TableId, long Stake, long Entry, int Seated, int Seats);

/// <summary>The table part of a table frame (KNS:1619-1635, GS:336-356): its id and number, its seats with the dealer's, its limits.</summary>
/// <param name="SideMost">The most a side or cross bet takes: every side gate's limit (mxa).</param>
public sealed record XiDachAutoDrawTo21TableInfo(string TableId, long Number, int Seats, long Stake, long Entry, long MainMost, long SideMost);

/// <summary>A side bet (<c>pbds</c>, <c>tbds</c>): its gate, its TOTAL.</summary>
public readonly record struct XiDachAutoDrawTo21Side(int Gate, long Amount);

/// <summary>A side bet's result (<c>pbrs</c>, <c>tbrs</c>): won or lost, and its amount — a win's alone, the client adds the stake back (FST:441-455).</summary>
public readonly record struct XiDachAutoDrawTo21SideResult(int Gate, bool Won, long Amount);

/// <summary>A cross bet on a target (<c>sc</c>, <c>ob</c>, <c>otb</c>): the target's id, the gate (2, a pair), the amount.</summary>
public readonly record struct XiDachAutoDrawTo21Cross(string Target, int Gate, long Amount);

/// <summary>A cross bet's result (<c>or</c>, <c>otr</c>): its target, gate, won or lost, and a win's amount alone, or the stake lost.</summary>
public readonly record struct XiDachAutoDrawTo21CrossResult(string Target, int Gate, bool Won, long Amount);

/// <summary>
/// A player frame (<c>stateType</c> "player", KNS:1645-1697, GS:358-547): one seat's whole state at a moment — the phase, its own line, every line
/// of the table (its own, the others', the dealer's), the round's session, what it may do, its bets and everyone's, the results shown so far.
/// Nothing of another player's or the dealer's cards before they are shown is in it: the lines are built so.
/// </summary>
/// <param name="PlaySession">The round's session (<c>psId</c>): a new one is a new round to the client (GAME:90-114); null before any round.</param>
/// <param name="Lines">Everyone at the table in <c>ps</c>: the viewer's own line, the others', the dealer's last.</param>
/// <param name="Crossable">The players the viewer may cross (<c>sc</c>): seated with a main stake, while bets are taken.</param>
/// <param name="OthersCrosses">What the others crossed on each target, by target (<c>otb</c>) — the viewer among the targets.</param>
/// <param name="Winners">At the end, what each player netted (<c>ws</c>): the first phase-10 frame must carry it (FST:221-503, L6).</param>
/// <param name="Playing">The players with a main stake this round (<c>pp</c>).</param>
/// <param name="AutoDraw">The player's <c>adc</c> (<see cref="XiDachAutoDrawTo21Frames.AutoDraw"/>).</param>
/// <param name="Events">What just happened (<c>le</c>): the client copies it into its last event (KNS:1693-1697).</param>
public sealed record XiDachAutoDrawTo21PlayerState(
    string TableId,
    long GameNumber,
    string? PlaySession,
    int Phase,
    long PhaseStarts,
    long PhaseEnds,
    XiDachAutoDrawTo21Line Me,
    IReadOnlyList<XiDachAutoDrawTo21Line> Lines,
    IReadOnlyList<string> Actions,
    IReadOnlyList<XiDachAutoDrawTo21Side> MySides,
    IReadOnlyList<(string Player, IReadOnlyList<XiDachAutoDrawTo21Side> Sides)> OthersSides,
    IReadOnlyList<XiDachAutoDrawTo21SideResult> MySideResults,
    IReadOnlyList<(string Player, IReadOnlyList<XiDachAutoDrawTo21SideResult> Results)> OthersSideResults,
    IReadOnlyList<XiDachAutoDrawTo21Cross> Crossable,
    IReadOnlyList<XiDachAutoDrawTo21Cross> MyCrosses,
    IReadOnlyList<XiDachAutoDrawTo21CrossResult> MyCrossResults,
    IReadOnlyList<XiDachAutoDrawTo21Cross> OthersCrosses,
    IReadOnlyList<(string Player, IReadOnlyList<XiDachAutoDrawTo21CrossResult> Results)> OthersCrossResults,
    IReadOnlyList<(string Player, long Net)>? Winners,
    IReadOnlyList<string> Playing,
    string AutoDraw,
    JsonObject? Events);

/// <summary>Xì Dách AutoDrawTo21's frames, each as the client reads it.</summary>
public static class XiDachAutoDrawTo21Frames
{
    /// <summary>"#" + the game number: the client shows it as it comes (TI:26-28) and sends it back with a side bet (GS:619-651).</summary>
    public static string GameNumber(long gn) => "#" + gn.ToString(CultureInfo.InvariantCulture);

    /// <summary>A phase on the wire, "phase:start:end" in the server's epoch milliseconds (KNS:1210-1230, 1657-1661).</summary>
    public static string Phase(int phase, long starts, long ends) =>
        string.Create(CultureInfo.InvariantCulture, $"{phase}:{starts}:{ends}");

    /// <summary>Whether a text holds one of the separators every list of the wire splits on (L8): ":" "," ";" "|".</summary>
    public static bool HasSeparator(string? text) => text is not null && text.AsSpan().IndexOfAny(":,;|") >= 0;

    /// <summary>A name or an avatar inside a field of a line: the separators replaced by a space.</summary>
    public static string Clean(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : string.Create(text.Length, text, static (span, value) =>
        {
            for (var index = 0; index < value.Length; index++)
            {
                span[index] = value[index] is ':' or ',' or ';' or '|' ? ' ' : value[index];
            }
        });

    /// <summary>
    /// <c>adc</c> (CUR:484-498): "1:18" draws to 18; off is a word WITHOUT ":" — one part reads as 0, off — and never empty, which the client
    /// skips (the setting would not show).
    /// </summary>
    public static string AutoDraw(bool enabled, int score) =>
        enabled ? string.Create(CultureInfo.InvariantCulture, $"1:{score}") : "0";

    /// <summary>The lobby's list, <c>tl</c> (KI:673-689).</summary>
    public static string TableList(IReadOnlyList<XiDachAutoDrawTo21ListedTable> tables)
    {
        ArgumentNullException.ThrowIfNull(tables);
        return string.Join(',', tables.Select(t =>
        {
            if (HasSeparator(t.TableId))
            {
                throw new InvalidOperationException($"A table's id \"{t.TableId}\" is a plain word.");
            }

            return string.Create(CultureInfo.InvariantCulture, $"{t.TableId}:{t.Stake}:{t.Entry}:{t.Seated}:{t.Seats}:0:");
        }));
    }

    /// <summary>The room as a join's answer and a glt's carry it, under the service id: <c>{tl}</c>, not wrapped in <c>data</c> (KNS:1318-1321, 999-1001).</summary>
    public static JsonObject Room(IReadOnlyList<XiDachAutoDrawTo21ListedTable> tables) => new() { ["tl"] = TableList(tables) };

    /// <summary>
    /// <c>client-join-game-result</c> (KNS:1287-1328): <c>extendData.mdu</c> — the player as the table knows it, avatar, name, its id, money
    /// (without it the client throws) — and the room under the service id; a player seated at a table goes straight back there:
    /// <c>extendData.tableId</c>, the table frame under that id and the player frame under its user id.
    /// </summary>
    public static JsonObject JoinGameResult(
        IReadOnlyList<XiDachAutoDrawTo21ListedTable> tables,
        string userId,
        string displayName,
        string avatar,
        long money,
        (string TableId, JsonObject Table, JsonObject Player)? seated,
        string? commandId)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);
        var extend = new JsonObject
        {
            ["mdu"] = new JsonObject { ["av"] = Clean(avatar), ["dn"] = Clean(displayName), ["eui"] = userId, ["mn"] = money },
        };
        var json = new JsonObject { ["extendData"] = extend, [XiDachAutoDrawTo21Wire.ServiceId] = Room(tables) };
        if (seated is { } at)
        {
            extend["tableId"] = at.TableId;
            json[at.TableId] = at.Table;
            json[userId] = at.Player;
        }

        AddCommand(json, commandId);
        return json;
    }

    /// <summary>
    /// <c>client-join-table-result</c> (KNS:700-731, 1397-1425): the table under its id, named by <c>groupId</c>, and the player under its
    /// user id — the player frame with its <c>tableId</c> and <c>pi</c>.
    /// </summary>
    public static JsonObject JoinTableResult(string userId, string tableId, JsonObject table, JsonObject player, string? commandId)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);
        ArgumentException.ThrowIfNullOrEmpty(tableId);
        var json = new JsonObject { ["groupId"] = tableId, [tableId] = table, [userId] = player };
        AddCommand(json, commandId);
        return json;
    }

    /// <summary>
    /// <c>multi-state-pushed</c> answering <c>glt</c> (KNS:969-1010): at a table, the player frame under its user id — its <c>tableId</c> names
    /// the table frame beside it; in the lobby, the room under the service id.
    /// </summary>
    public static JsonObject MultiState(string userId, IReadOnlyList<XiDachAutoDrawTo21ListedTable> tables, (string TableId, JsonObject Table, JsonObject Player)? seated, string? commandId)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);
        var json = seated is { } at
            ? new JsonObject { [userId] = at.Player, [at.TableId] = at.Table }
            : new JsonObject { [XiDachAutoDrawTo21Wire.ServiceId] = Room(tables) };
        AddCommand(json, commandId);
        return json;
    }

    /// <summary>
    /// <c>client-leave-table-result</c> (KNS:835-868, 1103-1124): its data must not be empty — the client then goes to the lobby and asks
    /// for it by a join of the game.
    /// </summary>
    public static JsonObject LeaveTable(string? commandId)
    {
        var json = new JsonObject { ["serviceId"] = XiDachAutoDrawTo21Wire.ServiceId };
        AddCommand(json, commandId);
        return json;
    }

    /// <summary><c>error-pushed</c> (KNS:402-413, KI:264-272): an array whose LAST element the client reads — its code and the command it answers.</summary>
    public static JsonArray Error(string code, string? commandId)
    {
        ArgumentException.ThrowIfNullOrEmpty(code);
        return [new JsonObject { ["code"] = code, ["commandId"] = commandId ?? string.Empty }];
    }

    /// <summary>A state pushed, <c>state-updated</c> (KNS:1074-1101): the state under its table's id.</summary>
    public static JsonObject Pushed(string tableId, JsonObject state)
    {
        ArgumentException.ThrowIfNullOrEmpty(tableId);
        return new JsonObject { [tableId] = state };
    }

    /// <summary>
    /// A command's answer, <c>state-update</c> (GS:150-209, 551-651): the player frame under its table's id, the command named — the client
    /// stops waiting on it (KNS:391-420), and reads the frame as a pushed one.
    /// </summary>
    public static JsonObject Answer(string tableId, JsonObject player, string commandId)
    {
        ArgumentException.ThrowIfNullOrEmpty(commandId);
        var json = Pushed(tableId, player);
        json["commandId"] = commandId;
        return json;
    }

    /// <summary>
    /// A table frame (<c>stateType</c> "table", KNS:1619-1635, GS:336-356): <c>tbi</c> "number:seats:stake:entry:mostMain", everyone's lines,
    /// the round's session, the chips, and each gate's most — 1 and 2, and the cross gates by seat, 15 to 18.
    /// </summary>
    public static JsonObject Table(XiDachAutoDrawTo21TableInfo table, IReadOnlyList<XiDachAutoDrawTo21Line> lines, string? playSession, long version)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(lines);
        var gates = new[] { XiDachAutoDrawTo21Wire.DealerPairGate, XiDachAutoDrawTo21Wire.PlayerPairGate }.Concat(XiDachAutoDrawTo21Wire.CrossGates);
        var json = new JsonObject
        {
            ["stateType"] = XiDachAutoDrawTo21Wire.TableState,
            ["tableId"] = table.TableId,
            ["version"] = version,
            ["tbi"] = string.Create(CultureInfo.InvariantCulture, $"{table.Number}:{table.Seats}:{table.Stake}:{table.Entry}:{table.MainMost}"),
            ["ps"] = string.Join(',', lines.Select(line => line.ToWire())),
            ["rob"] = XiDachAutoDrawTo21Wire.Chips,
            ["mxa"] = string.Join(',', gates.Select(gate => string.Create(CultureInfo.InvariantCulture, $"{gate}:{table.SideMost}"))),
        };
        if (playSession is not null)
        {
            json["psId"] = playSession;
        }

        return json;
    }

    /// <summary>
    /// A player frame (<c>stateType</c> "player"): every field the client reads (GS:358-547), each list written only when it has something —
    /// but <c>ac</c> always, as <c>{cmds}</c> or <c>{}</c>: a player frame of phase 4, 5, 7 or 8 with neither <c>ac</c> nor <c>le</c> makes the
    /// client throw (GAME:173-180, L4).
    /// </summary>
    public static JsonObject Player(XiDachAutoDrawTo21PlayerState state, long version)
    {
        ArgumentNullException.ThrowIfNull(state);
        var actions = new JsonObject();
        if (state.Actions.Count > 0)
        {
            actions["cmds"] = string.Join(',', state.Actions);
        }

        var json = new JsonObject
        {
            ["stateType"] = XiDachAutoDrawTo21Wire.PlayerState,
            ["tableId"] = state.TableId,
            ["version"] = version,
            ["cs"] = Phase(state.Phase, state.PhaseStarts, state.PhaseEnds),
            ["pi"] = state.Me.ToWire(),
            ["ps"] = string.Join(',', state.Lines.Select(line => line.ToWire())),
            ["ac"] = actions,
            ["adc"] = state.AutoDraw,
        };
        if (state.GameNumber > 0)
        {
            json["gn"] = GameNumber(state.GameNumber);
        }

        if (state.PlaySession is { } session)
        {
            json["psId"] = session;
        }

        // pbds: no ";" at its end — an empty entry reads as gate NaN and the client throws (TBL:151-165).
        Put(json, "pbds", string.Join(';', state.MySides.Select(Side)));
        Put(json, "tbds", string.Join(',', state.OthersSides.Where(other => other.Sides.Count > 0).Select(other => $"{other.Player}:{string.Join(';', other.Sides.Select(Side))}")));
        Put(json, "pbrs", string.Join(';', state.MySideResults.Select(SideResult)));
        Put(json, "tbrs", string.Join(',', state.OthersSideResults.Where(other => other.Results.Count > 0).Select(other => $"{other.Player}:{string.Join(';', other.Results.Select(SideResult))}")));
        Put(json, "sc", string.Join(',', state.Crossable.Select(Cross)));
        Put(json, "ob", string.Join(',', state.MyCrosses.Select(Cross)));
        Put(json, "or", string.Join(',', state.MyCrossResults.Select(result => string.Create(CultureInfo.InvariantCulture, $"{result.Target}:{result.Gate}|{result.Amount}|{Status(result.Won)}"))));
        Put(json, "otb", string.Join(',', state.OthersCrosses.Select(Cross)));
        Put(json, "otr", string.Join(',', state.OthersCrossResults.Where(other => other.Results.Count > 0).Select(other =>
            $"{other.Player}:{string.Join('_', other.Results.Select(result => string.Create(CultureInfo.InvariantCulture, $"{result.Target}|{result.Gate};{Status(result.Won)};{result.Amount}")))}")));
        if (state.Winners is { } winners)
        {
            Put(json, "ws", string.Join(',', winners.Select(won => string.Create(CultureInfo.InvariantCulture, $"{won.Player}:{won.Net}"))));
        }

        Put(json, "pp", string.Join(',', state.Playing.Select(player => player + ":1")));
        if (state.Events is { Count: > 0 } events)
        {
            json["le"] = events;
        }

        return json;
    }

    private static string Status(bool won) => won ? XiDachAutoDrawTo21Wire.Won : XiDachAutoDrawTo21Wire.Lost;

    private static string Side(XiDachAutoDrawTo21Side side) => string.Create(CultureInfo.InvariantCulture, $"{side.Gate}|{side.Amount}");

    private static string SideResult(XiDachAutoDrawTo21SideResult result) =>
        string.Create(CultureInfo.InvariantCulture, $"{result.Gate}|{Status(result.Won)}|{result.Amount}");

    private static string Cross(XiDachAutoDrawTo21Cross cross) => string.Create(CultureInfo.InvariantCulture, $"{cross.Target}:{cross.Gate}|{cross.Amount}");

    private static void Put(JsonObject json, string name, string value)
    {
        if (value.Length > 0)
        {
            json[name] = value;
        }
    }

    private static void AddCommand(JsonObject json, string? commandId)
    {
        if (commandId is not null)
        {
            json["commandId"] = commandId;
        }
    }
}
