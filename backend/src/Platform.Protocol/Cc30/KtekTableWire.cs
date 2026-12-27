using System.Globalization;
using System.Text.Json.Nodes;

namespace Platform.Protocol.Cc30;

/// <summary>
/// The LONG-key dialect of the cc30 socket, which two generation-B Ktek bundles speak and only two, as measured: Xì Dách
/// <c>ktek_rng_7994</c> (gid 2422) and Sicbo Dragon <c>ktek_rng_3998</c> (2407). 🔴 The other Ktek table bundles speak the SHORT
/// names of <see cref="Cc30Wire"/> (<c>nlr</c>, <c>tsu</c>, <c>ep</c>…), each through its own key map: Baccarat 3997
/// (scripts/T346/gameState3997.js:63 → T129/GameStateBacarat.js:78 → T181/BTGameState), Sicbo Super 3932
/// (scripts/T418/BTGameState3932.js:45 → T419/BTKeyMapping3932.js) and Rồng Hổ 3919 (scripts/T366/gameState3919.js:82-84 →
/// T374/BTKeyMapping3919.js:11-44). Those games reuse the crowded-table BOOKKEEPING of this layer, never its names.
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
/// One listed table of a Ktek lobby, as a row of <c>tlc</c> (public) or <c>tl</c> (password) spells it:
/// "&lt;id&gt;:&lt;stake&gt;:&lt;most&gt;:&lt;seats&gt;:&lt;seated&gt;" (Director3998.js:1054-1091 parses exactly these five).
/// </summary>
/// <param name="TableId">Its wire id (<see cref="KtekTableWire.TableId"/>).</param>
/// <param name="Stake">The least a bet of the table takes, whole coins — the row's "Mức cược".</param>
/// <param name="Most">The most one player may hold on the table, whole coins.</param>
/// <param name="Seats">How many the table seats.</param>
/// <param name="Seated">How many sit there now — the real players and the guests the table shows.</param>
public sealed record KtekListedTable(string TableId, long Stake, long Most, int Seats, int Seated);

/// <summary>
/// The frames every crowded Ktek table writes (<see cref="KtekTableWire"/>): the lobby's list, the three joins, the pushed
/// state, the error. What rides inside a table's or a player's frame is the game's own — these put it where the client looks.
/// </summary>
public static class KtekTableFrames
{
    /// <summary>A word that would break a packed field: its separators are the client's split characters.</summary>
    public static bool HasSeparator(string? text) => text is not null && text.AsSpan().IndexOfAny(":,;|") >= 0;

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
    /// The lobby's list, one row a table (Director3998.js:1054-1091, KNS's <c>tl</c>): the public tables go under <c>tlc</c>,
    /// the password ones under <c>tl</c> — this server opens no password table, so <c>tl</c> stays out.
    /// </summary>
    public static string TableList(IReadOnlyList<KtekListedTable> tables)
    {
        ArgumentNullException.ThrowIfNull(tables);
        return string.Join(',', tables.Select(table =>
        {
            if (HasSeparator(table.TableId))
            {
                throw new InvalidOperationException($"A table's id \"{table.TableId}\" is a plain word.");
            }

            return string.Create(CultureInfo.InvariantCulture, $"{table.TableId}:{table.Stake}:{table.Most}:{table.Seats}:{table.Seated}");
        }));
    }

    /// <summary>The room under the service id: its public tables. A room with no row is a list of no rows, never a missing key.</summary>
    public static JsonObject Room(IReadOnlyList<KtekListedTable> tables) => new() { ["tlc"] = TableList(tables) };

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
    /// <c>client-join-game-result</c>, FLAT (GS:346-381): <c>extendData.mdu</c> — the player as the lobby shows it, without
    /// which the client goes to panic — and the room under the service id. A player already seated goes straight back:
    /// <c>extendData.tableId</c>, the table frame under that id, the player's own under its user id.
    /// </summary>
    public static JsonObject JoinGameResult(
        string serviceId,
        IReadOnlyList<KtekListedTable> tables,
        string userId,
        string displayName,
        string avatar,
        long money,
        (string TableId, JsonObject Table, JsonObject Player)? seated,
        string? commandId)
    {
        ArgumentException.ThrowIfNullOrEmpty(serviceId);
        ArgumentException.ThrowIfNullOrEmpty(userId);
        var extend = new JsonObject
        {
            ["mdu"] = new JsonObject { ["av"] = Clean(avatar), ["dn"] = Clean(displayName), ["eui"] = userId, ["mn"] = money },
        };
        var json = new JsonObject { ["extendData"] = extend, [serviceId] = Room(tables) };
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
    /// <c>client-join-table-result</c>, FLAT (GS:1091-1108): <c>groupId</c> names the table, whose frame is under that id and
    /// whose player frame is under the user's id. A frame missing either sends the client to panic.
    /// </summary>
    public static JsonObject JoinTableResult(string userId, string tableId, JsonObject table, JsonObject player, string? commandId)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);
        ArgumentException.ThrowIfNullOrEmpty(tableId);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(player);
        var json = new JsonObject { ["groupId"] = tableId, [tableId] = table, [userId] = player };
        AddCommand(json, commandId);
        return json;
    }

    /// <summary>
    /// <c>multi-state-pushed</c> answering a <c>glt</c>, FLAT (GS:832-867): seated, the player's own frame under its user id —
    /// 🔴 its <c>tbId</c> names the table frame beside it, NOT <c>tableId</c> — and the table's beside it; in the lobby, the
    /// room under the service id.
    /// </summary>
    public static JsonObject MultiState(
        string serviceId,
        string userId,
        IReadOnlyList<KtekListedTable> tables,
        (string TableId, JsonObject Table, JsonObject Player)? seated,
        string? commandId)
    {
        ArgumentException.ThrowIfNullOrEmpty(serviceId);
        ArgumentException.ThrowIfNullOrEmpty(userId);
        JsonObject json;
        if (seated is { } at)
        {
            at.Player["tbId"] = at.TableId;
            json = new JsonObject { [userId] = at.Player, [at.TableId] = at.Table };
        }
        else
        {
            json = new JsonObject { [serviceId] = Room(tables) };
        }

        AddCommand(json, commandId);
        return json;
    }

    /// <summary>
    /// <c>client-leave-table-result</c>: its data must not be empty — the client then goes to the lobby and asks for it by a
    /// join of the game (KNS:835-868).
    /// </summary>
    public static JsonObject LeaveTableResult(string serviceId, string? commandId)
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
