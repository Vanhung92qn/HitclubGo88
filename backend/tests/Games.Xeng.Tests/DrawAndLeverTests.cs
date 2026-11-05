namespace Games.Xeng.Tests;

public sealed class DrawAndLeverTests
{
    private static int CellOf(SymbolKind kind) => Ring.CellsOf(kind)[0];

    [Fact]
    public void A_fair_draw_lands_as_weighted_and_scores_evenly()
    {
        const int draws = 2_000_000;
        var random = new SeededSource(3985);
        var stops = new int[Ring.Cells + 1];
        var scores = new int[Paytable.HighestScore + 1];
        var three = 0;
        var lucky = 0;
        for (var i = 0; i < draws; i++)
        {
            var result = RoundDraw.Draw(random);
            stops[result.Stop]++;
            scores[result.Score]++;
            if (result.IsLucky)
            {
                lucky++;
                three += result.Picks.Count == 3 ? 1 : 0;
            }
        }

        for (var cell = 1; cell <= Ring.Cells; cell++)
        {
            var expected = (double)draws * RingWeights.AtCell(cell) / RingWeights.Total;
            Assert.InRange(stops[cell], expected - (6 * Math.Sqrt(expected)), expected + (6 * Math.Sqrt(expected)));
        }

        for (var score = 1; score <= Paytable.HighestScore; score++)
        {
            var expected = draws / 13.0;
            Assert.InRange(scores[score], expected - (6 * Math.Sqrt(expected)), expected + (6 * Math.Sqrt(expected)));
        }

        Assert.InRange(three, (lucky / 2.0) - (6 * Math.Sqrt(lucky / 4.0)), (lucky / 2.0) + (6 * Math.Sqrt(lucky / 4.0)));
    }

    [Fact]
    public void A_scripted_draw_goes_where_its_weights_say()
    {
        // Score 1 + 8; the first 2 × 91,775 + … of the roll lands in cell order: a roll of 0 is cell 1 (watermelon).
        var result = RoundDraw.Draw(new ScriptedSource(8, 0));
        Assert.Equal(9, result.Score);
        Assert.Equal([1], result.Cells);
        // The last unit of the total is cell 24.
        Assert.Equal([24], RoundDraw.Draw(new ScriptedSource(0, RingWeights.Total - 1)).Cells);
    }

    [Fact]
    public void Auto_lose_keeps_the_most_for_the_house()
    {
        // Only Tai is bet: every class on Xiu or the tie keeps it all — except JACKPOT, which pays 10 on every gate.
        var bets = new[] { new PlacedBet(1, 7, (int)Gate.Big, 10_000) };
        var worst = AutoLose.Worst(bets);
        Assert.All(worst, outcome => Assert.NotEqual(ScoreSide.Big, outcome.Side));
        Assert.DoesNotContain(worst, outcome => outcome.Stop == SymbolKind.Jackpot);
        Assert.Equal(2 * 833, worst.Count);
        var result = AutoLose.Pick(worst, new SeededSource(1));
        Assert.Equal(10_000, RoundRules.Settle(bets, result).HouseNet);
    }

    [Fact]
    public void Auto_lose_against_every_gate_finds_the_cheapest_stop()
    {
        var bets = Enumerable.Range(1, 10).Select(gate => new PlacedBet(gate, 7, gate, gate == (int)Gate.Star ? 50_000 : 1_000)).ToList();
        var worst = AutoLose.Worst(bets);
        var best = worst.Select(outcome => RoundRules.Settle(bets, outcome.Realize(new SeededSource(2))).HouseNet).Distinct().Single();
        foreach (var outcome in OutcomeClass.All)
        {
            Assert.True(RoundRules.Settle(bets, outcome.Realize(new SeededSource(3))).HouseNet <= best);
        }
    }

    [Fact]
    public void Auto_lose_picks_ties_as_a_fair_round_would()
    {
        // Betting only Tai ties 1,666 classes, 1,632 of them LUCKY; a fair round is LUCKY 3 % of the time, and so must the forced be.
        var worst = AutoLose.Worst([new PlacedBet(1, 7, (int)Gate.Big, 10_000)]);
        var random = new SeededSource(9);
        var lucky = Enumerable.Range(0, 20_000).Count(_ => AutoLose.Pick(worst, random).IsLucky);
        Assert.InRange(lucky, 400, 800);
    }

    [Fact]
    public void Every_class_is_counted_once_and_realizes_into_itself()
    {
        Assert.Equal(3 * (17 + 1 + 136 + 680), OutcomeClass.All.Count);
        Assert.Equal(OutcomeClass.All.Count, OutcomeClass.All.Distinct().Count());
        var random = new SeededSource(4);
        foreach (var outcome in OutcomeClass.All)
        {
            Assert.Equal(outcome, OutcomeClass.Of(outcome.Realize(random)));
        }
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(100, 99, true)]
    [InlineData(30, 29, true)]
    [InlineData(30, 30, false)]
    public void Strikes_leans_by_the_percentage(int percent, int roll, bool strikes) =>
        Assert.Equal(strikes, AutoLose.Strikes(percent, roll));

    [Fact]
    public void An_order_names_what_it_names_and_draws_the_rest()
    {
        var full = ResultOrder.Of(9, SymbolKind.BarX100, null).Realize(new SeededSource(5));
        Assert.Equal(RoundResult.Of(9, [CellOf(SymbolKind.BarX100)]), full);

        var lucky = ResultOrder.Of(4, SymbolKind.Lucky, [SymbolKind.Orange, SymbolKind.Apple]).Realize(new SeededSource(6));
        Assert.Equal(Ring.LuckyCell, lucky.Stop);
        Assert.Equal([SymbolKind.Orange, SymbolKind.Apple], lucky.Picks.Select(Ring.KindAt));

        var jackpot = ResultOrder.Of(null, SymbolKind.Jackpot, null).Realize(new SeededSource(7));
        Assert.True(jackpot.IsJackpot);

        var scoreOnly = ResultOrder.Of(7, null, null).Realize(new SeededSource(8));
        Assert.Equal(ScoreSide.Tie, scoreOnly.Side);
    }

    [Fact]
    public void An_order_against_the_rules_is_refused()
    {
        Assert.ThrowsAny<ArgumentException>(() => ResultOrder.Of(14, null, null));
        Assert.ThrowsAny<ArgumentException>(() => ResultOrder.Of(null, SymbolKind.Apple, [SymbolKind.Orange, SymbolKind.Bell]));
        Assert.ThrowsAny<ArgumentException>(() => ResultOrder.Of(null, SymbolKind.Lucky, [SymbolKind.Orange]));
        Assert.ThrowsAny<ArgumentException>(() => ResultOrder.Of(null, SymbolKind.Lucky, [SymbolKind.Orange, SymbolKind.Jackpot]));
        Assert.ThrowsAny<ArgumentException>(() => ResultOrder.Of(null, SymbolKind.Lucky, [SymbolKind.Orange, SymbolKind.Orange]));
        Assert.ThrowsAny<ArgumentException>(() => ResultOrder.Of(null, (SymbolKind)20, null));
    }

    [Fact]
    public void The_schedule_lasts_as_the_result_needs()
    {
        var opens = new DateTimeOffset(2026, 11, 6, 0, 0, 0, TimeSpan.Zero);
        var opened = RoundSchedule.Approved.TimesFrom(opens);
        Assert.Equal(opens.AddSeconds(3), opened.Betting);
        Assert.Equal(opens.AddSeconds(28), opened.Closes);
        Assert.Equal(opens.AddSeconds(30), opened.Reveals);
        Assert.Equal(opens.AddSeconds(38), opened.Settles);
        Assert.Equal(opens.AddSeconds(45), opened.Ends);

        var lucky = RoundSchedule.Approved.For(opened, RoundResult.Of(4, [Ring.LuckyCell, 2, 17, 6]));
        Assert.Equal(opens.AddSeconds(47), lucky.Settles); // 8 s + 3 × 3 s
        Assert.Equal(opens.AddSeconds(54), lucky.Ends);
        Assert.Equal(opened.Reveals, lucky.Reveals);

        var jackpot = RoundSchedule.Approved.For(opened, RoundResult.Of(4, [Ring.JackpotCell]));
        Assert.Equal(opens.AddSeconds(38), jackpot.Settles);
        Assert.Equal(opens.AddSeconds(52), jackpot.Ends);

        Assert.Equal(XengPhase.Start, opened.PhaseAt(opens).Phase);
        Assert.Equal(XengPhase.Betting, opened.PhaseAt(opens.AddSeconds(27.9)).Phase);
        Assert.Equal(XengPhase.EndBetting, opened.PhaseAt(opens.AddSeconds(28)).Phase);
        Assert.Equal(new PhaseWindow(XengPhase.ShowResult, opened.Reveals, opened.Settles), opened.PhaseAt(opens.AddSeconds(30)));
        Assert.Equal(XengPhase.Finish, opened.PhaseAt(opens.AddSeconds(44)).Phase);
    }
}
