namespace Games.Roulette.Tests;

/// <summary>The table of gates, on its own shape: tools/roulette-diff holds it against the client.</summary>
public sealed class GateTests
{
    [Theory]
    [InlineData(GateGroup.Straight, 37, 1)]
    [InlineData(GateGroup.Split, 60, 2)]
    [InlineData(GateGroup.Street, 14, 3)]
    [InlineData(GateGroup.Corner, 23, 4)]
    [InlineData(GateGroup.Line, 11, 6)]
    [InlineData(GateGroup.Column, 3, 12)]
    [InlineData(GateGroup.Dozen, 3, 12)]
    [InlineData(GateGroup.RedBlack, 2, 18)]
    [InlineData(GateGroup.OddEven, 2, 18)]
    [InlineData(GateGroup.LowHigh, 2, 18)]
    public void A_group_has_its_count_of_gates_and_each_covers_its_count_of_numbers(GateGroup group, int gates, int numbers)
    {
        var ofGroup = Gates.All.Where(gate => gate.Group == group).ToList();
        Assert.Equal(gates, ofGroup.Count);
        Assert.All(ofGroup, gate =>
        {
            Assert.Equal(numbers, gate.Numbers.Count);
            Assert.Equal(numbers, gate.Numbers.Distinct().Count());
            Assert.All(gate.Numbers, number => Assert.True(Wheel.IsNumber(number)));
        });
    }

    [Fact]
    public void There_are_157_gates_and_the_ids_the_client_leaves_out_do_not_exist()
    {
        Assert.Equal(Gates.Count, Gates.All.Count);
        Assert.Equal(Gates.Count, Gates.All.Select(gate => gate.Id).Distinct().Count());
        foreach (var missing in new[] { 0, 38, 101, 114, 161 })
        {
            Assert.False(Gates.IsValid(missing));
            Assert.Throws<ArgumentOutOfRangeException>(() => Gates.Of(missing));
        }
    }

    [Fact]
    public void A_straight_gate_is_the_number_plus_one()
    {
        for (var number = 0; number < Wheel.Pockets; number++)
        {
            var gate = Gates.Of(Gates.StraightOf(number));
            Assert.Equal(GateGroup.Straight, gate.Group);
            Assert.Equal([number], gate.Numbers);
        }
    }

    [Fact]
    public void Odd_and_even_gates_hold_what_their_names_say_and_the_client_lights_them_where_the_table_prints_them()
    {
        // 157 ODD and 158 EVEN: x 238 under "LẺ", x -240 under "CHẴN" (R3959L.scene, node BetBox; the rules image).
        Assert.All(Gates.Of(157).Numbers, number => Assert.Equal(1, number % 2));
        Assert.All(Gates.Of(158).Numbers, number => Assert.Equal(0, number % 2));
        Assert.DoesNotContain(0, Gates.Of(158).Numbers);
    }

    [Fact]
    public void Red_and_black_gates_hold_the_colours_of_the_wheel()
    {
        Assert.All(Gates.Of(155).Numbers, number => Assert.Equal(PocketColor.Red, Wheel.ColorOf(number)));
        Assert.All(Gates.Of(156).Numbers, number => Assert.Equal(PocketColor.Black, Wheel.ColorOf(number)));
    }

    [Fact]
    public void Low_high_dozens_and_columns_are_what_the_table_prints()
    {
        Assert.Equal(Enumerable.Range(1, 18), Gates.Of(159).Numbers);
        Assert.Equal(Enumerable.Range(19, 18), Gates.Of(160).Numbers);
        Assert.Equal(Enumerable.Range(1, 12), Gates.Of(152).Numbers);
        Assert.Equal(Enumerable.Range(25, 12), Gates.Of(154).Numbers);
        Assert.Equal(Enumerable.Range(0, 12).Select(row => 1 + (3 * row)), Gates.Of(149).Numbers);
        Assert.Equal(Enumerable.Range(0, 12).Select(row => 3 + (3 * row)), Gates.Of(151).Numbers);
    }

    [Fact]
    public void Zero_wins_only_the_gates_that_name_it()
    {
        var winning = Gates.Winning(0);
        Assert.Equal([1, 39, 40, 41, 99, 100, 137], winning);
        Assert.All(winning, gate => Assert.Contains(0, Gates.Of(gate).Numbers));
    }

    [Fact]
    public void A_number_wins_exactly_the_gates_that_name_it_ascending()
    {
        for (var number = 0; number < Wheel.Pockets; number++)
        {
            var winning = Gates.Winning(number);
            Assert.Equal(winning.OrderBy(id => id), winning);
            Assert.Equal(Gates.All.Where(gate => gate.Numbers.Contains(number)).Select(gate => gate.Id), winning);
        }
    }

    [Fact]
    public void The_wheel_has_each_number_once()
    {
        Assert.Equal(Enumerable.Range(0, Wheel.Pockets), Wheel.Order.OrderBy(number => number));
        Assert.Equal(PocketColor.Green, Wheel.ColorOf(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Wheel.ColorOf(37));
    }
}
