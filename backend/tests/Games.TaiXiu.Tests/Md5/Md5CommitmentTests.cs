using Games.TaiXiu.Md5;

namespace Games.TaiXiu.Tests.Md5;

/// <summary>
/// Tài Xỉu MD5's commitment is BINDING (the Sicbo precedent, docs/NHAT-KY.md 2026-12-10): the MD5 shown before the bets is
/// of a string that holds the dice, so a player who hashes the <c>rs</c> they copied checks the result itself — and a result
/// steered at the close no longer opens it.
/// </summary>
public sealed class Md5CommitmentTests
{
    private const string Key = "aB3dE5gH7jK9mN1pQ3sT5vW7yZ9bC2dF";

    [Fact]
    public void The_string_is_the_session_the_dice_in_braces_and_the_key()
    {
        Assert.Equal("#1201{3-4-5}" + Key, Md5Commitment.ResultString(1201, new Dice(3, 4, 5), Key));
    }

    [Fact]
    public void The_md5_is_the_lowercase_hex_of_the_strings_utf8_bytes()
    {
        // Vectors computed outside .NET (Python hashlib.md5), so the check is not the code checking itself.
        Assert.Equal("a4ae1c3b0b4dd27090fdf1508b23ddcb", Md5Commitment.Md5Of("#1201{3-4-5}" + Key));
        Assert.Equal("1e84c8addb04ccbda2cbf6320f617386", Md5Commitment.Md5Of("#1201{6-6-6}" + Key));
    }

    [Fact]
    public void The_clients_pattern_reads_back_every_one_of_the_216_dice()
    {
        var seen = 0;
        foreach (var dice in AllDice())
        {
            Assert.Equal(dice, Md5Commitment.TryReadDice(Md5Commitment.ResultString(77, dice, Key)));
            seen++;
        }

        Assert.Equal(216, seen);
    }

    [Fact]
    public void A_drawn_md5_binds_to_its_dice_every_dice_hashing_differently()
    {
        // The binding: with the same session and key, the 216 dice give 216 different MD5s — and the one published at the
        // open is recomputed from the string sent with the result.
        var md5s = AllDice().Select(dice => Md5Commitment.Md5Of(Md5Commitment.ResultString(77, dice, Key))).ToHashSet();
        Assert.Equal(216, md5s.Count);

        var draw = new Md5RoundDraw(77, new Dice(2, 5, 6), Key);
        Assert.Equal(draw.Md5, Md5Commitment.Md5Of(draw.ResultStringFor(draw.Dice)));
        Assert.Contains("{2-5-6}", draw.ResultString, StringComparison.Ordinal);
    }

    [Fact]
    public void A_result_steered_at_the_close_no_longer_opens_the_published_md5()
    {
        // The owner accepted it: steering shows. Nothing may hide it (that was V554).
        var draw = new Md5RoundDraw(77, new Dice(6, 6, 5), Key);
        var steered = new Dice(1, 2, 3);

        Assert.NotEqual(draw.Md5, Md5Commitment.Md5Of(draw.ResultStringFor(steered)));
        Assert.Equal(steered, Md5Commitment.TryReadDice(draw.ResultStringFor(steered)));
    }

    [Fact]
    public void A_draw_takes_the_dice_then_the_key_from_the_source()
    {
        // Faces 2, 5, 6 (NextBelow 1, 4, 5), then 32 characters: index 10 of the alphabet is 'A'.
        var draw = Md5RoundDraw.Draw(9, new Scripted([1, 4, 5, .. Enumerable.Repeat(10, 32)]));

        Assert.Equal(new Dice(2, 5, 6), draw.Dice);
        Assert.Equal(new string('A', 32), draw.Key);
        Assert.Equal("#9{2-5-6}" + new string('A', 32), draw.ResultString);
    }

    [Fact]
    public void A_key_is_32_characters_of_the_alphabet_and_never_a_brace()
    {
        Assert.DoesNotContain('{', Md5Commitment.KeyAlphabet);
        Assert.DoesNotContain('}', Md5Commitment.KeyAlphabet);
        Assert.True(Md5Commitment.IsKey(Key));
        Assert.False(Md5Commitment.IsKey(Key[..31]));
        Assert.False(Md5Commitment.IsKey(Key[..31] + "}"));
        Assert.Throws<ArgumentException>(() => new Md5RoundDraw(1, new Dice(1, 1, 1), "short"));

        var drawn = Md5Commitment.DrawKey(new Seeded(20261212));
        Assert.True(Md5Commitment.IsKey(drawn));
    }

    [Theory]
    [InlineData("#1{3-4-5}")]
    [InlineData("{3-4-5}abc")]
    [InlineData("#1{3-4-7}abc")]
    [InlineData("#1{3-4}abc")]
    [InlineData("#1(3-4-5)abc")]
    public void A_string_the_clients_pattern_cannot_read_has_no_dice(string text)
    {
        Assert.Null(Md5Commitment.TryReadDice(text));
    }

    private static IEnumerable<Dice> AllDice()
    {
        for (var a = 1; a <= 6; a++)
        {
            for (var b = 1; b <= 6; b++)
            {
                for (var c = 1; c <= 6; c++)
                {
                    yield return new Dice(a, b, c);
                }
            }
        }
    }

    private sealed class Scripted(IReadOnlyList<int> values) : IRandomSource
    {
        private int next;

        public int NextBelow(int exclusiveMax)
        {
            var value = values[next++];
            Assert.InRange(value, 0, exclusiveMax - 1);
            return value;
        }
    }

    private sealed class Seeded(int seed) : IRandomSource
    {
        private readonly Random random = new(seed);

        public int NextBelow(int exclusiveMax) => random.Next(exclusiveMax);
    }
}
