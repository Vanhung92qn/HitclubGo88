using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Games.Sicbo;

/// <summary>
/// Everything a round's result is, drawn when the round OPENS (docs/THIET-KE-SICBO.md §0): the client is shown the MD5 of
/// the commitment before it takes a bet. The commitment is NON-BINDING (owner 2026-12-08, docs/HOP-DONG-SICBO.md §8): the
/// MD5 is of <c>keyR + "|" + key</c>, two random strings that do NOT encode the dice, so an admin lever may steer the
/// result at the close (<see cref="CloseLevers"/>) and the MD5 the player copies still opens with the published value —
/// the lab's own goal (docs/TINH-NANG-CHO-PHEP.md). The dice are a cryptographic draw (CLAUDE.md rule 15).
/// </summary>
public sealed record RoundDraw
{
    public RoundDraw(Dice dice, RoundBonus? bonus, string keyR, string key)
    {
        if (bonus is { } given && !Gates.Winning(dice).Contains(given.GateId))
        {
            throw new ArgumentException($"The bonus fell on gate {given.GateId}, which {dice} does not win.", nameof(bonus));
        }

        Dice = dice;
        Bonus = bonus;
        KeyR = Commitment.IsKeyR(keyR) ? keyR : throw new ArgumentException("A keyR is the key alphabet, 12 characters (or a legacy round's 5).", nameof(keyR));
        Key = Commitment.IsKey(key) ? key : throw new ArgumentException("A key is the key alphabet, 52 characters (or a legacy round's 37).", nameof(key));
    }

    public Dice Dice { get; }

    public RoundBonus? Bonus { get; }

    /// <summary>
    /// The visible half of the commitment: a random string that looks like an encoded result code, on the wire only with the
    /// result. It does NOT encode the dice, so steering the result leaves the MD5 unchanged. Legacy rounds (opened before
    /// V554) hold the dice as <c>"d1-d2-d3"</c> here, backfilled by the migration so their MD5 still opens.
    /// </summary>
    public string KeyR { get; }

    /// <summary>The secret half of the commitment: never on the wire before the result.</summary>
    public string Key { get; }

    /// <summary>What the client shows before the bets (the table's <c>md5</c>): <c>MD5(keyR + "|" + key)</c>, lowercase hex.</summary>
    public string Md5 => Commitment.Md5Of(KeyR, Key);

    /// <summary>
    /// Draws a round from <paramref name="random"/>, in order: the three dice, the bonus (<see cref="BonusDraw.Draw"/>), the
    /// keyR (<see cref="Commitment.KeyRLength"/> characters), the key (<see cref="Commitment.KeyLength"/> characters).
    /// </summary>
    public static RoundDraw Draw(IRandomSource random, BonusOdds odds)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(odds);
        var dice = Dice.Roll(random);
        var bonus = BonusDraw.Draw(dice, odds, random);
        var keyR = Commitment.DrawString(random, Commitment.KeyRLength);
        var key = Commitment.DrawString(random, Commitment.KeyLength);
        return new RoundDraw(dice, bonus, keyR, key);
    }
}

/// <summary>
/// The commitment the client lets a player check (help_info_luatchoi.png, "MD5 - minh bạch tuyệt đối"): the player copies
/// <c>keyR + keyS + key</c> (MD53979.ts:126-130) and compares its MD5 with the one shown before the bets. NON-BINDING since
/// V554 (owner 2026-12-08): keyR and key are two random strings that do NOT encode the dice, so steering the result at the
/// close leaves the published MD5 opening (docs/HOP-DONG-SICBO.md §8). keyS is <c>"|"</c>; keyR is <see cref="KeyRLength"/>
/// characters, the key <see cref="KeyLength"/>, both drawn from the same 85 printable ones the live game used; the MD5 is
/// lowercase hex. Legacy rounds (opened before V554) keep keyR as the dice <c>"d1-d2-d3"</c> and a 37-character key, so
/// their published MD5 still opens.
/// </summary>
public static class Commitment
{
    /// <summary>The 85 characters every key of the live game's 100-round history was made of — the separator <c>|</c> not among them.</summary>
    public const string KeyAlphabet = "!#$%&()*+,-0123456789;<=>@ABCDEFGHIJKLMNOPQRSTUVWXYZ[]^_abcdefghijklmnopqrstuvwxyz{}~";

    /// <summary>The characters a round opened since V554 draws for its key.</summary>
    public const int KeyLength = 52;

    /// <summary>The characters a round opened since V554 draws for its keyR (the random result code the player sees).</summary>
    public const int KeyRLength = 12;

    /// <summary>The key length of a round opened before V554 (<c>"d1-d2-d3"</c> keyR, 37 key).</summary>
    public const int LegacyKeyLength = 37;

    /// <summary>The longest keyR of a round opened before V554: the dice as <c>"d1-d2-d3"</c> (6-6-6 is 5 characters).</summary>
    public const int LegacyKeyRLength = 5;

    /// <summary>The client's keyS.</summary>
    public const string Separator = "|";

    public static bool IsKey(string? key) =>
        key is { Length: KeyLength or LegacyKeyLength } && key.All(c => KeyAlphabet.Contains(c, StringComparison.Ordinal));

    public static bool IsKeyR(string? keyR) =>
        keyR is { Length: KeyRLength or LegacyKeyRLength } && keyR.All(c => KeyAlphabet.Contains(c, StringComparison.Ordinal));

    /// <summary>A cryptographic draw of <paramref name="length"/> characters from <see cref="KeyAlphabet"/> (CLAUDE.md rule 15).</summary>
    public static string DrawString(IRandomSource random, int length)
    {
        ArgumentNullException.ThrowIfNull(random);
        var chars = new StringBuilder(length);
        for (var i = 0; i < length; i++)
        {
            chars.Append(KeyAlphabet[random.NextBelow(KeyAlphabet.Length)]);
        }

        return chars.ToString();
    }

    /// <summary>MD5 of <c>keyR + "|" + key</c>, lowercase hex — exactly what the client's check recomputes.</summary>
    [SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "The client's own check: a player compares the MD5 shown before the bets with md5hashgenerator.com. It hides nothing — the key does — and decides nothing.")]
    public static string Md5Of(string keyR, string key)
    {
        ArgumentNullException.ThrowIfNull(keyR);
        ArgumentNullException.ThrowIfNull(key);
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(keyR + Separator + key));
        return Convert.ToHexStringLower(hash);
    }
}
