using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Games.TaiXiu.Md5;

/// <summary>
/// The commitment Tài Xỉu MD5 (the generation-B client's gid 101) lets a player check. Before the bets the client shows the
/// round's <c>md5</c> (TaiXiuMd5Controller.ts:777, updateMD5New :1024); with the result it shows the <c>rs</c> string it
/// was made from (:787, updateMD5Result :1048) and copies it on a tap (:1754-1755), so a player can hash it and compare.
/// The client reads <c>rs</c> as <c>^(.+?){(\d+-\d+-\d+)}(.+)$</c> (:1050): a head, the dice in braces, a tail.
/// <para>
/// BINDING, after the Sicbo precedent (docs/NHAT-KY.md 2026-12-10; V554's non-binding commitment was reverted by the
/// owner): the dice ARE in the hashed string, so the MD5 shown before the bets encodes the result. A result steered at the
/// close is shown with the dice it now has, and its string no longer hashes to the MD5 published at the open — steering is
/// detectable, a trade-off the owner accepted (docs/TINH-NANG-CHO-PHEP.md). Nothing here hides a steer.
/// </para>
/// <para>
/// The string is <c>"#" + sid + "{d1-d2-d3}" + key</c>: the head is the session the client already shows ("#sid"), the
/// tail a secret <see cref="KeyLength"/>-character key drawn at the open. The key is what keeps the dice secret until
/// the result: with 216 possible dice and a guessable key, a player could try them all against the MD5. Its alphabet has
/// no brace, so the client's pattern finds exactly one dice group. The MD5 is of the string's UTF-8 bytes, lowercase hex.
/// </para>
/// </summary>
public static partial class Md5Commitment
{
    /// <summary>Letters and digits: no brace, nothing a clipboard or a JSON string would alter.</summary>
    public const string KeyAlphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

    /// <summary>32 characters of 62: about 190 bits, beyond any search of the 216 dice.</summary>
    public const int KeyLength = 32;

    /// <summary>The head that names the session, as the client prints it next to the dice ("#" + sid).</summary>
    public const string SessionMark = "#";

    /// <summary>The dice as the client's pattern reads them between the braces: <c>"d1-d2-d3"</c>.</summary>
    public static string DiceString(Dice dice) => $"{dice.First}-{dice.Second}-{dice.Third}";

    /// <summary>The client's <c>rs</c>: <c>"#" + sid + "{d1-d2-d3}" + key</c>.</summary>
    public static string ResultString(long sid, Dice dice, string key)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sid);
        if (!IsKey(key))
        {
            throw new ArgumentException($"A key is {KeyLength} characters of the key alphabet.", nameof(key));
        }

        return $"{SessionMark}{sid}{{{DiceString(dice)}}}{key}";
    }

    public static bool IsKey(string? key) =>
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

    /// <summary>MD5 of the string's UTF-8 bytes, lowercase hex: what a player recomputes from the <c>rs</c> they copied.</summary>
    [SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "The client's own check: a player compares the MD5 shown before the bets with one they compute. It hides nothing — the key does — and decides nothing.")]
    public static string Md5Of(string resultString)
    {
        ArgumentNullException.ThrowIfNull(resultString);
        return Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(resultString)));
    }

    /// <summary>
    /// The dice the client's own pattern (TaiXiuMd5Controller.ts:1050) reads out of <paramref name="resultString"/>, or
    /// null when it does not match or a face is not 1 to 6.
    /// </summary>
    public static Dice? TryReadDice(string? resultString)
    {
        if (resultString is null || ClientPattern().Match(resultString) is not { Success: true } found)
        {
            return null;
        }

        var faces = found.Groups[2].Value.Split('-');
        if (faces.Length != 3 || faces.Any(face => face is not ("1" or "2" or "3" or "4" or "5" or "6")))
        {
            return null;
        }

        return new Dice(faces[0][0] - '0', faces[1][0] - '0', faces[2][0] - '0');
    }

    // The client's pattern, character for character; .NET reads the unquantified brace as a literal, as JavaScript does.
    [GeneratedRegex(@"^(.+?){(\d+-\d+-\d+)}(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex ClientPattern();
}

/// <summary>A source of uniform whole numbers, injected so the rules stay pure and tests can fix the draw.</summary>
public interface IRandomSource
{
    /// <summary>A whole number in [0, <paramref name="exclusiveMax"/>), each equally likely.</summary>
    int NextBelow(int exclusiveMax);
}

/// <summary>
/// The source for money (CLAUDE.md rule 15): the operating system's cryptographic generator. <c>GetInt32</c> draws by
/// rejection, so every value is exactly equally likely.
/// </summary>
public sealed class CryptoRandomSource : IRandomSource
{
    public int NextBelow(int exclusiveMax) => RandomNumberGenerator.GetInt32(exclusiveMax);
}
