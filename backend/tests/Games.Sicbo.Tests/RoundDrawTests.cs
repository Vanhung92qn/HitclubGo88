namespace Games.Sicbo.Tests;

/// <summary>
/// The result drawn at the open, and the NON-BINDING commitment a player checks (V554, docs/HOP-DONG-SICBO.md §8): the MD5 is
/// of keyR and key — two random strings that do not encode the dice — so steering the result at the close leaves it opening.
/// </summary>
public sealed class RoundDrawTests
{
    [Theory]
    // Rounds #2767588, #2767571, #2767548 of the live game's history (docs/HOP-DONG-SICBO.md §8), copied as served: a round
    // opened before V554 has the dice as its keyR ("d1-d2-d3") and a 37-character key. The formula md5(keyR + "|" + key) is
    // unchanged by V554, so every published MD5 — old and new — still opens. The dice passed below are arbitrary: the
    // commitment does not depend on them, which is the whole point.
    [InlineData("3-4-5", "b%S;94wj1w@CjUAxp]V8IGl3av[!SD-&ERhte", "05e0b2cc03c5c085e8351c8381fcea53")]
    [InlineData("3-4-6", "]P~Vw^(zoKAEt<hCj[Dp5a>zMvD3iA>RWhehB", "b539ca3640137d845da4dd45caca1f43")]
    [InlineData("4-3-3", "9Yy12>(kTruAY!*9}MY0_D~0lFUTsI,eHggz<", "fb9e053cf5d6210b40f6f10115dafc6a")]
    public void The_commitment_is_the_md5_of_the_keyr_a_bar_and_the_key(string keyR, string key, string md5)
    {
        Assert.True(Commitment.IsKeyR(keyR));
        Assert.True(Commitment.IsKey(key));
        Assert.Equal(md5, Commitment.Md5Of(keyR, key));
        Assert.Equal(md5, new RoundDraw(new Dice(6, 6, 5), null, keyR, key).Md5);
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
    public void The_commitment_lengths_are_the_current_ones_and_the_legacy_ones()
    {
        Assert.Equal(52, Commitment.KeyLength);
        Assert.Equal(12, Commitment.KeyRLength);
        Assert.Equal(37, Commitment.LegacyKeyLength);
        Assert.Equal(5, Commitment.LegacyKeyRLength);

        // A key is 52 characters since V554, 37 before it, and nothing else; a keyR is 12 since, 5 before it (6-6-6), and nothing else.
        Assert.True(Commitment.IsKey(new string('a', 52)));
        Assert.True(Commitment.IsKey(new string('a', 37)));
        Assert.False(Commitment.IsKey(new string('a', 36)));
        Assert.False(Commitment.IsKey(new string('a', 53)));
        Assert.True(Commitment.IsKeyR(new string('a', 12)));
        Assert.True(Commitment.IsKeyR(new string('a', 5)));
        Assert.False(Commitment.IsKeyR(new string('a', 4)));
        Assert.False(Commitment.IsKeyR(new string('a', 13)));
    }

    private static readonly int[] DiceThenBonus = [1, 1, 4, 0, 1, 50];

    [Fact]
    public void A_draw_takes_the_dice_then_the_bonus_then_the_keyr_then_the_key()
    {
        // Dice 2-2-5 (draws 1, 1, 4); a bonus (chance 0 < 300) on the second eligible winning gate, Cặp 2-5 (25), ×5 (pick 50
        // of 100: past ×2's 40); then the 12 keyR characters and the 52 key characters, each the first of the alphabet.
        var draws = DiceThenBonus.Concat(Enumerable.Repeat(0, Commitment.KeyRLength + Commitment.KeyLength)).ToArray();
        var draw = RoundDraw.Draw(new BonusTests.ScriptedSource(draws), BonusOdds.Approved);

        Assert.Equal(new Dice(2, 2, 5), draw.Dice);
        Assert.Equal(new RoundBonus(25, 5), draw.Bonus);
        Assert.Equal(new string('!', Commitment.KeyRLength), draw.KeyR);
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
    public void A_drawn_keyr_is_a_random_code_of_its_own_length_not_the_dice()
    {
        // The visible keyR of a round opened since V554 is 12 characters of the key alphabet — never the dice as "d1-d2-d3"
        // (5 characters at most), so nobody reads the result off it before it is shown.
        var random = new CryptoRandomSource();
        for (var i = 0; i < 500; i++)
        {
            var draw = RoundDraw.Draw(random, BonusOdds.Approved);
            Assert.Equal(Commitment.KeyRLength, draw.KeyR.Length);
            Assert.NotEqual($"{draw.Dice.First}-{draw.Dice.Second}-{draw.Dice.Third}", draw.KeyR);
        }
    }

    [Fact]
    public void Steering_the_dice_leaves_the_published_md5_opening()
    {
        // The non-binding guarantee, at the unit: a round is opened with its keyR and key; re-drawing the SAME round with any
        // other dice and bonus — as a steered close does — never touches the MD5 the player copied, because it is of keyR and
        // key alone (docs/HOP-DONG-SICBO.md §8).
        var opened = RoundDraw.Draw(new CryptoRandomSource(), BonusOdds.Approved);
        var published = opened.Md5;
        foreach (var dice in new[] { new Dice(1, 1, 1), new Dice(6, 6, 6), new Dice(2, 3, 5) })
        {
            var steered = new RoundDraw(dice, dice.Total == 3 ? null : new RoundBonus(Gates.Winning(dice)[0], 2), opened.KeyR, opened.Key);
            Assert.NotEqual(opened.Dice, steered.Dice);
            Assert.Equal(published, steered.Md5);
        }
    }

    [Fact]
    public void A_draw_with_a_bonus_the_dice_do_not_win_or_a_bad_keyr_or_key_cannot_exist()
    {
        var keyR = new string('b', Commitment.KeyRLength);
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
