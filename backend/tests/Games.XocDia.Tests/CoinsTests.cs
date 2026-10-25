namespace Games.XocDia.Tests;

public sealed class CoinsTests
{
    [Fact]
    public void White_count_counts_the_white_coins_over_every_outcome()
    {
        var byCount = new int[5];
        foreach (var coins in AllResults.Outcomes())
        {
            var expected = new[] { coins.First, coins.Second, coins.Third, coins.Fourth }.Count(face => face == CoinFace.White);
            Assert.Equal(expected, coins.WhiteCount);
            byCount[coins.WhiteCount]++;
        }

        // C(4, k) outcomes have k white coins: the sixteen outcomes split 1, 4, 6, 4, 1.
        Assert.Equal([1, 4, 6, 4, 1], byCount);
    }

    [Theory]
    [InlineData(CoinFace.Red, CoinFace.Red, CoinFace.Red, CoinFace.Red, 0)]
    [InlineData(CoinFace.White, CoinFace.Red, CoinFace.Red, CoinFace.Red, 1)]
    [InlineData(CoinFace.White, CoinFace.White, CoinFace.Red, CoinFace.Red, 2)]
    [InlineData(CoinFace.White, CoinFace.White, CoinFace.White, CoinFace.Red, 3)]
    [InlineData(CoinFace.White, CoinFace.White, CoinFace.White, CoinFace.White, 4)]
    public void White_count_is_the_result_rt(CoinFace a, CoinFace b, CoinFace c, CoinFace d, int rt) =>
        Assert.Equal(rt, new Coins(a, b, c, d).WhiteCount);

    [Fact]
    public void Roll_takes_four_faces_from_the_source_in_order()
    {
        var coins = Coins.Roll(new ScriptedRandom(1, 0, 1, 0));
        Assert.Equal(new Coins(CoinFace.White, CoinFace.Red, CoinFace.White, CoinFace.Red), coins);
        Assert.Equal(2, coins.WhiteCount);
    }

    [Fact]
    public void Roll_draws_each_coin_from_two_faces()
    {
        // Every coin asks for a value in [0, 2): red or white, equally likely.
        var seen = new HashSet<Coins>();
        for (var mask = 0; mask < 16; mask++)
        {
            var coins = Coins.Roll(new ScriptedRandom((mask >> 3) & 1, (mask >> 2) & 1, (mask >> 1) & 1, mask & 1));
            seen.Add(coins);
        }

        Assert.Equal(16, seen.Count);
    }

    [Fact]
    public void An_invalid_face_cannot_be_a_coin() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new Coins((CoinFace)2, CoinFace.Red, CoinFace.Red, CoinFace.Red));
}
