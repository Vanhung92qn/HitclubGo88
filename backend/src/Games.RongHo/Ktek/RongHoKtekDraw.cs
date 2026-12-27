using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Games.RongHo.Ktek;

/// <summary>
/// Everything a round's result is, drawn when the round OPENS: the client shows the MD5 of the coup before it takes a bet
/// (subgames/ktek_rng_3919/scripts/T398/MD53919.js) and reveals the key with the result when the round ends. Nothing is drawn
/// later by chance — what auto-lose or the admin's set result replaces at the close is another coup, and that round's MD5 no
/// longer matches, as accepted for the other non-binding tables (docs/THIET-KE-ADMIN-CAN-THIEP.md §2.1).
/// </summary>
public sealed record RongHoKtekDraw
{
    public RongHoKtekDraw(Coup coup, string key, int keyIndex)
    {
        Coup = coup;
        Key = RongHoKtekCommitment.IsKey(key) ? key : throw new ArgumentException("A key is 37 characters of the key alphabet.", nameof(key));
        KeyIndex = RongHoKtekCommitment.IsKeyIndex(keyIndex)
            ? keyIndex
            : throw new ArgumentOutOfRangeException(nameof(keyIndex), keyIndex, "The result goes into the key before one of its 37 characters.");
    }

    public Coup Coup { get; }

    /// <summary>The secret half of the commitment: never on the wire before the result.</summary>
    public string Key { get; }

    /// <summary>The client's <c>keyI</c>: the result is written into the key BEFORE its character at this index.</summary>
    public int KeyIndex { get; }

    /// <summary>The client's <c>keyR</c>: what the result reads as inside the key.</summary>
    public string KeyR => RongHoKtekCommitment.KeyROf(Coup);

    /// <summary>What the client shows before the bets (the table's <c>md5</c>).</summary>
    public string Md5 => RongHoKtekCommitment.Md5Of(Coup, Key, KeyIndex);

    /// <summary>
    /// Draws a round from <paramref name="random"/>, in order: the coup off a fresh one-deck shoe
    /// (<see cref="RongHoKtekShoe.Deal"/>), the 37 characters of the key, then where the result goes into it.
    /// </summary>
    public static RongHoKtekDraw Draw(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var coup = RongHoKtekShoe.Deal(random);
        var key = new StringBuilder(RongHoKtekCommitment.KeyLength);
        for (var i = 0; i < RongHoKtekCommitment.KeyLength; i++)
        {
            key.Append(RongHoKtekCommitment.KeyAlphabet[random.NextBelow(RongHoKtekCommitment.KeyAlphabet.Length)]);
        }

        return new RongHoKtekDraw(coup, key.ToString(), random.NextBelow(RongHoKtekCommitment.KeyLength));
    }

    /// <summary>The same round with another coup — what a forced result keeps: the key and its index, so the reveal still parses.</summary>
    public RongHoKtekDraw With(Coup coup) => new(coup, Key, KeyIndex);
}

/// <summary>
/// The commitment the client lets a player check: the result string <c>keyR</c> is written INTO the key, BEFORE its character
/// at <c>keyI</c> — <c>key[0..keyI] + keyR + key[keyI..]</c> — and the MD5 of that compared with the one shown before the bets.
/// <para>
/// 🔴 The split is at <c>keyI</c> itself: MD53919.js:188 calls <c>_splitStringByIndex(key, keyI)</c> and
/// MD53919.js:252 is <c>[t.slice(0, e), t.slice(e)]</c>, then line 191 joins <c>first + keyR + second</c>. Baccarat Kim Tài's
/// BTMD5v2 splits at <c>keyI + 1</c> and Sicbo hashes <c>keyR + "|" + key</c> — three different schemes in one socket; copying
/// either of the others here makes every hash the player checks come out wrong.
/// </para>
/// <para>
/// No live round exists to read <c>keyR</c>'s form off, so it is the project's (docs/cong/go88/HOP-DONG-RONG-HO-3919.md §7):
/// the two card numbers of this bundle's own wire, the Dragon's then the Tiger's, joined by a hyphen — "25-7". The key is 37
/// characters of the 85 the live cc30 keys use (the same socket family).
/// </para>
/// </summary>
public static class RongHoKtekCommitment
{
    /// <summary>The 85 printable characters of the live cc30 keys (Sicbo's, docs/HOP-DONG-SICBO.md §8).</summary>
    public const string KeyAlphabet = "!#$%&()*+,-0123456789;<=>@ABCDEFGHIJKLMNOPQRSTUVWXYZ[]^_abcdefghijklmnopqrstuvwxyz{}~";

    public const int KeyLength = 37;

    /// <summary>The client's <c>keyR</c>: the Dragon's card number, a hyphen, the Tiger's.</summary>
    public static string KeyROf(Coup coup) =>
        $"{RongHoKtekCards.Code(coup.DragonCard)}-{RongHoKtekCards.Code(coup.TigerCard)}";

    public static bool IsKey(string? key) => key is { Length: KeyLength } && key.All(c => KeyAlphabet.Contains(c, StringComparison.Ordinal));

    public static bool IsKeyIndex(int keyIndex) => keyIndex is >= 0 and < KeyLength;

    /// <summary>What the player copies and hashes: the result written into the key before its character at <paramref name="keyIndex"/>.</summary>
    public static string Revealed(string keyR, string key, int keyIndex)
    {
        ArgumentNullException.ThrowIfNull(keyR);
        if (!IsKey(key))
        {
            throw new ArgumentException("A key is 37 characters of the key alphabet.", nameof(key));
        }

        if (!IsKeyIndex(keyIndex))
        {
            throw new ArgumentOutOfRangeException(nameof(keyIndex), keyIndex, "The result goes into the key before one of its 37 characters.");
        }

        return string.Concat(key.AsSpan(0, keyIndex), keyR, key.AsSpan(keyIndex));
    }

    /// <summary>MD5 of the revealed string, lowercase hex.</summary>
    [SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "The client's own check: a player compares the MD5 shown before the bets with md5hashgenerator.com. It hides nothing — the key does — and decides nothing.")]
    public static string Md5Of(Coup coup, string key, int keyIndex)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(Revealed(KeyROf(coup), key, keyIndex)));
        return Convert.ToHexStringLower(hash);
    }
}
