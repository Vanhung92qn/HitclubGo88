using System.Collections.Frozen;

namespace Platform.GameHost.Games.Sicbo.Live;

/// <summary>
/// What the Sicbo live page reads and sends on its game socket, spelled exactly as the client does (docs/HOP-DONG-SICBO-LIVE.md §2–§4;
/// paths from <c>Client/assets/c5-sicbo-livestream/_restored_scripts/</c>).
/// </summary>
internal static class SicboLiveWire
{
    /// <summary>The <c>gameId</c> of the page's socket URL and of its commands (r000/C5SBL_Define.ts:142, 220-222).</summary>
    public const string GameId = "sb_77783";

    /// <summary>The table the page names (r000/C5SBL_Define.ts:146).</summary>
    public const string TableId = "77783";

    /// <summary>The chat room the page joins; the opening frame's <c>chatRoomId</c> overwrites its own (r000/C5SBL_Define.ts:154, r000/C5SBL_GameController.ts:477).</summary>
    public const string ChatRoomId = "sicbo_77783";

    // The page's commands (r000/C5SBL_Define.ts:22-25; r000/C5SBL_WebSocketHandler.ts:50-93).
    public const int Bet = 200;
    public const int Tip = 201;
    public const int TopTip = 216;
    public const int BetHistory = 218;

    // The frames it reads (r000/C5SBL_WebSocketHandler.ts:16-48): 102, 105, 107–113, 115, 117 are not read.
    public const int Subscribe = 100;
    public const int RoundUpdate = 101;
    public const int BetResponse = 103;
    public const int Finish = 104;
    public const int TipRanking = 114;
    public const int BetHistoryFrame = 116;
    public const int Error = 406;

    // The round's states the page reads (r000/C5SBL_GameController.ts:534-556; r000/C5SBL_Define.ts:117-125). "waiting" — the scene of the
    // super-win multipliers, with its sound — is never sent: the owner's Q1 = A (docs/THIET-KE-SICBO-LIVE.md §4.1).
    public const string Betting = "betting";
    public const string Locked = "locked";
    public const string Starting = "starting";

    /// <summary>The only bet history the page draws (r000/C5SBL_GameController.ts:626).</summary>
    public const string Concluded = "CONCLUDED";

    /// <summary>A refunded round in the bet history: the page leaves it out, as it leaves out anything not concluded.</summary>
    public const string Refunded = "REFUNDED";

    /// <summary>
    /// The page's gifts, the only amounts a tip may be: its tip popup's twelve items, each its <c>tipAmount</c>
    /// (data/scene/c5-sicbo-livestream.scene; sent as they are, r005/C5SBL_TipItemView.ts, r000/C5SBL_WebSocketHandler.ts:59-67).
    /// </summary>
    public static readonly FrozenSet<long> Gifts = FrozenSet.ToFrozenSet<long>(
        [1_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 20_000_000]);

    /// <summary>
    /// The name the page takes for a ticket that is dead (r000/C5SBL_WebSocketHandler.ts:18): a player called exactly so would be shown it
    /// in the opening frame's <c>user</c> and the page would ask for a new ticket again and again.
    /// </summary>
    public const string Anonymous = "Anonymous";
}
