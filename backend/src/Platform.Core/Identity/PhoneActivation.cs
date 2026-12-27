namespace Platform.Core.Identity;

/// <summary>
/// The numbers that guard the generation-B phone activation (chat 03 of the fourth round, package 3b;
/// docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.12). Every one of them is counted in the database, so a restart hands out no more codes
/// than the limit says. They are the Telegram verification's numbers (<see cref="PhonePolicy"/>) read again for this sandbox, not a
/// reference to them: that stack belongs to the Sunwin dialect, which never loads in a generation-B portal.
/// </summary>
public static class PhoneActivationPolicy
{
    /// <summary>A code lives 5 minutes: long enough to open the inbox and come back, short enough that an old one is useless.</summary>
    public static readonly TimeSpan CodeLife = TimeSpan.FromMinutes(5);

    /// <summary>A code dies at its fifth wrong try: the player then asks for a new one.</summary>
    public const int WrongTriesPerCode = 5;

    /// <summary>Codes one account may draw within <see cref="CodeWindow"/>.</summary>
    public const int CodesPerWindow = 5;

    public static readonly TimeSpan CodeWindow = TimeSpan.FromHours(1);

    /// <summary>Two taps in a row keep the code just drawn: a second one within this is refused.</summary>
    public static readonly TimeSpan LeastBetweenCodes = TimeSpan.FromSeconds(30);
}

/// <summary>
/// What the phone popup toasts ([H] T613/PopupActivePhone.ts:219-231 and :249-260 show <c>msg</c> on every refusal, and the popup
/// writes its own words on success). The sandbox sends no SMS: the code is in the player's inbox, and these words say so.
/// </summary>
public static class PhoneActivationMessages
{
    public const string InvalidPhone = "Số điện thoại không hợp lệ. Chỉ nhận số di động Việt Nam.";

    /// <summary>The button is hidden once a number is active ([H] T627/PopupUserInfo.ts:130-137), so this answers a second tab.</summary>
    public const string AlreadyActive = "Tài khoản đã kích hoạt SĐT.";

    public const string NumberTaken = "Số điện thoại này đã được dùng cho tài khoản khác.";

    public const string TooSoon = "Vui lòng đợi ít giây rồi lấy mã mới.";

    public const string TooManyCodes = "Bạn lấy mã quá nhiều lần, vui lòng thử lại sau.";

    /// <summary>Read on success by nobody (the popup writes its own line), but an answer of this server always carries words.</summary>
    public const string CodeSent = "Mã xác thực đã gửi vào Hộp thư của bạn.";

    public const string NoCode = "Chưa có mã nào đang chờ. Vui lòng bấm Kích hoạt để lấy mã.";

    public const string WrongCode = "Mã xác thực không đúng hoặc đã hết hạn.";

    public const string Locked = "Bạn nhập sai quá nhiều lần. Vui lòng lấy mã mới.";

    /// <summary>
    /// Too many wrong codes within the hour on the bot's way (<see cref="PhonePolicy.MissesPerWindow"/>): the account types no code
    /// at all until the oldest miss leaves the window, so a new code would not help.
    /// </summary>
    public const string TooManyWrong = "Bạn nhập sai quá nhiều lần, vui lòng thử lại sau.";

    public const string Activated = "Kích hoạt số điện thoại thành công.";

    /// <summary>
    /// The code is coming through the players' Telegram bot, not the inbox (V824, package 4): the popup shows this above its code
    /// box, beside the MỞ TELEGRAM button that opens the bot at the link this answer carries. The bot is named for a player who
    /// would rather open Telegram by hand.
    /// </summary>
    public static string BotCodeSent(string botUsername) =>
        $"Bấm MỞ TELEGRAM (bot @{botUsername}), bấm Chia sẻ số điện thoại rồi nhập mã 6 số bot gửi vào đây.";

    /// <summary>
    /// <c>activePhoneNumberData.textKichHoatPopup</c>, the line under the number box ([H] T613/PopupActivePhone.ts:136-142): where
    /// the code will come from, which is whichever way is open right now.
    /// </summary>
    public const string PopupHintByInbox = "Mã xác thực sẽ gửi vào Hộp thư của bạn";

    /// <summary>The same line while the players' Telegram bot is open.</summary>
    public const string PopupHintByBot = "Mã xác thực sẽ gửi qua bot Telegram";

    /// <summary>The mail that carries the code. Its subject, which the inbox lists.</summary>
    public const string MailTitle = "Mã kích hoạt số điện thoại";

    /// <summary>
    /// The mail's body: the number asked for, the six digits, and how long they live. The whole sandbox is here — no SMS is sent, so
    /// this mail (and the admin's player page) is where the code can be read.
    /// </summary>
    public static string MailContent(string localNumber, string code) =>
        $"Mã kích hoạt số điện thoại {localNumber} của bạn là {code}. " +
        $"Mã sống {PhoneActivationPolicy.CodeLife.TotalMinutes:0} phút và chỉ dùng được một lần. " +
        "Nhập mã vào ô Xác thực OTP trong popup Kích hoạt SĐT.";

    /// <summary>Who the mail says wrote it (<c>lobby.mail.sent_by</c>): this feature, not a person.</summary>
    public const string MailSentBy = "phone-activation";
}
