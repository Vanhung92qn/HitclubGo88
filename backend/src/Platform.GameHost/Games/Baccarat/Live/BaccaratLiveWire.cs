using System.Collections.Frozen;

namespace Platform.GameHost.Games.Baccarat.Live;

/// <summary>
/// Baccarat Live's words on the C5 game socket, each exactly as the page reads or sends it (docs/HOP-DONG-BACCARAT-LIVE.md; paths from
/// <c>Client/assets/c5_baccaratlivestream/_restored_scripts/</c>).
/// </summary>
internal static class BaccaratLiveWire
{
    /// <summary>The page's <c>gameId</c> on its socket's URL and in its commands (r001/C5BCRL_Define.ts:94, 182-184).</summary>
    public const string GameId = "bacca_77778";

    /// <summary>The table (r001/C5BCRL_Define.ts:98).</summary>
    public const string TableId = "77778";

    /// <summary>
    /// The chat room the page opens once 100 names it (<c>chatRoomId</c> overrides <c>ROOM_ID</c>, r000/C5_BaccaratLiveController.ts:537;
    /// its own default "baccarat_77778", r001/C5BCRL_Define.ts:106).
    /// </summary>
    public const string ChatRoomId = "baccarat_77778";

    /// <summary>
    /// A round's id is the table and a number, <c>"77778-&lt;n&gt;"</c>: the page splits it on <c>-</c> and compares the second parts
    /// (r000/C5_BaccaratLiveController.ts:600-602) — ours carry the Dealer's round number.
    /// </summary>
    public const string RoundIdPrefix = TableId + "-";

    // The page's commands (r001/C5BCRL_Define.ts:22-27; r000/C5_BaccaratLiveWebSocketHandler.ts:59-123).
    public const int Bet = 200;
    public const int Tip = 201;
    public const int BetHistory = 211;
    public const int TopTip = 216;
    public const int JackpotHistory = 219;
    public const int JackpotDetail = 220;

    // The frames it reads (r000/C5_BaccaratLiveWebSocketHandler.ts:16-57: 102 and 107–113, 115 are not read).
    public const int Initial = 100;
    public const int RoundUpdate = 101;
    public const int BetAccepted = 103;
    public const int Finish = 104;
    public const int BetHistoryFrame = 106;
    public const int TipRanking = 114;
    public const int JackpotHistoryFrame = 117;
    public const int JackpotDetailFrame = 118;
    public const int Refused = 406;

    /// <summary>The pops a 117 page holds: the popup shows four (r004/C5BCRL_JackpotView.ts:46, <c>maxItemOverview</c>).</summary>
    public const int JackpotHistoryPage = 4;

    /// <summary>The winners a 118 page holds: the popup shows seven (r004/C5BCRL_JackpotView.ts:69, <c>maxItemDetail</c>).</summary>
    public const int JackpotDetailPage = 7;

    // The round's states, as the upstream writes them (r000/C5_BaccaratLiveController.ts:587-616; the live capture of 2026-11-16).
    public const string Betting = "betting";
    public const string Locked = "locked";
    public const string ShowResults = "showResults";

    /// <summary>The tip popup's gifts (its <c>tipAmount</c>s in scenes/c5_baccarat_livestream.scene): a 201 of any other amount is no tip.</summary>
    public static readonly FrozenSet<long> Gifts = FrozenSet.ToFrozenSet<long>(
        [1_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 20_000_000]);

    // A bet history line's status: anything but "LOSE" reads as a win (r000/C5_BaccaratLiveController.ts:746).
    public const string Win = "WIN";
    public const string Lose = "LOSE";
}
