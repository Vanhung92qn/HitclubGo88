using System.Globalization;

namespace Platform.GameHost.Games.XocDia;

/// <summary>
/// The words a player is told (cmd 1, shown as a toast — XocDiaTuLinhGameView.ts:1054-1064), the same as Tài Xỉu's
/// (<see cref="TaiXiu.TaiXiuMessages"/>) where the thing said is the same: every game says it alike.
/// </summary>
internal static class XocDiaMessages
{
    public const string BettingClosed = "Đã hết thời gian đặt cược.";

    public const string InsufficientFunds = "Số dư không đủ.";

    public const string SessionEnded = "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.";

    public const string TooFast = "Thao tác quá nhanh, vui lòng thử lại.";

    public const string Busy = "Hệ thống đang bận, vui lòng thử lại.";

    public const string OverLimit = "Vượt quá mức cược cho phép.";

    public const string ChatTooFast = "Bạn gửi tin quá nhanh.";

    /// <summary>The writer stopped before it knew: the bet may be in the round. The snapshot that follows shows what is.</summary>
    public const string Unknown = "Chưa rõ kết quả đặt cược, vui lòng chờ.";

    /// <summary>
    /// A request the official client never sends (a gate the room does not show, an amount that is not a whole positive
    /// number): the client shows nothing for these exact words (XocDiaTuLinhGameView.ts:1060).
    /// </summary>
    public const string InvalidBet = "Cược không hợp lệ";

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    public static string BelowMinimum(long minimum) => string.Format(Vietnamese, "Mức cược tối thiểu là {0:N0}.", minimum);
}
