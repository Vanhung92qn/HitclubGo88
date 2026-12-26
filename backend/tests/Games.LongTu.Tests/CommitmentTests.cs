namespace Games.LongTu.Tests;

/// <summary>
/// The commitment (docs/cong/go88/HOP-DONG-LONG-TU.md §7): the string <c>#&lt;sid&gt;{&lt;blue&gt;|&lt;red&gt;}&lt;key&gt;</c> and its
/// SHA-256, the vectors computed apart (Python's hashlib) so the formula — the same one the database holds as a CHECK — cannot drift from
/// both at once.
/// </summary>
public sealed class CommitmentTests
{
    private const string Key = "aZ09bY18cX27dW36eV45fU54gT63hS72";

    public static TheoryData<long, int[], int[], string, string> Vectors => new()
    {
        {
            1201, [8, 0, 4, 3], [1, 12, 5, 11], Key,
            "d099f2e8f6260f611c172615008a3696b015252aa2d061c047a24ab17e6ad1c7"
        },
        {
            1, [0, 1, 2, 3], [4, 5, 6, 7], "00000000000000000000000000000000",
            "0b4244d6ce7f5e896029ceac1d01c89d80d2cb37c80bf8d96c4f9fca6eb45fad"
        },
        {
            9_007_199_254_740_991, [51, 50, 49, 48], [47, 46, 45, 44], "zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz",
            "818581d1ef2c0a249199ced2ab49863d4a47e8c863e0d23a5d88926609072729"
        },
    };

    [Theory]
    [MemberData(nameof(Vectors))]
    public void The_hash_is_the_SHA_256_of_the_result_string_in_lower_case_hex(
        long counter, int[] blue, int[] red, string key, string hash)
    {
        var drawn = Deal.Of(blue, red);

        Assert.Equal($"#{counter}{{{string.Join(",", blue)}|{string.Join(",", red)}}}{key}", Commitment.ResultText(counter, drawn, key));
        Assert.Equal(hash, Commitment.Of(counter, drawn, key));
        Assert.Equal(64, hash.Length);
    }

    [Fact]
    public void Another_deal_under_the_same_key_does_not_match_the_hash()
    {
        // Why a steered round shows a string that does not hash to what it published (§7): the hash names the cards DEALT.
        var drawn = Deal.Of([8, 0, 4, 3], [1, 12, 5, 11]);
        var published = Commitment.Of(1201, drawn, Key);

        // The sides swapped, the order inside a side changed, one card changed, another round's number: all different strings.
        Assert.NotEqual(published, Commitment.Of(1201, Deal.Of([1, 12, 5, 11], [8, 0, 4, 3]), Key));
        Assert.NotEqual(published, Commitment.Of(1201, Deal.Of([0, 8, 4, 3], [1, 12, 5, 11]), Key));
        Assert.NotEqual(published, Commitment.Of(1201, drawn.WithLastCards(2, 11), Key));
        Assert.NotEqual(published, Commitment.Of(1202, drawn, Key));
    }

    [Fact]
    public void A_key_is_32_characters_each_drawn_from_the_62()
    {
        int[] draws = [.. Enumerable.Range(0, Commitment.KeyLength).Select(i => ((i * 7) + 3) % 62)];
        var source = new ScriptedSource(draws);

        var key = Commitment.DrawKey(source);

        Assert.Equal(Commitment.KeyLength, source.Asked);
        Assert.All(source.Bounds, bound => Assert.Equal(Commitment.KeyAlphabet.Length, bound));
        Assert.Equal(new string([.. draws.Select(d => Commitment.KeyAlphabet[d])]), key);
        Assert.True(Commitment.IsKey(key));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("aZ09bY18cX27dW36eV45fU54gT63hS7")]
    [InlineData("aZ09bY18cX27dW36eV45fU54gT63hS723")]
    [InlineData("aZ09bY18cX27dW36eV45fU54gT63hS7-")]
    public void A_string_that_is_not_a_key_is_refused(string? key)
    {
        Assert.False(Commitment.IsKey(key));
        Assert.Throws<ArgumentException>(() => Commitment.ResultText(1, Deal.Of([0, 1, 2, 3], [4, 5, 6, 7]), key!));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_round_number_below_one_is_refused(long counter) => Assert.Throws<ArgumentOutOfRangeException>(
        () => Commitment.ResultText(counter, Deal.Of([0, 1, 2, 3], [4, 5, 6, 7]), Key));
}
