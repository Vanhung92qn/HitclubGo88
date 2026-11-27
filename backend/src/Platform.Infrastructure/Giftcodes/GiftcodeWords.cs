using System.Globalization;

namespace Platform.Infrastructure.Giftcodes;

/// <summary>
/// Every word of a giftcode the player reads (docs/THIET-KE-GIFTCODE.md §6): the popup of a code taken, the toast of a refusal, the mail —
/// word for word as the owner approved them (2026-11-27, through the lead; GiftcodePureTests pins each). The player reads "tiền" and "đ",
/// never "xu", and nothing of an approval or an admin. Times are Vietnam's.
/// </summary>
public static class GiftcodeWords
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>The window of the misses limit, in minutes, as the toast says it.</summary>
    public const int MissMinutes = 15;

    public static string Money(long amount) => amount.ToString("#,0", Vietnamese) + "đ";

    /// <summary>The popup of a code taken (status 0: the client shows it, then asks the balance again).</summary>
    public static string Taken(long amount) => $"Nhận giftcode thành công! Bạn được cộng {Money(amount)} vào tài khoản.";

    /// <summary>The player took this code before — or the request is sent again after an answer that never came: what was done, and when.</summary>
    public static string AlreadyTaken(long amount, DateTimeOffset at, TimeZoneInfo zone) =>
        $"Bạn đã nhận giftcode này rồi: +{Money(amount)} lúc {Moment(at, zone)}.";

    /// <summary>The answer never came: the code may be taken. Typing it again tells (the same key replays what was done).</summary>
    public const string Unknown = "Giftcode đang được xử lý. Vui lòng nhập lại mã để xem kết quả.";

    /// <summary>
    /// The toast of a refusal, with the campaign's numbers where it has any (<paramref name="rules"/> required for those). A code taken before
    /// is never told here: it is told with what was taken (<see cref="AlreadyTaken"/>).
    /// </summary>
    /// <exception cref="ArgumentException">A refusal that says the campaign's numbers, without them; or <see cref="GiftcodeRefusal.AlreadyTaken"/>.</exception>
    public static string Refused(GiftcodeRefusal why, GiftcodeCampaignRules? rules, TimeZoneInfo zone) => why switch
    {
        GiftcodeRefusal.NotFound => "Mã giftcode không đúng. Vui lòng kiểm tra lại.",
        GiftcodeRefusal.NotAPerson => "Tài khoản này không dùng được giftcode.",
        GiftcodeRefusal.Expired => "Giftcode đã hết hạn sử dụng.",
        GiftcodeRefusal.Paused => "Chương trình giftcode đang tạm dừng, vui lòng quay lại sau.",
        GiftcodeRefusal.NotYet when rules is not null => $"Giftcode chưa tới thời gian sử dụng. Bắt đầu lúc {Moment(rules.StartsAt, zone)}.",
        GiftcodeRefusal.OutsideHours when rules is { DailyFrom: { } from, DailyTo: { } to } =>
            $"Giftcode chỉ dùng được từ {Clock(from)} đến {Clock(to)} mỗi ngày.",
        GiftcodeRefusal.NotNew when rules is { NewWithinDays: { } days } => $"Giftcode chỉ dành cho tài khoản mới tạo trong {days} ngày.",
        GiftcodeRefusal.NeedsPhone => "Giftcode chỉ dành cho tài khoản đã xác minh số điện thoại.",
        GiftcodeRefusal.NeedsDeposit when rules is { LeastDeposit: { } least } => $"Giftcode chỉ dành cho tài khoản đã nạp từ {Money(least)} trở lên.",
        GiftcodeRefusal.WrongLabel => "Giftcode không dành cho tài khoản của bạn.",
        GiftcodeRefusal.PlayerLimit => "Bạn đã nhận đủ giftcode của chương trình này.",
        GiftcodeRefusal.UsedUp => "Giftcode đã hết lượt sử dụng.",
        GiftcodeRefusal.DailyUsedUp => "Giftcode đã hết lượt hôm nay, vui lòng quay lại vào ngày mai.",
        GiftcodeRefusal.TooManyMisses => $"Bạn nhập sai mã quá nhiều lần, vui lòng thử lại sau {MissMinutes} phút.",
        GiftcodeRefusal.NotYet or GiftcodeRefusal.OutsideHours or GiftcodeRefusal.NotNew or GiftcodeRefusal.NeedsDeposit or GiftcodeRefusal.AlreadyTaken =>
            throw new ArgumentException($"The refusal {why} is told with its numbers.", nameof(why)),
        _ => throw new ArgumentOutOfRangeException(nameof(why), why, "Unknown refusal."),
    };

    /// <summary>The mail of a code taken, written in the money transaction.</summary>
    public static (string Title, string Content) Mail(string code, string campaign, long amount, long balanceAfter) =>
        ("Nhận giftcode thành công",
         $"Bạn đã nhận giftcode {code} của chương trình \"{campaign}\": +{Money(amount)}. Số dư hiện tại: {Money(balanceAfter)}. Chúc bạn chơi vui vẻ!");

    private static string Moment(DateTimeOffset at, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(at, zone).ToString("HH:mm dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static string Clock(int minuteOfDay) =>
        string.Create(CultureInfo.InvariantCulture, $"{minuteOfDay / 60:00}:{minuteOfDay % 60:00}");
}
