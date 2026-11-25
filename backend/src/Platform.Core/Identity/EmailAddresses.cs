using System.Text.RegularExpressions;

namespace Platform.Core.Identity;

/// <summary>
/// The email a player types in the game (registerEmail; docs/THIET-KE-XAC-MINH-SDT.md §2.9). The owner chose on 2026-11-25 to keep it as
/// typed, with no code sent. <see cref="Normalize"/> is the one form the database takes (V492 ck_player_email_form says the same); the
/// wire carries only <see cref="Masked"/>, and the whole address never goes to a log.
/// </summary>
public static partial class EmailAddresses
{
    public const int MostLength = 254;

    /// <summary>
    /// The address in the stored form — trimmed, the domain in lower case — or null when it is not an address: the client's own check
    /// (StringUtils.isValidEmail) with a stricter domain (labels between single dots) and at most 64 characters before the @.
    /// </summary>
    public static string? Normalize(string? typed)
    {
        if (typed is null)
        {
            return null;
        }

        var trimmed = typed.Trim();
        var at = trimmed.LastIndexOf('@');
        if (trimmed.Length > MostLength || at < 1)
        {
            return null;
        }

        var address = trimmed[..at] + "@" + trimmed[(at + 1)..].ToLowerInvariant();
        return Form().IsMatch(address) ? address : null;
    }

    /// <summary>
    /// The address as the game shows it, the client's StringUtils.maskEmail: the first character, ***, the last character (only when there
    /// are more than two before the @), then the domain whole — <c>a***z@gmail.com</c>, <c>a***@gmail.com</c>.
    /// </summary>
    public static string Masked(string email)
    {
        ArgumentNullException.ThrowIfNull(email);
        var at = email.LastIndexOf('@');
        if (at < 1)
        {
            return "***";
        }

        var local = email[..at];
        var domain = email[(at + 1)..];
        return local.Length <= 2 ? local[0] + "***@" + domain : local[0] + "***" + local[^1] + "@" + domain;
    }

    /// <summary>cmd 100's <c>em</c>: the masked address, or "" for none.</summary>
    public static string Wire(string? email) => email is null ? string.Empty : Masked(email);

    [GeneratedRegex(@"^[A-Za-z0-9._%+-]{1,64}@[a-z0-9-]+(\.[a-z0-9-]+)*\.[a-z]{2,}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Form();
}
