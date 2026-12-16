using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Games.LoDe.Md5;

/// <summary>
/// The commitment of a Lô Đề Siêu Tốc MD5 draw (canonical id 2303; docs/cong/go88/HOP-DONG-LO-DE.md §7): the sheet is drawn when the draw
/// OPENS, and the client is shown <c>md5</c> before any ticket (frames 100 and 200); with the result it is shown <c>origin</c>, the string
/// the md5 was made from, which a player can copy and hash (SC:3677-3690). The client never hashes it itself.
/// <para>
/// <c>origin</c> is <c>"#" + draw key + "{" + the 27 numbers in layout order joined by "-" + "}" + key</c>: the draw's own id first,
/// the northern sheet (special, first, second ×2, third ×6, fourth ×4, fifth ×6, sixth ×3, seventh ×4) in braces, then a secret
/// <see cref="KeyLength"/>-character key drawn at the open — what keeps the sheet secret until the close. The key's alphabet has no brace
/// and no dash. The md5 is of the string's UTF-8 bytes, lowercase hex. A sheet once committed never changes (V680 holds it to its md5),
/// so the <c>origin</c> of a closed draw always hashes to the md5 published at its open.
/// </para>
/// </summary>
public static class LoDeMd5Commitment
{
    /// <summary>Letters and digits: no brace, no dash, nothing a clipboard or a JSON string would alter.</summary>
    public const string KeyAlphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

    /// <summary>32 characters of 62: about 190 bits, beyond any search of the sheets.</summary>
    public const int KeyLength = 32;

    /// <summary>The string the md5 is of: <c>"#" + drawKey + "{n1-n2-…-n27}" + key</c>.</summary>
    public static string Origin(string drawKey, PrizeSheet sheet, string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(drawKey);
        ArgumentNullException.ThrowIfNull(sheet);
        if (!ReferenceEquals(sheet.Layout, SheetLayout.North))
        {
            throw new ArgumentException("A Siêu Tốc MD5 sheet is the North's 27 numbers.", nameof(sheet));
        }

        if (!IsKey(key))
        {
            throw new ArgumentException($"A key is {KeyLength} characters of the key alphabet.", nameof(key));
        }

        return $"#{drawKey}{{{string.Join('-', sheet.Numbers)}}}{key}";
    }

    public static bool IsKey([NotNullWhen(true)] string? key) =>
        key is { Length: KeyLength } && key.All(c => KeyAlphabet.Contains(c, StringComparison.Ordinal));

    /// <summary>A cryptographic draw of the key, character by character (CLAUDE.md rule 15).</summary>
    public static string DrawKey(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var chars = new StringBuilder(KeyLength);
        for (var i = 0; i < KeyLength; i++)
        {
            chars.Append(KeyAlphabet[random.NextBelow(KeyAlphabet.Length)]);
        }

        return chars.ToString();
    }

    /// <summary>MD5 of the string's UTF-8 bytes, lowercase hex: what a player recomputes from the <c>origin</c> they copied.</summary>
    [SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "The client's own check: a player compares the md5 shown before the tickets with one they compute. It hides nothing — the key does — and decides nothing.")]
    public static string Md5Of(string origin)
    {
        ArgumentNullException.ThrowIfNull(origin);
        return Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(origin)));
    }
}
