namespace Games.TamHoa.Tests;

/// <summary>
/// The commitment (docs/cong/go88/HOP-DONG-TAM-HOA.md §7): the string <c>#&lt;sid&gt;{&lt;rs&gt;}&lt;key&gt;</c> and its SHA-256, the
/// vectors computed apart (Python's hashlib) so the formula — the same the database's CHECK holds — cannot drift from both at once.
/// </summary>
public sealed class CommitmentTests
{
    [Theory]
    [InlineData(1201, 2, "aZ09bY18cX27dW36eV45fU54gT63hS72", "0af12ee64c4bd9de705ef890f7cdc2b9237e0a6ecdfd31cf31ef866f0b04cb63")]
    [InlineData(1, 1, "00000000000000000000000000000000", "ebfaaea7f5071afab49b77c6849015f316faf7c356b20be22188eae86a409f3b")]
    [InlineData(9_007_199_254_740_991, 3, "zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz", "c0049cebf9f790cd53b94f63755e3db7c77a15d8c3300aaf66b44a017f557e69")]
    public void The_hash_is_the_SHA_256_of_the_result_string_in_lower_case_hex(long counter, int result, string key, string hash)
    {
        Assert.Equal($"#{counter}{{{result}}}{key}", Commitment.ResultText(counter, result, key));
        Assert.Equal(hash, Commitment.Of(counter, result, key));
        Assert.Equal(64, hash.Length);
    }

    [Fact]
    public void Another_result_under_the_same_key_does_not_match_the_hash()
    {
        // Why a steered round shows a string that does not hash to what it published (§7, plan A): the hash names the drawn result.
        const string key = "aZ09bY18cX27dW36eV45fU54gT63hS72";
        var published = Commitment.Of(1201, 2, key);

        Assert.NotEqual(published, Commitment.Of(1201, 1, key));
        Assert.NotEqual(published, Commitment.Of(1201, 3, key));
        Assert.NotEqual(published, Commitment.Of(1202, 2, key));
    }

    [Fact]
    public void A_key_is_32_characters_each_drawn_from_the_62()
    {
        int[] draws = [.. Enumerable.Range(0, Commitment.KeyLength).Select(i => (i * 7 + 3) % 62)];
        var source = new ScriptedSource(draws);

        var key = Commitment.DrawKey(source);

        Assert.Equal(Commitment.KeyLength, source.Asked);
        Assert.All(source.Bounds, bound => Assert.Equal(62, bound));
        Assert.Equal(string.Concat(draws.Select(d => Commitment.KeyAlphabet[d])), key);
        Assert.True(Commitment.IsKey(key));
        Assert.Equal(62, Commitment.KeyAlphabet.Distinct().Count());
    }

    [Theory]
    [InlineData("")]
    [InlineData("aZ09bY18cX27dW36eV45fU54gT63hS7")]
    [InlineData("aZ09bY18cX27dW36eV45fU54gT63hS72x")]
    [InlineData("aZ09bY18cX27dW36eV45fU54gT63hS7_")]
    [InlineData("aZ09bY18cX27dW36eV45fU54gT63hS7{")]
    public void A_string_that_is_not_a_key_is_refused(string key)
    {
        Assert.False(Commitment.IsKey(key));
        Assert.Throws<ArgumentException>(() => Commitment.ResultText(1, 1, key));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(1, 4)]
    public void A_round_number_below_1_or_a_result_out_of_1_to_3_is_refused(long counter, int result)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Commitment.ResultText(counter, result, "00000000000000000000000000000000"));
    }
}
