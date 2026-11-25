namespace Platform.Core.Identity;

/// <summary>
/// What the game says about the phone verification, in <c>data.message</c> of getOTPCode / activePhone / deactivePhone
/// (docs/THIET-KE-XAC-MINH-SDT.md §11; the owner edits them). A status 0 of getOTPCode is shown above the OTP box
/// (OTPPopup.ts:113, 650×80, font 24: two lines at most); every other message is a toast.
/// </summary>
public static class PhoneMessages
{
    public const string Closed = "Xác minh SĐT đang tạm đóng.";

    public const string InvalidPhone = "Số điện thoại không hợp lệ. Chỉ nhận số di động Việt Nam.";

    /// <summary>Owner's Q1 = A: no second number without unlinking the first.</summary>
    public const string AlreadyLinked = "Tài khoản đã kích hoạt SĐT. Muốn đổi số, hãy Hủy SĐT trước.";

    public const string Linked = "Kích hoạt SĐT thành công.";

    /// <summary>No live code of the asked number matched — the same words whether none was issued, it expired, or another number was shared.</summary>
    public const string WrongCode = "Mã không đúng hoặc đã hết hạn. Số nhập trong game phải trùng số Telegram của bạn.";

    public const string NoRequest = "Yêu cầu kích hoạt đã hết hạn. Vui lòng bấm Kích hoạt lại.";

    /// <summary>Shown only to whoever typed a good code — the number's owner (§6.6).</summary>
    public const string NumberTaken = "Số điện thoại này đã được dùng cho tài khoản khác.";

    public const string Locked = "Bạn nhập sai quá nhiều lần, vui lòng thử lại sau.";

    public const string NotLinked = "Tài khoản chưa kích hoạt SĐT.";

    public const string UnlinkSent = "Mã hủy SĐT đã gửi tới Telegram của bạn. Nhập mã vào đây.";

    public const string TooManyCodes = "Bạn lấy mã quá nhiều lần, vui lòng thử lại sau.";

    /// <summary>Telegram did not say it took the code: it is not claimed to have been sent (rule 19), and the code is dead.</summary>
    public const string UnlinkUnknown = "Chưa chắc mã đã tới Telegram, vui lòng thử lại sau ít phút.";

    /// <summary>Telegram surely did not take the unlink code (too many messages, a refused request): nothing was sent.</summary>
    public const string UnlinkNotSent = "Không gửi được mã tới Telegram, vui lòng thử lại sau ít phút.";

    /// <summary>deactivePhone with a code that is not the live unlink code (none sent, expired, or mistyped).</summary>
    public const string UnlinkWrongCode = "Mã không đúng hoặc đã hết hạn.";

    public const string Unlinked = "Hủy SĐT thành công.";

    /// <summary>
    /// getOTPCode type 1 accepted: the words above the OTP box, beside its "MỞ TELEGRAM" (client patch #63b; #64 opens the request's own
    /// link with it). Two lines at most: the bot is named for a player who opens Telegram by hand.
    /// </summary>
    public static string Requested(string botUsername) =>
        $"Bấm MỞ TELEGRAM (bot @{botUsername}), chia sẻ số điện thoại rồi nhập mã 6 số bot gửi vào đây.";

    /// <summary>Telegram refused the unlink code (the player blocked or deleted the bot, or never started the current one).</summary>
    public static string UnlinkBlocked(string botUsername) =>
        $"Không gửi được mã tới Telegram: bạn đã chặn hoặc xoá bot @{botUsername}. Mở bot, bấm Bắt đầu rồi thử lại.";
}
