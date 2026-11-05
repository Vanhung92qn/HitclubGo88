namespace Games.Xeng.Tests;

public sealed class RoundRulesTests
{
    private static int CellOf(SymbolKind kind) => Ring.CellsOf(kind)[0];

    [Fact]
    public void The_rules_pages_jackpot_example_returns_three_point_two_million()
    {
        // help_info_Xeng_2.png: Orange 200K, Tai 100K, the score 8 (Tai) and JACKPOT: 200K×10 + 100K×10 + 100K×2 = 3.2M.
        var result = RoundResult.Of(8, [Ring.JackpotCell]);
        var outcome = RoundRules.Settle(
            [new PlacedBet(1, 7, (int)Gate.Orange, 200_000), new PlacedBet(2, 7, (int)Gate.Big, 100_000)], result);
        Assert.Equal(3_200_000, outcome.TotalReturned);
        Assert.Equal(300_000 - 3_200_000, outcome.HouseNet);
        Assert.Equal(Enumerable.Range(1, 10), outcome.WinningGates); // every gate, as the client expects (FinishState3985.ts:182-187)
    }

    [Fact]
    public void Seven_loses_both_Tai_and_Xiu()
    {
        var outcome = RoundRules.Settle(
            [new PlacedBet(1, 7, (int)Gate.Big, 1_000), new PlacedBet(2, 7, (int)Gate.Small, 1_000)], RoundResult.Of(7, [CellOf(SymbolKind.Star)]));
        Assert.Equal(0, outcome.TotalReturned);
        Assert.Equal([(int)Gate.Star], outcome.WinningGates);
    }

    [Fact]
    public void A_plain_stop_pays_its_picture_and_the_score_pays_its_side()
    {
        var result = RoundResult.Of(3, [CellOf(SymbolKind.AppleX3)]);
        var outcome = RoundRules.Settle(
        [
            new PlacedBet(1, 7, (int)Gate.Apple, 10_000),
            new PlacedBet(2, 7, (int)Gate.Small, 5_000),
            new PlacedBet(3, 8, (int)Gate.Big, 5_000),
            new PlacedBet(4, 8, (int)Gate.Bar, 2_000),
        ], result);
        Assert.Equal([30_000, 10_000, 0, 0], outcome.Bets.Select(bet => bet.Returned));
        Assert.Equal([(int)Gate.Small, (int)Gate.Apple], outcome.WinningGates);
        Assert.Equal(new PlayerOutcome(7, 15_000, 40_000), outcome.Players[0]);
        Assert.Equal(new PlayerOutcome(8, 7_000, 0), outcome.Players[1]);
    }

    [Fact]
    public void Lucky_lighting_all_three_bars_returns_175_times_and_lucky_itself_pays_nothing()
    {
        var result = RoundResult.Of(10, [Ring.LuckyCell, CellOf(SymbolKind.BarX25), CellOf(SymbolKind.BarX100), CellOf(SymbolKind.BarX50)]);
        var outcome = RoundRules.Settle([new PlacedBet(1, 7, (int)Gate.Bar, 1_000), new PlacedBet(2, 7, (int)Gate.Apple, 1_000)], result);
        Assert.Equal([175_000, 0], outcome.Bets.Select(bet => bet.Returned));
    }

    [Fact]
    public void Lucky_pays_a_fruit_and_its_small_picture_both()
    {
        var result = RoundResult.Of(2, [Ring.LuckyCell, CellOf(SymbolKind.TripleSeven), CellOf(SymbolKind.TripleSevenX3)]);
        Assert.Equal(43_000, RoundRules.Settle([new PlacedBet(1, 7, (int)Gate.TripleSeven, 1_000)], result).TotalReturned);
    }

    [Fact]
    public void A_bet_that_is_not_whole_chips_or_on_no_gate_or_out_of_order_is_a_bug()
    {
        var result = RoundResult.Of(2, [CellOf(SymbolKind.Star)]);
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([new PlacedBet(1, 7, 1, 1_500)], result));
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([new PlacedBet(1, 7, 11, 1_000)], result));
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([new PlacedBet(2, 7, 1, 1_000), new PlacedBet(1, 7, 2, 1_000)], result));
    }

    [Fact]
    public void A_hundred_thousand_fair_rounds_balance_to_the_coin()
    {
        var random = new SeededSource(404);
        for (var round = 0; round < 100_000; round++)
        {
            var result = RoundDraw.Draw(random);
            var bets = Enumerable.Range(1, 1 + random.NextBelow(12))
                .Select(i => new PlacedBet(i, 1 + random.NextBelow(4), 1 + random.NextBelow(10), 1_000L * (1 + random.NextBelow(500))))
                .ToList();
            var outcome = RoundRules.Settle(bets, result);
            Assert.Equal(bets.Sum(bet => bet.Amount), outcome.TotalStake);
            Assert.Equal(outcome.TotalStake, outcome.TotalReturned + outcome.HouseNet);
            Assert.Equal(outcome.TotalReturned, outcome.Players.Sum(player => player.Returned));
            Assert.All(outcome.Bets, bet => Assert.Equal(bet.Amount * Paytable.ReturnOf((Gate)bet.GateId, result), bet.Returned));
        }
    }
}
