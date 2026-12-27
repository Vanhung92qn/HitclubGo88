using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Games.Sicbo;

/// <summary>
/// Everything a round's result is, drawn when the round OPENS (docs/THIET-KE-SICBO.md §0): the client is shown the MD5 of
/// the commitment before it takes a bet, and the key that opens it with the result. The commitment is BINDING (the owner
/// reverted V554 on 2026-12-10, docs/HOP-DONG-SICBO.md §8): the MD5 is of <c>keyR + "|" + key</c> where keyR is the dice
/// drawn at the open as <c>"d1-d2-d3"</c>, so it encodes the result. An admin lever that steers the result at the close
/// (<see cref="CloseLevers"/>) cannot touch the published MD5 — it stays bound to the dice drawn at the open — so a player
/// who recomputes it from the result the board now shows finds it no longer opens: steering is detectable by design, a
/// legitimate virtual-coin sandbox trade-off (docs/TINH-NANG-CHO-PHEP.md). The dice are a cryptographic draw (CLAUDE.md
/// rule 15). Nothing is drawn after the open, so nothing can be chosen after the bets are seen — by anybody.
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
        KeyR = Commitment.IsKeyR(keyR) ? keyR : throw new ArgumentException("A keyR is the key alphabet: the dice \"d1-d2-d3\" (5 characters), bracketed \"[d1-d2-d3]\" (7), or a V554-era round's 12.", nameof(keyR));
        Key = Commitment.IsKey(key) ? key : throw new ArgumentException("A key is the key alphabet, 37 characters (or a V554-era round's 52).", nameof(key));
    }

    public Dice Dice { get; }

    public RoundBonus? Bonus { get; }

    /// <summary>
    /// The visible half of the commitment: the dice drawn at the open as <c>"d1-d2-d3"</c> (<see cref="Commitment.KeyROf"/>),
    /// so the MD5 binds to the result. Stored in <c>key_r</c> and never changed; a round steered at the close keeps here the
    /// dice it committed to while the board shows the steered result — which is how a player's recomputed MD5 reveals the
    /// steer. (A round opened 2026-12-08..10 under V554 holds 12 random characters here instead: its MD5 did not bind to the
    /// dice. Such rounds are still read back and still open with the value their player copied.)
    /// </summary>
    public string KeyR { get; }

    /// <summary>The secret half of the commitment: never on the wire before the result.</summary>
    public string Key { get; }

    /// <summary>What the client shows before the bets (the table's <c>md5</c>): <c>MD5(keyR + "|" + key)</c>, lowercase hex.</summary>
    public string Md5 => Commitment.Md5Of(KeyR, Key);

    /// <summary>
    /// Draws a round from <paramref name="random"/>, in order: the three dice, the bonus (<see cref="BonusDraw.Draw"/>), the
    /// <see cref="Commitment.KeyLength"/> characters of the key. The keyR is the dice (<see cref="Commitment.KeyROf"/>), not
    /// a draw, so the MD5 binds to them.
    /// </summary>
    /// <param name="bracketedKeyR">
    /// The version writes its keyR in brackets, <c>"[d1-d2-d3]"</c> (<see cref="SicboVariant.BracketedKeyR"/>): what the
    /// client of that version shows and copies. The commitment is the same either way — the dice ARE the visible half —, only
    /// its spelling differs, and it is fixed here at the open and never rewritten.
    /// </param>
    public static RoundDraw Draw(IRandomSource random, BonusOdds odds, bool bracketedKeyR = false)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(odds);
        var dice = Dice.Roll(random);
        var bonus = BonusDraw.Draw(dice, odds, random);
        var key = Commitment.DrawString(random, Commitment.KeyLength);
        return new RoundDraw(dice, bonus, Commitment.KeyROf(dice, bracketedKeyR), key);
    }
}

/// <summary>
/// The commitment the client lets a player check (help_info_luatchoi.png, "MD5 - minh bạch tuyệt đối"): the player copies
/// <c>keyR + keyS + key</c> (MD53979.ts:126-130) and compares its MD5 with the one shown before the bets. BINDING (the owner
/// reverted V554 on 2026-12-10): keyR is the dice as <c>"d1-d2-d3"</c>, so the MD5 encodes the result and steering it at the
/// close makes a player's recomputed MD5 no longer open (docs/HOP-DONG-SICBO.md §8). keyS is <c>"|"</c>; the key is
/// <see cref="KeyLength"/> characters of the 85 printable ones the live game used; the MD5 is lowercase hex. Checked on the
/// live game's 100-round history: 100 of 100 matched. A round opened 2026-12-08..10 under V554 had a 12-character random keyR
/// and a 52-character key; both lengths are still accepted so its published MD5 still opens.
/// </summary>
public static class Commitment
{
    /// <summary>The 85 characters every key of the live game's 100-round history was made of — the separator <c>|</c> not among them.</summary>
    public const string KeyAlphabet = "!#$%&()*+,-0123456789;<=>@ABCDEFGHIJKLMNOPQRSTUVWXYZ[]^_abcdefghijklmnopqrstuvwxyz{}~";

    /// <summary>The characters a round draws for its key (the binding commitment, as before V554).</summary>
    public const int KeyLength = 37;

    /// <summary>The length of a keyR: the dice as <c>"d1-d2-d3"</c> (6-6-6 is 5 characters).</summary>
    public const int KeyRLength = 5;

    /// <summary>
    /// The length of a BRACKETED keyR, <c>"[d1-d2-d3]"</c> — 7 characters, the dice being single digits. Sicbo Dragon's
    /// client shows the visible half in brackets and its history popup splits one field at exactly 7
    /// (docs/cong/go88/HOP-DONG-SICBO-DRAGON.md §7.2-7.3, BTMD5.js:133-197, HistoryPopup3998.js:551-559), so that version
    /// commits to the dice written that way (<see cref="SicboVariant.BracketedKeyR"/>). Nothing else changes: the hash is
    /// still of <c>keyR + "|" + key</c>, and the dice are still in it.
    /// </summary>
    public const int BracketedKeyRLength = 7;

    /// <summary>The key length of a round opened 2026-12-08..10 under V554's non-binding commitment, still read back from the DB.</summary>
    public const int V554KeyLength = 52;

    /// <summary>The keyR length of a V554-era round: 12 random characters (a binding round's keyR is the dice, 5).</summary>
    public const int V554KeyRLength = 12;

    /// <summary>The client's keyS.</summary>
    public const string Separator = "|";

    /// <summary>
    /// The client's keyR: the dice as the result shows them — <c>"[d1-d2-d3]"</c> when the version brackets them
    /// (<see cref="BracketedKeyRLength"/>), <c>"d1-d2-d3"</c> otherwise.
    /// </summary>
    public static string KeyROf(Dice dice, bool bracketed = false) =>
        bracketed ? $"[{dice.First}-{dice.Second}-{dice.Third}]" : $"{dice.First}-{dice.Second}-{dice.Third}";

    public static bool IsKey(string? key) =>
        key is { Length: KeyLength or V554KeyLength } && key.All(c => KeyAlphabet.Contains(c, StringComparison.Ordinal));

    public static bool IsKeyR(string? keyR) =>
        keyR is { Length: KeyRLength or BracketedKeyRLength or V554KeyRLength } && keyR.All(c => KeyAlphabet.Contains(c, StringComparison.Ordinal));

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
