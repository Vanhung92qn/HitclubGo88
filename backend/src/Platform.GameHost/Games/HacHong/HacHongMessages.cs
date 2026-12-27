using System.Globalization;
using Games.HacHong;

namespace Platform.GameHost.Games.HacHong;

/// <summary>
/// What a Hắc Hồng player reads in the minigame socket's error popup (<c>[5,{cmd:1, mgs}]</c>, MGN:947-972; contract §6.9): the words the
/// owner approved for Tài Xỉu on 2026-10-09 (docs/THIET-KE-P5.md §11, E8), as 602 and 3012 say them — Hắc Hồng's own copy (CLAUDE.md §2: a
/// family's parts are its own). The client's own six lines (Localization_HacHong.csv) are for what it refuses by itself.
/// </summary>
internal static class HacHongMessages
{
    /// <summary>E8-a: outside the betting phase, or a 5010 for a round other than the one taking bets.</summary>
    public const string BettingClosed = "Đã hết thời gian đặt cược.";

    /// <summary>E8-b.</summary>
    public const string InsufficientFunds = "Số dư không đủ.";

    /// <summary>E8-e.</summary>
    public const string SessionEnded = "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.";

    /// <summary>E8-f: over the betting budget.</summary>
    public const string TooFast = "Thao tác quá nhanh, vui lòng thử lại.";

    /// <summary>E8-h: the zone not logged in, or the request's fate unknown here.</summary>
    public const string Busy = "Hệ thống đang bận, vui lòng thử lại.";

    /// <summary>An <c>eid</c> or an amount the client could not have sent.</summary>
    public const string InvalidBet = "Cược không hợp lệ";

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>E8-d, with the game's own smallest chip: "Mức cược tối thiểu là 500."</summary>
    public static string BelowMinimum { get; } = $"Mức cược tối thiểu là {BetAdmission.LeastStake.ToString("#,0", Vietnamese)}.";

    /// <summary>An entry's holding over its limit: "Mức cược tối đa mỗi cửa là 100.000.000."</summary>
    public static string OverLimit { get; } = $"Mức cược tối đa mỗi cửa là {BetAdmission.MostPerEntry.ToString("#,0", Vietnamese)}.";

    /// <summary>E8-i, to every player who bet in a round once it is refunded whole.</summary>
    public static string Voided(long sid) =>
        $"Phiên #{sid.ToString(CultureInfo.InvariantCulture)} đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại.";

    public static string For(BetRefusal refusal) => refusal switch
    {
        BetRefusal.BettingClosed => BettingClosed,
        BetRefusal.SessionEnded => SessionEnded,
        BetRefusal.BelowMinimum => BelowMinimum,
        BetRefusal.OverLimit => OverLimit,
        BetRefusal.InsufficientFunds => InsufficientFunds,
        BetRefusal.Malformed => InvalidBet,
        _ => Busy,
    };
}
