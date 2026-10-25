namespace Games.Sicbo.Tests;

/// <summary>The result drawn at the open, and the commitment a player checks against the live game's own rounds.</summary>
public sealed class RoundDrawTests
{
    [Theory]
    // Rounds #2767588, #2767571, #2767548 of the live game's history (docs/HOP-DONG-SICBO.md §8), copied as served.
    [InlineData(3, 4, 5, "b%S;94wj1w@CjUAxp]V8IGl3av[!SD-&ERhte", "05e0b2cc03c5c085e8351c8381fcea53")]
    [InlineData(3, 4, 6, "]P~Vw^(zoKAEt<hCj[Dp5a>zMvD3iA>RWhehB", "b539ca3640137d845da4dd45caca1f43")]
    [InlineData(4, 3, 3, "9Yy12>(kTruAY!*9}MY0_D~0lFUTsI,eHggz<", "fb9e053cf5d6210b40f6f10115dafc6a")]
    public void The_commitment_is_the_live_games_md5_of_the_dice_a_bar_and_the_key(int first, int second, int third, string key, string md5)
    {
        var dice = new Dice(first, second, third);
        Assert.Equal($"{first}-{second}-{third}", Commitment.KeyROf(dice));
        Assert.True(Commitment.IsKey(key));
        Assert.Equal(md5, Commitment.Md5Of(dice, key));
        Assert.Equal(md5, new RoundDraw(dice, null, key).Md5);
    }

    [Fact]
    public void The_key_alphabet_is_85_printable_characters_without_the_separator()
    {
        Assert.Equal(85, Commitment.KeyAlphabet.Length);
        Assert.Equal(85, Commitment.KeyAlphabet.Distinct().Count());
        Assert.DoesNotContain('|', Commitment.KeyAlphabet);
        Assert.All(Commitment.KeyAlphabet, c => Assert.InRange(c, '!', '~'));
    }

    private static readonly int[] DiceThenBonus = [1, 1, 4, 0, 1, 50];

    [Fact]
    public void A_draw_takes_the_dice_then_the_bonus_then_the_key()
    {
        // Dice 2-2-5 (draws 1, 1, 4); a bonus (chance 0 < 300) on the second eligible winning gate, Cặp 2-5 (25), ×5
        // (pick 50 of 100: past ×2's 40); then 37 key characters, each the first of the alphabet.
        var draws = DiceThenBonus.Concat(Enumerable.Repeat(0, Commitment.KeyLength)).ToArray();
        var draw = RoundDraw.Draw(new BonusTests.ScriptedSource(draws), BonusOdds.Approved);

        Assert.Equal(new Dice(2, 2, 5), draw.Dice);
        Assert.Equal(new RoundBonus(25, 5), draw.Bonus);
        Assert.Equal(new string('!', Commitment.KeyLength), draw.Key);
        Assert.Equal(Commitment.Md5Of(draw.Dice, draw.Key), draw.Md5);
    }

    [Fact]
    public void Cryptographic_draws_are_well_formed()
    {
        var random = new CryptoRandomSource();
        for (var i = 0; i < 500; i++)
        {
            var draw = RoundDraw.Draw(random, BonusOdds.Approved);
            Assert.True(Commitment.IsKey(draw.Key));
            Assert.Matches("^[0-9a-f]{32}$", draw.Md5);
        }
    }

    [Fact]
    public void A_draw_with_a_bonus_the_dice_do_not_win_or_a_bad_key_cannot_exist()
    {
        var key = new string('a', Commitment.KeyLength);
        Assert.Throws<ArgumentException>(() => new RoundDraw(new Dice(2, 2, 5), new RoundBonus(3, 2), key));
        Assert.Throws<ArgumentException>(() => new RoundDraw(new Dice(2, 2, 5), null, key[1..]));
        Assert.Throws<ArgumentException>(() => new RoundDraw(new Dice(2, 2, 5), null, key[1..] + "|"));
        Assert.False(Commitment.IsKey(null));
    }
}
