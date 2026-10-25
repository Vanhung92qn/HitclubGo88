using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Games.XocDia;

/// <summary>
/// Everything a round's result is, drawn when the round OPENS (the owner chose provably-fair MD5 commit-reveal, 2026-10-15):
/// the client shows the MD5 of the result before it takes a bet, and the key that opens it with the result at the finish.
/// Nothing is drawn later, so nothing can be chosen after the bets are seen — by anybody (CLAUDE.md rule 15).
/// Whether a room SHOWS the MD5 is per-room (Chu Tước and Huyền Vũ show it; Hoàng Kim Long and Bạch Hổ do not), but every
/// room draws its result the same fair way — not showing the MD5 only hides the display, it opens no door.
/// </summary>
public sealed record RoundDraw
{
    public RoundDraw(Coins coins, string key)
    {
        Coins = coins;
        Key = Commitment.IsKey(key) ? key : throw new ArgumentException($"A key is {Commitment.KeyLength} characters of the key alphabet.", nameof(key));
    }

    public Coins Coins { get; }

    /// <summary>The secret half of the commitment: never on the wire before the result.</summary>
    public string Key { get; }

    /// <summary>What the client shows before the bets (the table's <c>md5</c>).</summary>
    public string Md5 => Commitment.Md5Of(Coins, Key);

    /// <summary>What the finish reveals so a player can check the MD5: <c>keyR + "|" + key</c>.</summary>
    public string Reveal => Commitment.RevealOf(Coins, Key);

    /// <summary>Draws a round from <paramref name="random"/>: the four coins, then the key.</summary>
    public static RoundDraw Draw(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var coins = Coins.Roll(random);
        var key = new StringBuilder(Commitment.KeyLength);
        for (var i = 0; i < Commitment.KeyLength; i++)
        {
            key.Append(Commitment.KeyAlphabet[random.NextBelow(Commitment.KeyAlphabet.Length)]);
        }

        return new RoundDraw(coins, key.ToString());
    }
}

/// <summary>
/// The commitment a player can check: before the bets the server shows <c>md5(keyR + "|" + key)</c>; at the finish it
/// reveals <c>keyR + "|" + key</c>, so the player hashes it and compares. <c>keyR</c> is the four coin faces as
/// <c>"c1-c2-c3-c4"</c> (0 = red, 1 = white); the key is <see cref="KeyLength"/> random characters. Server-defined — the
/// client only displays it, it does not verify (XocDiaTuLinhMd5Loader shows and copies, no hashing) — so the exact format
/// is ours to set; confirm it against what the client shows when wiring. MD5 is the client's own transparency check: it
/// hides nothing (the key does) and decides nothing.
/// </summary>
public static class Commitment
{
    /// <summary>The characters a key is made of: digits and letters, the separator <c>|</c> not among them.</summary>
    public const string KeyAlphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

    public const int KeyLength = 32;

    public const string Separator = "|";

    /// <summary>The result half: the four coin faces as the finish reveals them (0 = red, 1 = white).</summary>
    public static string KeyROf(Coins coins) =>
        $"{(int)coins.First}-{(int)coins.Second}-{(int)coins.Third}-{(int)coins.Fourth}";

    public static bool IsKey(string? key) =>
        key is { Length: KeyLength } && key.All(c => KeyAlphabet.Contains(c, StringComparison.Ordinal));

    /// <summary>What the finish reveals: <c>keyR + "|" + key</c>, the string whose MD5 is the commitment.</summary>
    public static string RevealOf(Coins coins, string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return KeyROf(coins) + Separator + key;
    }

    /// <summary>MD5 of <c>keyR + "|" + key</c>, lowercase hex.</summary>
    [SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "The client's own transparency check: a player compares the MD5 shown before the bets with a hash they take themselves. It hides nothing — the key does — and decides nothing.")]
    public static string Md5Of(Coins coins, string key)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(RevealOf(coins, key)));
        return Convert.ToHexStringLower(hash);
    }
}
