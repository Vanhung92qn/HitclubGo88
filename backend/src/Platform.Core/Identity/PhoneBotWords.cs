using System.Globalization;

namespace Platform.Core.Identity;

/// <summary>
/// What the players' Telegram bot says (docs/THIET-KE-XAC-MINH-SDT.md §11). The owner chose the bold, emoji-led style on 2026-11-25.
/// The buttons named here are the generation-B account popup's own — <b>KÍCH HOẠT</b> asks for a code and <b>XÁC NHẬN</b> sends the one
/// typed ([H] T613/PopupActivePhone.ts, the prefab's labels; ticket 03, package 4) —, because those are the portals this repository
/// serves (CLAUDE.md §9).
/// Every message is Telegram HTML (<see cref="ParseMode"/>): only <c>&lt;b&gt;</c> and <c>&lt;code&gt;</c> tags, and whatever is put into
/// a message goes through <see cref="Html"/> — the masked number, the domain and the code too. A code sits in <c>&lt;code&gt;</c>, so a tap
/// on it copies it. A code appears in a message only for the chat it is sent to; no message names another account.
/// </summary>
public static class PhoneBotWords
{
    /// <summary>sendMessage's parse_mode for every message here.</summary>
    public const string ParseMode = "HTML";

    /// <summary>The one button of the bot's keyboard: it shares the user's own number (request_contact). A button is never parsed.</summary>
    public const string ShareButton = "📱 Chia sẻ số điện thoại";

    public const string NotYours =
        "⛔ Bot chỉ nhận số điện thoại của <b>chính bạn</b>.\n"
        + "Bấm nút <b>" + ShareButton + "</b> ở dưới nhé.";

    public const string NotVietnamese = "🇻🇳 Hiện bot chỉ hỗ trợ <b>số điện thoại Việt Nam</b>.";

    public const string LinkedElsewhere =
        "📌 Số này <b>đang dùng cho một tài khoản game</b>.\n"
        + "Muốn dùng cho tài khoản khác, hãy vào tài khoản cũ bấm <b>Hủy SĐT</b> trước.";

    public const string TooSoon =
        "⏳ Mã vừa gửi ở trên <b>vẫn còn hiệu lực</b>.\n"
        + "Cần mã mới? Đợi 30 giây rồi chia sẻ lại.";

    public const string TooMany =
        "🚫 Bạn đã lấy mã quá nhiều lần.\n"
        + "Vui lòng thử lại sau ít phút.";

    /// <summary>The answer to /start and to anything else typed. <paramref name="domain"/>: the game's host, shown in capitals.</summary>
    public static string Welcome(string? domain) =>
        "👋 <b>Xin chào!</b>\n"
        + "Đây là bot xác minh số điện thoại" + (domain is null ? string.Empty : " của <b>" + Html(domain.ToUpperInvariant()) + "</b>") + ".\n\n"
        + "📲 <b>Cách nhận mã:</b>\n"
        + "1️⃣ Bấm nút <b>" + ShareButton + "</b> ở dưới\n"
        + "2️⃣ Bot gửi bạn mã 6 số\n"
        + "3️⃣ Nhập mã vào game rồi bấm <b>XÁC NHẬN</b> ✅\n\n"
        + "🔒 Bot chỉ nhận số của chính bạn và không bao giờ hỏi mật khẩu.";

    /// <summary>
    /// The answer to the game's own link (<c>/start &lt;code&gt;</c>, client patch #64): the account that asked, by its display name, and the
    /// number it typed (<paramref name="hinted"/>, PhoneNumbers.Hinted). Only whoever holds the link sees it — the game gave it to that
    /// account's page.
    /// </summary>
    public static string Greeting(string displayName, string hinted) =>
        "👋 <b>Xin chào " + Html(displayName) + "!</b>\n"
        + "Bạn đang xác minh số <b>" + Html(hinted) + "</b> cho tài khoản game.\n\n"
        + "📲 Bấm nút <b>" + ShareButton + "</b> ở dưới, bot sẽ gửi mã 6 số.\n"
        + "Rồi quay lại game, nhập mã rồi bấm <b>XÁC NHẬN</b> là xong ✅\n\n"
        + "🔒 Bot chỉ nhận số của chính bạn và không bao giờ hỏi mật khẩu.";

    /// <summary>A link of the game that opens nothing now: expired, the request done or replaced, or a code was already given through it.</summary>
    public const string StartSpent =
        "⌛ Link này <b>đã hết hạn</b> hoặc đã dùng rồi.\n"
        + "Vào game bấm <b>KÍCH HOẠT</b> để có link mới — hoặc bấm <b>" + ShareButton + "</b> ở dưới để nhận mã ngay.";

    /// <summary>
    /// A contact after the game's link, of another number than the one typed in the game (<paramref name="asked"/>): no code, which could
    /// not be used there anyway. Both numbers are the sharer's own business: the one it shared, the one its link names.
    /// </summary>
    public static string WrongNumber(string shared, string asked) =>
        "⚠️ <b>Số Telegram của bạn khác số đã nhập trong game.</b>\n\n"
        + "📱 Số Telegram: <b>" + Html(shared) + "</b>\n"
        + "🎮 Số trong game: <b>" + Html(asked) + "</b>\n\n"
        + "Vào game nhập đúng số Telegram của bạn, bấm <b>KÍCH HOẠT</b> rồi mở lại bot.";

    /// <summary>
    /// The code that links the number <paramref name="hinted"/> (PhoneNumbers.Hinted) to the account that asked for it — named by its
    /// display name when the sharer came through that account's link (<paramref name="displayName"/>), never otherwise.
    /// </summary>
    public static string LinkCode(string code, string hinted, string? displayName = null) =>
        "🔐 <b>MÃ XÁC MINH CỦA BẠN</b>\n\n"
        + "<code>" + Html(code) + "</code>  👈 chạm để sao chép\n\n"
        + (displayName is null ? string.Empty : "👤 Tài khoản: <b>" + Html(displayName) + "</b>\n")
        + "📱 Số: <b>" + Html(hinted) + "</b>\n"
        + Life + "\n\n"
        + "⚠️ Không đưa mã cho bất kỳ ai, kể cả người xưng là admin.";

    /// <summary>The code that removes the account's number, sent by the API to the chat the number was linked from.</summary>
    public static string UnlinkCode(string code) =>
        "🗑 <b>MÃ HỦY SỐ ĐIỆN THOẠI</b>\n\n"
        + "<code>" + Html(code) + "</code>  👈 chạm để sao chép\n\n"
        + Life + "\n\n"
        + "❗ Không phải bạn yêu cầu? Hãy đổi mật khẩu game ngay.";

    /// <summary>
    /// An admin removed the number <paramref name="hinted"/> from the account (V491; the owner chose "bot báo", 2026-11-25). Neutral: the
    /// admin's reason is internal and never sent.
    /// </summary>
    public static string AdminUnlinked(string hinted) =>
        "🔓 <b>SỐ ĐIỆN THOẠI ĐÃ ĐƯỢC GỠ</b>\n\n"
        + "Số <b>" + Html(hinted) + "</b> vừa được quản trị viên gỡ khỏi tài khoản game của bạn.\n"
        + "Muốn dùng lại, hãy vào game bấm <b>Kích hoạt</b> SĐT.\n\n"
        + "❗ Không phải bạn yêu cầu? Hãy đổi mật khẩu game ngay.";

    /// <summary>Text made safe inside Telegram HTML: its three special characters as entities, nothing else touched.</summary>
    public static string Html(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);
    }

    private static string Life =>
        "⏳ Hiệu lực <b>" + ((int)PhonePolicy.CodeLife.TotalMinutes).ToString(CultureInfo.InvariantCulture) + " phút</b> · dùng <b>1 lần</b>";
}
