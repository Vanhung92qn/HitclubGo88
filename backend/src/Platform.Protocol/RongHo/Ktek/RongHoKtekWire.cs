using Platform.Protocol.Cc30;

namespace Platform.Protocol.RongHo.Ktek;

/// <summary>
/// The names the <c>ktek_rng_3919</c> bundle speaks, each as the client spells it. 🔴 The SHORT cc30 set
/// (<see cref="Cc30Wire"/>), not the long-key set of the other Ktek tables (<see cref="KtekTableWire"/>):
/// scripts/T374/BTKeyMapping3919.js lists the long names, and scripts/T373/BTGameStateTable3919.js:131-139
/// <c>defineKeyMapping</c> maps the four that differ back — ERROR_PUSHED to "ep", MULTI_STATE_PUSHED to "mst",
/// CLIENT_LEAVE_GAME_RESULT to "lg", PLAYER_FINISH_EVENT to "pfe". The rest are already short, so the whole set matches the
/// framework's character for character and this game brings no name of its own
/// (docs/cong/go88/HOP-DONG-RONG-HO-3919.md §3.1). Cited from Client/hitclub/assets/: CFG =
/// subgames/ktek_rng_3919/scripts/T365/Config3919.js, GD = scripts/T367/GameDefine3919.js, GST = scripts/T366/gameState3919.js,
/// BGS = scripts/T373/BTGameState3919.js, BGT = scripts/T373/BTGameStateTable3919.js.
/// </summary>
public static class RongHoKtekWire
{
    /// <summary>The service id every request names and every message carries as <c>sid</c> (CFG:21 <c>gameID</c>).</summary>
    public const string ServiceId = "3919";

    /// <summary>What the REST history calls the game, and the lobby its tile (PopupHistory3919.js:111).</summary>
    public const string HistoryGameKey = "ktrng_" + ServiceId;

    // The framework's names, under the names this game's code uses.
    public const string WalletServiceId = Cc30Wire.WalletServiceId;
    public const string ChatServiceId = Cc30Wire.ChatServiceId;
    public const string ChatIdSeparator = Cc30Wire.ChatIdSeparator;
    public const string EmotionPrefix = Cc30Wire.EmotionPrefix;
    public const string Private = Cc30Wire.Private;
    public const string Presence = Cc30Wire.Presence;
    public const string JoinGame = Cc30Wire.JoinGame;
    public const string Bet = Cc30Wire.Bet;
    public const string LeaveTable = Cc30Wire.LeaveTable;
    public const string LatestState = Cc30Wire.LatestState;
    public const string SendChat = Cc30Wire.SendChat;
    public const string ReadChat = Cc30Wire.ReadChat;
    public const string StateRequest = Cc30Wire.StateRequest;
    public const string ExtendToken = Cc30Wire.ExtendToken;
    public const string UpdateToken = Cc30Wire.UpdateToken;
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

    /// <summary>The one table of this game, as its own id (BGT:156-157 opens presence-&lt;tableId&gt;).</summary>
    public const string TableId = ServiceId + "-1";

    /// <summary>
    /// 🔴 No room channel: the game has no jackpot, so presence-3919 is never opened (BGS:546-549 opens it only for a
    /// jackpot game, and the lobby tile's <c>jackPotType</c> is empty). The game's notices ride this one (BGT:164-165).
    /// </summary>
    public static string NotifyChannel { get; } = Presence + "-" + ServiceId + "-notify";

    /// <summary>
    /// 🔴 The chat channel carries the LANGUAGE: GST:145-148 <c>isSupportFilterChatByLanguage()</c> returns true, so this
    /// bundle's chat rides presence-&lt;tableId&gt;-vi and its lines name "&lt;tableId&gt;-vi" as groupId (BGS:1886-1912 — vi
    /// stays "vi", en and th become "enth"). Sicbo 3979 and Baccarat 3971 have no suffix: a line sent without it reaches
    /// nobody, and no error says so.
    /// </summary>
    public const string ChatLanguage = "vi";

    /// <summary>The table's own channel: everything about the round.</summary>
    public static string TableChannel(string tableId)
    {
        ArgumentException.ThrowIfNullOrEmpty(tableId);
        return Presence + "-" + tableId;
    }

    /// <summary>The table's CHAT channel: the table's own, with the language after it.</summary>
    public static string ChatChannel(string tableId) => TableChannel(tableId) + "-" + ChatLanguage;

    /// <summary>The group every chat line of the table names (BGS:1903-1918).</summary>
    public static string ChatGroup(string tableId)
    {
        ArgumentException.ThrowIfNullOrEmpty(tableId);
        return tableId + "-" + ChatLanguage;
    }

    /// <summary>A channel as the client opens it: /p-&lt;channel's tail&gt;.</summary>
    public static string NamespaceOf(string channel) => Cc30Wire.NamespaceOf(channel);

    /// <summary>Its table's namespace as the client opens it.</summary>
    public static readonly string TableNamespace = Cc30Wire.NamespaceOf(Presence + "-" + TableId);

    // Error codes.
    public const string BettingActionFailed = Cc30Wire.BettingActionFailed;
    public const string ServerMaintain = Cc30Wire.ServerMaintain;
    public const string KickedPanic = Cc30Wire.KickedPanic;
    public const string LoginGone = Cc30Wire.LoginGone;

    // Chat (CFG:352-357).

    /// <summary>🔴 Fourteen, not the thirty of the Sunwin bundles (CFG:355 TOTAL_SMILEY).</summary>
    public const int TotalEmotions = 14;

    /// <summary>CFG:356 LIMIT_CHAT_HISTORY.</summary>
    public const int ChatHistoryKept = 40;

    /// <summary>CFG:354 CHAT_DELAY_IN_SECONDS: the client waits this long between its own lines; the table holds writers to it too.</summary>
    public static readonly TimeSpan ChatEvery = TimeSpan.FromSeconds(3);

    /// <summary>CFG:353 MIN_CHAT: under this the client will not even send a line.</summary>
    public const long ChatLeastBalance = 20_000;

    // The board.

    /// <summary>CFG:26 MAX_SEAT: the seats the table draws. Seat 1 is the reader's own (GW:260-271).</summary>
    public const int SeatCount = 5;

    /// <summary>GD:44 MAX_RESULT_HISTORY: the results the road keeps, newest first (GW:703-714).</summary>
    public const int ResultHistoryKept = 12;

    // GD:6-11 STATES. SQUEEZE_SHOW_RESULT 100 is the client's own: the server never sends it.
    public const int PhaseStart = 0;
    public const int PhaseBetting = 1;
    public const int PhaseLocked = 2;
    public const int PhaseResult = 3;

    // GD:13-17 RESULT_TYPE.
    public const int Dragon = 1;
    public const int Tiger = 2;
    public const int Tie = 3;

    // GD:39-43 WIN_TYPE: what the third field of pbr and pwr says.
    public const int Lose = 0;
    public const int Win = 1;
    public const int Refund = 2;
}
