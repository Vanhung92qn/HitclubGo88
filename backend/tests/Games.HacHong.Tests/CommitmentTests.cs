using System.Security.Cryptography;
using System.Text;

namespace Games.HacHong.Tests;

/// <summary>The round's commitment (docs/cong/go88/HOP-DONG-HAC-HONG.md §7): the string, its hash and the key.</summary>
public sealed class CommitmentTests
{
    [Fact]
    public void The_result_string_names_the_round_its_cards_and_its_key()
    {
        var key = new string('A', Commitment.KeyLength);

        var text = Commitment.ResultText(1_201, Outcome.Of([4, 17, 33]), key);

        Assert.Equal($"#1201{{4,17,33}}{key}", text);
    }

    [Fact]
    public void The_cards_go_into_the_string_in_the_order_they_are_dealt()
    {
        var key = new string('z', Commitment.KeyLength);

        Assert.Equal($"#9{{33,4,17}}{key}", Commitment.ResultText(9, Outcome.Of([33, 4, 17]), key));
    }

    [Fact]
    public void The_hash_is_the_SHA_256_of_the_string_in_lower_case_hex()
    {
        var key = Commitment.DrawKey(new SeededSource(7));
        var hand = Outcome.Of([0, 1, 2]);
        var text = Commitment.ResultText(42, hand, key);

        var hash = Commitment.Of(42, hand, key);

        Assert.Equal(64, hash.Length);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))), hash);
        Assert.DoesNotContain(hash, char.IsUpper);
    }

    [Fact]
    public void A_key_is_thirty_two_characters_each_drawn_on_its_own()
    {
        var source = new ScriptedSource([.. Enumerable.Repeat(0, Commitment.KeyLength)]);

        var key = Commitment.DrawKey(source);

        Assert.Equal(Commitment.KeyLength, source.Asked);
        Assert.All(source.Bounds, bound => Assert.Equal(Commitment.KeyAlphabet.Length, bound));
        Assert.Equal(new string('0', Commitment.KeyLength), key);
        Assert.True(Commitment.IsKey(key));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!")]
    public void Anything_but_a_key_is_refused(string? key)
    {
        Assert.False(Commitment.IsKey(key));
        Assert.Throws<ArgumentException>(() => Commitment.ResultText(1, Outcome.Of([0, 1, 2]), key!));
    }

    [Fact]
    public void A_round_number_below_one_is_refused()
    {
        var key = new string('A', Commitment.KeyLength);

        Assert.Throws<ArgumentOutOfRangeException>(() => Commitment.ResultText(0, Outcome.Of([0, 1, 2]), key));
    }

    [Fact]
    public void Two_rounds_that_deal_the_same_cards_publish_different_hashes()
    {
        var hand = Outcome.Of([0, 1, 2]);
        var key = new string('A', Commitment.KeyLength);

        Assert.NotEqual(Commitment.Of(1, hand, key), Commitment.Of(2, hand, key));
        Assert.NotEqual(Commitment.Of(1, hand, key), Commitment.Of(1, hand, new string('B', Commitment.KeyLength)));
    }
}
