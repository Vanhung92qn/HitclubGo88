namespace Games.XocDia.Tests;

public sealed class AutoLoseTests
{
    [Fact]
    public void With_no_bets_the_house_keeps_nothing_whatever_the_count_so_the_tie_break_decides()
    {
        // Every count pays and takes nothing: all five tie at HouseNet 0, and the cryptographic tie-break picks one.
        Assert.Equal(0, AutoLose.Worst([], new ScriptedRandom(0)).WhiteCount);
        Assert.Equal(4, AutoLose.Worst([], new ScriptedRandom(4)).WhiteCount);
    }

    [Fact]
    public void A_heavy_bet_on_chan_is_forced_to_an_odd_count_so_chan_loses()
    {
        // Chẵn wins on an even count (0/2/4); to keep the stake, the forced result is odd (1 or 3).
        var bets = new List<PlacedBet> { new(1, 1, (int)Gate.Even, 1_000_000) };
        Assert.Equal(1, AutoLose.Worst(bets, new ScriptedRandom(0)).WhiteCount % 2);
    }

    [Fact]
    public void A_heavy_bet_on_le_is_forced_to_an_even_count_so_le_loses()
    {
        // Lẻ wins on an odd count (1/3); to keep the stake, the forced result is even (0/2/4).
        var bets = new List<PlacedBet> { new(1, 1, (int)Gate.Odd, 1_000_000) };
        Assert.Equal(0, AutoLose.Worst(bets, new ScriptedRandom(0)).WhiteCount % 2);
    }

    [Fact]
    public void Worst_keeps_the_house_at_least_as_much_as_any_count()
    {
        var bets = new List<PlacedBet>
        {
            new(1, 1, (int)Gate.Even, 500_000),
            new(2, 2, (int)Gate.FourWhite, 100_000),
            new(3, 3, (int)Gate.ThreeRed, 250_000),
        };
        var worst = RoundRules.Settle(bets, AutoLose.Worst(bets, new ScriptedRandom(0))).HouseNet;
        for (var rt = 0; rt <= 4; rt++)
        {
            Assert.True(worst >= RoundRules.Settle(bets, WithWhiteCount(rt)).HouseNet);
        }
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(0, 99, false)]
    [InlineData(100, 0, true)]
    [InlineData(100, 99, true)]
    [InlineData(50, 49, true)]
    [InlineData(50, 50, false)]
    public void Strikes_is_a_gentle_long_term_lean(int percent, int roll, bool expected) =>
        Assert.Equal(expected, AutoLose.Strikes(percent, roll));

    private static Coins WithWhiteCount(int rt) => new(
        rt > 0 ? CoinFace.White : CoinFace.Red,
        rt > 1 ? CoinFace.White : CoinFace.Red,
        rt > 2 ? CoinFace.White : CoinFace.Red,
        rt > 3 ? CoinFace.White : CoinFace.Red);
}
