using System.Globalization;
using System.Text.Json.Nodes;

namespace Platform.Protocol.Cc30;

/// <summary>
/// The LONG-key dialect of the cc30 socket, which three generation-B Ktek bundles speak, as measured: Xì Dách
/// <c>ktek_rng_7994</c> (gid 2422), Sicbo Dragon <c>ktek_rng_3998</c> (2407) and Baccarat <c>ktek_rng_3997</c> (2420).
/// <para>
/// 🔴 3997 was written down twice as speaking the SHORT names "as the Sunwin build does", and does not (ticket 43,
/// docs/cong/go88/HOP-DONG-BACCARAT-3997.md §2, KHAO-SAT-KTEK.md §4). Its key map is EMPTY:
/// scripts/T346/gameState3997.js:63 → T129/GameStateBacarat.js:78 → T181/BTGameState.js, whose
/// <c>defineKeyMapping()</c> returns <c>{}</c> (:359-362), so <c>getKeyMapping</c> (:344-346) gives back the base names of
/// T182/BTKeyMapping.js — the long ones. The short <c>ep</c> / <c>mst</c> / <c>lg</c> come only from
/// T181/BTGameStateTable.js:84-92, which 3997 does not inherit and Sunwin's 3971 does (GameState3971.ts:11).
/// </para>
/// 🔴 Still on the SHORT names of <see cref="Cc30Wire"/>, each through its own key map: Sicbo Super 3932
/// (scripts/T418/BTGameState3932.js:45 → T419/BTKeyMapping3932.js) and Rồng Hổ 3919 (scripts/T366/gameState3919.js:82-84 →
/// T374/BTKeyMapping3919.js:11-44). Those two reuse the crowded-table BOOKKEEPING of this layer, never its names.
/// One socket, one envelope
/// (<see cref="Cc30Envelope"/>): only the event names and the shape of what rides in <c>da.da</c> differ.
/// <para>
/// Client sources are cited from <c>Client/hitclub/assets/</c>: KNS = scripts/T205/ktNetworkGameState.js (the framework, 7994's),
/// GS = scripts/T412/gameState3998.js (Sicbo Dragon's). A game that needs a name no table game shares keeps it in its own wire
/// class; what every crowded Ktek table needs is here, so two games never spell one frame two ways.
/// </para>
/// 🔴 Three shapes, not one (GS:346-381, 762-800, 832-867, 1091-1108):
/// <list type="bullet">
/// <item><c>state-updated</c> is NESTED: the body is <c>data[key].data</c>, and <c>da.ch</c> says whose — "presence" the room's
/// or the table's, "private" the player's own.</item>
/// <item><c>client-join-game-result</c>, <c>client-join-table-result</c> and <c>multi-state-pushed</c> are FLAT:
/// <c>data[key]</c> straight, no second <c>data</c>.</item>
/// <item>A seated player's own frame names its table by <c>tbId</c> in <c>multi-state-pushed</c> (GS:837-838) but by
/// <c>extendData.tableId</c> in a join of the game (GS:350-352). Both must be written.</item>
/// </list>
/// </summary>
public static class KtekTableWire
{
    // Requests. JoinGame, Bet, LeaveTable, LatestState, SendChat and ReadChat are the framework's: Cc30Wire spells them the
    // same, and these games send them under the same names (GS:334-344, 925-954, 1333-1343).
    public const string JoinGame = Cc30Wire.JoinGame;
    public const string LatestState = Cc30Wire.LatestState;
    public const string Bet = Cc30Wire.Bet;
    public const string LeaveTable = Cc30Wire.LeaveTable;
    public const string SendChat = Cc30Wire.SendChat;
    public const string ReadChat = Cc30Wire.ReadChat;

    /// <summary>Joining a named table, the only join the lobby's rows send (GS:976-990, KNS:700-731).</summary>
    public const string JoinTableWithId = "client-join-table-with-id-request";

    /// <summary>Joining by room and table group (GS:957-974). No generation-B bundle fires it: its lobby rows send the id.</summary>
    public const string JoinTableByGroup = "client-join-table-request";

    /// <summary>"Vào nhanh": any table with room (GS:1137-1152).</summary>
    public const string QuickJoinTable = "client-quick-join-table-request";

    /// <summary>A password table's join; and <see cref="CreateTable"/> makes one (GS:1117-1134). Dead in Sicbo Dragon's scene.</summary>
    public const string JoinTableWithPassword = "client-join-table-with-password-request";

    public const string CreateTable = "client-create-table-request";

    // Messages.
    public const string JoinGameResult = "client-join-game-result";

    /// <summary>The login is barred (GS:382-387): the client leaves the game.</summary>
    public const string JoinGameDenied = "join-game-denied";

    public const string JoinTableResult = "client-join-table-result";
    public const string LeaveTableResult = "client-leave-table-result";
    public const string LeaveGameResult = "client-leave-game-result";

    /// <summary>A state pushed on a channel, NESTED (GS:418-427, 537-559, 762-800).</summary>
    public const string StateUpdated = "state-updated";

    /// <summary>A command's own answer where a game sends one (KNS:391-420): the frame, with the command named.</summary>
    public const string CommandAnswer = "state-update";

    /// <summary>Everything at once, answering a <c>glt</c>, FLAT (GS:832-867).</summary>
    public const string MultiState = "multi-state-pushed";

    public const string Error = "error-pushed";
    public const string ChatMessage = "chat-message";
    public const string ChatHistory = "chat-history";

    /// <summary>The chat history is too old to show (GS:1455-1470).</summary>
    public const string ChatOutdated = "chat-outdate";

    /// <summary>A line of the house, told on its own event "1" (GS:1472-1486).</summary>
    public const string SystemChat = "1";

    // What a state is, stateType (KNS:1074-1101).
    public const string TableState = "table";
    public const string PlayerState = "player";

    /// <summary>The room's channel: the lobby's table list goes here (GS:417, 433).</summary>
    public static string RoomChannel(string serviceId)
    {
        ArgumentException.ThrowIfNullOrEmpty(serviceId);
        return Cc30Wire.Presence + "-" + serviceId;
    }

    /// <summary>The game's notify channel, subscribed beside the table's (GS:461-463).</summary>
    public static string NotifyChannel(string serviceId)
    {
        ArgumentException.ThrowIfNullOrEmpty(serviceId);
        return RoomChannel(serviceId) + "-notify";
    }

    /// <summary>A table's channel (GS:460, KNS:1416-1420): where its state and its chat go.</summary>
    public static string TableChannel(string tableId)
    {
        ArgumentException.ThrowIfNullOrEmpty(tableId);
        return Cc30Wire.Presence + "-" + tableId;
    }

    /// <summary>
    /// A table's id on the wire: the service id, "T", its number on six digits — as Xì Dách 7994's are. The id shares ONE key
    /// space with the player's user id and the service id in a join's answer (KNS:1311-1316, GS:350-352), so the letter keeps it
    /// apart from every user id, all digits.
    /// </summary>
    public static string TableId(string serviceId, long table)
    {
        ArgumentException.ThrowIfNullOrEmpty(serviceId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(table);
        return serviceId + TablePrefix + table.ToString("D6", CultureInfo.InvariantCulture);
    }

    private const string TablePrefix = "T";

    /// <summary>The table a wire id names; false for one this server never gave.</summary>
    public static bool TryParseTableId(string serviceId, string? wire, out long table)
    {
        ArgumentException.ThrowIfNullOrEmpty(serviceId);
        table = 0;
        var head = serviceId.Length + TablePrefix.Length;
        return wire is not null
               && wire.Length >= head + 6
               && wire.Length <= head + 18
               && wire.StartsWith(serviceId + TablePrefix, StringComparison.Ordinal)
               && wire.AsSpan(head).IndexOfAnyExceptInRange('0', '9') < 0
               && long.TryParse(wire.AsSpan(head), NumberStyles.None, CultureInfo.InvariantCulture, out table)
               && table > 0
               && TableId(serviceId, table) == wire;
    }
}

/// <summary>
/// The frames a crowded Ktek table WITHOUT a table lobby writes (<see cref="KtekTableWire"/>): the join, the catch-up, the pushed
/// state, the leave, the error. What rides inside a table's or a player's frame is the game's own — these put it where the client looks.
/// 🔴 No table lobby: the client's <c>isLobbyMode()</c> is false (GS:1026-1029) and its scene's room view is drawn at opacity 0, so
/// nothing a server sends brings a list of tables on screen. In is the table at once, out is out of the game.
/// </summary>
public static class KtekTableFrames
{
    /// <summary>A name or an avatar inside a packed field: the separators replaced by a space, so no field shifts after it.</summary>
    public static string Clean(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : string.Create(text.Length, text, static (span, value) =>
        {
            for (var index = 0; index < value.Length; index++)
            {
                span[index] = value[index] is ':' or ',' or ';' or '|' ? ' ' : value[index];
            }
        });

    /// <summary>The command a frame answers, where it answers one; a pushed frame names none.</summary>
    public static void AddCommand(JsonObject json, string? commandId)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (commandId is not null)
        {
            json["commandId"] = commandId;
        }
    }

    /// <summary>
    /// <c>state-updated</c>, NESTED (GS:418-427, 537-559, 762-800): the body under <paramref name="key"/> and a second
    /// <c>data</c>. <paramref name="key"/> is the table's id on its channel, the service id on the room's and on the player's
    /// own. The envelope's <c>da.ch</c> says which (<see cref="Cc30Envelope.ChannelType"/>).
    /// </summary>
    public static JsonObject Pushed(string key, JsonObject body)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(body);
        return new JsonObject { [key] = new JsonObject { ["data"] = body } };
    }

    /// <summary>
    /// <c>client-join-game-result</c>, FLAT, the player AT the table (GS:346-367): <c>extendData.tableId</c> names it, its frame is
    /// under that id and the player's own under its user id — either missing sends the client to panic — and <c>extendData.mdu</c> is
    /// the player as the game shows it. 🔴 An answer without <c>extendData.tableId</c> takes the client to its room view, which is
    /// never on screen: the player stands before an empty background.
    /// </summary>
    public static JsonObject JoinGameResult(
        string userId,
        string displayName,
        string avatar,
        long money,
        string tableId,
        JsonObject table,
        JsonObject player,
        string? commandId)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);
        ArgumentException.ThrowIfNullOrEmpty(tableId);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(player);
        var json = new JsonObject
        {
            ["extendData"] = new JsonObject
            {
                ["mdu"] = new JsonObject { ["av"] = Clean(avatar), ["dn"] = Clean(displayName), ["eui"] = userId, ["mn"] = money },
                ["tableId"] = tableId,
            },
            [tableId] = table,
            [userId] = player,
        };
        AddCommand(json, commandId);
        return json;
    }

    /// <summary>
    /// <c>multi-state-pushed</c> answering a <c>glt</c>, FLAT (GS:832-867): the player's own frame under its user id — 🔴 its
    /// <c>tbId</c> names the table frame beside it, NOT <c>tableId</c>; without it the client leaves the table for its room view —
    /// and the table's.
    /// </summary>
    public static JsonObject MultiState(string userId, string tableId, JsonObject table, JsonObject player, string? commandId)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);
        ArgumentException.ThrowIfNullOrEmpty(tableId);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(player);
        player["tbId"] = tableId;
        var json = new JsonObject { [userId] = player, [tableId] = table };
        AddCommand(json, commandId);
        return json;
    }

    /// <summary>
    /// <c>client-leave-game-result</c>, answering a <c>client-leave-table-request</c>: the client goes to the portal's lobby
    /// (GS:1067-1071). 🔴 Not <c>client-leave-table-result</c>, which this client also takes: it joins the game again on it
    /// (GS:1061-1066) and would sit down at the table it has just left.
    /// </summary>
    public static JsonObject LeaveGameResult(string serviceId, string? commandId)
    {
        ArgumentException.ThrowIfNullOrEmpty(serviceId);
        var json = new JsonObject { ["serviceId"] = serviceId };
        AddCommand(json, commandId);
        return json;
    }

    /// <summary>
    /// <c>error-pushed</c> (GS:742-761, KNS:402-413): an array whose LAST element the client reads — its code and the command
    /// it answers. The client splits <c>commandId</c> on ";", so one error may answer several commands.
    /// </summary>
    public static JsonArray Error(string code, string? commandId)
    {
        ArgumentException.ThrowIfNullOrEmpty(code);
        return [new JsonObject { ["code"] = code, ["commandId"] = commandId ?? string.Empty }];
    }
}
