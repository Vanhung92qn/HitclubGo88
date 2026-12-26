using System.Text.RegularExpressions;

namespace Platform.Core.Identity;

/// <summary>
/// Input rules of sign-up and sign-in, enforced by the server whatever the client checked before sending. Mirrored by
/// the CHECK constraints of identity.player (V003_identity.sql). Contract: docs/HOP-DONG-DANG-NHAP.md.
/// </summary>
public static partial class IdentityRules
{
    public const int PasswordMinLength = 6;

    /// <summary>LoginPopup.ts:247-253 refuses a longer password: an account created with one could never sign in.</summary>
    public const int PasswordMaxLength = 30;

    /// <summary>
    /// The deepest a referral chain goes: a player's referral path holds at most this many ids (identity.player
    /// ck_player_referral_depth, V004). The GiST index on the path keeps whole paths in its keys, and about 1,000 levels
    /// make every insert below them fail (review round 1); a scripted chain of sign-ups could get there. A code whose
    /// owner sits at this depth signs up without a referrer, like an unknown code.
    /// </summary>
    public const int MaxReferralDepth = 100;

    /// <summary>
    /// The client lowercases both names before sending them (RegisterPopup.ts:409-410, LoginPopup.ts:265); the server
    /// does the same, then checks.
    /// </summary>
    public static string NormalizeName(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.ToLowerInvariant();
    }

    /// <summary>
    /// 6-20 lowercase letters and digits. Letters and digits only, so no name can contain "dealer_", which switches the
    /// client into a dealer mode (LobbyViewController.ts:1609-1668, MiniGameNetworkHandler.ts:24-34).
    /// </summary>
    public static bool IsValidUsername(string? value) => value is not null && UsernamePattern().IsMatch(value);

    /// <summary>6-15 lowercase letters and digits: the client's own rule (CreateDisplayNamePopup.ts:96, code 206).</summary>
    public static bool IsValidDisplayName(string? value) => value is not null && DisplayNamePattern().IsMatch(value);

    /// <summary>
    /// 6-30 printable ASCII characters without spaces, with at least one letter and one digit (the client's rule:
    /// RegexPasswordUtils.ts:24-30). ASCII, because the client only refuses Vietnamese marks (StringUtils.isNonAccent):
    /// emoji or other scripts would pass it, and many keyboards could not type such a password back.
    /// </summary>
    public static PasswordProblem CheckPassword(string? value)
    {
        if (value is null || value.Length is < PasswordMinLength or > PasswordMaxLength)
        {
            return PasswordProblem.Length;
        }

        foreach (var c in value)
        {
            if (c is < '!' or > '~')
            {
                return PasswordProblem.Characters;
            }
        }

        return value.Any(char.IsAsciiLetter) && value.Any(char.IsAsciiDigit) ? PasswordProblem.None : PasswordProblem.Strength;
    }

    // \z, not $: in .NET "$" also matches before a final line feed, which the database CHECK rejects.
    [GeneratedRegex(@"^[a-z0-9]{6,20}\z", RegexOptions.CultureInvariant)]
    private static partial Regex UsernamePattern();

    [GeneratedRegex(@"^[a-z0-9]{6,15}\z", RegexOptions.CultureInvariant)]
    private static partial Regex DisplayNamePattern();
}

public enum PasswordProblem
{
    None,
    Length,
    Characters,
    Strength,
}

/// <summary>
/// Texts shown to the player, in Vietnamese. Where the client has its own wording for a case, it is reused verbatim
/// (cited); the client even compares one of them (<see cref="UsernameTaken"/>).
/// </summary>
public static class IdentityMessages
{
    /// <summary>LobbyViewController.ts:1156 compares the message to this exact text.</summary>
    public const string UsernameTaken = "Tên đăng nhập đã tồn tại";

    public const string InvalidUsername = "Tên đăng nhập chỉ gồm chữ thường không dấu và số, dài từ 6 đến 20 ký tự.";

    /// <summary>CreateDisplayNamePopup.ts:96 (code 203).</summary>
    public const string DisplayNameTaken = "Tên hiển thị đã tồn tại!";

    /// <summary>CreateDisplayNamePopup.ts:96 (code 206).</summary>
    public const string InvalidDisplayName = "Tên hiển thị phải từ 6-15 ký tự và không chứa ký tự đặc biệt!";

    /// <summary>CreateDisplayNamePopup.ts:96 (code 207).</summary>
    public const string DisplayNameSameAsUsername = "Tên hiển thị không được trùng với tên đăng nhập!";

    /// <summary>LoginPopup.ts:249.</summary>
    public const string PasswordLength = "Mật khẩu phải từ 6 tới 30 ký tự.";

    public const string PasswordCharacters = "Mật khẩu chỉ gồm chữ cái không dấu, số và ký hiệu, không có khoảng trắng.";

    /// <summary>RegexPasswordUtils.ts:26.</summary>
    public const string PasswordStrength = "Mật khẩu tối thiểu 6 kí tự gồm chữ và số";

    public const string WrongCredentials = "Tên đăng nhập hoặc mật khẩu không đúng.";

    public const string Locked = "Tài khoản của bạn đã bị khoá. Vui lòng liên hệ CSKH.";

    /// <summary>
    /// A password sign-in (or a tab coming back) of a player locked until a time (V541; the owner's words, 2026-11-27, §8 of
    /// docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md): the time in the business calendar's zone. The admin's reason is never told (Q7).
    /// </summary>
    public static string LockedUntil(DateTimeOffset until, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var local = TimeZoneInfo.ConvertTime(until, zone);
        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"Tài khoản của bạn đã bị khoá tới {local:HH:mm} ngày {local:dd/MM}. Vui lòng liên hệ CSKH.");
    }

    public const string Throttled = "Bạn đã nhập sai quá nhiều lần. Vui lòng thử lại sau 15 phút.";

    /// <summary>Also a socket LogIn's answer for a login past its time, or unknown (D3-e, docs/THIET-KE-P4.md).</summary>
    public const string SessionEnded = "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.";

    /// <summary>A socket LogIn's answer: another password sign-in replaced the login (D3-a).</summary>
    public const string LoggedInElsewhere = "Tài khoản đã đăng nhập trên thiết bị khác.";

    /// <summary>A socket LogIn's answer: the player signed out, here or in another tab (D3-b).</summary>
    public const string SignedOut = "Bạn đã đăng xuất. Vui lòng đăng nhập lại.";

    /// <summary>A socket LogIn's answer: the login was revoked on a replayed refresh token (D3-c).</summary>
    public const string LoginRevoked = "Phiên đăng nhập đã bị thu hồi để bảo vệ tài khoản. Vui lòng đăng nhập lại.";

    /// <summary>A socket LogIn's answer: the player is locked (D3-d).</summary>
    public const string AccountLocked = "Tài khoản đã bị khoá.";

    /// <summary>A socket LogIn's answer: an admin ended the login — a forced logout, a new password, a new name (V541, §8).</summary>
    public const string AdminEnded = "Phiên đăng nhập đã kết thúc. Vui lòng đăng nhập lại.";

    /// <summary>
    /// A socket LogIn's answer: the worker ended the login while a maintenance of the whole site ran (V561, docs/THIET-KE-VONG-DOI-DU-LIEU.md §23).
    /// True during the window and after it: the page may come back once the site is open again.
    /// </summary>
    public const string MaintenanceEnded = "Phiên đăng nhập đã kết thúc do bảo trì hệ thống. Vui lòng đăng nhập lại sau.";

    /// <summary>
    /// A password sign-in while a maintenance of the whole site runs, of a person not on its pass list (V561, §23): until when, as the business
    /// calendar reads it. A modal (status 404, LoginPopup.ts:491-504): the client breaks the words at ". " and " - ".
    /// </summary>
    public static string MaintenanceUntil(DateTimeOffset ends, Time.BusinessCalendar calendar) =>
        $"Hệ thống đang bảo trì đến {TimeOf(ends, calendar)}. Vui lòng quay lại sau.";

    public const string Busy = "Hệ thống đang bận, vui lòng thử lại.";

    /// <summary>A command of a game the player is banned from for good (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md, §8; the owner's words).</summary>
    public const string GameBanned = "Bạn đang bị tạm ngưng chơi game này.";

    /// <summary>A command of a game the player is banned from until a time (§8): the time as the business calendar reads it; never the reason (Q7).</summary>
    public static string GameBannedUntil(DateTimeOffset until, Time.BusinessCalendar calendar) =>
        $"Bạn đang bị tạm ngưng chơi game này tới {TimeOf(until, calendar)}.";

    /// <summary>A line of chat, an emotion, a brag of a player whose chat is closed for good (part B3, §8; the owner's words).</summary>
    public const string ChatBanned = "Bạn đang bị khoá chat.";

    /// <summary>A line of chat of a player whose chat is closed until a time (§8): the time as the business calendar reads it; never the reason.</summary>
    public static string ChatBannedUntil(DateTimeOffset until, Time.BusinessCalendar calendar) =>
        $"Bạn đang bị khoá chat tới {TimeOf(until, calendar)}.";

    /// <summary>"HH:mm ngày dd/MM" of <paramref name="until"/> in the business calendar's zone: the one conversion (CLAUDE.md rule 14).</summary>
    private static string TimeOf(DateTimeOffset until, Time.BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        var local = calendar.LocalTimeOf(until);
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{local:HH:mm} ngày {local:dd/MM}");
    }

    public const string TooManyRequests = "Bạn thao tác quá nhiều, vui lòng thử lại sau ít phút.";

    /// <summary>A command this server does not offer (yet): said plainly instead of failing silently.</summary>
    public const string Unsupported = "Chức năng này chưa được hỗ trợ.";

    /// <summary>registerEmail with what is not an address (EmailAddresses.Normalize): the client's own words for it (ActiveEmailPopup).</summary>
    public const string InvalidEmail = "Địa chỉ email không hợp lệ!";

    /// <summary>registerEmail kept the address (no code: the owner, 2026-11-25). A toast; the profile shows the masked address.</summary>
    public const string EmailSaved = "Đã lưu email của bạn.";

    /// <summary>registerEmail without a live login (the access token expired or was revoked).</summary>
    public const string EmailNeedsLogin = "Phiên đăng nhập đã hết, vui lòng đăng nhập lại.";

    /// <summary>Public sign-up is closed (the sandbox is private to the owner). Shown as a toast (status 1).</summary>
    public const string RegistrationClosed = "Đăng ký hiện đang tạm đóng.";

    /// <summary>A socket LogIn's answer: the person set a new password itself, in another tab (V820).</summary>
    public const string PasswordWasChanged = "Mật khẩu đã được đổi. Vui lòng đăng nhập lại.";

    /// <summary>update-info with a password that is not the one stored: told apart from a weak new one, so the person knows which box is wrong.</summary>
    public const string WrongCurrentPassword = "Mật khẩu hiện tại không đúng.";

    /// <summary>update-info with the new password equal to the old one: nothing would change, and the other tabs would be signed out for nothing.</summary>
    public const string PasswordUnchanged = "Mật khẩu mới phải khác mật khẩu hiện tại.";

    /// <summary>What a socket LogIn refused for this reason tells the player (docs/THIET-KE-P4.md §4.5.2, D3).</summary>
    public static string WhyLoginEnded(LoginEnd end) => end switch
    {
        LoginEnd.Replaced => LoggedInElsewhere,
        LoginEnd.SignedOut => SignedOut,
        LoginEnd.RefreshTokenReplayed => LoginRevoked,
        LoginEnd.Locked => AccountLocked,
        LoginEnd.AdminEnded => AdminEnded,
        LoginEnd.Maintenance => MaintenanceEnded,
        LoginEnd.PasswordChanged => PasswordWasChanged,
        _ => SessionEnded,
    };
}
