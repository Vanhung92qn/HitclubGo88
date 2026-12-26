using System.Numerics;
using Games.XocDia.SevenGates;

namespace Games.XocDia.Tests.SevenGates;

public sealed class XocDiaSevenGatesSlotTests
{
    private static readonly int[] Figures = [0, 1, 2, 3, 4];

    [Fact]
    public void The_weights_add_up_to_the_draw_and_give_the_bowls_figure_p_0_0657()
    {
        Assert.Equal(2_628, XocDiaSevenGatesSlot.MatchWeight);
        Assert.Equal(9_343, XocDiaSevenGatesSlot.OtherWeight);
        Assert.Equal(XocDiaSevenGatesSlot.Weights, XocDiaSevenGatesSlot.MatchWeight + (4 * XocDiaSevenGatesSlot.OtherWeight));
        Assert.Equal(152_116, XocDiaSevenGatesSlot.PoppingWeights);
    }

    [Fact]
    public void Cells_each_on_its_own_would_pop_about_once_in_927_so_32_draws_never_run_out()
    {
        // q = p⁴ + 4 p³ (1 − p), exactly, over 40000⁴.
        BigInteger p = XocDiaSevenGatesSlot.MatchWeight;
        BigInteger notP = XocDiaSevenGatesSlot.Weights - XocDiaSevenGatesSlot.MatchWeight;
        var pops = BigInteger.Pow(p, 4) + (4 * BigInteger.Pow(p, 3) * notP);
        var all = BigInteger.Pow(XocDiaSevenGatesSlot.Weights, 4);

        Assert.InRange((double)all / (double)pops, 926.0, 928.0);
    }

    [Fact]
    public void Each_figure_pops_on_its_one_single_gate_never_on_chan_or_le()
    {
        Assert.Equal(Gate.FourRed, XocDiaSevenGatesSlot.GateOf(0));
        Assert.Equal(Gate.ThreeRed, XocDiaSevenGatesSlot.GateOf(1));
        Assert.Equal(Gate.DoublePair, XocDiaSevenGatesSlot.GateOf(2));
        Assert.Equal(Gate.ThreeWhite, XocDiaSevenGatesSlot.GateOf(3));
        Assert.Equal(Gate.FourWhite, XocDiaSevenGatesSlot.GateOf(4));
        foreach (var figure in Figures)
        {
            var gate = XocDiaSevenGatesSlot.GateOf(figure);
            Assert.True(Gates.Wins(gate, figure));
            Assert.All(Figures.Where(other => other != figure), other => Assert.False(Gates.Wins(gate, other)));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaSevenGatesSlot.GateOf(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaSevenGatesSlot.GateOf(5));
    }

    [Fact]
    public void A_cell_of_a_slot_that_must_not_pop_shows_the_bowls_figure_on_2628_numbers_and_each_other_on_9343_every_number_counted()
    {
        foreach (var figure in Figures)
        {
            var shown = new int[XocDiaSevenGatesSlot.Figures];
            for (var drawn = 0; drawn < XocDiaSevenGatesSlot.Weights; drawn++)
            {
                // The last three never the bowl's figure: whatever the first shows, it does not pop.
                var cells = XocDiaSevenGatesSlot.Draw(figure, SlotDraw.NotPopping, new ScriptedRandom(drawn, 2_628, 2_628, 2_628));
                shown[cells[0]]++;
            }

            for (var other = 0; other < XocDiaSevenGatesSlot.Figures; other++)
            {
                Assert.Equal(other == figure ? 2_628 : 9_343, shown[other]);
            }
        }
    }

    [Fact]
    public void A_slot_that_must_not_pop_takes_one_number_a_cell_in_order()
    {
        var cells = XocDiaSevenGatesSlot.Draw(2, SlotDraw.NotPopping, new ScriptedRandom(0, 2_627, 2_628, 39_999));

        int[] expected = [2, 2, 0, 4];
        Assert.Equal(expected, cells);
        Assert.Equal(2, XocDiaSevenGatesSlot.Matches(cells, 2));
        Assert.False(XocDiaSevenGatesSlot.Pops(cells, 2));
    }

    [Fact]
    public void Three_or_four_alike_the_bowl_pop_and_two_do_not()
    {
        Assert.True(XocDiaSevenGatesSlot.Pops([3, 3, 3, 3], 3));
        Assert.True(XocDiaSevenGatesSlot.Pops([3, 0, 3, 3], 3));
        Assert.False(XocDiaSevenGatesSlot.Pops([3, 0, 3, 1], 3));
        Assert.False(XocDiaSevenGatesSlot.Pops([1, 1, 1, 1], 3)); // four alike, but not the bowl's figure
    }

    [Fact]
    public void A_popping_slot_shows_four_alike_on_2628_of_152116_numbers_and_three_alike_otherwise()
    {
        foreach (var figure in Figures)
        {
            Assert.Equal(
                new[] { figure, figure, figure, figure },
                XocDiaSevenGatesSlot.Draw(figure, SlotDraw.Popping, new ScriptedRandom(2_627)));

            for (var odd = 0; odd < XocDiaSevenGatesSlot.Cells; odd++)
            {
                var others = new HashSet<int>();
                for (var other = 0; other < XocDiaSevenGatesSlot.Figures - 1; other++)
                {
                    var cells = XocDiaSevenGatesSlot.Draw(figure, SlotDraw.Popping, new ScriptedRandom(2_628, odd, other));

                    Assert.Equal(3, XocDiaSevenGatesSlot.Matches(cells, figure));
                    Assert.True(XocDiaSevenGatesSlot.Pops(cells, figure));
                    Assert.NotEqual(figure, cells[odd]);
                    others.Add(cells[odd]);
                }

                // The odd cell shows each of the four other figures.
                Assert.Equal(Figures.Where(f => f != figure), others.Order());
            }

            var last = XocDiaSevenGatesSlot.Draw(figure, SlotDraw.Popping, new ScriptedRandom(152_115, 3, 3));
            Assert.Equal(3, XocDiaSevenGatesSlot.Matches(last, figure));
        }
    }

    [Fact]
    public void A_slot_that_must_not_pop_draws_again_until_it_shows_fewer_than_three_alike()
    {
        var random = new ScriptedRandom(0, 0, 0, 0, 0, 0, 0, 2_628, 0, 0, 2_628, 2_628);

        var cells = XocDiaSevenGatesSlot.Draw(1, SlotDraw.NotPopping, random);

        int[] expected = [1, 1, 0, 0];
        Assert.Equal(expected, cells);
        Assert.False(XocDiaSevenGatesSlot.Pops(cells, 1));
    }

    [Fact]
    public void A_slot_that_must_not_pop_is_refused_after_32_popping_draws_never_laid()
    {
        var random = new ScriptedRandom(Enumerable.Repeat(0, XocDiaSevenGatesSlot.MostDraws * XocDiaSevenGatesSlot.Cells).ToArray());

        var refused = Assert.Throws<InvalidOperationException>(() => XocDiaSevenGatesSlot.Draw(4, SlotDraw.NotPopping, random));

        Assert.Contains("after 32 draws", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_cryptographic_source_keeps_each_way_of_drawing()
    {
        var random = new CryptoRandomSource();
        foreach (var figure in Figures)
        {
            for (var i = 0; i < 200; i++)
            {
                Assert.True(XocDiaSevenGatesSlot.Pops(XocDiaSevenGatesSlot.Draw(figure, SlotDraw.Popping, random), figure));
                Assert.False(XocDiaSevenGatesSlot.Pops(XocDiaSevenGatesSlot.Draw(figure, SlotDraw.NotPopping, random), figure));
            }
        }
    }

    [Fact]
    public void A_slot_is_four_cells_of_0_to_4_and_a_bowl_0_to_4_white()
    {
        Assert.Throws<ArgumentException>(() => XocDiaSevenGatesSlot.Matches([0, 0, 0], 0));
        Assert.Throws<ArgumentException>(() => XocDiaSevenGatesSlot.Matches([0, 0, 0, 5], 0));
        Assert.Throws<ArgumentException>(() => XocDiaSevenGatesSlot.Pops([0, -1, 0, 0], 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaSevenGatesSlot.Draw(5, SlotDraw.NotPopping, new ScriptedRandom(0, 0, 0, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaSevenGatesSlot.Draw(0, (SlotDraw)3, new ScriptedRandom(0, 0, 0, 0)));
    }
}
