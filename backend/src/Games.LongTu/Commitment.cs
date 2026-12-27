using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Games.LongTu;

/// <summary>
/// The round's commitment (docs/cong/go88/HOP-DONG-LONG-TU.md §7, the shape Tam Hoa's §7 set): at the open the eight cards are dealt with a
/// key of <see cref="KeyLength"/> characters, and the hash of <c>#&lt;sid&gt;{&lt;blue&gt;|&lt;red&gt;}&lt;key&gt;</c> is published
/// (<c>15005 md5</c>); the string itself comes out with <c>15006</c> (<c>rs.t</c>). The hash is SHA-256 — the client calls it SHA256
/// (Localization_LongTu.csv:3, the label at T595/LongTuController.ts:810-825) —, though the wire's field keeps the name <c>md5</c>. The
/// database holds the same formula as a CHECK.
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

    /// <summary>
    /// The result's string, <c>rs.t</c>: <c>#&lt;counter&gt;{&lt;blue's cards&gt;|&lt;red's cards&gt;}&lt;key&gt;</c>, the cards as their
    /// codes, blue first — e.g. <c>#1201{8,0,4,3|1,12,5,11}aZ09…</c>. Always the cards DEALT at the open, the ones the hash names: a round a
    /// lever steered shows other cards and carries its <see cref="ResultSource"/> (contract §7).
    /// </summary>
    public static string ResultText(long counter, Deal drawn, string key)
    {
        ArgumentNullException.ThrowIfNull(drawn);
        if (counter < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(counter), counter, "A round's number starts at 1.");
        }

        if (!IsKey(key))
        {
            throw new ArgumentException("Not a key.", nameof(key));
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"#{counter}{{{Joined(drawn.Blue)}|{Joined(drawn.Red)}}}{key}");
    }

    /// <summary>A side's cards as the string has them: the codes, comma separated, in the order they are turned over.</summary>
    public static string Joined(IReadOnlyList<int> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        return string.Join(",", cards.Select(card => card.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>The published hash of <paramref name="text"/>: SHA-256 of its UTF-8, 64 hex in lower case.</summary>
    public static string HashOf(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>The hash a round of number <paramref name="counter"/> publishes for <paramref name="drawn"/> under <paramref name="key"/>.</summary>
    public static string Of(long counter, Deal drawn, string key) => HashOf(ResultText(counter, drawn, key));
}
