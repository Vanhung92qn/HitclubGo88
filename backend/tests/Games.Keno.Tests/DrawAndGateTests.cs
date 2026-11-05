namespace Games.Keno.Tests;

/// <summary>The balls, the draw, and the twenty gates as the rules image words them.</summary>
public sealed class DrawAndGateTests
{
    [Fact]
    public void A_draw_is_ten_different_balls_of_one_to_forty()
    {
        Assert.Throws<ArgumentException>(() => Draw.Of([1, 2, 3, 4, 5, 6, 7, 8, 9]));
        Assert.Throws<ArgumentException>(() => Draw.Of([1, 2, 3, 4, 5, 6, 7, 8, 9, 9]));
        Assert.Throws<ArgumentException>(() => Draw.Of([0, 2, 3, 4, 5, 6, 7, 8, 9, 10]));
        Assert.Throws<ArgumentException>(() => Draw.Of([41, 2, 3, 4, 5, 6, 7, 8, 9, 10]));
        var draw = Draw.Of([13, 2, 27, 5, 33, 18, 40, 3, 21, 9]);
        Assert.Equal([13, 2, 27, 5, 33, 18, 40, 3, 21, 9], draw.Order);
        Assert.Equal([2, 3, 5, 9, 13, 18, 21, 27, 33, 40], draw.Rising);
        Assert.Equal(171, draw.Total);
        Assert.Equal(6, draw.LowCount);
    }

    [Fact]
    public void A_drawn_set_is_ten_different_balls_and_every_ball_equally_likely_at_every_place()
    {
        const int draws = 120_000;
        var source = new SeededSource(415);
        var counts = new long[Balls.Drawn, Balls.Count + 1];
        for (var i = 0; i < draws; i++)
        {
            var draw = Draw.Random(source);
            Assert.Equal(Balls.Drawn, draw.Order.Distinct().Count());
            for (var place = 0; place < Balls.Drawn; place++)
            {
                counts[place, draw.Order[place]]++;
            }
        }

        // Each place: 40 cells, each expected draws / 40; chi-square with 39 degrees of freedom, 0.1 % critical value 72.05.
        for (var place = 0; place < Balls.Drawn; place++)
        {
            var expected = draws / 40.0;
            var chiSquare = Enumerable.Range(1, Balls.Count).Sum(ball => Math.Pow(counts[place, ball] - expected, 2) / expected);
            Assert.True(chiSquare < 72.05, $"place {place}: chi-square {chiSquare:0.0}");
        }
    }

    [Fact]
    public void An_operators_ten_fall_in_a_drawn_order()
    {
        var draw = Draw.Shuffled([1, 2, 3, 4, 5, 6, 7, 8, 9, 10], new ScriptedSource(0, 0, 0, 0, 0, 0, 0, 0, 0));
        Assert.Equal([2, 3, 4, 5, 6, 7, 8, 9, 10, 1], draw.Order);
        Assert.Throws<ArgumentException>(() => Draw.Shuffled([1, 2, 3], new SeededSource(1)));
    }

    [Theory]
    [InlineData(164, GateKind.Dragon)] // the rules image: "Tổng điểm là 164: số hàng chục (6) > số hàng đơn vị (4)"
    [InlineData(355, GateKind.DragonTigerTie)] // "Tổng điểm là 355: hàng chục (5) = hàng đơn vị (5)"
    [InlineData(246, GateKind.Tiger)] // "Tổng điểm là 246: hàng chục (4) < hàng đơn vị (6)"
    public void The_dragon_reads_the_totals_tens_and_units_digits(int total, GateKind winner)
    {
        GateKind[] dragon = [GateKind.Dragon, GateKind.Tiger, GateKind.DragonTigerTie];
        Assert.Equal([winner], dragon.Where(gate => Gates.Wins(gate, total, 5)));
    }

    [Fact]
    public void A_total_of_205_loses_tai_xiu_and_their_four_crossings()
    {
        GateKind[] losing = [GateKind.Tai, GateKind.Xiu, GateKind.TaiOdd, GateKind.TaiEven, GateKind.XiuOdd, GateKind.XiuEven];
        Assert.All(losing, gate => Assert.False(Gates.Wins(gate, 205, 5)));
        Assert.True(Gates.Wins(GateKind.Exact205, 205, 5));
        Assert.True(Gates.Wins(GateKind.Odd, 205, 5));
        Assert.True(Gates.Wins(GateKind.Water, 205, 5));
    }

    [Theory]
    [InlineData(4, GateKind.Up)]
    [InlineData(5, GateKind.Middle)]
    [InlineData(6, GateKind.Down)]
    public void Up_middle_and_down_count_the_low_balls(int low, GateKind winner)
    {
        GateKind[] halves = [GateKind.Up, GateKind.Middle, GateKind.Down];
        Assert.Equal([winner], halves.Where(gate => Gates.Wins(gate, 205, low)));
    }

    [Theory]
    [InlineData(55, GateKind.Metal)]
    [InlineData(163, GateKind.Metal)]
    [InlineData(164, GateKind.Wood)]
    [InlineData(187, GateKind.Wood)]
    [InlineData(188, GateKind.Water)]
    [InlineData(222, GateKind.Water)]
    [InlineData(223, GateKind.Fire)]
    [InlineData(246, GateKind.Fire)]
    [InlineData(247, GateKind.Earth)]
    [InlineData(355, GateKind.Earth)]
    public void Each_total_has_one_element_with_the_rules_bounds(int total, GateKind element)
    {
        GateKind[] elements = [GateKind.Metal, GateKind.Wood, GateKind.Water, GateKind.Fire, GateKind.Earth];
        Assert.Equal([element], elements.Where(gate => Gates.Wins(gate, total, 5)));
    }

    [Fact]
    public void Every_gate_wins_on_exactly_the_number_of_draws_counted_apart()
    {
        // The counts, worked out apart (docs/HOP-DONG-KENO.md §8.4) — a gate's words changed by one total shows here.
        Dictionary<GateKind, long> pinned = new()
        {
            [GateKind.Tai] = 418_635_870, [GateKind.Xiu] = 418_635_870, [GateKind.Exact205] = 10_388_788,
            [GateKind.Dragon] = 370_574_042, [GateKind.Tiger] = 390_574_766, [GateKind.DragonTigerTie] = 86_511_720,
            [GateKind.Up] = 303_643_256, [GateKind.Down] = 303_643_256, [GateKind.Middle] = 240_374_016,
            [GateKind.Even] = 423_822_512, [GateKind.Odd] = 423_838_016,
            [GateKind.Metal] = 84_027_933, [GateKind.Wood] = 166_138_460, [GateKind.Water] = 347_327_742, [GateKind.Fire] = 166_138_460,
            [GateKind.Earth] = 84_027_933,
            [GateKind.TaiOdd] = 206_724_614, [GateKind.TaiEven] = 211_911_256, [GateKind.XiuOdd] = 206_724_614, [GateKind.XiuEven] = 211_911_256,
        };
        long seen = 0;
        for (var low = 0; low <= 10; low++)
        {
            for (var total = 0; total <= 355; total++)
            {
                seen += AllDraws.Counts[low, total];
            }
        }

        Assert.Equal(AllDraws.Total, seen);
        foreach (var gate in Gates.All)
        {
            long wins = 0;
            for (var low = 0; low <= 10; low++)
            {
                for (var total = 55; total <= 355; total++)
                {
                    if (AllDraws.Counts[low, total] != 0 && Gates.Wins(gate, total, low))
                    {
                        wins += AllDraws.Counts[low, total];
                    }
                }
            }

            Assert.True(pinned[gate] == wins, $"{gate}: {wins}");
        }
    }

    [Fact]
    public void The_gates_names_are_the_clients()
    {
        // Config3995.ts MAP_BET_BOX and TYPE_RESULT, 1..20.
        string[] boxes = ["big", "small", "tie", "dragon", "tiger", "dragon_equal_tiger", "most_up", "most_down", "up_equal_down", "even", "odd",
            "metal", "wood", "water", "fire", "earth", "big_odd", "big_even", "small_odd", "small_even"];
        Assert.Equal(boxes, Gates.All.Select(Gates.BoxName));
        Assert.Equal("up", Gates.ResultName(GateKind.Up));
        Assert.Equal("down", Gates.ResultName(GateKind.Down));
        Assert.Equal(Enumerable.Range(1, 20), Gates.All.Select(gate => (int)gate));
        Assert.False(Gates.IsValid(Gates.TicketGate));
    }

    [Fact]
    public void A_draw_tells_its_winning_gates_and_its_five_kinds_of_result()
    {
        // 13 2 27 5 33 18 40 3 21 9: total 171, six low — Xỉu, Rồng (7 > 1), Dưới, Lẻ, Mộc, Lẻ Xỉu.
        var draw = Draw.Of([13, 2, 27, 5, 33, 18, 40, 3, 21, 9]);
        Assert.Equal([2, 4, 8, 11, 13, 19], Gates.Winning(draw));
        Assert.Equal([2, 11, 4, 8, 13], Gates.ResultTypes(draw));
        Assert.Equal(2, Gates.TaiXiuCode(draw));
    }
}
