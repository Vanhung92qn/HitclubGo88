using Games.Slots.Cc30;
using Games.Slots.Frankenstein;
using static Games.Slots.Frankenstein.FrankensteinSymbol;

namespace Games.Slots.Tests;

/// <summary>
/// Frankenstein's rules (docs/THIET-KE-SLOT-CC30-RESPIN.md §3.3 FK1–FK6, §8; the client's lines and paytable, docs/HOP-DONG-SLOT-CC30-RESPIN.md
/// §3.4): the lines, the pins and their cash, the Mega pin, the respins of the free game, and every order of the admin page.
/// </summary>
public sealed class FrankensteinRulesTests
{
    private static readonly CoinBet Bet = FrankensteinGame.Ladder.Of("40")!.Value;

    [Fact]
    public void The_bets_are_twenty_coins_of_fifty_to_fifty_thousand_keyed_one_to_nine_and_a()
    {
        Assert.Equal(
            [1_000L, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000],
            FrankensteinGame.Ladder.All.Select(bet => bet.TotalBet));
        Assert.Equal(["10", "20", "30", "40", "50", "60", "70", "80", "90", "a0"], FrankensteinGame.Ladder.All.Select(bet => bet.Id));
        Assert.Equal(750_000, FrankensteinGame.Pools.Seed(JackpotTier.Grand, FrankensteinGame.Ladder.Of("10")!.Value));
        Assert.Equal(750_000_000, FrankensteinGame.Pools.Seed(JackpotTier.Grand, FrankensteinGame.Ladder.Of("a0")!.Value));
        Assert.Equal(10_000, FrankensteinGame.Pools.Contribution(JackpotTier.Grand, FrankensteinGame.Ladder.Of("a0")!.Value));
    }

    [Fact]
    public void The_twenty_lines_are_the_clients()
    {
        Assert.Equal(20, FrankensteinSymbols.Lines.Count);
        Assert.Equal([0, 3, 6, 9, 12], FrankensteinSymbols.Lines.CellsOf(1));
        Assert.Equal([0, 3, 7, 11, 14], FrankensteinSymbols.Lines.CellsOf(2));
        Assert.Equal([1, 5, 7, 11, 13], FrankensteinSymbols.Lines.CellsOf(12));
        Assert.Equal([2, 5, 7, 9, 12], FrankensteinSymbols.Lines.CellsOf(19));
        Assert.Equal([2, 5, 8, 11, 14], FrankensteinSymbols.Lines.CellsOf(20));
    }

    [Fact]
    public void The_paytable_is_the_rules_card()
    {
        Assert.Equal([20, 40, 100], Pays(Wild));
        Assert.Equal([20, 40, 100], Pays(Monster));
        Assert.Equal([15, 30, 60], Pays(Scientist));
        Assert.Equal([12, 25, 50], Pays(Brain));
        Assert.Equal([10, 20, 40], Pays(Potion));
        Assert.Equal([8, 15, 30], Pays(Dna));
        Assert.Equal([5, 10, 20], Pays(Ace));
        Assert.Equal([5, 10, 20], Pays(King));
        Assert.Equal([3, 5, 10], Pays(Queen));
        Assert.Equal([3, 5, 10], Pays(Jack));
        Assert.Equal([0, 0, 0], Pays(MiniPin));
        Assert.Equal([0, 0, 0], Pays(MegaPin));
        Assert.Equal(0, FrankensteinSymbols.PayOf(Monster, 2));
    }

    [Fact]
    public void A_pin_cuts_a_line_and_the_wild_stands_in_for_every_other_symbol()
    {
        // Row 0: 4 K 4 A1 4 — the pin cuts it at three; row 1: K K K K K; row 2: 9 9 9 J J.
        var grid = Columns([Brain, Wild, Queen], [Wild, Wild, Queen], [Brain, Wild, Queen], [MiniPin, Wild, Jack], [Brain, Wild, Jack]);
        var lines = FrankensteinSymbols.LinesOf(grid);
        var top = Assert.Single(lines, line => line.Line == 1);
        Assert.Equal(((int)Brain, 3, 12L), (top.Symbol, top.Count, top.Value));
        var middle = Assert.Single(lines, line => line.Line == 10);
        Assert.Equal(((int)Wild, 5, 100L), (middle.Symbol, middle.Count, middle.Value));
        var bottom = Assert.Single(lines, line => line.Line == 20);
        Assert.Equal(((int)Queen, 3, 3L), (bottom.Symbol, bottom.Count, bottom.Value));
    }

    [Fact]
    public void The_instant_cash_climbs_from_six_pins_and_fifteen_are_the_grand()
    {
        Assert.Equal([0, 5, 10, 20, 30, 50, 100, 200, 300, 500, 0], Enumerable.Range(5, 11).Select(FrankensteinSymbols.CashTimesOf));
        Assert.Equal(100_000, Bet.Pay(FrankensteinGame.CashCoins(7)));
    }

    [Fact]
    public void A_mega_pin_sits_whole_on_two_reels_by_two_rows_or_shows_one_row_cut()
    {
        Assert.Equal(8, FrankensteinMega.WholePlaces.Count);
        Assert.Equal(8, FrankensteinMega.CutPlaces.Count);
        Assert.Equal("7,8,10,11", new FrankensteinMega(2, 1, true).ToString());
        Assert.Equal("0,1,3,4", new FrankensteinMega(0, 0, true).ToString());
        Assert.Equal("2,5", new FrankensteinMega(0, 2, false).ToString());
        Assert.Equal("9,12", new FrankensteinMega(3, 0, false).ToString());
        Assert.Throws<InvalidOperationException>(() => new FrankensteinMega(4, 0, true).Cells);
        Assert.Throws<InvalidOperationException>(() => new FrankensteinMega(1, 1, false).Cells);
    }

    [Fact]
    public void A_paid_spin_pays_its_lines_and_the_cash_of_its_pins_counting_a_cut_mega_as_its_two_cells()
    {
        var cut = new FrankensteinMega(0, 2, false);
        var grid = Columns([Jack, Queen, MegaPin], [MiniPin, Queen, MegaPin], [MiniPin, Ace, King], [MiniPin, Dna, Potion], [MiniPin, Brain, Scientist]);
        var step = FrankensteinGame.PaidSpin(Bet, grid, [cut], OutcomeSource.Drawn, null);
        var shown = FrankensteinGame.ReadShown(step.Shown);
        Assert.Equal(6, FrankensteinSymbols.PinsOf(grid));
        Assert.Equal(5 * 20, shown.CashCoins);
        Assert.Equal(Bet.Pay(shown.LineCoins + shown.CashCoins), step.Won);
        Assert.Null(step.Next);
        Assert.Null(step.Pop);
    }

    [Fact]
    public void A_paid_spin_of_fifteen_pins_pops_the_grand_and_its_whole_mega_still_opens_the_free_game()
    {
        var grid = Enumerable.Repeat(MiniPin, 15).ToArray();
        var mega = new FrankensteinMega(1, 0, true);
        foreach (var cell in mega.Cells)
        {
            grid[cell] = MegaPin;
        }

        var step = FrankensteinGame.PaidSpin(Bet, grid, [mega], OutcomeSource.Drawn, null);
        Assert.Equal(new JackpotPop(JackpotTier.Grand, 0), step.Pop);
        Assert.Equal(0, step.Won);
        Assert.Equal(PlayCommand.FreeSpin, step.Next);
    }

    [Fact]
    public void Five_mini_pins_of_a_free_spin_respin_and_spend_no_free_spin_and_the_chain_ends_on_the_pins_it_brought()
    {
        var session = FreeGame(left: 7);
        var five = Grid([0, 1, 2, 7, 8]);
        var held = FrankensteinGame.FreeSpun(Bet, session, five, jackpotChain: false);
        Assert.Equal(PlayCommand.Respin, held.Next);
        var after = FrankensteinGame.Read(held.State);
        Assert.Equal((6, 1), (after.Free!.Left, after.Respins));

        var seven = Grid([0, 1, 2, 3, 7, 8, 9]);
        var again = FrankensteinGame.Respun(Bet, after, seven);
        Assert.Equal(PlayCommand.Respin, again.Next);
        Assert.Equal(0, again.Won);
        after = FrankensteinGame.Read(again.State);
        Assert.Equal((6, 2, 1), (after.Free!.Left, after.Respins, after.Chain));

        var none = FrankensteinGame.Respun(Bet, after, seven);
        Assert.Equal(PlayCommand.FreeSpin, none.Next);
        Assert.Equal(Bet.Pay(10 * 20), none.Won);
        var ended = FrankensteinGame.Read(none.State);
        Assert.Equal((FrankensteinPhase.FreeGame, 6, 2), (ended.Phase, ended.Free!.Left, ended.Respins));
        Assert.Equal(10 * 20, ended.Free.SpinCoins);
    }

    [Fact]
    public void Four_mini_pins_hold_nothing_and_five_that_bring_none_pay_nothing()
    {
        Assert.Equal(PlayCommand.FreeSpin, FrankensteinGame.FreeSpun(Bet, FreeGame(left: 7), Grid([0, 1, 2, 3]), false).Next);
        var held = FrankensteinGame.Read(FrankensteinGame.FreeSpun(Bet, FreeGame(left: 7), Grid([0, 1, 2, 3, 4]), false).State);
        var none = FrankensteinGame.Respun(Bet, held, Grid([0, 1, 2, 3, 4]));
        Assert.Equal(0, none.Won);
        Assert.Equal(PlayCommand.FreeSpin, none.Next);
    }

    [Fact]
    public void A_chain_on_the_last_free_spin_ends_the_session_when_it_ends()
    {
        var held = FrankensteinGame.FreeSpun(Bet, FreeGame(left: 1), Grid([0, 1, 2, 7, 8, 9]), false);
        Assert.Equal(PlayCommand.Respin, held.Next);
        var ended = FrankensteinGame.Respun(Bet, FrankensteinGame.Read(held.State), Grid([0, 1, 2, 7, 8, 9]));
        Assert.Null(ended.Next);
        Assert.Equal(Bet.Pay(5 * 20), ended.Won);
        Assert.Equal(FrankensteinPhase.Finished, FrankensteinGame.Read(ended.State).Phase);
    }

    [Fact]
    public void A_chain_that_fills_the_grid_pops_the_grand_pays_no_cash_and_the_free_game_plays_on()
    {
        var all = Enumerable.Range(0, 15).ToArray();
        var held = FrankensteinGame.Read(FrankensteinGame.FreeSpun(Bet, FreeGame(left: 4), Grid(all[..14]), false).State);
        var pop = FrankensteinGame.Respun(Bet, held, Grid(all));
        Assert.Equal(new JackpotPop(JackpotTier.Grand, 0), pop.Pop);
        Assert.Equal(0, pop.Won);
        Assert.Equal(PlayCommand.FreeSpin, pop.Next);

        // A free spin of fifteen pins as drawn has nothing left to respin: the GRAND at once.
        var drawn = FrankensteinGame.FreeSpun(Bet, FreeGame(left: 4), Grid(all), false);
        Assert.NotNull(drawn.Pop);
        Assert.Equal(PlayCommand.FreeSpin, drawn.Next);
    }

    /// <summary>FK2: a respin pays no line, however its grid reads — only the cash of the pins its chain ends on.</summary>
    [Fact]
    public void A_respin_pays_no_line_whatever_its_grid_would_pay()
    {
        int[] pins = [2, 5, 12, 13, 14];
        var held = FrankensteinGame.Read(FrankensteinGame.FreeSpun(Bet, FreeGame(left: 4), Grid(pins), false).State);
        var wilds = Enumerable.Range(0, 15).Select(cell => pins.Contains(cell) ? MiniPin : Wild).ToArray();
        Assert.Equal(400, FrankensteinSymbols.LinesOf(wilds).Sum(line => line.Value));
        var respun = FrankensteinGame.Respun(Bet, held, wilds);
        var shown = FrankensteinGame.ReadShown(respun.Shown);
        Assert.Equal((0L, 0L, 0L), (respun.Won, shown.LineCoins, shown.CashCoins));
        Assert.Equal(PlayCommand.FreeSpin, respun.Next);
    }

    [Fact]
    public void A_respin_draws_again_only_the_cells_that_held_no_pin()
    {
        var held = FrankensteinGame.Read(FrankensteinGame.FreeSpun(Bet, FreeGame(left: 4), Grid([0, 1, 2, 7, 8]), false).State);
        var moved = Grid([0, 1, 2, 7, 9]);
        Assert.Throws<ArgumentException>(() => FrankensteinGame.Respun(Bet, held, moved));
        var redrawn = Grid([0, 1, 2, 7, 8]);
        redrawn[14] = held.Matrix[14] == Jack ? Queen : Jack;
        Assert.Equal(PlayCommand.FreeSpin, FrankensteinGame.Respun(Bet, held, redrawn).Next);
    }

    [Fact]
    public void A_command_out_of_turn_is_none_the_session_takes()
    {
        var game = new FrankensteinGame();
        var random = new Xoshiro(1);
        var opened = game.Spin(Bet, Cc30SlotCarries.None, Levers(FrankensteinOrders.FreeGame), random);
        Assert.Null(game.Advance(opened.State, PlayCommand.Respin, 0, random));
        Assert.Null(game.Advance(opened.State, PlayCommand.FreeSpinOption, 0, random));
        Assert.Null(game.Advance(opened.State, PlayCommand.FreeSpin, 1, random));
        var held = FrankensteinGame.FreeSpun(Bet, FreeGame(left: 4), Grid([0, 1, 2, 7, 8]), false);
        Assert.Null(game.Advance(held.State, PlayCommand.FreeSpin, 0, random));
        Assert.NotNull(game.Advance(held.State, PlayCommand.Respin, 0, random));
    }

    [Fact]
    public void A_free_game_order_lays_a_whole_mega_pin()
    {
        var game = new FrankensteinGame();
        var random = new Xoshiro(2);
        for (var at = 0; at < 200; at++)
        {
            var step = game.Spin(Bet, Cc30SlotCarries.None, Levers(FrankensteinOrders.FreeGame), random);
            var shown = FrankensteinGame.ReadShown(step.Shown);
            Assert.Equal(OutcomeSource.Forced, step.Source);
            Assert.Contains(shown.Megas, mega => mega.Full);
            Assert.Equal((FrankensteinGame.FreeSpins, PlayCommand.FreeSpin), (shown.FreeSpinsWon, step.Next));
            Assert.Null(FrankensteinGame.Read(step.State).Free!.JackpotAt);
        }
    }

    [Fact]
    public void A_free_game_order_with_the_grand_fills_the_grid_in_one_chain_and_the_free_game_plays_on()
    {
        var game = new FrankensteinGame();
        var random = new Xoshiro(3);
        for (var at = 0; at < 200; at++)
        {
            var step = game.Spin(Bet, Cc30SlotCarries.None, Levers(FrankensteinOrders.FreeGame, JackpotTier.Grand), random);
            var jackpotAt = FrankensteinGame.Read(step.State).Free!.JackpotAt!.Value;
            Assert.InRange(jackpotAt, 1, FrankensteinGame.FreeSpins);
            var pops = 0;
            var freeSpins = 0;
            var popAt = 0;
            while (step.Next is { } next)
            {
                var before = FrankensteinGame.Read(step.State);
                step = game.Advance(step.State, next, 0, random)!;
                freeSpins += next == PlayCommand.FreeSpin ? 1 : 0;
                if (step.Pop is not null)
                {
                    pops++;
                    popAt = freeSpins;
                    Assert.Equal(PlayCommand.Respin, next);
                    Assert.True(before.JackpotChain);
                }
            }

            // A chain as drawn fills the grid in one free game of some 2,400 (FrankensteinRtpTests): this seeded run of 200 sees the order's alone.
            Assert.Equal(1, pops);
            Assert.Equal(jackpotAt, popAt);
            Assert.Equal(FrankensteinGame.FreeSpins, freeSpins);
        }
    }

    [Fact]
    public void A_cash_order_lays_its_mini_pins_and_no_other_pin()
    {
        var game = new FrankensteinGame();
        var random = new Xoshiro(4);
        for (var pins = FrankensteinOrders.LeastCash; pins <= FrankensteinOrders.MostCash; pins++)
        {
            for (var at = 0; at < 30; at++)
            {
                var step = game.Spin(Bet, Cc30SlotCarries.None, Levers(pins), random);
                var shown = FrankensteinGame.ReadShown(step.Shown);
                Assert.Equal(pins, FrankensteinSymbols.MiniPinsOf(shown.Matrix));
                Assert.Empty(shown.Megas);
                Assert.Equal(FrankensteinGame.CashCoins(pins), shown.CashCoins);
                Assert.Equal(Bet.Pay(shown.LineCoins + shown.CashCoins), step.Won);
                Assert.Null(step.Next);
            }
        }
    }

    [Fact]
    public void Nothing_and_the_auto_lose_pay_nothing_and_open_nothing()
    {
        var game = new FrankensteinGame();
        var random = new Xoshiro(5);
        for (var at = 0; at < 500; at++)
        {
            var ordered = game.Spin(Bet, Cc30SlotCarries.None, Levers(FrankensteinOrders.Nothing), random);
            var lost = game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(null, PayRates.Scale), random);
            foreach (var (step, source) in new[] { (ordered, OutcomeSource.Forced), (lost, OutcomeSource.AutoLose) })
            {
                var shown = FrankensteinGame.ReadShown(step.Shown);
                Assert.Equal(source, step.Source);
                Assert.Equal((0L, (PlayCommand?)null, (JackpotPop?)null), (step.Won, step.Next, step.Pop));
                Assert.Empty(FrankensteinSymbols.LinesOf(shown.Matrix));
                Assert.InRange(FrankensteinSymbols.PinsOf(shown.Matrix), 0, 5);
                Assert.DoesNotContain(shown.Megas, mega => mega.Full);
            }
        }
    }

    [Fact]
    public void Each_order_fits_what_it_names()
    {
        var game = new FrankensteinGame();
        Assert.True(game.Fits(new Cc30SlotOrder(FrankensteinOrders.FreeGame, null), Bet));
        Assert.True(game.Fits(new Cc30SlotOrder(FrankensteinOrders.FreeGame, JackpotTier.Grand), Bet));
        Assert.False(game.Fits(new Cc30SlotOrder(FrankensteinOrders.FreeGame, JackpotTier.Major), Bet));
        Assert.True(game.Fits(new Cc30SlotOrder(FrankensteinOrders.Nothing, null), Bet));
        Assert.All(Enumerable.Range(6, 9), kind => Assert.True(game.Fits(new Cc30SlotOrder((short)kind, null), Bet)));
        Assert.All(new short[] { 3, 4, 5, 15, 16 }, kind => Assert.False(game.Fits(new Cc30SlotOrder(kind, null), Bet)));
        Assert.False(game.Fits(new Cc30SlotOrder(8, JackpotTier.Grand), Bet));
        Assert.False(game.Fits(new Cc30SlotOrder(FrankensteinOrders.Nothing, null), new CoinBet(4, 0, 400, 25)));
    }

    private static int[] Pays(FrankensteinSymbol symbol) => [.. Enumerable.Range(3, 3).Select(count => FrankensteinSymbols.PayOf(symbol, count))];

    private static Cc30SlotLevers Levers(short kind, JackpotTier? tier = null) => new(new Cc30SlotOrder(kind, tier), 0);

    private static FrankensteinSymbol[] Columns(params FrankensteinSymbol[][] reels) => [.. reels.SelectMany(reel => reel)];

    // A free grid with Mini pins at these cells, the rest symbols that pay no line: no reel shares a symbol with the one before.
    private static FrankensteinSymbol[] Grid(int[] pins)
    {
        FrankensteinSymbol[] reels = [Jack, Queen, Jack, Queen, Jack];
        var grid = new FrankensteinSymbol[15];
        for (var cell = 0; cell < 15; cell++)
        {
            grid[cell] = pins.Contains(cell) ? MiniPin : reels[cell / 3] == Jack ? (cell % 2 == 0 ? Jack : Ace) : (cell % 2 == 0 ? Queen : King);
        }

        return grid;
    }

    private static FrankensteinSession FreeGame(int left) =>
        new(4, FrankensteinPhase.FreeGame, Grid([]), [], new FrankensteinFree(left, FrankensteinGame.FreeSpins, FrankensteinGame.FreeSpins - left, 0, 0, null), 0, 0, false);
}
