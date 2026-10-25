using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Games.XocDia.Tests;

public sealed class RoundDrawTests
{
    [Fact]
    public void Draw_takes_the_four_coins_then_the_key_from_the_source()
    {
        // Four coins (1,0,1,0), then 32 key characters (indices into the alphabet).
        var indices = new int[4 + Commitment.KeyLength];
        indices[0] = 1;
        indices[1] = 0;
        indices[2] = 1;
        indices[3] = 0;
        for (var i = 0; i < Commitment.KeyLength; i++)
        {
            indices[4 + i] = i % Commitment.KeyAlphabet.Length;
        }

        var draw = RoundDraw.Draw(new ScriptedRandom(indices));

        Assert.Equal(new Coins(CoinFace.White, CoinFace.Red, CoinFace.White, CoinFace.Red), draw.Coins);
        Assert.True(Commitment.IsKey(draw.Key));
        Assert.Equal(Commitment.KeyLength, draw.Key.Length);
    }

    [Fact]
    public void Key_r_is_the_four_faces_with_red_zero_and_white_one()
    {
        Assert.Equal("0-0-0-0", Commitment.KeyROf(new Coins(CoinFace.Red, CoinFace.Red, CoinFace.Red, CoinFace.Red)));
        Assert.Equal("1-1-1-1", Commitment.KeyROf(new Coins(CoinFace.White, CoinFace.White, CoinFace.White, CoinFace.White)));
        Assert.Equal("1-0-1-0", Commitment.KeyROf(new Coins(CoinFace.White, CoinFace.Red, CoinFace.White, CoinFace.Red)));
    }

    [Fact]
    public void Reveal_is_key_r_then_separator_then_key()
    {
        var coins = new Coins(CoinFace.White, CoinFace.Red, CoinFace.Red, CoinFace.Red);
        var key = new string('A', Commitment.KeyLength);
        Assert.Equal("1-0-0-0|" + key, Commitment.RevealOf(coins, key));
        Assert.Equal("1-0-0-0|" + key, new RoundDraw(coins, key).Reveal);
    }

    [Fact]
    [SuppressMessage("Security", "CA5351:Do Not Use Broken Cryptographic Algorithms", Justification = "Oracle for the client's own transparency check; hides and decides nothing.")]
    public void The_md5_hashes_exactly_the_reveal_string()
    {
        var coins = new Coins(CoinFace.White, CoinFace.White, CoinFace.Red, CoinFace.Red);
        var key = new string('z', Commitment.KeyLength);

        // Oracle: hash keyR + "|" + key with MD5 independently and compare.
        var expected = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes("1-1-0-0|" + key)));
        Assert.Equal(expected, Commitment.Md5Of(coins, key));
        Assert.Equal(expected, new RoundDraw(coins, key).Md5);
        Assert.Matches("^[0-9a-f]{32}$", Commitment.Md5Of(coins, key));
    }

    [Fact]
    public void A_different_result_or_key_gives_a_different_commitment()
    {
        var key = new string('K', Commitment.KeyLength);
        var otherKey = new string('L', Commitment.KeyLength);
        var md5s = new HashSet<string>();
        foreach (var coins in AllResults.Outcomes())
        {
            md5s.Add(Commitment.Md5Of(coins, key));
        }

        // Sixteen distinct results give sixteen distinct commitments, and the key matters too.
        Assert.Equal(16, md5s.Count);
        var allRed = new Coins(CoinFace.Red, CoinFace.Red, CoinFace.Red, CoinFace.Red);
        Assert.NotEqual(Commitment.Md5Of(allRed, key), Commitment.Md5Of(allRed, otherKey));
    }

    [Theory]
    [InlineData("")]
    [InlineData("tooshort")]
    [InlineData("aaaaaaaaaaaaaaaa aaaaaaaaaaaaaaa")] // 32 chars, but a space is not in the alphabet
    public void A_key_is_thirty_two_alphanumeric_characters(string key)
    {
        Assert.False(Commitment.IsKey(key));
        Assert.Throws<ArgumentException>(() => new RoundDraw(new Coins(CoinFace.Red, CoinFace.Red, CoinFace.Red, CoinFace.Red), key));
    }
}
