using System.Text.Json.Nodes;

namespace Platform.Protocol.Cc30;

/// <summary>
/// The cc30 framework's names on the wire — the client side is cc-common's, the same for every cc30 bundle (Sicbo 3979,
/// Baccarat 3971…; docs/HOP-DONG-SICBO.md §4–5, docs/HOP-DONG-BACCARAT.md §4–5), each as the client spells it. What is one
/// game's (its service id, its room's channel) is that game's.
/// </summary>
public static class Cc30Wire
{
    /// <summary>The service of the wallet's state (live capture): <c>client-state-request</c> names it.</summary>
    public const string WalletServiceId = "wallet-service-id";

    /// <summary>The service of the chat (BTGameState.ts:1428-1453); the game is its <c>chatServiceId</c>.</summary>
    public const string ChatServiceId = "chat-service";

    /// <summary>
    /// Between a chat line's writer and its text, "&lt;id&gt;:::&lt;text&gt;": the client writes its own id before every line
    /// it sends (ChatPopup3979.ts:418-425), and splits a line it is told at the first one (GameWriter3979.ts:429-450).
    /// </summary>
    public const string ChatIdSeparator = ":::";

    /// <summary>An emotion's text: "Emotion_" and its number, 1 to <see cref="TotalEmotions"/> (ChatPopup3979.ts:446-451, 375-416).</summary>
    public const string EmotionPrefix = "Emotion_";

    /// <summary>The client's emotions (Config3979.ts and Config3971.ts TOTAL_SMILEY).</summary>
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

/// <summary>The cc30 framework's messages that are no game's own: the error, the wallet.</summary>
public static class Cc30Frames
{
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
}
