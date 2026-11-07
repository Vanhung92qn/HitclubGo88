using System.Globalization;
using System.Text.Json.Nodes;

namespace Platform.Protocol.CoUp;

/// <summary>
/// The names Cờ Úp's client (cc30 service "7993") speaks — every one from its code (docs/HOP-DONG-CO-UP.md §3–§6). 7993's state class
/// maps only one key, so every other event keeps the framework's LONG name (<c>error-pushed</c>, <c>client-join-table-result</c>,
/// <c>multi-state-pushed</c>…), and answers are matched by <c>commandId</c>.
/// </summary>
public static class CoUpWire
{
    public const string ServiceId = "7993";

    // Requests (gameState7993.ts, BTGameState.ts).
    public const string JoinGroup = "client-join-table-by-group-info";
    public const string QuickJoin = "client-quick-join-table-request";
    public const string CreateTable = "client-create-table-request";
    public const string FindByCode = "get-table-info-by-pass-request";
    public const string JoinByCode = "client-join-table-with-password-request";
    public const string JoinById = "client-join-table-with-id-request";
    public const string Ready = "client-ready-request";
    public const string AutoReady = "client-auto-ready-request";
    public const string ConfirmReady = "confirm-ready";
    public const string Move = "client-down-chess-request";
    public const string OfferDraw = "client-xin-hoa-request";
    public const string AnswerDraw = "client-confirm-xin-hoa-request";
    public const string QuitInfo = "client-quit-info-request";
    public const string Resign = "client-xin-thua-request";
    public const string Rematch = "client-start-game-request";
    public const string AutoRematch = "client-auto-replay-request";
    public const string Active = "player-active";
    public const string Merge = "merge-table-request";

    // Frames.
    public const string JoinGameResult = "client-join-game-result";
    public const string JoinTableResult = "client-join-table-result";
    public const string LeaveTableResult = "client-leave-table-result";
    public const string MultiState = "multi-state-pushed";
    public const string StateUpdated = "state-updated";
    public const string Error = "error-pushed";
    public const string LobbyData = "lobby-data-update";
    public const string SyncTime = "sync-time";

    /// <summary>The lobby's channel (BGS:665-666) and a table's (BGS:701-702).</summary>
    public const string LobbyChannel = "presence-7993-lobby";

    public static string TableChannel(string tableId) => "presence-" + tableId;

    /// <summary>A table's id on the wire: the service and six digits, like Xì Dách's.</summary>
    public static string TableId(long id) => ServiceId + id.ToString("D6", CultureInfo.InvariantCulture);

    public static bool TryParseTableId(string? text, out long id)
    {
        id = 0;
        return text is { Length: > 4 } && text.StartsWith(ServiceId, StringComparison.Ordinal)
               && long.TryParse(text.AsSpan(ServiceId.Length), NumberStyles.None, CultureInfo.InvariantCulture, out id);
    }

    /// <summary>A lobby group's row id: what the client sends back as <c>groupId</c>.</summary>
    public static string GroupId(long stake, short minutes) => string.Create(CultureInfo.InvariantCulture, $"G{stake}_{minutes}");

    public static bool TryParseGroupId(string? text, out long stake, out short minutes)
    {
        stake = 0;
        minutes = 0;
        if (text is not { Length: > 3 } || text[0] != 'G')
        {
            return false;
        }

        var cut = text.IndexOf('_', StringComparison.Ordinal);
        if (cut < 2)
        {
            return false;
        }

        return long.TryParse(text.AsSpan(1, cut - 1), NumberStyles.None, CultureInfo.InvariantCulture, out stake)
               && short.TryParse(text.AsSpan(cut + 1), NumberStyles.None, CultureInfo.InvariantCulture, out minutes);
    }

    // Commands the player may send (ac, GS:104-115, 377-482) and the ready button (wac, PTP:181).
    public const string MayLeave = "lt";
    public const string MayOfferDraw = "xh";
    public const string MayResign = "xt";
    public const string MayReady = "r";

    // Error codes (Config7993 extendErrorCodeID; BTConfig; docs/HOP-DONG-CO-UP.md §6.11).
    public const string NotEnoughToCreate = "0047";
    public const string NotEnoughToStart = "0049";
    public const string OpponentNotEnough = "0050";
    public const string WaitedTooLong = "0045";
    public const string NotReady = "0069";
    public const string NotConfirmed = "0070";
    public const string NotEnoughToReplay = "0067";
    public const string Absent = "0064";
    public const string NoSuchTable = "0021";
    public const string NotInTable = "0028";
    public const string Maintain = "0099";

    // Move refusals (drs, GameWriter7993.ts:553-556; BoardView.ts:265-286).
    public const string MoveValid = "0000";
    public const string MoveInvalid = "0053";
    public const string PerpetualCheck = "0043";
    public const string PerpetualChase = "0044";
    public const string MoveTimedOut = "0068";

    // Result reasons (Config7993 REASON).
    public const string Checkmate = "CB";
    public const string Stalemate = "EB";
    public const string Resigned = "XT";
    public const string TimedOut = "HG";
    public const string Abandoned = "TB";
    public const string AgreedDraw = "CH";
    public const string NoCaptureDraw = "H60";
}

/// <summary>The money of a player as a line shows it: whole coins divided by 100 (the client multiplies, GameWriter7993.ts:217).</summary>
public sealed record CoUpLine(string ExternalId, string Name, string Avatar, long Coins, bool Host)
{
    public string Text() => string.Create(
        CultureInfo.InvariantCulture,
        $"{ExternalId}:{CoUpFrames.Clean(Name)}:{CoUpFrames.Clean(Avatar)}:{CoUpFrames.Hundredths(Coins)}:1:{(Host ? 1 : 0)}:0");
}

/// <summary>A lobby row (DIR:271-320): a group, its stake and entry in hundredths, its clock in seconds, and how full it is.</summary>
public sealed record CoUpRow(string GroupId, long Stake, long Entry, int MatchSeconds, int TurnSeconds, int Waiting, int Players)
{
    public string Text() => string.Create(
        CultureInfo.InvariantCulture,
        $"{GroupId}:{CoUpFrames.Hundredths(Stake)}:{CoUpFrames.Hundredths(Entry)}:{MatchSeconds}:{TurnSeconds}:2:{Waiting}:{Math.Min(Players, 20)}|20");
}

public static class CoUpFrames
{
    /// <summary>A name or an avatar inside a field: the line's separators replaced by a space.</summary>
    public static string Clean(string text) => text.Replace(':', ' ').Replace(',', ' ').Replace('|', ' ').Replace(';', ' ');

    /// <summary>Whole coins as the client's "/100" number: exact (a fraction when the coins are not a multiple of 100).</summary>
    public static JsonValue HundredthsValue(long coins) =>
        coins % 100 == 0 ? JsonValue.Create(coins / 100) : JsonValue.Create(coins / 100m);

    public static string Hundredths(long coins) =>
        coins % 100 == 0 ? (coins / 100).ToString(CultureInfo.InvariantCulture) : (coins / 100m).ToString(CultureInfo.InvariantCulture);

    /// <summary><c>cs</c>: the phase and its start and end, epoch milliseconds of the server's clock (BGS:1803-1813).</summary>
    public static string Phase(int phase, long starts, long ends) => string.Create(CultureInfo.InvariantCulture, $"{phase}:{starts}:{ends}");

    /// <summary>The game number players see.</summary>
    public static string GameNumber(long gn) => "#" + gn.ToString(CultureInfo.InvariantCulture);

    /// <summary>The lobby's room: the rows and the player's auto-ready setting (DIR:397 reads <c>sard</c> without checking).</summary>
    public static JsonObject Room(IEnumerable<CoUpRow> rows, bool autoReady) => new()
    {
        ["tl"] = string.Join(',', rows.Select(r => r.Text())),
        ["sard"] = autoReady,
    };

    /// <summary>
    /// <c>client-join-game-result</c> (GS:764-794): the room under the service id and the player as the table knows it (<c>mdu</c>);
    /// <paramref name="seated"/>: straight to the table, the player and the table beside.
    /// </summary>
    public static JsonObject JoinGameResult(JsonObject room, string userId, string name, string avatar, long money, (string TableId, JsonObject Player, JsonObject Table)? seated, string? commandId)
    {
        var userInfo = new JsonObject { ["mdu"] = new JsonObject { ["dn"] = Clean(name), ["av"] = Clean(avatar), ["eui"] = userId, ["mn"] = money } };
        var json = new JsonObject { [CoUpWire.ServiceId] = room, ["userInfo"] = userInfo, ["extendData"] = userInfo.DeepClone() };
        if (seated is { } at)
        {
            userInfo["tableId"] = at.TableId;
            json["extendData"]!["tableId"] = at.TableId;
            at.Player["tbId"] = at.TableId;
            json[userId] = at.Player;
            json[at.TableId] = at.Table;
        }

        return Command(json, commandId);
    }

    /// <summary><c>client-join-table-result</c> (GS:184-228): the table under <c>groupId</c>'s id, the player under its user id.</summary>
    public static JsonObject JoinTableResult(string userId, string tableId, JsonObject player, JsonObject table, string? commandId) =>
        Command(new JsonObject { ["groupId"] = tableId, [userId] = player, [tableId] = table }, commandId);

    /// <summary><c>multi-state-pushed</c> answering <c>glt</c>: at a table, the player (with <c>tbId</c>) and the table; otherwise the room.</summary>
    public static JsonObject MultiState(string userId, JsonObject room, (string TableId, JsonObject Player, JsonObject Table)? seated, string? commandId)
    {
        JsonObject json;
        if (seated is { } at)
        {
            at.Player["tbId"] = at.TableId;
            json = new JsonObject { [userId] = at.Player, [at.TableId] = at.Table };
        }
        else
        {
            json = new JsonObject { [CoUpWire.ServiceId] = room };
        }

        // The client splits the command id of a multi state with a player in it (BGS:998): always one.
        return Command(json, commandId ?? string.Empty);
    }

    /// <summary><c>client-leave-table-result</c>: only its command id is read; the client asks to join the game again (BGS:571-578).</summary>
    public static JsonObject LeaveTable(string? commandId) => Command(new JsonObject { ["serviceId"] = CoUpWire.ServiceId }, commandId);

    /// <summary><c>error-pushed</c>: an array whose LAST element the client reads (DIR:445-449).</summary>
    public static JsonArray Error(string code, string? commandId) =>
        [new JsonObject { ["code"] = code, ["commandId"] = commandId ?? string.Empty, ["cId"] = commandId ?? string.Empty }];

    /// <summary><c>lobby-data-update</c> answering a code lookup (GS:528-544): the host's line, its avatar, and <c>ti</c> = stake/100 : match s : turn s.</summary>
    public static JsonObject LobbyData(CoUpLine host, long stake, int matchSeconds, int turnSeconds, string? commandId) => Command(
        new JsonObject
        {
            ["pi"] = host.Text(),
            ["a1"] = host.Avatar,
            ["ti"] = string.Create(CultureInfo.InvariantCulture, $"{Hundredths(stake)}:{matchSeconds}:{turnSeconds}"),
        },
        commandId);

    /// <summary>A private <c>state-updated</c> (GS:132-134, 296-300): the player's state under <c>data["7993"].data</c>.</summary>
    public static JsonObject PlayerUpdate(JsonObject state) => new() { [CoUpWire.ServiceId] = new JsonObject { ["data"] = state } };

    /// <summary>A table's <c>state-updated</c> on its channel (BGS:765, 797): the table under <c>data[tableId].data</c>.</summary>
    public static JsonObject TableUpdate(string tableId, JsonObject table) => new() { [tableId] = new JsonObject { ["data"] = table } };

    /// <summary>The lobby's <c>state-updated</c> on its channel (BGS:667-672): the room under <c>data["7993"].data</c>.</summary>
    public static JsonObject LobbyUpdate(JsonObject room) => new() { [CoUpWire.ServiceId] = new JsonObject { ["data"] = room } };

    /// <summary><c>sync-time</c> on the table's channel (GS:275-288; GW:445-478): the board's version and the clock of the side to move.</summary>
    public static JsonObject SyncTime(string tableId, int boardVersion, string activeClock) =>
        new() { [tableId] = new JsonObject { ["bv"] = boardVersion, ["apc"] = activeClock } };

    /// <summary>The command a frame answers: <c>commandId</c> (what 7993 matches, GS:133, 193) and <c>cId</c> (what the framework reads).</summary>
    public static JsonObject Command(JsonObject json, string? commandId)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (commandId is not null)
        {
            json["commandId"] = commandId;
            json["cId"] = commandId;
        }

        return json;
    }
}
