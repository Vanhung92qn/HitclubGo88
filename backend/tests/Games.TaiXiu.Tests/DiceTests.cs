namespace Games.TaiXiu.Tests;

/// <summary>The dice and the source money draws from (docs/THIET-KE-P5.md §4.1, V4).</summary>
public sealed class DiceTests
{
    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(1, 7, 1)]
    [InlineData(1, 1, -3)]
    public void A_face_outside_one_to_six_cannot_exist(int first, int second, int third) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new Dice(first, second, third));

    [Fact]
    public void A_roll_takes_three_faces_in_order_from_its_source()
    {
        var dice = Dice.Roll(new FixedFaces(4, 2, 6));

        Assert.Equal((4, 2, 6), (dice.First, dice.Second, dice.Third));
        Assert.Equal(12, dice.Total);
    }

    /// <summary>
    /// One million faces from the source money uses: every face 1–6 and nothing else, and the counts pass a chi-squared
    /// test against 1/6 each. The bound, 40 on 5 degrees of freedom, fails a fair source about once in ten million runs;
    /// the old system's <c>byte % 6</c> (43/256 for faces 1–4, 42/256 for 5–6) scores about 122 at this size.
    /// </summary>
    [Fact]
    public void The_money_source_gives_every_face_one_time_in_six()
    {
        const int Draws = 1_000_000;
        var source = new CryptoDieSource();
        var counts = new long[7];
        for (var i = 0; i < Draws; i++)
        {
            var face = source.NextFace();
            Assert.InRange(face, 1, 6);
            counts[face]++;
        }

        const double Expected = Draws / 6.0;
        var chiSquared = counts.Skip(1).Sum(c => (c - Expected) * (c - Expected) / Expected);

        Assert.True(chiSquared < 40, $"chi-squared {chiSquared:F1} over counts {string.Join(", ", counts.Skip(1))}");
    }

    private sealed class FixedFaces(params int[] faces) : IDieSource
    {
        private int _next;

        public int NextFace() => faces[_next++];
    }
}
