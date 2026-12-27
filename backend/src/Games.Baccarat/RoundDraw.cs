using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Games.Baccarat;

/// <summary>
/// Everything a round's result is, drawn when the round OPENS (docs/THIET-KE-BACCARAT.md §0, decision 4): the client shows
/// the MD5 of the coup while it deals the cards face down, before it takes a bet, and the key that opens it with the result
/// (the rules image: "Nhà cái sẽ chia bài ở đầu phiên cược"). Nothing is drawn later by chance — what an admin lever replaces
/// at the close is another coup the levers' search drew (<see cref="CoupSearch"/>), and that round's MD5 no longer matches,
/// as accepted (docs/THIET-KE-ADMIN-CAN-THIEP.md §2.1).
/// </summary>
public sealed record RoundDraw
{
    public RoundDraw(Coup coup, string key, int keyIndex)
    {
        ArgumentNullException.ThrowIfNull(coup);
        Coup = coup;
        Key = Commitment.IsKey(key) ? key : throw new ArgumentException("A key is 37 characters of the key alphabet.", nameof(key));
        KeyIndex = Commitment.IsKeyIndex(keyIndex)
            ? keyIndex
            : throw new ArgumentOutOfRangeException(nameof(keyIndex), keyIndex, "The result goes in after one of the key's 37 characters.");
    }

    public Coup Coup { get; }

    /// <summary>The secret half of the commitment: never on the wire before the result.</summary>
    public string Key { get; }

    /// <summary>The client's <c>keyI</c>: the result is written into the key after its character at this index.</summary>
    public int KeyIndex { get; }

    /// <summary>What the client shows before the bets (the table's <c>md5</c>).</summary>
    public string Md5 => Commitment.Md5Of(Coup, Key, KeyIndex);

    /// <summary>
    /// Draws a round from <paramref name="random"/>, in order: the coup off a fresh shoe (<see cref="Shoe.Deal"/>), the 37
    /// characters of the key, then where the result goes into it.
    /// </summary>
    /// <param name="decks">How many decks the version's shoe holds (<see cref="BaccaratVariants.DecksOf"/>).</param>
    public static RoundDraw Draw(IRandomSource random, int decks)
    {
        ArgumentNullException.ThrowIfNull(random);
        var coup = Shoe.Deal(random, decks);
        var key = new StringBuilder(Commitment.KeyLength);
        for (var i = 0; i < Commitment.KeyLength; i++)
        {
            key.Append(Commitment.KeyAlphabet[random.NextBelow(Commitment.KeyAlphabet.Length)]);
        }

        return new RoundDraw(coup, key.ToString(), random.NextBelow(Commitment.KeyLength));
    }
}

/// <summary>
/// The commitment the client lets a player check: the result string <c>keyR</c> is written INTO the key, after its
/// character at <c>keyI</c> — <c>key[0..keyI] + keyR + key[keyI+1..]</c> — and its MD5 compared with the one shown before
/// the bets (MD53971.ts:111-126, BTMD5v2.ts:238-258 <c>_splitStringByIndex(key, keyI + 1)</c>; NOT Sicbo's
/// <c>keyR + "|" + key</c>). No live round exists to check against, so <c>keyR</c>'s form is the owner's
/// (2026-10-28, docs/THIET-KE-BACCARAT.md §10.Q5): the card numbers of each hand in deal order, Player first,
/// <c>"p1,p2[,p3]-b1,b2[,b3]"</c>. The key is 37 characters of the 85 the live Sicbo keys use (the same cc30 family).
/// </summary>
public static class Commitment
{
    /// <summary>The 85 printable characters of the live cc30 keys (Sicbo's, docs/HOP-DONG-SICBO.md §8).</summary>
    public const string KeyAlphabet = "!#$%&()*+,-0123456789;<=>@ABCDEFGHIJKLMNOPQRSTUVWXYZ[]^_abcdefghijklmnopqrstuvwxyz{}~";

    public const int KeyLength = 37;

    /// <summary>The client's <c>keyR</c>: the coup's card numbers, Player's hand then Banker's.</summary>
    public static string KeyROf(Coup coup)
    {
        ArgumentNullException.ThrowIfNull(coup);
        return string.Join(',', coup.Player.Select(card => card.Code)) + "-" + string.Join(',', coup.Banker.Select(card => card.Code));
    }

    public static bool IsKey(string? key) => key is { Length: KeyLength } && key.All(c => KeyAlphabet.Contains(c, StringComparison.Ordinal));

    public static bool IsKeyIndex(int keyIndex) => keyIndex is >= 0 and < KeyLength;

    /// <summary>What the player copies and hashes: the result written into the key after its character at <paramref name="keyIndex"/>.</summary>
    public static string Revealed(string keyR, string key, int keyIndex)
    {
        ArgumentNullException.ThrowIfNull(keyR);
        if (!IsKey(key))
        {
            throw new ArgumentException("A key is 37 characters of the key alphabet.", nameof(key));
        }

        if (!IsKeyIndex(keyIndex))
        {
            throw new ArgumentOutOfRangeException(nameof(keyIndex), keyIndex, "The result goes in after one of the key's 37 characters.");
        }

        return string.Concat(key.AsSpan(0, keyIndex + 1), keyR, key.AsSpan(keyIndex + 1));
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
