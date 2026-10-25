using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Games.Sicbo;

/// <summary>
/// Everything a round's result is, drawn when the round OPENS (docs/THIET-KE-SICBO.md §0, decision 2): the client shows
/// the MD5 of the result before it takes a bet, and the key that opens it with the result. Nothing is drawn later, so
/// nothing can be chosen after the bets are seen — by anybody (CLAUDE.md rule 15).
/// </summary>
public sealed record RoundDraw
{
    public RoundDraw(Dice dice, RoundBonus? bonus, string key)
    {
        if (bonus is { } given && !Gates.Winning(dice).Contains(given.GateId))
        {
            throw new ArgumentException($"The bonus fell on gate {given.GateId}, which {dice} does not win.", nameof(bonus));
        }

        Dice = dice;
        Bonus = bonus;
        Key = Commitment.IsKey(key) ? key : throw new ArgumentException("A key is 37 characters of the key alphabet.", nameof(key));
    }

    public Dice Dice { get; }

    public RoundBonus? Bonus { get; }

    /// <summary>The secret half of the commitment: never on the wire before the result.</summary>
    public string Key { get; }

    /// <summary>What the client shows before the bets (the table's <c>md5</c>).</summary>
    public string Md5 => Commitment.Md5Of(Dice, Key);

    /// <summary>
    /// Draws a round from <paramref name="random"/>, in order: the three dice, the bonus (<see cref="BonusDraw.Draw"/>),
    /// the 37 characters of the key.
    /// </summary>
    public static RoundDraw Draw(IRandomSource random, BonusOdds odds)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(odds);
        var dice = Dice.Roll(random);
        var bonus = BonusDraw.Draw(dice, odds, random);
        var key = new StringBuilder(Commitment.KeyLength);
        for (var i = 0; i < Commitment.KeyLength; i++)
        {
            key.Append(Commitment.KeyAlphabet[random.NextBelow(Commitment.KeyAlphabet.Length)]);
        }

        return new RoundDraw(dice, bonus, key.ToString());
    }
}

/// <summary>
/// The commitment the client lets a player check (help_info_luatchoi.png, "MD5 - minh bạch tuyệt đối"): the player copies
/// <c>keyR + keyS + key</c> (MD53979.ts:126-130) and compares its MD5 with the one shown before the bets. Checked on the
/// live game's 100-round history: keyR is the dice as <c>"d1-d2-d3"</c>, keyS is <c>"|"</c>, the key 37 characters drawn
/// from 85 printable ones, the MD5 lowercase hex — 100 of 100 matched (docs/HOP-DONG-SICBO.md §8).
/// </summary>
public static class Commitment
{
    /// <summary>The 85 characters every key of the live game's 100-round history was made of — the separator <c>|</c> not among them.</summary>
    public const string KeyAlphabet = "!#$%&()*+,-0123456789;<=>@ABCDEFGHIJKLMNOPQRSTUVWXYZ[]^_abcdefghijklmnopqrstuvwxyz{}~";

    public const int KeyLength = 37;

    /// <summary>The client's keyS.</summary>
    public const string Separator = "|";

    /// <summary>The client's keyR: the dice as the result shows them.</summary>
    public static string KeyROf(Dice dice) => $"{dice.First}-{dice.Second}-{dice.Third}";

    public static bool IsKey(string? key) => key is { Length: KeyLength } && key.All(c => KeyAlphabet.Contains(c, StringComparison.Ordinal));

    /// <summary>MD5 of <c>keyR + "|" + key</c>, lowercase hex.</summary>
    [SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "The client's own check: a player compares the MD5 shown before the bets with md5hashgenerator.com. It hides nothing — the key does — and decides nothing.")]
    public static string Md5Of(Dice dice, string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(KeyROf(dice) + Separator + key));
        return Convert.ToHexStringLower(hash);
    }
}
