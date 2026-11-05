namespace Games.Keno.Tests;

/// <summary>When a winning gate became certain, held against listing every way the balls still to fall could fall.</summary>
public sealed class SureWinsTests
{
    /// <summary>Whether <paramref name="gate"/> wins on every way of drawing the rest after the first <paramref name="fallen"/> balls — by listing them all.</summary>
    private static bool CertainAfter(Draw draw, int fallen, GateKind gate)
    {
        var known = draw.Order.Take(fallen).ToList();
        var rest = Enumerable.Range(1, Balls.Count).Except(known).ToArray();
        var need = Balls.Drawn - fallen;
        var total = known.Sum();
        var low = known.Count(Balls.IsLow);
        return Every(0, need, total, low);

        bool Every(int from, int left, int sum, int lows)
        {
            if (left == 0)
            {
                return Gates.Wins(gate, sum, lows);
            }

            for (var i = from; i <= rest.Length - left; i++)
            {
                if (!Every(i + 1, left - 1, sum + rest[i], lows + (Balls.IsLow(rest[i]) ? 1 : 0)))
                {
                    return false;
                }
            }

            return true;
        }
    }

    [Fact]
    public void Down_is_sure_when_the_sixth_low_ball_falls()
    {
        // Six low balls first: from then on, at most four of the ten can be high.
        var draw = Draw.Of([1, 2, 3, 4, 5, 6, 30, 31, 32, 33]);
        var marks = SureWins.Of(draw);
        var down = marks.Single(mark => mark.Gates.Contains((int)GateKind.Down));
        Assert.Equal(6, down.Ball);
    }

    [Fact]
    public void Every_winning_gate_is_marked_once_no_losing_one_ever_and_in_the_order_the_balls_fell()
    {
        var source = new SeededSource(99);
        for (var round = 0; round < 300; round++)
        {
            var draw = Draw.Random(source);
            var marks = SureWins.Of(draw);
            Assert.Equal(Gates.Winning(draw), marks.SelectMany(mark => mark.Gates).Order());
            var places = marks.Select(mark => draw.Order.ToList().IndexOf(mark.Ball)).ToList();
            Assert.Equal(places.Order(), places);
            Assert.Equal(places.Distinct().Count(), places.Count);
        }
    }

    [Fact]
    public void A_mark_falls_under_the_earliest_ball_after_which_the_gate_cannot_lose()
    {
        // Listing every way the rest can fall is cheap from the sixth ball on (C(34, 4) at most): every mark there is held to it, and the
        // ball before the mark must leave a way to lose.
        var source = new SeededSource(7);
        var checkedMarks = 0;
        for (var round = 0; round < 200; round++)
        {
            var draw = Draw.Random(source);
            foreach (var mark in SureWins.Of(draw))
            {
                var place = draw.Order.ToList().IndexOf(mark.Ball) + 1;
                if (place < 6)
                {
                    continue;
                }

                foreach (var gate in mark.Gates.Select(Gates.Of))
                {
                    Assert.True(CertainAfter(draw, place, gate), $"{draw}: {gate} marked at ball {place} but can still lose");
                    if (place > 6)
                    {
                        Assert.False(CertainAfter(draw, place - 1, gate), $"{draw}: {gate} was already certain before ball {place}");
                    }

                    checkedMarks++;
                }
            }
        }

        Assert.True(checkedMarks > 1_000, $"only {checkedMarks} marks checked");
    }
}
