namespace Games.Qilin.Tests;

public sealed class RoundRulesTests
{
    [Fact]
    public void A_round_pays_each_bet_by_the_paytable_and_the_house_keeps_the_rest()
    {
        var walk = new Walk(1, new Dice(2, 3, 4)); // 9 tiles: tile 10, Lam and even
        Assert.Equal(10, walk.End);
        var bets = new List<PlacedBet>
        {
            new(1, 100, Gate.Blue, 10_000),
            new(2, 100, Gate.Even, 5_000),
            new(3, 200, Gate.Yellow, 20_000),
            new(4, 200, Gate.Odd, 1_000),
        };

        var outcome = RoundRules.Settle(bets, walk);

        Assert.Equal([30_000L, 10_000L, 0L, 0L], outcome.Bets.Select(bet => bet.Returned));
        Assert.Equal([new PlayerOutcome(100, 15_000, 40_000), new PlayerOutcome(200, 21_000, 0)], outcome.Players);
        Assert.Equal(36_000, outcome.TotalStake);
        Assert.Equal(40_000, outcome.TotalReturned);
        Assert.Equal(-4_000, outcome.HouseNet);
    }

    [Fact]
    public void A_round_nobody_bet_on_still_has_its_walk()
    {
        var outcome = RoundRules.Settle([], new Walk(32, new Dice(1, 1, 1)));
        Assert.Equal(3, outcome.Walk.End);
        Assert.Equal(0, outcome.HouseNet);
        Assert.Empty(outcome.Players);
    }

    [Fact]
    public void Bets_out_of_placement_order_are_refused() =>
        Assert.Throws<ArgumentException>(() => RoundRules.Settle(
            [new PlacedBet(2, 1, Gate.Red, 1_000), new PlacedBet(1, 1, Gate.Red, 1_000)], new Walk(1, new Dice(1, 2, 3))));

    [Fact]
    public void Every_round_balances_to_the_coin_over_random_bets()
    {
        var random = new Random(508);
        for (var round = 0; round < 2_000; round++)
        {
            var bets = Enumerable.Range(1, random.Next(0, 12))
                .Select(id => new PlacedBet(id, random.Next(1, 5), Gates.Of(random.Next(0, 7)), random.Next(1, 5_000_000)))
                .ToList();
            var walk = new Walk(random.Next(1, 33), Dice.All[random.Next(0, 216)]);
            var outcome = RoundRules.Settle(bets, walk);
            Assert.Equal(outcome.TotalStake, outcome.Players.Sum(player => player.Stake));
            Assert.Equal(outcome.TotalReturned, outcome.Players.Sum(player => player.Returned));
            Assert.Equal(outcome.TotalStake - outcome.TotalReturned, outcome.HouseNet);
            foreach (var bet in outcome.Bets)
            {
                Assert.Equal(
                    Oracle.Returned(bet.Gate, bet.Amount, walk.Start, walk.Dice.D1, walk.Dice.D2, walk.Dice.D3), bet.Returned);
            }
        }
    }
}
