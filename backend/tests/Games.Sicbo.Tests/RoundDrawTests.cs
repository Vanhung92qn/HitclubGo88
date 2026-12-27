namespace Games.Sicbo.Tests;

/// <summary>
/// The result drawn at the open, and the BINDING commitment a player checks (the owner reverted V554 on 2026-12-10,
/// docs/HOP-DONG-SICBO.md §8): the MD5 is of keyR and key where keyR is the dice as "d1-d2-d3", so it encodes the result and
/// steering it at the close makes a player's recomputed MD5 no longer open.
/// </summary>
public sealed class RoundDrawTests
{
    [Theory]
    // Rounds #2767588, #2767571, #2767548 of the live game's history (docs/HOP-DONG-SICBO.md §8), copied as served: the keyR is
    // the dice as "d1-d2-d3", the key is 37 characters, and md5(keyR + "|" + key) is the published MD5 — the commitment binds to
    // the dice, so no other roll opens it.
    [InlineData("3-4-5", "b%S;94wj1w@CjUAxp]V8IGl3av[!SD-&ERhte", "05e0b2cc03c5c085e8351c8381fcea53")]
    [InlineData("3-4-6", "]P~Vw^(zoKAEt<hCj[Dp5a>zMvD3iA>RWhehB", "b539ca3640137d845da4dd45caca1f43")]
    [InlineData("4-3-3", "9Yy12>(kTruAY!*9}MY0_D~0lFUTsI,eHggz<", "fb9e053cf5d6210b40f6f10115dafc6a")]
    public void The_commitment_is_the_md5_of_the_dice_a_bar_and_the_key(string keyR, string key, string md5)
    {
        var dice = new Dice(keyR[0] - '0', keyR[2] - '0', keyR[4] - '0');
        Assert.Equal(keyR, Commitment.KeyROf(dice));
        Assert.True(Commitment.IsKeyR(keyR));
        Assert.True(Commitment.IsKey(key));
        Assert.Equal(md5, Commitment.Md5Of(keyR, key));

        var draw = new RoundDraw(dice, null, keyR, key);
        Assert.Equal(md5, draw.Md5);
        Assert.Equal(keyR, draw.KeyR);
    }

    [Fact]
    public void The_key_alphabet_is_85_printable_characters_without_the_separator()
    {
        Assert.Equal(85, Commitment.KeyAlphabet.Length);
        Assert.Equal(85, Commitment.KeyAlphabet.Distinct().Count());
        Assert.DoesNotContain('|', Commitment.KeyAlphabet);
        Assert.All(Commitment.KeyAlphabet, c => Assert.InRange(c, '!', '~'));
    }

    [Fact]
    public void The_commitment_lengths_are_the_binding_ones_and_the_v554_ones_still_read()
    {
        Assert.Equal(37, Commitment.KeyLength);
        Assert.Equal(5, Commitment.KeyRLength);
        Assert.Equal(52, Commitment.V554KeyLength);
        Assert.Equal(12, Commitment.V554KeyRLength);

        // A key is 37 characters (binding) or 52 (a V554-era round still read back), and nothing else; a keyR is 5 (the dice) or 12.
        Assert.True(Commitment.IsKey(new string('a', 37)));
        Assert.True(Commitment.IsKey(new string('a', 52)));
        Assert.False(Commitment.IsKey(new string('a', 36)));
        Assert.False(Commitment.IsKey(new string('a', 53)));
        Assert.True(Commitment.IsKeyR(new string('a', 5)));
        Assert.True(Commitment.IsKeyR(new string('a', 7)));
        Assert.True(Commitment.IsKeyR(new string('a', 12)));
        Assert.False(Commitment.IsKeyR(new string('a', 4)));
        Assert.False(Commitment.IsKeyR(new string('a', 6)));
        Assert.False(Commitment.IsKeyR(new string('a', 13)));
        Assert.Equal(7, Commitment.BracketedKeyRLength);
    }

    [Fact]
    public void A_version_that_brackets_its_keyr_commits_to_the_same_dice_written_in_brackets()
    {
        // Sicbo Dragon writes the visible half "[d1-d2-d3]" (docs/cong/go88/HOP-DONG-SICBO-DRAGON.md §7.2-7.3), because its history
        // popup splits one field at exactly 7 characters. The hash is still of keyR + "|" + key, with the dice in it.
        Assert.Equal("[5-3-6]", Commitment.KeyROf(new Dice(5, 3, 6), bracketed: true));
        Assert.Equal(Commitment.BracketedKeyRLength, Commitment.KeyROf(new Dice(5, 3, 6), bracketed: true).Length);
        Assert.True(Commitment.IsKeyR(Commitment.KeyROf(new Dice(5, 3, 6), bracketed: true)));
        Assert.Equal("5-3-6", Commitment.KeyROf(new Dice(5, 3, 6)));

        var draws = DiceThenBonus.Concat(Enumerable.Repeat(0, Commitment.KeyLength)).ToArray();
        var bracketed = RoundDraw.Draw(new BonusTests.ScriptedSource(draws), BonusOdds.Approved, bracketedKeyR: true);
        var plain = RoundDraw.Draw(new BonusTests.ScriptedSource(draws), BonusOdds.Approved);
        Assert.Equal("[2-2-5]", bracketed.KeyR);
        Assert.Equal((plain.Dice, plain.Bonus, plain.Key), (bracketed.Dice, bracketed.Bonus, bracketed.Key));
        Assert.Equal(Commitment.Md5Of("[2-2-5]", bracketed.Key), bracketed.Md5);

        // It binds as the plain one does: no other roll, written the same way, opens it.
        Assert.NotEqual(bracketed.Md5, plain.Md5);
        Assert.NotEqual(bracketed.Md5, Commitment.Md5Of(Commitment.KeyROf(new Dice(2, 2, 6), bracketed: true), bracketed.Key));
    }

    private static readonly int[] DiceThenBonus = [1, 1, 4, 0, 1, 50];

    [Fact]
    public void A_draw_takes_the_dice_then_the_bonus_then_the_key_and_the_keyr_is_the_dice()
    {
        // Dice 2-2-5 (draws 1, 1, 4); a bonus (chance 0 < 300) on the second eligible winning gate, Cặp 2-5 (25), ×5 (pick 50
        // of 100: past ×2's 40); then the 37 key characters, each the first of the alphabet. The keyR is the dice, not a draw.
        var draws = DiceThenBonus.Concat(Enumerable.Repeat(0, Commitment.KeyLength)).ToArray();
        var draw = RoundDraw.Draw(new BonusTests.ScriptedSource(draws), BonusOdds.Approved);

        Assert.Equal(new Dice(2, 2, 5), draw.Dice);
        Assert.Equal(new RoundBonus(25, 5), draw.Bonus);
        Assert.Equal("2-2-5", draw.KeyR);
        Assert.Equal(Commitment.KeyROf(draw.Dice), draw.KeyR);
        Assert.Equal(new string('!', Commitment.KeyLength), draw.Key);
        Assert.Equal(Commitment.Md5Of(draw.KeyR, draw.Key), draw.Md5);
    }

    [Fact]
    public void Cryptographic_draws_are_well_formed()
    {
        var random = new CryptoRandomSource();
        for (var i = 0; i < 500; i++)
        {
            var draw = RoundDraw.Draw(random, BonusOdds.Approved);
            Assert.True(Commitment.IsKeyR(draw.KeyR));
            Assert.True(Commitment.IsKey(draw.Key));
            Assert.Matches("^[0-9a-f]{32}$", draw.Md5);
        }
    }

    [Fact]
    public void A_drawn_keyr_is_the_dice_so_the_commitment_binds_to_them()
    {
        // The keyR is the dice as "d1-d2-d3" (5 characters), so the MD5 encodes the result — the whole point of the binding
        // commitment: reading the result off a round's MD5 is exactly recomputing it from the dice and seeing it open.
        var random = new CryptoRandomSource();
        for (var i = 0; i < 500; i++)
        {
            var draw = RoundDraw.Draw(random, BonusOdds.Approved);
            Assert.Equal($"{draw.Dice.First}-{draw.Dice.Second}-{draw.Dice.Third}", draw.KeyR);
            Assert.Equal(Commitment.KeyRLength, draw.KeyR.Length);
        }
    }

    [Fact]
    public void Steering_the_dice_changes_the_commitment_so_the_published_md5_no_longer_opens()
    {
        // The binding guarantee, at the unit: the MD5 is of the dice. A round opened on one roll commits to it; any OTHER roll,
        // as a steered close lays, has a DIFFERENT MD5 with the same key — so a player who recomputes it from the result the
        // board now shows finds the published MD5 does not open (docs/HOP-DONG-SICBO.md §8).
        var opened = RoundDraw.Draw(new CryptoRandomSource(), BonusOdds.Approved);
        var published = opened.Md5;
        foreach (var dice in new[] { new Dice(1, 1, 1), new Dice(6, 6, 6), new Dice(2, 3, 5) })
        {
            if (Commitment.KeyROf(dice) == opened.KeyR)
            {
                continue;
            }

            Assert.NotEqual(published, Commitment.Md5Of(Commitment.KeyROf(dice), opened.Key));
        }
    }

    [Fact]
    public void A_draw_with_a_bonus_the_dice_do_not_win_or_a_bad_keyr_or_key_cannot_exist()
    {
        var keyR = Commitment.KeyROf(new Dice(2, 2, 5));
        var key = new string('a', Commitment.KeyLength);
        Assert.Throws<ArgumentException>(() => new RoundDraw(new Dice(2, 2, 5), new RoundBonus(3, 2), keyR, key));
        Assert.Throws<ArgumentException>(() => new RoundDraw(new Dice(2, 2, 5), null, keyR, key[1..]));
        Assert.Throws<ArgumentException>(() => new RoundDraw(new Dice(2, 2, 5), null, keyR, key[1..] + "|"));
        Assert.Throws<ArgumentException>(() => new RoundDraw(new Dice(2, 2, 5), null, keyR[1..], key));
        Assert.Throws<ArgumentException>(() => new RoundDraw(new Dice(2, 2, 5), null, keyR[1..] + "|", key));
        Assert.False(Commitment.IsKey(null));
        Assert.False(Commitment.IsKeyR(null));
    }
}
