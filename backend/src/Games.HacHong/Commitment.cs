using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Games.HacHong;

/// <summary>
/// The round's commitment (docs/cong/go88/HOP-DONG-HAC-HONG.md §7, the Tam Hoa pattern): at the open the cards are drawn with a key of
/// <see cref="KeyLength"/> characters, and the hash of <c>#&lt;sid&gt;{&lt;c1,c2,c3&gt;}&lt;key&gt;</c> is published (<c>5005 md5</c>);
/// the string itself comes out with <c>5006</c> (<c>rs.t</c>). The hash is SHA-256 — the client calls it SHA256
/// (assets/subgames/hachong/_frompack/Localization_HacHong.csv, CopyMd5Success) —, though the wire's field keeps the name
/// <c>md5</c>. The database holds the same formula as a CHECK.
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

    /// <summary>The result's string, <c>rs.t</c>: <c>#&lt;counter&gt;{&lt;c1,c2,c3&gt;}&lt;key&gt;</c>, e.g. <c>#1201{4,17,33}aZ09…</c>.</summary>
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

        var cards = string.Join(",", outcome.Cards.Select(card => card.ToString(CultureInfo.InvariantCulture)));
        return $"#{counter}{{{cards}}}{key}";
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
/// What decided a round's shown cards — a column of the round, written by the close, never inferred: only a round of
/// <see cref="Drawn"/> must match its commitment; the reconciliation skips the others, and only them
/// (docs/cong/go88/HOP-DONG-HAC-HONG.md §7, §8.3).
/// </summary>
public enum ResultSource : short
{
    /// <summary>The cards drawn at the open, the ones the hash commits to.</summary>
    Drawn = 1,

    /// <summary>The admin's set result (chỉnh cầu).</summary>
    AdminSet = 2,

    /// <summary>The admin's auto-lose.</summary>
    AutoLose = 3,

    /// <summary>The admin's jackpot pop: a straight flush of the popped suit.</summary>
    Jackpot = 4,
}

/// <summary>
/// How a round ends on the wire (<c>rs.tc</c>), which only decides how the dealer turns the third card
/// (assets/subgames/hachong/scripts/T120/HHCardResult.ts:122-130, HHDealer.ts:280-297). No money hangs on it.
/// </summary>
public enum EndGameType
{
    /// <summary>Turned one after another.</summary>
    Normal = 0,

    /// <summary>The third card turned slowly: it could still have made a straight flush (<see cref="Outcome.IsDramaticThirdCard"/>).</summary>
    DramaticCard = 1,

    /// <summary>The admin's jackpot pop: the slow turn and the pool's show.</summary>
    Jackpot = 2,
}

/// <summary>Which of the three ends a round has, read off its cards and whether the admin popped the pool.</summary>
public static class EndGameTypes
{
    public static EndGameType Of(Outcome outcome, bool popped)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (popped)
        {
            return EndGameType.Jackpot;
        }

        return outcome.IsDramaticThirdCard ? EndGameType.DramaticCard : EndGameType.Normal;
    }
}
