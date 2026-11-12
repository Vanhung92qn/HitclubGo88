using System.Collections.Frozen;

namespace Platform.GameHost.Games.BauCua.Live;

/// <summary>
/// What the Bầu Cua live page reads and sends on its game socket, spelled exactly as the client does (docs/HOP-DONG-BAU-CUA-LIVE.md §2–§4;
/// paths from <c>Client/assets/c5-baucua-livestream/_restored_scripts/</c>).
/// </summary>
internal static class BauCuaLiveWire
{
    /// <summary>The <c>gameId</c> of the page's socket URL and of its commands (r007/C5BCLConfig.ts:21, 69-71).</summary>
    public const string GameId = "bc_77784";

    /// <summary>The table the page names; the opening frame's <c>tableId</c> overwrites its own (r000/C5BCLDataManager.ts:175).</summary>
    public const string TableId = "77784";

    /// <summary>The chat room the page joins; the opening frame's <c>chatRoomId</c> overwrites its own (r000/C5BCLDataManager.ts:176).</summary>
    public const string ChatRoomId = "bau_cua_77784";

    // The page's commands (r006/C5BCLNetWorkHandler.ts:32-37).
    public const int Bet = 200;
    public const int Tip = 201;
    public const int BetHistory = 211;
    public const int TopTip = 216;

    // The frames it reads (r006/C5BCLNetWorkHandler.ts:55-65, 195-221: 1 and 110 are not read).
    public const int Error = 1;
    public const int Initial = 100;
    public const int RoundUpdate = 101;
    public const int Balance = 102;
    public const int BetAccepted = 103;
    public const int PlayerWinResult = 104;
    public const int BetHistoryFrame = 106;
    public const int TipRanking = 114;

    // The round's states (r000/C5BCLDataManager.ts:57-62). "waiting" (the super-win multipliers' scene) is never sent: the owner's BL1 = A.
    public const string Betting = "betting";
    public const string Locked = "locked";
    public const string ShowResults = "showResults";

    /// <summary>
    /// The page's gifts, the only amounts a tip may be: its gift popup's twelve items, each its <c>_value</c>
    /// (scenes/c5baucualive.scene:18840-19533; sent as they are, r001/C5BCLGiftPopup.ts:143-154, r005/C5BCLTipController.ts:46-48).
    /// </summary>
    public static readonly FrozenSet<long> Gifts = FrozenSet.ToFrozenSet<long>(
        [1_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 20_000_000]);

    /// <summary>
    /// An emotion as the page writes one in its chat: <c>"emo::N"</c>, N 1 to 24, shown as its emoji (r007/C5BCLHelper.ts:61-119;
    /// r001/C5BCLChatItemView.ts:144).
    /// </summary>
    public const string EmotionPrefix = "emo::";

    // The bet history's statuses (r002/C5BCLHistoryBetPopup.ts:120; anything else reads "Chờ Kết Quả").
    public const string Win = "WIN";
    public const string Lose = "LOSE";
    public const string Running = "RUNNING";
}
