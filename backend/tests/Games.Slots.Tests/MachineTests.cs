using Games.Slots.KimCuong.AnyTwo;
using Games.Slots.MiniPoker;

namespace Games.Slots.Tests;

/// <summary>
/// Mini Poker against what the client prints and what its samples say (docs/HOP-DONG-MINI-SLOT.md §5), and what every version of
/// <see cref="SlotMachines.All"/> keeps alike: whole amounts, the chooser's order of levers, a spin that never pops.
/// </summary>
public sealed class MachineTests
{
    private static readonly int[] EveryKimCuongLine = [.. Enumerable.Range(0, 20)];
    private static readonly int[] TheMiniPokerLine = [0];

    private static readonly MiniPokerMachine MiniPoker = new();
    private static readonly KimCuongAnyTwoMachine KimCuong = new(SlotMachines.KimCuongAnyTwoGid);

    // suit: 0 Bích, 1 Tép, 2 Rô, 3 Cơ (MauBinh_CardLib.ts:67-69); number 1 is the Ace, as the client's code has it.
    private static short Card(int number, int suit) => (short)((number - 1) * 4 + suit);

    private static short[] Five(params (int Number, int Suit)[] cards) => [.. cards.Select(card => Card(card.Number, card.Suit))];

    [Theory]
    [InlineData(HandRank.StraightFlush, 1000)]
    [InlineData(HandRank.FourOfAKind, 150)]
    [InlineData(HandRank.FullHouse, 50)]
    [InlineData(HandRank.Flush, 20)]
    [InlineData(HandRank.Straight, 13)]
    [InlineData(HandRank.Triple, 8)]
    [InlineData(HandRank.TwoPair, 5)]
    public void Mini_poker_pays_the_printed_whole_multipliers(HandRank rank, long multiple) =>
        Assert.Equal(multiple * PayRates.Scale, MiniPokerMachine.Paytable[rank]);

    [Fact]
    public void Mini_poker_reads_the_hands_of_the_printed_table()
    {
        Assert.Equal(HandRank.JackStraightFlush, Hand.Rank(Five((9, 2), (10, 2), (11, 2), (12, 2), (13, 2))));
        Assert.Equal(HandRank.JackStraightFlush, Hand.Rank(Five((10, 0), (11, 0), (12, 0), (13, 0), (1, 0))));
        Assert.Equal(HandRank.JackStraightFlush, Hand.Rank(Five((7, 1), (8, 1), (9, 1), (10, 1), (11, 1))));
        Assert.Equal(HandRank.StraightFlush, Hand.Rank(Five((4, 1), (5, 1), (6, 1), (7, 1), (8, 1))));
        Assert.Equal(HandRank.StraightFlush, Hand.Rank(Five((1, 3), (2, 3), (3, 3), (4, 3), (5, 3))));
        Assert.Equal(HandRank.FourOfAKind, Hand.Rank(Five((1, 0), (1, 1), (1, 2), (1, 3), (9, 2))));
        Assert.Equal(HandRank.FullHouse, Hand.Rank(Five((1, 0), (1, 3), (1, 2), (13, 1), (13, 2))));
        Assert.Equal(HandRank.Flush, Hand.Rank(Five((11, 1), (4, 1), (6, 1), (9, 1), (13, 1))));
        Assert.Equal(HandRank.Straight, Hand.Rank(Five((4, 3), (5, 1), (6, 2), (7, 2), (8, 0))));
        Assert.Equal(HandRank.Straight, Hand.Rank(Five((1, 3), (2, 1), (3, 2), (4, 2), (5, 0))));
        Assert.Equal(HandRank.Triple, Hand.Rank(Five((4, 2), (4, 3), (4, 0), (10, 3), (13, 2))));
        Assert.Equal(HandRank.TwoPair, Hand.Rank(Five((3, 1), (3, 0), (5, 2), (11, 2), (11, 1))));
        Assert.Equal(HandRank.JacksOrBetter, Hand.Rank(Five((12, 2), (12, 3), (8, 1), (6, 2), (3, 1))));
        Assert.Equal(HandRank.JacksOrBetter, Hand.Rank(Five((1, 2), (1, 3), (8, 1), (6, 2), (3, 1))));
        Assert.Equal(HandRank.LowPair, Hand.Rank(Five((10, 2), (10, 3), (8, 1), (6, 2), (3, 1))));
        Assert.Equal(HandRank.HighCard, Hand.Rank(Five((2, 2), (10, 3), (8, 1), (6, 2), (3, 1))));
    }

    [Fact]
    public void Mini_poker_pays_jacks_or_better_at_two_and_a_half_and_nothing_below()
    {
        Assert.Equal(250, MiniPoker.Evaluate(Five((12, 2), (12, 3), (8, 1), (6, 2), (3, 1)), 100, TheMiniPokerLine).Won);
        var low = MiniPoker.Evaluate(Five((10, 2), (10, 3), (8, 1), (6, 2), (3, 1)), 100, TheMiniPokerLine);
        Assert.Equal(0, low.Won);
        Assert.Empty(low.Lines);

        // The history tells every spin: a pair that pays nothing is not called what the client calls a paying one.
        Assert.Equal("Đôi", MiniPoker.Describe(Five((10, 2), (10, 3), (8, 1), (6, 2), (3, 1)), jackpot: false));
        Assert.Equal("Đôi J+", MiniPoker.Describe(Five((12, 2), (12, 3), (8, 1), (6, 2), (3, 1)), jackpot: false));
    }

    [Fact]
    public void Mini_poker_pops_with_no_line_money_and_every_forced_pop_is_a_pop()
    {
        var pop = MiniPoker.Evaluate(Five((9, 2), (10, 2), (11, 2), (12, 2), (13, 2)), 100, TheMiniPokerLine);
        Assert.True(pop.Jackpot);
        Assert.Equal(0, pop.Won);
        var random = new SeededRandom(1);
        for (var i = 0; i < 2_000; i++)
        {
            var cards = MiniPoker.DrawJackpot(random, TheMiniPokerLine);
            Assert.True(MiniPoker.Accepts(cards));
            Assert.True(MiniPoker.Evaluate(cards, 100, TheMiniPokerLine).Jackpot);
        }
    }

    [Fact]
    public void Mini_poker_draws_five_different_cards_and_takes_only_its_stakes_and_line()
    {
        var random = new SeededRandom(2);
        for (var i = 0; i < 2_000; i++)
        {
            Assert.True(MiniPoker.Accepts(MiniPoker.Draw(random)));
        }

        Assert.Equal(1_000, MiniPoker.TotalBet(1_000, TheMiniPokerLine));
        Assert.Null(MiniPoker.TotalBet(500, TheMiniPokerLine));
        Assert.Null(MiniPoker.TotalBet(100, [1]));
        Assert.Null(MiniPoker.TotalBet(100, [0, 0]));
        Assert.False(MiniPoker.Accepts([0, 0, 1, 2, 3]));
    }

    [Fact]
    public void Kim_cuong_and_mini_poker_history_lay_the_symbols_as_spun()
    {
        short[] grid = [.. Enumerable.Range(0, 9).Select(cell => (short)cell)];
        Assert.Equal(grid, SlotMachines.Of(SlotMachines.KimCuongAnyTwoGid)!.HistorySymbols(grid));
        short[] hand = [1, 2, 3, 4, 5];
        Assert.Equal(hand, SlotMachines.Of(MiniPokerMachine.Gid)!.HistorySymbols(hand));
    }

    [Fact]
    public void Every_machine_pays_whole_amounts_at_every_stake()
    {
        var random = new SeededRandom(5);
        foreach (var machine in SlotMachines.All)
        {
            var lines = Enumerable.Range(0, machine.Lines.Count).ToArray();
            foreach (var stake in machine.Stakes)
            {
                Assert.NotNull(machine.TotalBet(stake, lines));
                for (var i = 0; i < 20_000; i++)
                {
                    // PayRates.Pay throws on an amount that is not whole.
                    machine.Evaluate(machine.Draw(random), stake, lines);
                }
            }
        }

        Assert.Equal([100L, 1_000L, 10_000L], KimCuong.Stakes);
    }

    [Fact]
    public void The_chooser_serves_an_order_then_the_auto_lose_then_the_draw()
    {
        var forced = SpinChooser.Choose(KimCuong, new SeededRandom(6), 100, EveryKimCuongLine, new SpinLevers(new SpinForce(null), 10_000));
        Assert.Equal(OutcomeSource.Forced, forced.Source);
        Assert.True(KimCuong.Evaluate(forced.Symbols, 100, EveryKimCuongLine).Jackpot);

        short[] named = [0, 1, 2, 3, 4, 5, 0, 1, 2];
        Assert.Equal(named, SpinChooser.Choose(KimCuong, new SeededRandom(6), 100, EveryKimCuongLine, new SpinLevers(new SpinForce(named), 0)).Symbols);
        Assert.Throws<InvalidOperationException>(() => SpinChooser.Choose(KimCuong, new SeededRandom(6), 100, EveryKimCuongLine, new SpinLevers(new SpinForce(new short[] { 9 }), 0)));

        var random = new SeededRandom(7);
        for (var i = 0; i < 500; i++)
        {
            foreach (var machine in SlotMachines.All)
            {
                var lines = Enumerable.Range(0, machine.Lines.Count).ToArray();
                var losing = SpinChooser.Choose(machine, random, 100, lines, new SpinLevers(null, 10_000));
                Assert.Equal(OutcomeSource.AutoLose, losing.Source);
                var read = machine.Evaluate(losing.Symbols, 100, lines);
                Assert.Equal(0, read.Won);
                Assert.False(read.Jackpot);
            }
        }

        Assert.Equal(OutcomeSource.Drawn, SpinChooser.Choose(KimCuong, new SeededRandom(8), 100, EveryKimCuongLine, SpinLevers.None).Source);
    }

    [Fact]
    public void A_spin_that_never_pops_draws_again_past_a_pop_and_takes_no_order()
    {
        // Mini Poker deals by a partial shuffle (MiniPokerMachine.Draw): these picks deal 9-10-J-Q-K of clubs, its pop.
        short[] pop = [33, 37, 41, 45, 49];
        var plain = SpinChooser.Choose(MiniPoker, new Scripted(33, 36, 39, 42, 45), 100, TheMiniPokerLine, SpinLevers.None);
        Assert.Equal(pop, plain.Symbols);
        Assert.True(MiniPoker.Evaluate(plain.Symbols, 100, TheMiniPokerLine).Jackpot);

        // The same draw for a spin that never pops is drawn again: the next five picks deal the first five cards.
        var never = SpinChooser.Choose(MiniPoker, new Scripted(33, 36, 39, 42, 45, 0, 0, 0, 0, 0), 100, TheMiniPokerLine, new SpinLevers(null, 0, NeverPops: true));
        Assert.Equal(OutcomeSource.Drawn, never.Source);
        Assert.Equal([0, 1, 2, 3, 4], never.Symbols);
        Assert.False(MiniPoker.Evaluate(never.Symbols, 100, TheMiniPokerLine).Jackpot);

        // It takes no order, a pop or symbols.
        Assert.Throws<InvalidOperationException>(() => SpinChooser.Choose(MiniPoker, new SeededRandom(1), 100, TheMiniPokerLine, new SpinLevers(new SpinForce(null), 0, NeverPops: true)));
        Assert.Throws<InvalidOperationException>(() => SpinChooser.Choose(MiniPoker, new SeededRandom(1), 100, TheMiniPokerLine, new SpinLevers(new SpinForce(pop), 0, NeverPops: true)));

        // Over many draws of every version, never a pop.
        var random = new SeededRandom(9);
        foreach (var machine in SlotMachines.All)
        {
            var lines = Enumerable.Range(0, machine.Lines.Count).ToArray();
            for (var i = 0; i < 2_000; i++)
            {
                Assert.False(machine.Evaluate(SpinChooser.Choose(machine, random, 100, lines, new SpinLevers(null, 0, NeverPops: true)).Symbols, 100, lines).Jackpot);
            }
        }
    }
}
