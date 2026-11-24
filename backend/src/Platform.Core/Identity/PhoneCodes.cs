using System.Security.Cryptography;
using System.Text;

namespace Platform.Core.Identity;

/// <summary>
/// The 6-digit codes of the phone verification (docs/THIET-KE-XAC-MINH-SDT.md §6.5): drawn by the cryptographic generator, kept only as
/// SHA-256(salt || code) with a salt of their own, compared in constant time. A million codes do not resist someone who reads the
/// database; the hash keeps them out of every admin screen, dump and hand-typed query. A code is never logged.
/// </summary>
public static class PhoneCodes
{
    public const int Digits = 6;

    public const int SaltBytes = 16;

    private const int Space = 1_000_000;

    /// <summary>A new code, its zeros kept (<c>004217</c>).</summary>
    public static string NewCode() =>
        RandomNumberGenerator.GetInt32(0, Space).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);

    public static byte[] NewSalt() => RandomNumberGenerator.GetBytes(SaltBytes);

    public static byte[] Hash(ReadOnlySpan<byte> salt, string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (salt.Length != SaltBytes)
        {
            throw new ArgumentException("A code's salt is 16 bytes.", nameof(salt));
        }

        Span<byte> input = stackalloc byte[SaltBytes + Digits];
        salt.CopyTo(input);
        if (Encoding.ASCII.GetBytes(code, input[SaltBytes..]) != Digits)
        {
            throw new ArgumentException("A code is 6 digits.", nameof(code));
        }

        return SHA256.HashData(input);
    }

    /// <summary>
    /// The code a player typed (OTPPopup.ts:75-90 sends the box as typed, up to 15 characters), or null when it cannot be one: exactly
    /// six digits once the spaces around it are dropped.
    /// </summary>
    public static string? Read(string? typed)
    {
        var code = typed?.Trim();
        if (code is not { Length: Digits })
        {
            return null;
        }

        foreach (var c in code)
        {
            if (c is < '0' or > '9')
            {
                return null;
            }
        }

        return code;
    }

    /// <summary>Whether a well-formed code is the one stored, in constant time.</summary>
    public static bool Matches(ReadOnlySpan<byte> salt, ReadOnlySpan<byte> hash, string code) =>
        CryptographicOperations.FixedTimeEquals(Hash(salt, code), hash);
}
