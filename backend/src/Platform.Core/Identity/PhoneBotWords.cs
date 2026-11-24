using System.Globalization;

namespace Platform.Core.Identity;

/// <summary>
/// What the players' Telegram bot says (docs/THIET-KE-XAC-MINH-SDT.md §11; the owner edits them). Plain text: the bot sends no parse
/// mode, so nothing here is markup. A code appears in a message only for the chat it is sent to; no message names another account.
/// </summary>
public static class PhoneBotWords
{
    /// <summary>The one button of the bot's keyboard: it shares the user's own number (request_contact).</summary>
    public const string ShareButton = "📱 Chia sẻ số điện thoại";

    public const string NotYours = "Chỉ nhận số của chính bạn. Bấm nút " + ShareButton + " bên dưới.";

    public const string NotVietnamese = "Hiện chỉ hỗ trợ số điện thoại Việt Nam.";

    public const string LinkedElsewhere =
        "Số này đang dùng cho một tài khoản game. Muốn dùng cho tài khoản khác, hãy Hủy SĐT ở tài khoản cũ trước.";

    public const string TooSoon = "Mã vừa gửi ở trên vẫn còn hiệu lực. Muốn mã mới, hãy đợi 30 giây rồi chia sẻ lại.";

    public const string TooMany = "Bạn lấy mã quá nhiều lần, vui lòng thử lại sau.";

    /// <summary>The answer to /start and to anything else typed.</summary>
    public static string Welcome(string? domain) =>
        $"Chào bạn! Bot gửi mã xác minh số điện thoại cho tài khoản game{(domain is null ? string.Empty : " " + domain)}. "
        + $"Bấm nút {ShareButton} bên dưới để nhận mã.";

    public static string LinkCode(string code, string hinted) =>
        $"Mã xác minh: {code} — dùng cho số {hinted}, hết hạn sau {Minutes(PhonePolicy.CodeLife)} phút. Nhập mã vào game. "
        + "Không đưa mã cho bất kỳ ai, kể cả người xưng là admin.";

    public static string UnlinkCode(string code) =>
        $"Mã HỦY SĐT: {code}, hết hạn sau {Minutes(PhonePolicy.CodeLife)} phút. Nếu không phải bạn yêu cầu, hãy đổi mật khẩu game ngay.";

    private static string Minutes(TimeSpan span) => ((int)span.TotalMinutes).ToString(CultureInfo.InvariantCulture);
}
