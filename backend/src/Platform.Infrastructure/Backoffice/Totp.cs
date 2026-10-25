using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// Time-based one-time passwords (RFC 6238) over HMAC-SHA1, 6 digits, 30-second steps — the defaults every
/// authenticator app (Google Authenticator, Authy, ...) assumes when it scans an <c>otpauth://</c> QR. Written on the
/// BCL's <see cref="HMACSHA1"/> rather than a package: the algorithm is small, fixed and testable against the RFC's own
/// vectors, and the repo adds no dependency it can write itself. Verification allows one step on each side of now (clock
/// skew) and never short-circuits, so it does not leak which step matched.
/// </summary>
public static class Totp
{
    /// <summary>160-bit secret, RFC 6238 §5.1's recommendation for SHA-1.</summary>
    public const int SecretBytes = 20;

    private const int Digits = 6;
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(30);

    public static byte[] NewSecret() => RandomNumberGenerator.GetBytes(SecretBytes);

    /// <summary>
    /// The counter (step) that <paramref name="code"/> matches for <paramref name="secret"/> at <paramref name="now"/>,
    /// allowing <paramref name="window"/> steps of clock skew on each side; <c>null</c> if none. Every step is tried (no
    /// short-circuit) so the time taken does not reveal which matched — the caller uses the step to reject a replay of an
    /// already-used code within its window (RFC 6238 §5.2).
    /// </summary>
    public static long? Match(byte[]? secret, string? code, DateTimeOffset now, int window = 1)
    {
        if (secret is null || secret.Length == 0 || code is null || code.Length != Digits)
        {
            return null;
        }

        var counter = (long)Math.Floor((now - DateTimeOffset.UnixEpoch) / Step);
        Span<byte> given = stackalloc byte[Digits];
        Encoding.ASCII.GetBytes(code, given);

        var matched = long.MinValue;
        Span<byte> candidate = stackalloc byte[Digits];
        for (var w = -window; w <= window; w++)
        {
            var step = counter + w;
            Encoding.ASCII.GetBytes(Code(secret, step), candidate);
            if (CryptographicOperations.FixedTimeEquals(candidate, given))
            {
                matched = step;
            }
        }

        return matched == long.MinValue ? null : matched;
    }

    /// <summary>
    /// Whether <paramref name="code"/> is valid at <paramref name="now"/>. Does NOT guard against replay — a login uses
    /// <see cref="Match"/> and records the step. Same constant-time guarantee.
    /// </summary>
    public static bool Verify(byte[]? secret, string? code, DateTimeOffset now, int window = 1) =>
        Match(secret, code, now, window) is not null;

    /// <summary>The <c>otpauth://totp</c> URI an authenticator reads from a QR, naming the issuer and account.</summary>
    public static string OtpAuthUri(string issuer, string account, byte[] secret)
    {
        ArgumentException.ThrowIfNullOrEmpty(issuer);
        ArgumentException.ThrowIfNullOrEmpty(account);
        ArgumentNullException.ThrowIfNull(secret);

        var label = $"{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(account)}";
        return $"otpauth://totp/{label}?secret={Base32(secret)}&issuer={Uri.EscapeDataString(issuer)}"
             + $"&algorithm=SHA1&digits={Digits}&period={(int)Step.TotalSeconds}";
    }

    /// <summary>The HOTP code for a counter (RFC 4226 §5.3). Internal so the tests can drive it by the RFC's vectors.</summary>
    internal static string Code(byte[] secret, long counter)
    {
        Span<byte> message = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(message, counter);

        Span<byte> mac = stackalloc byte[20];
        // RFC 6238 TOTP is DEFINED over HMAC-SHA1, and every authenticator app (Google Authenticator, ...) assumes it;
        // this is an interoperability requirement, not a security hash whose collision resistance is relied on.
#pragma warning disable CA5350 // Do not use weak cryptographic algorithms
        HMACSHA1.HashData(secret, message, mac);
#pragma warning restore CA5350

        // Dynamic truncation: the low nibble of the last byte picks a 4-byte window; its top bit is cleared.
        var offset = mac[^1] & 0x0f;
        var binary = ((mac[offset] & 0x7f) << 24)
                   | ((mac[offset + 1] & 0xff) << 16)
                   | ((mac[offset + 2] & 0xff) << 8)
                   | (mac[offset + 3] & 0xff);
        return (binary % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    /// <summary>RFC 4648 base32, upper-case, no padding — the alphabet authenticator apps read.</summary>
    private static string Base32(ReadOnlySpan<byte> data)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var builder = new StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                bits -= 5;
                builder.Append(alphabet[(buffer >> bits) & 0x1f]);
            }
        }

        if (bits > 0)
        {
            builder.Append(alphabet[(buffer << (5 - bits)) & 0x1f]);
        }

        return builder.ToString();
    }
}
