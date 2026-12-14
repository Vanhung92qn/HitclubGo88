using System.Globalization;
using Games.TaiXiu;
using Games.TaiXiu.Md5;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// What a Tài Xỉu player reads in the minigame socket's error toast ([5,{cmd:1,mgs}]): the words the owner approved on
/// 2026-10-09 (docs/THIET-KE-P5.md §11, E8; docs/HOP-DONG-TAI-XIU.md §7).
/// </summary>
internal static class TaiXiuMessages
{
    /// <summary>E8-a: betting closed, or a session number that is not the round taking bets.</summary>
    public const string BettingClosed = "Đã hết thời gian đặt cược.";

    /// <summary>E8-b.</summary>
    public const string InsufficientFunds = "Số dư không đủ.";

    /// <summary>E8-c.</summary>
    public const string OtherSide = "Mỗi phiên chỉ được đặt một cửa.";

    /// <summary>E8-e (= D3-e of P4).</summary>
    public const string SessionEnded = "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.";

    /// <summary>E8-f.</summary>
    public const string TooFast = "Thao tác quá nhanh, vui lòng thử lại.";

    /// <summary>E8-h: the bet queue is full, the minigame zone is not logged in, or the batch's fate is unknown here.</summary>
    public const string Busy = "Hệ thống đang bận, vui lòng thử lại.";

    /// <summary>E8-g: a chat line over the budget (2 at once, then one every 3 s).</summary>
    public const string ChatTooFast = "Bạn gửi tin quá nhanh.";

    /// <summary>E8-g: a chat line over 50 characters.</summary>
    public const string ChatTooLong = "Tin nhắn tối đa 50 ký tự.";

    /// <summary>A bet the client could not have sent (TaiXiuGameView.ts:344): the client's own words for it.</summary>
    public const string InvalidBet = "Bet không hợp lệ!";

    /// <summary>The game closed from the operator switch: a 1005 is answered this, and the window is told it on a close.</summary>
    public const string Maintenance = "Tài Xỉu đang tạm dừng để bảo trì. Vui lòng quay lại sau.";

    /// <summary>
    /// Tài Xỉu MD5: the house's fund cannot hold what the bet could win (<see cref="BetRefusal.FundExhausted"/>) — the words the lead
    /// approved on 2026-12-14 (M3b).
    /// </summary>
    public const string FundExhausted = "Phiên này đã đạt hạn mức nhận cược. Vui lòng đặt mức nhỏ hơn hoặc chờ phiên sau.";

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>E8-d, with the round's own minimum ("1.000").</summary>
    public static string BelowMinimum(long minimumStake) =>
        $"Mức cược tối thiểu là {minimumStake.ToString("#,0", Vietnamese)}.";

    /// <summary>E8-i, to every player who bet in a round once it is refunded whole.</summary>
    public static string Voided(long sid) =>
        $"Phiên #{sid.ToString(CultureInfo.InvariantCulture)} đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại.";

    /// <summary>Tài Xỉu MD5: a bet above its round's cap of one bet ("500.000.000"; the lead's words, 2026-12-14).</summary>
    public static string AboveBetCap(long betCap) =>
        $"Mức cược tối đa mỗi lần đặt là {betCap.ToString("#,0", Vietnamese)}.";

    /// <summary>Tài Xỉu MD5: a bet that takes a player's round past its cap ("1.000.000.000"; the lead's words, 2026-12-14).</summary>
    public static string AboveRoundCap(long roundCap) =>
        $"Tổng cược mỗi phiên tối đa là {roundCap.ToString("#,0", Vietnamese)}.";

    /// <summary>
    /// Tài Xỉu MD5's refusals: its caps named with the round's own (<paramref name="limits"/>, as its commitment holds them), the others as
    /// the family words them.
    /// </summary>
    public static string For(BetRefusal refusal, long minimumStake, Md5Limits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        return refusal switch
        {
            BetRefusal.FundExhausted => FundExhausted,
            BetRefusal.AboveBetCap => AboveBetCap(limits.BetCap),
            BetRefusal.AboveRoundCap => AboveRoundCap(limits.RoundCap),
            _ => For(refusal, minimumStake),
        };
    }

    public static string For(BetRefusal refusal, long minimumStake) => refusal switch
    {
        BetRefusal.BettingClosed => BettingClosed,
        BetRefusal.SessionEnded => SessionEnded,
        BetRefusal.BelowMinimum => BelowMinimum(minimumStake),
        BetRefusal.OtherSide => OtherSide,
        BetRefusal.InsufficientFunds => InsufficientFunds,
        _ => Busy,
    };
}
