using System.Security.Cryptography;
using System.Text;

namespace Games.TamHoa;

/// <summary>
/// The round's commitment (docs/cong/go88/HOP-DONG-TAM-HOA.md §7; the lead's, 2026-12-17): at the open the result is drawn with a key of
/// <see cref="KeyLength"/> characters, and the hash of <c>#&lt;sid&gt;{&lt;rs&gt;}&lt;key&gt;</c> is published (<c>11005 md5</c>); the
/// result's string comes out with <c>11006</c> (<c>rs.t</c>). The hash is SHA-256 — the client calls it SHA256 (Localization_DW.csv:6)
/// and its mock sends 64 hex —, though the wire's field keeps the name <c>md5</c>. The database holds the same formula as a CHECK.
/// </summary>
public static class Commitment
{
    /// <summary>How many characters a key has.</summary>
    public const int KeyLength = 32;

    /// <summary>What a key is made of: 62 characters, each drawn evenly.</summary>
    public const string KeyAlphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

    /// <summary>A fresh key: <see cref="KeyLength"/> characters of <see cref="KeyAlphabet"/>, each drawn on its own.</summary>
    public static string DrawKey(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var key = new char[KeyLength];
        for (var i = 0; i < key.Length; i++)
        {
            key[i] = KeyAlphabet[random.NextBelow(KeyAlphabet.Length)];
        }

        return new string(key);
    }

    public static bool IsKey(string? key) => key is { Length: KeyLength } && key.All(KeyAlphabet.Contains);

    /// <summary>The result's string, <c>rs.t</c>: <c>#&lt;counter&gt;{&lt;result&gt;}&lt;key&gt;</c>, e.g. <c>#1201{2}aZ09…</c>.</summary>
    public static string ResultText(long counter, int result, string key)
    {
        if (counter < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(counter), counter, "A round's number starts at 1.");
        }

        if (!Wheel.IsGate(result))
        {
            throw new ArgumentOutOfRangeException(nameof(result), result, "Not a gate.");
        }

        if (!IsKey(key))
        {
            throw new ArgumentException("Not a key.", nameof(key));
        }

        return $"#{counter}{{{result}}}{key}";
    }

    /// <summary>The published hash of <paramref name="text"/>: SHA-256 of its UTF-8, 64 hex in lower case.</summary>
    public static string HashOf(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>The hash a round of number <paramref name="counter"/> publishes for <paramref name="result"/> under <paramref name="key"/>.</summary>
    public static string Of(long counter, int result, string key) => HashOf(ResultText(counter, result, key));
}

/// <summary>
/// What decided a round's shown result — a column of the round, written by the close, never inferred (the lead's, 2026-12-17): only a
/// round of <see cref="Drawn"/> must match its commitment; the reconciliation skips the others, and only them
/// (docs/cong/go88/HOP-DONG-TAM-HOA.md §7, §8.3).
/// </summary>
public enum ResultSource : short
{
    /// <summary>The result drawn at the open, the one the hash commits to.</summary>
    Drawn = 1,

    /// <summary>The admin's set result (chỉnh cầu).</summary>
    AdminSet = 2,

    /// <summary>The admin's auto-lose.</summary>
    AutoLose = 3,

    /// <summary>The admin's jackpot pop: the result is the popped gate.</summary>
    Jackpot = 4,
}
