namespace Games.Qilin.Tests;

/// <summary>The admin's levers: auto thua, set result, the jackpot's pop (docs/THIET-KE-QILIN.md §10, §11).</summary>
public sealed class LeverTests
{
    [Fact]
    public void Auto_lose_draws_among_the_throws_that_keep_the_house_the_most()
    {
        var random = new Random(5080);
        for (var round = 0; round < 300; round++)
        {
            var bets = Enumerable.Range(1, random.Next(1, 8))
                .Select(id => new PlacedBet(id, random.Next(1, 4), Gates.Of(random.Next(0, 7)), random.Next(1, 2_000) * 1_000L))
                .ToList();
            var start = random.Next(1, 33);
            var best = Dice.All.Max(dice => RoundRules.Settle(bets, new Walk(start, dice)).HouseNet);
            var bestThrows = Dice.All.Where(dice => RoundRules.Settle(bets, new Walk(start, dice)).HouseNet == best).ToList();

            for (var pick = 0; pick < bestThrows.Count; pick++)
            {
                Assert.Equal(bestThrows[pick], AutoLose.Worst(bets, start, new Scripted(pick)));
            }
        }
    }

    [Fact]
    public void Auto_lose_with_nobody_betting_is_a_fair_throw() =>
        Assert.Equal(Dice.All[100], AutoLose.Worst([], 7, new Scripted(100)));

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(100, 99, true)]
    [InlineData(30, 29, true)]
    [InlineData(30, 30, false)]
    public void Auto_lose_strikes_below_its_percentage(int percent, int roll, bool strikes) =>
        Assert.Equal(strikes, AutoLose.Strikes(percent, roll));

    /// <summary>Every (start, tile, triple): a set result can stop there exactly when some throw does, and stops there.</summary>
    [Fact]
    public void A_set_result_stops_the_qilin_on_the_chosen_tile_with_or_without_a_triple()
    {
        var possible = 0;
        foreach (var start in Board.Tiles)
        {
            foreach (var tile in Board.Tiles)
            {
                foreach (var triple in new[] { false, true })
                {
                    var throws = Oracle.Throws().Where(t =>
                        (t.D1 == t.D2 && t.D2 == t.D3) == triple && Oracle.Stop(start, t.D1, t.D2, t.D3) == tile).ToList();
                    Assert.Equal(throws.Count > 0, Steering.CanStopOn(start, tile, triple));
                    if (throws.Count == 0)
                    {
                        Assert.Throws<ArgumentException>(() => Steering.To(start, tile, triple, new Scripted(0)));
                        continue;
                    }

                    possible++;
                    for (var pick = 0; pick < throws.Count; pick++)
                    {
                        var dice = Steering.To(start, tile, triple, new Scripted(pick));
                        Assert.Equal(throws[pick], (dice.D1, dice.D2, dice.D3));
                    }
                }
            }
        }

        // From each start: 16 tiles without a triple except the 3- and 18-step ones (14), and 6 with one.
        Assert.Equal(32 * (14 + 6), possible);
    }

    [Fact]
    public void A_popping_round_wins_its_gate_from_every_start()
    {
        foreach (var start in Board.Tiles)
        {
            foreach (var gate in Gates.All)
            {
                var winning = Oracle.Throws().Count(t => Oracle.Wins(gate, Oracle.Stop(start, t.D1, t.D2, t.D3)));
                Assert.True(winning > 0);
                for (var pick = 0; pick < winning; pick++)
                {
                    Assert.True(new Walk(start, Steering.Winning(start, gate, new Scripted(pick))).Wins(gate));
                }
            }
        }
    }
}
