using System.Buffers.Text;
using System.Security.Cryptography;

namespace Platform.Core.Identity;

/// <summary>
/// The start code of one phone request: the payload of <c>https://t.me/&lt;bot&gt;?start=&lt;code&gt;</c>, which the game's "MỞ TELEGRAM"
/// opens (docs/THIET-KE-XAC-MINH-SDT.md §2.8, client patch #64). 24 bytes of the cryptographic RNG written in base64url: 32 characters of
/// <c>A–Z a–z 0–9 _ -</c>, as Telegram allows a start payload (at most 64). Only <see cref="HashOf"/> is stored; the code itself goes to
/// the game's answer and nowhere else, never to a log.
/// </summary>
public static class PhoneStarts
{
    public const int Bytes = 24;

    /// <summary>The length of a code: base64url of <see cref="Bytes"/> bytes, no padding.</summary>
    public const int Length = 32;

    /// <summary>The fixed payload the bot's link carried before the codes (patch #63), and still carries from a client without #64.</summary>
    public const string Plain = "otp";

    /// <summary>
    /// The link the generation-B popup opens for a request (package 4): <c>https://t.me/&lt;bot&gt;?start=&lt;code&gt;</c>, built here
    /// because that popup has no name of the bot of its own. Nothing is escaped and nothing needs to be — a Telegram username is
    /// letters, digits and underscores, and a code is base64url.
    /// </summary>
    public static string LinkTo(string botUsername, string start) => $"https://t.me/{botUsername}?start={start}";

    /// <summary>A new code and the hash to keep of it.</summary>
    public static (string Code, byte[] Hash) New()
    {
        var bytes = RandomNumberGenerator.GetBytes(Bytes);
        return (Base64Url.EncodeToString(bytes), SHA256.HashData(bytes));
    }

    /// <summary>The stored hash of <paramref name="code"/>, or null when it cannot be one of ours (so nothing is looked up for it).</summary>
    public static byte[]? HashOf(string? code)
    {
        if (code is null || code.Length != Length)
        {
            return null;
        }

        foreach (var c in code)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_')
            {
                return null;
            }
        }

        var bytes = new byte[Bytes];
        return Base64Url.TryDecodeFromChars(code, bytes, out var written) && written == Bytes ? SHA256.HashData(bytes) : null;
    }

    /// <summary>
    /// The payload of a /start the bot received (<c>/start &lt;payload&gt;</c>, what Telegram sends for a deep link), or null for any other
    /// text and for a bare /start. The payload is whatever follows: <see cref="HashOf"/> decides whether it is a code.
    /// </summary>
    public static string? PayloadOf(string? text)
    {
        const string command = "/start ";
        if (text is null || !text.StartsWith(command, StringComparison.Ordinal))
        {
            return null;
        }

        var payload = text[command.Length..].Trim();
        return payload.Length == 0 ? null : payload;
    }
}
