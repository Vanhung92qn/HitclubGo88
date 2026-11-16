using System.Collections.Frozen;

namespace Platform.GameHost.Games.XocDia.C5;

/// <summary>
/// What Xóc Đĩa's C5 page reads and sends on its game socket, spelled exactly as the client does — the same in both C5 versions' bundles
/// (docs/HOP-DONG-XOC-DIA-C5.md §2–§4; paths from <c>Client/assets/c5-xocdialivestream/_restored_scripts/</c>, the jackpot bundle's
/// <c>c5-xocdiajackpot</c> the same lines). What differs between the versions is in <see cref="XocDiaC5Table"/>.
/// </summary>
internal static class XocDiaC5Wire
{
    // The page's commands (r006/C5XDLNetWorkHandler.ts:32-37).
    public const int Bet = 200;
    public const int Tip = 201;
    public const int BetHistory = 211;
    public const int TopTip = 216;

    // The jackpot page's two more commands (Xóc Đĩa Jackpot 329: r007/C5XDLJPNetWorkHandler.ts:30-37, 177-197).
    public const int JackpotHistory = 219;
    public const int JackpotHistoryDetails = 220;

    // The frames it reads (r006/C5XDLNetWorkHandler.ts:55-65, 169-194: 1 and 110 are not read).
    public const int Error = 1;
    public const int Initial = 100;
    public const int RoundUpdate = 101;
    public const int Balance = 102;
    public const int BetAccepted = 103;
    public const int PlayerWinResult = 104;
    public const int BetHistoryFrame = 106;
    public const int TipRanking = 114;

    // The jackpot page's two more frames (r007/C5XDLJPNetWorkHandler.ts:55-67): its jackpot history and one pop's winners.
    public const int JackpotHistoryFrame = 117;
    public const int JackpotHistoryDetailsFrame = 118;

    /// <summary>The jackpot history's page: five pops (r007/C5XDLJPNetWorkHandler.ts:177-185, r003/C5XDLJPJackpotHistoryPopup.ts:189).</summary>
    public const int JackpotHistoryPage = 5;

    /// <summary>One pop's winners a page: twenty (r007/C5XDLJPNetWorkHandler.ts:187-197, r003/C5XDLJPJackpotHistoryDetails.ts:151).</summary>
    public const int JackpotDetailsPage = 20;

    // The round's states (r000/C5XDLDataManager.ts:58-67). The page's result state is "result" — not Bầu Cua's "showResults". "waiting",
    // "starting" and "hold" are never sent (docs/THIET-KE-XOC-DIA-C5.md §4.1).
    public const string Betting = "betting";
    public const string Locked = "locked";
    public const string Result = "result";

    /// <summary>
    /// The page's gifts, the only amounts a tip may be: its gift popup's twelve items (1K…20M, scenes/C5XocDiaLiveScene.scene; sent as they
    /// are, r001/C5XDLGiftPopup.ts, r006/C5XDLNetWorkHandler.ts:150-159).
    /// </summary>
    public static readonly FrozenSet<long> Gifts = FrozenSet.ToFrozenSet<long>(
        [1_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 20_000_000]);

    // The bet history's statuses (r002/C5XDLHistoryBetPopup.ts:120; anything else reads "Chờ Kết Quả").
    public const string Win = "WIN";
    public const string Lose = "LOSE";
    public const string Running = "RUNNING";
}
