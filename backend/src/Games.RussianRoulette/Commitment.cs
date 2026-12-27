using System.Security.Cryptography;
using System.Text;

namespace Games.RussianRoulette;

/// <summary>
/// The round's commitment (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §7): the result is drawn at the open with a key of
/// <see cref="KeyLength"/> characters, and the hash of <see cref="ResultText"/> is published right away (<c>8005 md5</c>), because
/// the client shows it all through the betting phase (T666/RRMD5.ts:50-62). The text itself comes out with the result
/// (<c>8006 rs.t</c>). The hash is SHA-256 — the client's own label (Localization_RR.csv:7 "Copy chuỗi SHA256 thành công!") —
/// though the wire's field keeps the name <c>md5</c>. The database holds the same formula as a CHECK.
/// <para>
/// 🔴 Unlike Tam Hoa's, the text's shape is not ours to choose: the client parses it
/// (scripts/T666/RRUtil.ts:32-44 <c>parseMD5Result</c>) with
/// <c>^#(\d+):___\[([^\]]+)\](?:___\[([^\]]+)\])?</c>, colours the first bracket red when its lower case holds "red" and green
/// otherwise, and drops what the match covers — so the key, in the second bracket, stays out of sight while the copy button still
/// hands over the whole string to hash again. A text that does not match is shown cut to 20 characters.
/// </para>
/// </summary>
public static class Commitment
{
    /// <summary>How many characters a key has.</summary>
    public const int KeyLength = 32;

    /// <summary>What a key is made of: 62 characters, each drawn evenly.</summary>
    public const string KeyAlphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

    /// <summary>The word the client's parser reads as red; any other leaves the line green.</summary>
    public const string RedWord = "RED";

    /// <summary>The word for the green gunman — the parser only has to not find <see cref="RedWord"/> in it.</summary>
    public const string GreenWord = "GREEN";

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

    /// <summary>The colour word of the gunman left standing.</summary>
    public static string WordOf(int colour) => colour switch
    {
        Entries.Red => RedWord,
        Entries.Green => GreenWord,
        _ => throw new ArgumentOutOfRangeException(nameof(colour), colour, "Not a gunman's gate."),
    };

    /// <summary>
    /// The result's string, <c>rs.t</c>: <c>#&lt;counter&gt;:___[RED - Viên đạn 3]___[&lt;key&gt;]</c>. The starter is not in it —
    /// the invariant (see <see cref="Outcome"/>) reads it back off the winner and the chamber.
    /// </summary>
    public static string ResultText(long counter, Outcome outcome, string key)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (counter < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(counter), counter, "A round's number starts at 1.");
        }

        if (!IsKey(key))
        {
            throw new ArgumentException("Not a key.", nameof(key));
        }

        return $"#{counter}:___[{WordOf(outcome.Winner)} - Viên đạn {outcome.Chamber}]___[{key}]";
    }

    /// <summary>The published hash of <paramref name="text"/>: SHA-256 of its UTF-8, 64 hex in lower case.</summary>
    public static string HashOf(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>The hash a round of number <paramref name="counter"/> publishes for <paramref name="outcome"/> under <paramref name="key"/>.</summary>
    public static string Of(long counter, Outcome outcome, string key) => HashOf(ResultText(counter, outcome, key));
}

/// <summary>
/// What decided a round's shown result — a column of the round, written by the close, never inferred
/// (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §7, §8.3; the lead's, 2026-12-27): only a round of <see cref="Drawn"/> must match its
/// commitment, and the reconciliation skips the others, and only them.
/// </summary>
public enum ResultSource : short
{
    /// <summary>The result drawn at the open, the one the hash commits to.</summary>
    Drawn = 1,

    /// <summary>The admin's set result (chỉnh cầu).</summary>
    AdminSet = 2,

    /// <summary>The admin's auto-lose.</summary>
    AutoLose = 3,

    /// <summary>The admin's jackpot pop: the live chamber is the popped gate.</summary>
    Jackpot = 4,
}
