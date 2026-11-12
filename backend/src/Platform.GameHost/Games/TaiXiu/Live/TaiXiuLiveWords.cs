using System.Globalization;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.TaiXiu.Live;

namespace Platform.GameHost.Games.TaiXiu.Live;

/// <summary>
/// What Tài Xỉu Live says to its players (docs/THIET-KE-TAI-XIU-LIVE.md §4.8): the family's words (docs/HOP-DONG-TAI-XIU.md §7) for the
/// same refusals, and its own for what only the live game has. Each goes out as an ERROR toast (TaiXiuLiveStreamController.ts:702-706).
/// </summary>
internal static class TaiXiuLiveWords
{
    public const string BettingClosed = "Đã hết thời gian đặt cược.";

    public const string NotEnoughMoney = "Số dư không đủ.";

    public const string LeastBet = "Mức cược tối thiểu là 1.000.";

    public const string OnePerPair = "Mỗi phiên chỉ được đặt Tài hoặc Xỉu, Chẵn hoặc Lẻ.";

    public const string SessionEnded = "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.";

    public const string TooFast = "Thao tác quá nhanh, vui lòng thử lại.";

    public const string Busy = "Hệ thống đang bận, vui lòng thử lại.";

    public const string TipsClosed = "Tính năng Tip đang tạm đóng.";

    /// <summary>Chat lines too fast: Sun Rồng's and Kỳ Lân's words, told as a red line in the writer's chat box only (§12).</summary>
    public const string ChatSpam = "Bạn không thể spam chat";

    /// <summary>A chat with less than the room's balance: the client's own red line (TXLiveStreamChatController.ts:139), word for word.</summary>
    public const string ChatBalance = "Số dư của bạn phải trên 20.000 để có thể chat";

    /// <summary>The toast for a tip the core refused: nothing was written.</summary>
    public static string For(LiveTipRefusal refusal) => refusal switch
    {
        LiveTipRefusal.InsufficientFunds => NotEnoughMoney,
        LiveTipRefusal.GameClosed => TipsClosed,
        LiveTipRefusal.SessionEnded => SessionEnded,
        // An amount not one of the page's: a right client cannot send it.
        _ => TaiXiuLiveWire.QuietRefusal,
    };

    /// <summary>A round of ours refunded: the family's (i), told with the player's gold (1964).</summary>
    public static string Voided(long sessionId) =>
        string.Create(CultureInfo.InvariantCulture, $"Phiên #{sessionId} đã bị huỷ do sự cố. Tiền cược đã được hoàn lại.");

    /// <summary>The toast for a refusal of the core's admission.</summary>
    public static string For(LiveBetRefusal refusal) => refusal switch
    {
        LiveBetRefusal.RoundClosed => BettingClosed,
        LiveBetRefusal.InsufficientFunds => NotEnoughMoney,
        LiveBetRefusal.BelowLeast or LiveBetRefusal.NotAUnit => LeastBet,
        LiveBetRefusal.ExclusiveGate => OnePerPair,
        LiveBetRefusal.SessionEnded => SessionEnded,
        // No ceiling but the balance (Q-TXL2 = A): a limit passed is a balance not covered.
        LiveBetRefusal.OverGateLimit or LiveBetRefusal.OverRoundLimit => NotEnoughMoney,
        // A right client cannot send these: the words it never toasts.
        _ => TaiXiuLiveWire.QuietRefusal,
    };
}
