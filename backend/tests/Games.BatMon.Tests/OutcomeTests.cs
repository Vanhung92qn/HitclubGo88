namespace Games.BatMon.Tests;

/// <summary>The board, the fair outcomes, the X2 draw and the wire's two forms of a cell list (docs/cong/go88/HOP-DONG-BAT-MON.md §1, §10).</summary>
public sealed class OutcomeTests
{
    [Fact]
    public void The_fair_outcomes_are_every_stop_of_four_wheels_but_the_eight_jackpot_patterns_each_once()
    {
        var all = Outcome.Normal;

        Assert.Equal(Outcome.NormalCount, all.Count);
        Assert.Equal(4_096 - 8, all.Count);
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.DoesNotContain(all, outcome => outcome.IsJackpotPattern);
        Assert.Contains(Outcome.Of([7, 0, 0, 0]), all);
        Assert.DoesNotContain(Outcome.Jackpot(2), all);

        // Each wheel stops on each gate equally often, the pattern left out: 511 times in 4,088 (one in eight).
        for (var wheel = 0; wheel < Wheels.Count; wheel++)
        {
            for (var gate = 0; gate < Wheels.Gates; gate++)
            {
                Assert.Equal(511, all.Count(outcome => outcome.Gates[wheel] == gate));
            }
        }
    }

    [Fact]
    public void A_fair_draw_takes_one_gate_per_wheel_and_draws_again_whole_on_the_jackpot_pattern()
    {
        var source = new ScriptedSource(2, 2, 2, 2, 2, 2, 2, 3);

        var outcome = Outcome.Draw(source);

        Assert.Equal([2, 2, 2, 3], outcome.Gates);
        Assert.Equal(8, source.Asked);
    }

    [Fact]
    public void Many_fair_draws_never_make_the_jackpot_pattern_and_reach_every_outcome()
    {
        var random = new SeededSource(5001);
        var seen = new HashSet<Outcome>();
        for (var i = 0; i < 200_000; i++)
        {
            var outcome = Outcome.Draw(random);
            Assert.False(outcome.IsJackpotPattern);
            seen.Add(outcome);
        }

        Assert.Equal(Outcome.NormalCount, seen.Count);
    }

    [Fact]
    public void The_X2_draw_takes_one_gate_on_each_wheel()
    {
        var source = new ScriptedSource(7, 0, 3, 3);

        var bonus = BonusCells.Draw(source);

        Assert.Equal([7, 0, 3, 3], bonus.Gates);
        Assert.Equal(4, source.Asked);
        Assert.Equal(1, BonusCells.PerWheel);
        Assert.True(bonus.IsDoubled(2, 3));
        Assert.False(bonus.IsDoubled(1, 3));
    }

    [Fact]
    public void On_the_wire_element_i_is_the_cell_of_wheel_i()
    {
        var outcome = Outcome.Of([3, 0, 7, 5]);

        Assert.Equal([3, 8, 23, 29], outcome.Cells);
        Assert.Equal(outcome, Outcome.OfCells([3, 8, 23, 29]));
        Assert.Equal([8 * 0 + 1, 8 * 1 + 1, 8 * 2 + 1, 8 * 3 + 1], BonusCells.Of([1, 1, 1, 1]).Cells);
        Assert.Equal(BonusCells.Of([1, 6, 0, 2]), BonusCells.OfCells([1, 14, 16, 26]));

        // A cell of another wheel, or no cell at all, is refused rather than read as some gate.
        Assert.Throws<ArgumentOutOfRangeException>(() => Outcome.OfCells([8, 8, 23, 29]));
        Assert.Throws<ArgumentOutOfRangeException>(() => Outcome.OfCells([3, 8, 23, 32]));
        Assert.Throws<ArgumentException>(() => BonusCells.OfCells([1, 14, 16]));
        Assert.Throws<ArgumentOutOfRangeException>(() => Outcome.Of([0, 0, 8, 0]));
    }

    [Fact]
    public void The_bet_history_marks_the_positions_of_the_balls_that_stopped_on_their_X2_cell()
    {
        var bonus = BonusCells.Of([3, 0, 7, 5]);

        Assert.Equal([0, 2], bonus.PositionsHit(Outcome.Of([3, 1, 7, 4])));
        Assert.Empty(bonus.PositionsHit(Outcome.Of([0, 1, 2, 3])));
        Assert.Equal([0, 1, 2, 3], BonusCells.Of([6, 6, 6, 6]).PositionsHit(Outcome.Jackpot(6)));
    }

    [Fact]
    public void A_wheel_counts_its_hits()
    {
        var outcome = Outcome.Of([4, 4, 1, 4]);

        Assert.Equal(3, outcome.HitsOn(4));
        Assert.Equal(1, outcome.HitsOn(1));
        Assert.Equal(0, outcome.HitsOn(0));
        Assert.True(Outcome.Jackpot(0).IsJackpotPattern);
        Assert.Throws<ArgumentOutOfRangeException>(() => Outcome.Jackpot(8));
    }
}
