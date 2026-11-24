namespace Platform.Core.Identity;

/// <summary>
/// Vietnamese mobile numbers, the only ones the phone verification takes (owner, 2026-10-18; docs/THIET-KE-XAC-MINH-SDT.md §6.3). The
/// stored form is 84 followed by the 9 digits of the number (identity.phone_* CHECK '^84[35789][0-9]{8}$'); a player reads it as 0 and
/// the 9 digits; the wire (cmd 100 <c>ph</c>, <c>data.phone</c>) only ever carries it masked.
/// </summary>
public static class PhoneNumbers
{
    /// <summary>The country code of Viet Nam, as the stored form starts.</summary>
    public const string CountryCode = "84";

    /// <summary>The digits of a number after its country code or its leading 0.</summary>
    public const int NationalDigits = 9;

    /// <summary>What the profile shows of a number: the last five characters (ProfilesPopup.ts:432-437 stars all the others).</summary>
    public const int ShownDigits = 5;

    /// <summary>
    /// The stored form of a number a player typed, or Telegram sent (with or without '+'), or null when it is not a Vietnamese mobile
    /// number. The client appends the typed text to the URL without encoding it (GameHTTPNetwork.ts:28), so a '+' arrives as a space:
    /// spaces, dots, dashes and brackets are dropped, then a leading '+' or 00. What is left must be 84 or 0 followed by 9 digits, the
    /// first of them 3, 5, 7, 8 or 9 — the mobile prefixes since 2018 (03x, 05x, 07x, 08x, 09x); a landline (02x) is refused.
    /// </summary>
    public static string? Normalize(string? raw)
    {
        if (raw is null || raw.Length > 32)
        {
            return null;
        }

        Span<char> digits = stackalloc char[32];
        var count = 0;
        var plus = false;
        foreach (var c in raw)
        {
            if (c is ' ' or '.' or '-' or '(' or ')' or '\t')
            {
                continue;
            }

            if (c == '+' && count == 0 && !plus)
            {
                plus = true;
                continue;
            }

            if (c is < '0' or > '9')
            {
                return null;
            }

            digits[count++] = c;
        }

        ReadOnlySpan<char> number = digits[..count];
        if (!plus && number.StartsWith("00", StringComparison.Ordinal))
        {
            number = number[2..];
        }

        scoped ReadOnlySpan<char> national;
        if (number.Length == CountryCode.Length + NationalDigits && number.StartsWith(CountryCode, StringComparison.Ordinal))
        {
            national = number[CountryCode.Length..];
        }
        else if (!plus && number.Length == 1 + NationalDigits && number[0] == '0')
        {
            national = number[1..];
        }
        else
        {
            return null;
        }

        return national[0] is '3' or '5' or '7' or '8' or '9' ? string.Concat(CountryCode, national) : null;
    }

    /// <summary>The number as a player writes it: 0 and the 9 digits.</summary>
    public static string Local(string stored)
    {
        CheckStored(stored);
        return string.Concat("0", stored.AsSpan(CountryCode.Length));
    }

    /// <summary>
    /// The number as the wire carries it: the last five digits of its local form, the rest stars (<c>*****45678</c>) — exactly what the
    /// profile shows of the full number (ProfilesPopup.ts:432-437), so the full number never leaves the server.
    /// </summary>
    public static string Masked(string stored)
    {
        var local = Local(stored);
        return string.Concat(new string('*', local.Length - ShownDigits), local.AsSpan(local.Length - ShownDigits));
    }

    /// <summary>The <c>ph</c> of every cmd 100: the masked number, or "" for none (ProfilesPopup.ts:428-441 calls .length: never null).</summary>
    public static string Wire(string? stored) => stored is null ? string.Empty : Masked(stored);

    /// <summary>The number as the bot writes it to its owner: the first two and last three digits of its local form (<c>09•••••678</c>).</summary>
    public static string Hinted(string stored)
    {
        var local = Local(stored);
        return string.Concat(local.AsSpan(0, 2), new string('•', local.Length - 5), local.AsSpan(local.Length - 3));
    }

    private static void CheckStored(string stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        if (Normalize(stored) != stored)
        {
            throw new ArgumentException("Not a stored phone number.", nameof(stored));
        }
    }
}
