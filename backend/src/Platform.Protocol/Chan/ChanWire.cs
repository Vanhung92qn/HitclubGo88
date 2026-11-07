using System.Globalization;
using System.Text.Json.Nodes;

namespace Platform.Protocol.Chan;

/// <summary>
/// Chắn's names on the cc30 wire (docs/HOP-DONG-CHAN.md §3–11), each as the client spells it. Client sources are cited from
/// <c>Client/assets/cc30-chan-7992/_restored_scripts/</c> — CFG = r001/Config7992.ts, GS = r000/GameState7992.ts, GW =
/// r000/GameWriter7992.ts, DIR = r000/Director7992.ts — and <c>cc-common/_restored_scripts/</c> (BGS = r023/BTGameState.ts, BKM =
/// r024/BTKeyMapping.ts). The game replaces the framework's key mapping for nine names (GS:69-81) and keeps BKM's for the others.
/// </summary>
public static class ChanWire
{
    /// <summary>CFG:85: every request names it, every message carries it.</summary>
    public const string ServiceId = "7992";

    /// <summary>What the history popup sends as gameId (CFG:417-423).</summary>
    public const string HistoryGameId = "ktc_" + ServiceId;

    /// <summary>The history popup's call, under API_URL (PopupHistory7992.ts:230-246).</summary>
    public const string HistoryPath = "history/getUserHistoryChan";

    /// <summary>The lobby's notices channel (GS:626-631): <c>lue</c> goes on the presence channel of the service.</summary>
    public const string NotifyChannel = "presence-" + ServiceId + "-notify";

    /// <summary>A table's channel: its chat (BGS:657-661).</summary>
    public static string TableChannel(string tableId) => "presence-" + tableId;

    /// <summary>The channel a code's confirm box listens on (GS:246-287): "presence-" + the table id + "-tbcu".</summary>
    public static string TableInfoChannel(string tableId) => "presence-" + tableId + "-tbcu";

    // ---------------------------------------------------------------------------------------------------------------------
    // Requests (GS:69-81, 290-370, 790-888; BKM:6-90)
    // ---------------------------------------------------------------------------------------------------------------------
    public const string JoinGame = "cjg";
    public const string JoinWithInvite = "cjti";
    public const string QuickJoin = "cqjt";
    public const string JoinGroup = "cjt";
    public const string CreateTable = "cct";
    public const string TableInfo = "gtc";
    public const string JoinWithCode = "cjtc";
    public const string PlayAgain = "pag";
    public const string ReadHelp = "glr";
    public const string JoinLobby = "cjr";
    public const string LeaveLobby = "clr";
    public const string LeaveTable = "clt";
    public const string Ready = "pr";
    public const string HostStart = "hr";
    public const string DealerDraw = "cbc";
    public const string Draw = "cdc";
    public const string Eat = "cec";
    public const string Discard = "cpc";
    public const string Pass = "cst";
    public const string Claim = "cc";
    public const string SkipClaim = "kcr";
    public const string ReturnCard = "ctc";
    public const string DeclareWin = "cbu";
    public const string SkipWin = "kur";
    public const string ClaimWin = "cuc";
    public const string SkipClaimWin = "kcur";
    public const string Call = "cx";
    public const string Active = "player-active";

    // ---------------------------------------------------------------------------------------------------------------------
    // Frames (GS:392-504, 554-621, 693-721, 925-958)
    // ---------------------------------------------------------------------------------------------------------------------
    public const string JoinGameResult = "client-join-game-result";
    public const string JoinTableResult = "jtr";
    public const string LeaveTableResult = "ltb";
    public const string LeaveGameResult = "lg";
    public const string MultiState = "mst";
    public const string Error = "ep";
    public const string TableInfoResult = "tbci";
    public const string TableInfoUpdate = "tbcu";
    public const string HelpResult = "glr";
    public const string JoinLobbyResult = "jrr";
    public const string LeaveLobbyResult = "lrr";
    public const string PlayerList = "psu";
    public const string PlayerNext = "pnu";
    public const string TablesPlaying = "lue";

    // A command's answer, which the client follows with a wait for ptu (GS:404-443, 561-572).
    public const string ReadyResult = "pr";
    public const string HostStartResult = "hr";
    public const string DealerDrawResult = "pbc";
    public const string DrawResult = "pdc";
    public const string EatResult = "pec";
    public const string DiscardResult = "ppc";
    public const string PassResult = "pst";
    public const string ClaimResult = "pc";
    public const string SkipClaimResult = "pcs";
    public const string ReturnResult = "ptc";
    public const string WinResult = "pu";
    public const string SkipWinResult = "pku";
    public const string CallResult = "px";
    public const string TurnUpdate = "ptu";

    // A phase entered (GS:450-500): the client then waits for the next one before nt + 1 s. [SUY] the name of each phase.
    public const string Waiting = "ws";
    public const string PlayersReady = "prs";
    public const string HostStarted = "hrs";
    public const string InitGame = "ise";
    public const string DealerDrawStarted = "bce";
    public const string DealStarted = "dse";
    public const string PlayStarted = "pse";
    public const string CallStarted = "xse";
    public const string ResultsStarted = "sse";
    public const string FinishStarted = "fse";
    public const string EndStarted = "ese";

    // ---------------------------------------------------------------------------------------------------------------------
    // Codes (CFG:35-71, 257-288, 372-391)
    // ---------------------------------------------------------------------------------------------------------------------
    public const string TableGone = "0021";
    public const string NotEnoughToPlay = "0032";
    public const string RoomFull = "0046";
    public const string NotYourTurn = "0047";
    public const string StartFailed = "0048";
    public const string TableFull = "0020";
    public const string NotEnoughToCreate = "0057";
    public const string RoundStarted = "0070";
    public const string TableHidden = "0097";
    public const string TableLocked = "0012";
    public const string ServerMaintain = "0099";

    /// <summary>The kicks (PopupMessage7992.ts:94-121): words only, so <c>ltb</c> follows to take the player out.</summary>
    public static string KickCode(short reason) => reason.ToString("D4", CultureInfo.InvariantCulture);

    /// <summary>A round's refusal as the client shows it (CFG:274-288, DIR:309-314).</summary>
    public static string RefusalCode(int code) => code.ToString("D4", CultureInfo.InvariantCulture);

    /// <summary>The <c>ac</c> codes (CFG:257-273): what the buttons the client shows send.</summary>
    public const int ActDiscard = 1;
    public const int ActEat = 2;
    public const int ActPass = 3;
    public const int ActDeclareWin = 4;
    public const int ActClaim = 5;
    public const int ActDraw = 6;
    public const int ActReturn = 7;
    public const int ActLeave = 8;
    public const int ActReady = 9;
    public const int ActHostStart = 10;
    public const int ActDealerDraw = 11;
    public const int ActSkipClaim = 13;
    public const int ActClaimWin = 14;
    public const int ActSkipClaimWin = 15;
    public const int ActSkipWin = 16;

    /// <summary><c>env</c> of the player's own line: the lobby mode the client asked for (BGS:584-591).</summary>
    public const int LobbyEnv = 1;

    /// <summary>A table's id on the wire: the service id and its number on six digits, like the other cc30 games'.</summary>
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

    /// <summary>"#" + the game number, as players see it.</summary>
    public static string GameNumber(long gn) => "#" + gn.ToString(CultureInfo.InvariantCulture);

    /// <summary>"phase:start:end" in the server's epoch milliseconds (GS:156-201).</summary>
    public static string Phase(int phase, long starts, long ends) => string.Create(CultureInfo.InvariantCulture, $"{phase}:{starts}:{ends}");

    /// <summary>
    /// Money the client multiplies by 100 on reading (<c>pi[3]</c>, <c>ps[3]</c>, <c>bln</c>, <c>ti[0]</c>; GW:178-187, DS:106-122): the
    /// coins in hundredths, written so that 100 × the number the client parses is the coins again — a tail of zeros and a 1 added where a
    /// plain decimal falls short in floating point.
    /// </summary>
    public static string Hundredths(long coins)
    {
        var text = Plain(coins);
        if (Read(text) == coins)
        {
            return text;
        }

        for (var zeros = 6; zeros >= 0; zeros--)
        {
            var nudged = text + new string('0', zeros) + "1";
            if (Read(nudged) == coins)
            {
                return nudged;
            }
        }

        return text;

        static string Plain(long coins)
        {
            var sign = coins < 0 ? "-" : string.Empty;
            var magnitude = Math.Abs(coins);
            var whole = magnitude / 100;
            var cents = magnitude % 100;
            return cents == 0
                ? sign + whole.ToString(CultureInfo.InvariantCulture)
                : sign + whole.ToString(CultureInfo.InvariantCulture) + "." + cents.ToString("D2", CultureInfo.InvariantCulture).TrimEnd('0');
        }

        static long Read(string hundredths) => (long)Math.Floor(100 * double.Parse(hundredths, NumberStyles.Float, CultureInfo.InvariantCulture));
    }

    /// <summary>Thousands, as <c>grn</c> carries a group's stake (DIR:544-565: × 1000 on reading).</summary>
    public static string Thousandths(long coins) =>
        (coins / 1000m).ToString(CultureInfo.InvariantCulture);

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

    /// <summary>The answer's command, under both names the client reads (GS:743-747; BGS:1170, 1178).</summary>
    public static void AddCommand(JsonObject json, string? commandId)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (commandId is not null)
        {
            json["cId"] = commandId;
            json["commandId"] = commandId;
        }
    }

    /// <summary><c>ep</c>: an array whose LAST element the client reads — its code, the command it answers, and words when given.</summary>
    public static JsonArray ErrorFrame(string code, string? commandId, string? message = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(code);
        var error = new JsonObject { ["code"] = code, ["commandId"] = commandId ?? string.Empty, ["cId"] = commandId ?? string.Empty };
        if (message is not null)
        {
            error["metaData"] = new JsonObject { ["msg"] = message };
        }

        return [error];
    }
}
