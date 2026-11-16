using System.Collections.Frozen;
using Platform.Infrastructure.Games.RongHo.Live;

namespace Platform.GameHost.Games.RongHo.Live;

/// <summary>
/// What the Rồng Hổ live page reads and sends on its game socket, spelled exactly as the client does (docs/HOP-DONG-RONG-HO-LIVE.md §2–§4;
/// paths from <c>Client/assets/c5-rongho-livestream/_restored_scripts/</c>).
/// </summary>
internal static class RongHoLiveWire
{
    /// <summary>The <c>gameId</c> of the page's socket URL and of its commands (r002/C5_RHLDefine.ts:113, 209-211).</summary>
    public const string GameId = "dt_314";

    /// <summary>The table the page names (r002/C5_RHLDefine.ts:115); the upstream's frames carry it too (HOP-DONG §11).</summary>
    public const string TableId = "314";

    /// <summary>The page's chat room: the one its CONFIG names (one constant for both).</summary>
    public const string ChatRoomId = RongHoLiveConfig.ChatRoomId;

    // The page's commands (r000/C5_RHLBetController.ts:39-86, r000/C5_RHLGiftPopupViewController.ts:130-139,
    // r000/C5_RHLHistoryBetViewController.ts:158-163, r000/C5_RHLRankViewController.ts:143-150).
    public const int Bet = 200;
    public const int Tip = 201;
    public const int BetHistory = 211;
    public const int TopTip = 216;

    // The frames (r002/C5_RHLDefine.ts:15-49; read at r000/C5_RHLViewController.ts:577-710).
    public const int Error = 1;
    public const int Initial = 100;
    public const int RoundUpdate = 101;
    public const int BetAccepted = 103;
    public const int RoundResult = 104;
    public const int BetHistoryFrame = 106;
    public const int TipAccepted = 108;
    public const int TipRanking = 114;
    public const int BetInsufficientBalance = 406;
    public const int TipTransactionFailed = 412;
    public const int TipInsufficientBalance = 413;
    public const int NoMessageReceived = 417;

    // The round's states the page reads (r002/C5_RHLDefine.ts:74-84; r000/C5_RHLViewController.ts:725-746), in the upstream's order
    // (HOP-DONG §4): "newshoe", "idle", "hold" and "none" are never sent — the round mirror does not know when the Dealer changes shoe.
    public const string Starting = "starting";
    public const string Betting = "betting";
    public const string Locked = "locked";
    public const string Waiting = "waiting";
    public const string Result = "result";

    /// <summary>
    /// The page's gifts, the only amounts a tip may be: its gift popup's twelve items, each its <c>_value</c>
    /// (Scenes/c5_rongholive.scene:17907-18281; sent as they are, r000/C5_RHLGiftPopupViewController.ts:121-139).
    /// </summary>
    public static readonly FrozenSet<long> Gifts = FrozenSet.ToFrozenSet<long>(
        [1_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 20_000_000]);

    /// <summary>
    /// An emotion as the page writes one in its chat: <c>"emo::N"</c>, N 1 to 24, shown as its emoji (r001/StringHelper.ts:43-101;
    /// r000/C5_RHLChatItemViewController.ts:136).
    /// </summary>
    public const string EmotionPrefix = "emo::";

    // The bet history's statuses: the page reads none (r000/C5_RHLHistoryBetItemViewController.ts:86-111); said as the 323 page reads them.
    public const string Win = "WIN";
    public const string Lose = "LOSE";
    public const string Refund = "REFUND";
}
