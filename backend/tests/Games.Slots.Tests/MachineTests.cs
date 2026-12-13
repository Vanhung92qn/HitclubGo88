using Games.Slots.DragonBall;
using Games.Slots.KimCuong.Classic;
using Games.Slots.MiniPoker;

namespace Games.Slots.Tests;

/// <summary>The three versions against what the client prints and what its samples say (docs/HOP-DONG-MINI-SLOT.md §5).</summary>
public sealed class MachineTests
{
    private static readonly int[] EveryKimCuongLine = [.. Enumerable.Range(0, 20)];
    private static readonly int[] EveryDragonBallLine = [.. Enumerable.Range(0, 27)];
    private static readonly int[] TheMiniPokerLine = [0];

    private static readonly MiniPokerMachine MiniPoker = new();
    private static readonly KimCuongClassicMachine KimCuong = new();
    private static readonly DragonBallMachine DragonBall = new();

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
    public void Kim_cuong_pays_the_sample_of_its_history_popup()
    {
        // Prefab sample: stake 100, 20 lines, total 2,000, two lines paid, 80 won: two lines of two purple, the rest nothing.
        // Lines 2 [0,0,0] and 14 [0,0,1] both read purple, purple, then red on either third reel; no other line pays.
        short[] grid =
        [
            KimCuongClassicMachine.Purple, KimCuongClassicMachine.Purple, KimCuongClassicMachine.Red,
            KimCuongClassicMachine.Red, KimCuongClassicMachine.Red, KimCuongClassicMachine.Red,
            KimCuongClassicMachine.Red, KimCuongClassicMachine.Red, KimCuongClassicMachine.Red,
        ];
        var outcome = KimCuong.Evaluate(grid, 100, EveryKimCuongLine);
        Assert.Equal(2_000, KimCuong.TotalBet(100, EveryKimCuongLine));
        Assert.Equal(80, outcome.Won);
        Assert.Equal([2, 14], outcome.Lines.Select(line => line.Line));
    }

    [Theory]
    [InlineData(KimCuongClassicMachine.Blue, KimCuongClassicMachine.Blue, KimCuongClassicMachine.Blue, 8_500)]
    [InlineData(KimCuongClassicMachine.Orange, KimCuongClassicMachine.Orange, KimCuongClassicMachine.Orange, 2_000)]
    [InlineData(KimCuongClassicMachine.Green, KimCuongClassicMachine.Green, KimCuongClassicMachine.Green, 700)]
    [InlineData(KimCuongClassicMachine.Purple, KimCuongClassicMachine.Purple, KimCuongClassicMachine.Purple, 300)]
    [InlineData(KimCuongClassicMachine.Green, KimCuongClassicMachine.Green, KimCuongClassicMachine.Red, 80)]
    [InlineData(KimCuongClassicMachine.Purple, KimCuongClassicMachine.Purple, KimCuongClassicMachine.Red, 40)]
    [InlineData(KimCuongClassicMachine.Red, KimCuongClassicMachine.Red, KimCuongClassicMachine.Red, 0)]
    [InlineData(KimCuongClassicMachine.Blue, KimCuongClassicMachine.Blue, KimCuongClassicMachine.Red, 0)]
    [InlineData(KimCuongClassicMachine.Red, KimCuongClassicMachine.Green, KimCuongClassicMachine.Green, 0)]
    [InlineData(KimCuongClassicMachine.Wild, KimCuongClassicMachine.Blue, KimCuongClassicMachine.Blue, 8_500)]
    [InlineData(KimCuongClassicMachine.Wild, KimCuongClassicMachine.Wild, KimCuongClassicMachine.Red, 80)]
    [InlineData(KimCuongClassicMachine.Wild, KimCuongClassicMachine.Red, KimCuongClassicMachine.Red, 0)]
    public void Kim_cuong_reads_one_line_by_its_best_row(short first, short second, short third, long won)
    {
        // Line 1 is the middle row; the other two rows are all red and pay nothing on it.
        short[] grid =
        [
            KimCuongClassicMachine.Red, KimCuongClassicMachine.Red, KimCuongClassicMachine.Red,
            first, second, third,
            KimCuongClassicMachine.Red, KimCuongClassicMachine.Red, KimCuongClassicMachine.Red,
        ];
        Assert.Equal(won, KimCuong.Evaluate(grid, 100, [1]).Won);
    }

    [Fact]
    public void Kim_cuong_pops_once_and_only_on_a_line_played()
    {
        short[] top =
        [
            KimCuongClassicMachine.Red, KimCuongClassicMachine.Red, KimCuongClassicMachine.Red,
            KimCuongClassicMachine.Red, KimCuongClassicMachine.Red, KimCuongClassicMachine.Red,
            KimCuongClassicMachine.Wild, KimCuongClassicMachine.Wild, KimCuongClassicMachine.Wild,
        ];
        var pop = KimCuong.Evaluate(top, 100, [0]);
        Assert.True(pop.Jackpot);
        Assert.Equal(0, pop.Won);
        Assert.False(KimCuong.Evaluate(top, 100, [1]).Jackpot);

        // Lines 0 and 11 share the first two reels; a second line of three Wilds pays as the best the Wilds stand for.
        short[] twoLines =
        [
            KimCuongClassicMachine.Red, KimCuongClassicMachine.Red, KimCuongClassicMachine.Red,
            KimCuongClassicMachine.Red, KimCuongClassicMachine.Red, KimCuongClassicMachine.Wild,
            KimCuongClassicMachine.Wild, KimCuongClassicMachine.Wild, KimCuongClassicMachine.Wild,
        ];
        var both = KimCuong.Evaluate(twoLines, 100, [0, 11]);
        Assert.True(both.Jackpot);
        Assert.Equal(8_500, both.Won);
        Assert.Single(both.Lines, line => line.Jackpot);
    }

    [Fact]
    public void Kim_cuong_names_lines_as_the_client_may()
    {
        Assert.Equal(100, KimCuong.TotalBet(100, [19]));
        Assert.Null(KimCuong.TotalBet(100, []));
        Assert.Null(KimCuong.TotalBet(100, [20]));
        Assert.Null(KimCuong.TotalBet(100, [-1]));
        Assert.Null(KimCuong.TotalBet(100, [3, 3]));
        Assert.Null(KimCuong.TotalBet(101, [3]));
    }

    [Fact]
    public void Kim_cuong_forced_pops_land_on_a_line_played()
    {
        var random = new SeededRandom(3);
        for (var i = 0; i < 2_000; i++)
        {
            int[] lines = [random.NextBelow(20)];
            var symbols = KimCuong.DrawJackpot(random, lines);
            Assert.True(KimCuong.Accepts(symbols));
            Assert.True(KimCuong.Evaluate(symbols, 100, lines).Jackpot);
        }
    }

    [Fact]
    public void Dragon_ball_has_every_way_across_its_three_reels()
    {
        Assert.Equal(27, DragonBall.Lines.Count);
        Assert.Equal(27, DragonBall.Lines.Select(line => string.Join(',', line)).Distinct().Count());
        Assert.All(DragonBall.Lines, line => Assert.All(line, row => Assert.InRange(row, 0, 2)));
    }

    [Fact]
    public void Dragon_ball_pays_the_example_it_prints()
    {
        // tut_0.png: 3 reels with 4 lines of Piccolo, ×10 ×10, stake 100: 4 × 0.35 × 10 × 10 × 100 = 14,000. As drawn:
        // reel 1 Piccolo once, reel 2 a Wild and a Piccolo, reel 3 Piccolo twice.
        const short P = DragonBallMachine.Piccolo;
        const short F = DragonBallMachine.Frieza;
        const short T = DragonBallMachine.Times10;
        short[] grid =
        [
            P, F, F, F, F,
            F, P, P, T, T,
            F, DragonBallMachine.Wild, P, F, F,
        ];
        var outcome = DragonBall.Evaluate(grid, 100, [.. EveryDragonBallLine]);
        Assert.Equal(14_000, outcome.Won);
        Assert.Equal(4, outcome.Lines.Count);
        Assert.False(outcome.Jackpot);
        Assert.Equal(100, DragonBall.TotalBet(100, EveryDragonBallLine));
    }

    [Theory]
    [InlineData(DragonBallMachine.Frieza, DragonBallMachine.Times10, 1)]
    [InlineData(DragonBallMachine.Frieza, DragonBallMachine.Frieza, 1)]
    [InlineData(DragonBallMachine.Times10, DragonBallMachine.Frieza, 10)]
    [InlineData(DragonBallMachine.Times3, DragonBallMachine.Times5, 15)]
    [InlineData(DragonBallMachine.Times10, DragonBallMachine.Times10, 100)]
    public void Dragon_ball_frieza_voids_what_stands_after_it(short fourth, short fifth, int factor) =>
        Assert.Equal(factor, DragonBallMachine.Factor(fourth, fifth));

    [Fact]
    public void Dragon_ball_wild_never_stands_for_goku()
    {
        const short G = DragonBallMachine.Goku;
        const short W = DragonBallMachine.Wild;
        const short F = DragonBallMachine.Frieza;
        short[] grid =
        [
            F, F, F, F, F,
            G, W, G, DragonBallMachine.Times3, F,
            F, F, F, F, F,
        ];
        Assert.Equal(0, DragonBall.Evaluate(grid, 100, EveryDragonBallLine).Won);
    }

    [Fact]
    public void Dragon_ball_pops_on_three_goku_and_two_tens_once()
    {
        const short G = DragonBallMachine.Goku;
        const short F = DragonBallMachine.Frieza;
        const short T = DragonBallMachine.Times10;
        short[] grid =
        [
            F, F, G, F, F,
            G, G, G, T, T,
            F, F, F, F, F,
        ];
        var outcome = DragonBall.Evaluate(grid, 100, EveryDragonBallLine);
        Assert.True(outcome.Jackpot);
        Assert.Single(outcome.Lines, line => line.Jackpot);

        // Two lines of three Goku: one pops, the other pays 10 × 100 × 100.
        Assert.Equal(100_000, outcome.Won);

        // Without both tens it pays as three Goku.
        short[] notTens =
        [
            F, F, F, F, F,
            G, G, G, T, F,
            F, F, F, F, F,
        ];
        var plain = DragonBall.Evaluate(notTens, 100, EveryDragonBallLine);
        Assert.False(plain.Jackpot);
        Assert.Equal(10_000, plain.Won);
    }

    [Fact]
    public void Dragon_ball_takes_all_its_lines_or_none()
    {
        Assert.Null(DragonBall.TotalBet(100, [0]));
        Assert.Null(DragonBall.TotalBet(100, [.. Enumerable.Range(0, 26)]));
        Assert.Null(DragonBall.TotalBet(100, [.. Enumerable.Range(1, 27)]));
    }

    [Fact]
    public void Dragon_ball_forced_pops_are_pops()
    {
        var random = new SeededRandom(4);
        for (var i = 0; i < 2_000; i++)
        {
            var symbols = DragonBall.DrawJackpot(random, EveryDragonBallLine);
            Assert.True(DragonBall.Accepts(symbols));
            Assert.True(DragonBall.Evaluate(symbols, 100, EveryDragonBallLine).Jackpot);
        }
    }

    [Fact]
    public void Dragon_ball_multiplier_reels_hold_only_what_the_client_draws()
    {
        var symbols = new short[15];
        Array.Fill(symbols, DragonBallMachine.Frieza);
        symbols[3] = DragonBallMachine.Goku;
        Assert.False(DragonBall.Accepts(symbols));
        symbols[3] = DragonBallMachine.Times5;
        symbols[0] = DragonBallMachine.Times5;
        Assert.False(DragonBall.Accepts(symbols));
    }

    [Fact]
    public void Dragon_ball_history_lays_the_grid_reel_by_reel_and_the_others_as_spun()
    {
        // Each cell names its own place: row × 5 + reel, as a spin's sbs runs.
        short[] spun = [.. Enumerable.Range(0, 15).Select(cell => (short)cell)];

        // The detail's cell n is reel × 3 + row, bottom row first (DragonBallBetHistoryDetail.ts:51-60).
        short[] laid = [0, 5, 10, 1, 6, 11, 2, 7, 12, 3, 8, 13, 4, 9, 14];
        Assert.Equal(laid, DragonBall.HistorySymbols(spun));
        Assert.Throws<ArgumentException>(() => DragonBall.HistorySymbols([.. spun.Take(9)]));

        short[] grid = [.. Enumerable.Range(0, 9).Select(cell => (short)cell)];
        Assert.Equal(grid, SlotMachines.Of(KimCuongClassicMachine.Gid)!.HistorySymbols(grid));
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
