using Games.RongHo.Ktek;

namespace Games.RongHo.Tests.Ktek;

/// <summary>
/// Admin "auto thua" over nineteen gates: the forced deal is one the house does best on, drawn uniformly among the deals
/// that tie for best — so with nobody betting the forced round is a plain round of the shoe and nothing about the cards gives
/// it away. The oracle here walks the shoe itself.
/// </summary>
public sealed class RongHoKtekAutoLoseTests
{
    [Fact]
    public void With_no_bet_every_deal_of_the_shoe_is_still_possible()
    {
        var reached = new HashSet<(int, int)>();
        for (var index = 0; index < RongHoKtekShoe.Deals; index++)
        {
            var coup = RongHoKtekAutoLose.Worst([], new Scripted(index));
            reached.Add((coup.DragonCard.Kind, coup.TigerCard.Kind));
        }

        Assert.Equal(RongHoKtekShoe.Deals, reached.Count);
    }

    /// <summary>One bet on Rồng: every deal the house does best on is one where the Dragon LOSES — a tie still refunds half.</summary>
    [Fact]
    public void One_bet_on_the_dragon_forces_a_deal_the_dragon_loses()
    {
        PlacedBet[] bets = [new(1, 10, (int)RongHoKtekGate.Dragon, 1_000_000)];
        for (var draw = 0; draw < 64; draw++)
        {
            var coup = RongHoKtekAutoLose.Worst(bets, new Scripted(draw));
            Assert.Equal(Winner.Tiger, coup.Winner);
            Assert.Equal(0, RongHoKtekRules.Settle(bets, coup).TotalReturned);
        }
    }

    /// <summary>Whatever the bets, no deal of the shoe pays the players less than the one auto-lose forces.</summary>
    [Theory]
    [InlineData(RongHoKtekGate.Tie)]
    [InlineData(RongHoKtekGate.DragonHigh)]
    [InlineData(RongHoKtekGate.TigerSpade)]
    public void The_forced_deal_is_one_no_deal_of_the_shoe_beats(RongHoKtekGate gate)
    {
        PlacedBet[] bets =
        [
            new(1, 10, (int)gate, 3_000_000),
            new(2, 11, (int)RongHoKtekGate.Tiger, 1_500_000),
            new(3, 11, (int)RongHoKtekGate.DragonRed, 700_001),
        ];

        var forced = RongHoKtekAutoLose.Worst(bets, new Scripted(0));
        var paid = RongHoKtekRules.Settle(bets, forced).TotalReturned;
        var least = KtekDeals.All().Min(coup => RongHoKtekRules.Settle(bets, coup).TotalReturned);
        Assert.Equal(least, paid);
    }

    /// <summary>What a forced round pays is what the settlement pays: the search floors each bet exactly as the settlement does.</summary>
    [Fact]
    public void Every_tied_best_deal_pays_the_same_as_the_settlement_says()
    {
        PlacedBet[] bets = [new(1, 10, (int)RongHoKtekGate.DragonHeart, 1_000_001), new(2, 10, (int)RongHoKtekGate.TigerLow, 999_999)];
        var least = KtekDeals.All().Min(coup => RongHoKtekRules.Settle(bets, coup).TotalReturned);
        for (var draw = 0; draw < 32; draw++)
        {
            var coup = RongHoKtekAutoLose.Worst(bets, new Scripted(draw));
            Assert.Equal(least, RongHoKtekRules.Settle(bets, coup).TotalReturned);
        }
    }

    /// <summary>The percentage is the family's: off at 0 or less, always at 100 or more, and the roll decides between.</summary>
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(-5, 0, false)]
    [InlineData(100, 99, true)]
    [InlineData(30, 29, true)]
    [InlineData(30, 30, false)]
    public void The_strike_percentage_reads_the_roll(int percent, int roll, bool strikes)
    {
        Assert.Equal(strikes, RongHoKtekAutoLose.Strikes(percent, roll));
    }
}
