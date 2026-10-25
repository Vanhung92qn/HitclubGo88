using System.Globalization;
using Games.BauCua;

namespace Platform.GameHost.Games.BauCua;

/// <summary>
/// What a Bầu Cua player reads in the Dual socket's error toast (ERROR_MESSAGE, BauCuaController.ts:777-780): the words the
/// owner approved for Tài Xỉu on 2026-10-09 (docs/THIET-KE-P5.md §11, E8), the same everywhere a player bets.
/// </summary>
internal static class BauCuaMessages
{
    /// <summary>E8-a: betting closed — the countdown had run out, or the round is no longer taking bets.</summary>
    public const string BettingClosed = "Đã hết thời gian đặt cược.";

    /// <summary>E8-b.</summary>
    public const string InsufficientFunds = "Số dư không đủ.";

    /// <summary>E8-e (= D3-e of P4).</summary>
    public const string SessionEnded = "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.";

    /// <summary>E8-f: over the betting budget.</summary>
    public const string TooFast = "Thao tác quá nhanh, vui lòng thử lại.";

    /// <summary>E8-h: the bet queue full, the zone not logged in, or the bet's fate unknown here.</summary>
    public const string Busy = "Hệ thống đang bận, vui lòng thử lại.";

    /// <summary>
    /// A bet the client could not have sent (a gate out of 0..5, an amount out of range): the old server's words, which both
    /// Dual games deliberately leave untoasted (BauCuaController.ts:779; Tứ Linh likewise, docs/HOP-DONG-DUAL.md §1).
    /// </summary>
    public const string InvalidBet = "Cược không hợp lệ";

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>E8-d, with the round's own minimum ("1.000").</summary>
    public static string BelowMinimum(long minimumStake) =>
        $"Mức cược tối thiểu là {minimumStake.ToString("#,0", Vietnamese)}.";

    /// <summary>A gate's total over its limit (<see cref="GateLimits"/>, owner Q5): the limit, as E8-d says its minimum.</summary>
    public static string OverLimit(long limit) =>
        $"Mức cược tối đa mỗi cửa là {limit.ToString("#,0", Vietnamese)}.";

    /// <summary>E8-i, to every player who bet in a round once it is refunded whole.</summary>
    public static string Voided(long gn) =>
        $"Phiên #{gn.ToString(CultureInfo.InvariantCulture)} đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại.";

    /// <param name="limit">The limit of the request's gates — they share one (<see cref="GateLimits.Default"/>).</param>
    public static string For(BetRefusal refusal, long minimumStake, long limit) => refusal switch
    {
        BetRefusal.BettingClosed => BettingClosed,
        BetRefusal.SessionEnded => SessionEnded,
        BetRefusal.BelowMinimum => BelowMinimum(minimumStake),
        BetRefusal.OverLimit => OverLimit(limit),
        BetRefusal.InsufficientFunds => InsufficientFunds,
        BetRefusal.Malformed => InvalidBet,
        _ => Busy,
    };
}
