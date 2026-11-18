using System.Collections.Frozen;

namespace Platform.GameHost.Games.Roulette.Live;

/// <summary>
/// What the Roulette C5 page reads and sends on its game socket, spelled exactly as the client does (docs/HOP-DONG-ROULETTE-C5.md §2–§4;
/// paths from <c>Client/assets/c5-roullet/_restored_scripts/</c>).
/// </summary>
internal static class RouletteLiveWire
{
    /// <summary>
    /// The <c>gameId</c> of the page's socket URL and of every command it sends (r007/C5RoulletConfig.ts:21, 69-71; r006/
    /// C5RoulletNetWorkHandler.ts:138, 149, 158, 175) — the long form, unlike every other C5 table.
    /// </summary>
    public const string GameId = "lctp_roulette_77886";

    /// <summary>The table the page names; the opening frame's <c>tableId</c> overwrites its own (r000/C5RoulletDataManager.ts:223).</summary>
    public const string TableId = "77886";

    /// <summary>The chat room the page joins; the opening frame's <c>chatRoomId</c> overwrites its own (r000/C5RoulletDataManager.ts:224).</summary>
    public const string ChatRoomId = "roulette_77886";

    // The page's commands (r006/C5RoulletNetWorkHandler.ts:33-36).
    public const int Bet = 200;
    public const int Tip = 201;
    public const int BetHistory = 211;
    public const int TopTip = 216;

    // The frames it reads (r006/C5RoulletNetWorkHandler.ts:56-65, 196-224: 1, 110 and 109 are not read).
    public const int Error = 1;
    public const int Initial = 100;
    public const int RoundUpdate = 101;
    public const int Balance = 102;
    public const int BetAccepted = 103;
    public const int PlayerWinResult = 104;
    public const int BetHistoryFrame = 106;
    public const int TipRanking = 114;
    public const int Notice = 407;

    // The round's states (r000/C5RoulletDataManager.ts:70-79).
    public const string Betting = "betting";
    public const string Locked = "locked";

    /// <summary>The Dealer has locked and lit the lucky numbers: the page draws their "X…" and plays "Tỉ lệ siêu thắng lớn" (r005/C5RoulletGameStateInfo.ts:165-166).</summary>
    public const string Waiting = "waiting";

    public const string Result = "result";
    public const string Starting = "starting";

    /// <summary>The only 407 the page reads: "Bạn chỉ được cược tối đa 32 số" (r005/C5RoulletGameStateInfo.ts:107, 262-264).</summary>
    public const string BetLimitReached = "Bet limit reached";

    /// <summary>The most straight numbers one player may hold in a round (the page's own words; the owner's RL3).</summary>
    public const int MostStraightNumbers = 32;

    /// <summary>
    /// The page's gifts, the only amounts a tip may be: its gift popup's twelve items, each its <c>_value</c> (scenes/c5_roullet.scene, the
    /// twelve <c>C5RoulletGiftItem</c> of the popup; sent as they are, r001/C5RoulletGiftPopup.ts:140-151).
    /// </summary>
    public static readonly FrozenSet<long> Gifts = FrozenSet.ToFrozenSet<long>(
        [1_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 20_000_000]);

    /// <summary>
    /// An emotion as the page writes one in its chat: <c>"emo::N"</c>, N 1 to 24, the whole line shown as its emoji (r001/
    /// C5RoulletChatItemView.ts:136; r007/C5RoulletHelper.ts:214-272).
    /// </summary>
    public const string EmotionPrefix = "emo::";

    // The bet history's statuses (r002/C5RoulletHistoryBetItemView_2.ts:181-194: anything else shows no money).
    public const string Win = "WIN";
    public const string Lose = "LOSE";
    public const string Running = "RUNNING";
}
