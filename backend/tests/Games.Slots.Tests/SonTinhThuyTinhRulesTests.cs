using Games.Slots.Cc30;
using Games.Slots.SonTinhThuyTinh;
using static Games.Slots.SonTinhThuyTinh.SonTinhThuyTinhSymbols;
using static Games.Slots.Tests.SonTinhThuyTinhCells;

namespace Games.Slots.Tests;

/// <summary>
/// The rules of Sơn Tinh Thuỷ Tinh that the recorded round does not reach: the big Wild, the jackpot's reading, the free game's
/// retriggers, the mini game a free spin opens, and the one rule that keeps a chest nobody opened out of sight.
/// </summary>
public sealed class SonTinhThuyTinhRulesTests
{
    private static readonly SonTinhThuyTinhGame Game = new();

    private static readonly CoinBet Cheapest = SonTinhThuyTinhGame.Ladder.Of("10")!.Value;

    private static readonly CoinBet Dearest = SonTinhThuyTinhGame.Ladder.Of("60")!.Value;

    [Fact]
    public void The_six_bet_levels_are_the_six_pools_the_recorded_frames_list()
    {
        // trialJpl of TutorialData9999b.json: STTT_JACKPOT_25, _50, _250, _500, _2500, _25000.
        Assert.Equal([25L, 50L, 250L, 500L, 2_500L, 25_000L], SonTinhThuyTinhGame.Ladder.Coins);
        Assert.Equal([20], SonTinhThuyTinhGame.Ladder.ExtraCoins);
        Assert.Equal(
            [500L, 1_000L, 5_000L, 10_000L, 50_000L, 500_000L],
            SonTinhThuyTinhGame.Ladder.All.Select(bet => bet.TotalBet));

        // The same frames: a seed of 10,000 coins, and 1 % of a spin's bet fed to the pool of its own level.
        Assert.Equal(10_000, SonTinhThuyTinhGame.Pools.SeedCoins(JackpotTier.Grand));
        Assert.Equal(100, SonTinhThuyTinhGame.Pools.ContributionBp(JackpotTier.Grand));
        Assert.Equal(25_000_000, SonTinhThuyTinhGame.Pools.Seed(JackpotTier.Grand, SonTinhThuyTinhGame.Ladder.Of("50")!.Value));
        Assert.Equal(500, SonTinhThuyTinhGame.Pools.Contribution(JackpotTier.Grand, SonTinhThuyTinhGame.Ladder.Of("50")!.Value));

        // Every bet level plays for its own pool: the client reads a key for each of the six.
        foreach (var bet in SonTinhThuyTinhGame.Ladder.All)
        {
            Assert.Equal(bet, ((ICc30Slot)Game).PoolBet(bet));
        }
    }

    [Fact]
    public void The_twenty_lines_are_the_clients_own_and_each_takes_the_same_row_on_reel_one_and_five()
    {
        Assert.Equal(20, Table.Count);
        Assert.Equal([1, 1, 1, 1, 1], Table.Of(1));
        Assert.Equal([0, 0, 0, 0, 0], Table.Of(2));
        Assert.Equal([2, 2, 0, 2, 2], Table.Of(20));

        // What the jackpot's reading rests on: every line's first and last reel take one row, and the nine
        // (that row, the row of reel 3) pairs the lines take are all nine there are.
        var pairs = new HashSet<(int Edge, int Middle)>();
        for (var line = 1; line <= Table.Count; line++)
        {
            var rows = Table.Of(line);
            Assert.Equal(rows[0], rows[4]);
            pairs.Add((rows[0], rows[2]));
        }

        Assert.Equal(Rows * Rows, pairs.Count);
    }

    /// <summary>The wire lays a grid by ROW and the rules hold it by REEL: the one turn, and what it is worth getting right.</summary>
    [Fact]
    public void A_grid_is_held_by_reel_and_the_rules_never_read_it_by_row()
    {
        var cells = Wire(
            "2", "3", "4", "5", "6",
            "7", "8", "9", "10", "J",
            "A", "R", "2", "3", "4");

        // Reel 1 top to bottom is 2, 7, A — a column of the names above, not the first three of them.
        Assert.Equal([King, Bear, Scatter], cells.Take(Rows));
        Assert.Equal([Elephant, Chung, Bonus], cells.Skip(Rows).Take(Rows));
        Assert.Equal(King, cells[(2 * Rows) + 2]);
        Assert.Empty(Table.Read(cells));
        Assert.NotEqual<IReadOnlyList<short>>(
            cells,
            ByReel("2", "3", "4", "5", "6", "7", "8", "9", "10", "J", "A", "R", "2", "3", "4"));
    }

    [Fact]
    public void The_recorded_grid_taken_by_reel_instead_of_by_row_does_not_pay_what_the_vendor_paid()
    {
        // The fifteen names of the recorded paid spin, laid as if the wire wrote them by reel: line 1 is then
        // Chung, Chung, Elephant, Horse, Bear, which pays nothing — not the three elephants the vendor paid 40 coins for.
        var muddled = ByReel("9", "8", "10", "R", "8", "3", "3", "3", "4", "2", "4", "6", "6", "7", "10");
        Assert.DoesNotContain(new PayLineWin(1, Elephant, 3, 40), Table.Read(muddled));
    }

    [Fact]
    public void Two_kings_pay_and_no_other_symbol_pays_a_run_of_two()
    {
        // The King is the only symbol of the table with a pay for a run of two (Sprites/info2.png: x 2).
        Assert.Equal(2, Multiples[King][2]);
        foreach (var symbol in Paying.Where(symbol => symbol != King))
        {
            Assert.Equal(0, Multiples[symbol][2]);
        }

        var cells = ByReel(
            "2", "9", "9",
            "2", "9", "9",
            "9", "9", "9",
            "9", "9", "9",
            "9", "9", "9");
        Assert.Contains(new PayLineWin(2, King, 2, 2), Table.Read(cells));
    }

    [Fact]
    public void A_line_of_wilds_pays_nothing_and_pops_the_lowest_line_it_runs_on()
    {
        // The top row all Wild: lines 2, 8 and 16 are all Wild, and line 2 is the lowest of them.
        var cells = ByReel(
            "K", "3", "5",
            "K", "K", "K",
            "K", "8", "6",
            "K", "K", "K",
            "K", "7", "3");
        var spin = SonTinhThuyTinhSpin.Read(cells);

        Assert.Equal(2, spin.JackpotLine);
        Assert.DoesNotContain(spin.Wins, win => win.Line is 2 or 8 or 16);
        Assert.DoesNotContain(spin.Wins, win => win.Symbol == Wild);
        Assert.Equal(0, Multiples[Wild].Max());
    }

    [Fact]
    public void Five_wilds_pop_on_a_crooked_line_too()
    {
        // Line 4 is 0, 1, 2, 1, 0 and is the lowest all-Wild line here; the three straight rows are not all Wild.
        var cells = ByReel(
            "K", "3", "5",
            "K", "K", "K",
            "8", "6", "K",
            "K", "K", "K",
            "K", "7", "3");
        Assert.Equal(4, SonTinhThuyTinhSpin.JackpotLineOf(cells));
    }

    [Fact]
    public void Four_wilds_and_a_paying_cell_pay_that_cell_and_pop_nothing()
    {
        // Line 2: K, K, 6, K, K — the run is counted from the first cell, the Wilds in front included.
        var cells = ByReel(
            "K", "3", "5",
            "K", "K", "K",
            "6", "8", "9",
            "K", "K", "K",
            "K", "7", "3");
        var spin = SonTinhThuyTinhSpin.Read(cells);

        Assert.Equal(0, spin.JackpotLine);
        Assert.Contains(new PayLineWin(2, Tiger, 5, 140), spin.Wins);
    }

    [Fact]
    public void The_big_wild_takes_the_whole_of_reel_two_or_reel_four_and_never_one_cell_of_them()
    {
        var random = new Xoshiro(9_999_625);
        var wholes = 0;
        for (var spin = 0; spin < 20_000; spin++)
        {
            var cells = SonTinhThuyTinhReels.Draw(random);
            foreach (var reel in (int[])[1, 3])
            {
                var wilds = 0;
                for (var row = 0; row < Rows; row++)
                {
                    wilds += cells[(reel * Rows) + row] == Wild ? 1 : 0;
                }

                Assert.True(wilds is 0 or Rows, $"Reel {reel + 1} showed {wilds} Wilds.");
                wholes += wilds == Rows ? 1 : 0;
            }
        }

        // Once in twenty on each of the two reels, give or take: 40,000 chances, 2,000 expected.
        Assert.InRange(wholes, 1_800, 2_200);
    }

    [Fact]
    public void A_free_spin_of_three_scatters_adds_its_own_free_spins()
    {
        var opening = SonTinhThuyTinhSpin.Read(Wire(
            "A", "3", "5", "A", "6",
            "7", "8", "9", "10", "J",
            "A", "4", "2", "3", "4"));
        Assert.Equal(3, opening.Scatters);
        var step = SonTinhThuyTinhGame.Opened(Dearest, opening, [], OutcomeSource.Drawn);
        Assert.Equal((5, 5), Free(step));

        // The first free spin shows four Scatters: ten more, on top of the four it leaves behind.
        var retrigger = SonTinhThuyTinhSpin.Read(Wire(
            "A", "3", "5", "A", "6",
            "7", "8", "9", "10", "J",
            "A", "4", "2", "A", "4"));
        Assert.Equal(4, retrigger.Scatters);
        var after = SonTinhThuyTinhGame.FreeSpun(SonTinhThuyTinhGame.Read(step.State), retrigger, []);

        Assert.Equal((4 + 10, 5 + 10), Free(after));
        Assert.Equal(PlayCommand.FreeSpin, after.Next);
        Assert.Equal(Dearest.Pay(100), after.Won);   // four Scatters pay 100 coins
    }

    [Fact]
    public void A_free_spin_of_three_bonuses_opens_a_mini_game_and_the_free_game_waits_for_it()
    {
        var opening = SonTinhThuyTinhSpin.Read(Wire(
            "A", "3", "5", "A", "6",
            "7", "8", "9", "10", "J",
            "A", "4", "2", "3", "4"));
        var step = SonTinhThuyTinhGame.Opened(Dearest, opening, [], OutcomeSource.Drawn);

        var withBonus = SonTinhThuyTinhSpin.Read(Wire(
            "R", "3", "5", "R", "6",
            "7", "8", "9", "10", "J",
            "R", "4", "2", "3", "4"));
        var free = SonTinhThuyTinhGame.FreeSpun(SonTinhThuyTinhGame.Read(step.State), withBonus, UnshuffledChests());
        var session = SonTinhThuyTinhGame.ReadShown(free.Shown).After;

        Assert.Equal(PlayCommand.MiniGame, free.Next);
        Assert.Equal(SonTinhThuyTinhPhase.MiniGame, session.Phase);
        Assert.Equal((4, 5), (session.FreeLeft, session.FreeTotal));
        Assert.Equal(1, session.MiniCount);   // the paid spin opened none, so this is the session's first
        Assert.Equal(3, session.MiniLeft);

        // Its three picks done, the session goes back to the free spins it still owes.
        var state = free.State;
        foreach (var box in (int[])[14, 13, 12])
        {
            state = SonTinhThuyTinhGame.Picked(SonTinhThuyTinhGame.Read(state), box)!.State;
        }

        Assert.Equal(SonTinhThuyTinhPhase.FreeGame, SonTinhThuyTinhGame.Read(state).Session.Phase);
    }

    [Fact]
    public void A_chest_opens_once_and_only_a_chest_of_the_board_opens_at_all()
    {
        var opening = SonTinhThuyTinhSpin.Read(Wire(
            "R", "3", "5", "R", "6",
            "7", "8", "9", "10", "J",
            "R", "4", "2", "3", "4"));
        var step = SonTinhThuyTinhGame.Opened(Dearest, opening, UnshuffledChests(), OutcomeSource.Drawn);
        var held = SonTinhThuyTinhGame.Read(step.State);

        Assert.Null(SonTinhThuyTinhGame.Picked(held, -1));
        Assert.Null(SonTinhThuyTinhGame.Picked(held, SonTinhThuyTinhMiniGame.Boxes));
        var first = SonTinhThuyTinhGame.Picked(held, 14)!;
        Assert.Equal(Dearest.Pay(400), first.Won);
        Assert.Null(SonTinhThuyTinhGame.Picked(SonTinhThuyTinhGame.Read(first.State), 14));

        // Nothing else moves the session on: the free spin command is not this phase's.
        Assert.Null(Game.Advance(first.State, PlayCommand.FreeSpin, 0, new Xoshiro(1)));
    }

    /// <summary>🔴 The one rule that keeps the mini game honest: a chest nobody opened is nowhere a frame, the history or an operator's page can read it.</summary>
    [Fact]
    public void What_a_step_shows_never_holds_a_chest_the_player_has_not_opened()
    {
        var opening = SonTinhThuyTinhSpin.Read(Wire(
            "R", "3", "5", "R", "6",
            "7", "8", "9", "10", "J",
            "R", "4", "2", "3", "4"));
        // A board whose unopened chests are all 400: if one of them leaked, the number 400 would be in the shown JSON.
        var board = Chests(100, 400, 400, 400, 400, 400, 400, 400, 400, 400, 400, 400, 400, 400, 400);
        var step = SonTinhThuyTinhGame.Opened(Dearest, opening, board, OutcomeSource.Drawn);

        Assert.DoesNotContain("400", step.Shown);
        Assert.Contains("400", step.State);   // the store keeps them, so a pick cannot be steered afterwards

        var picked = SonTinhThuyTinhGame.Picked(SonTinhThuyTinhGame.Read(step.State), 0)!;
        Assert.DoesNotContain("400", picked.Shown);
        Assert.Equal(100, SonTinhThuyTinhGame.ReadShown(picked.Shown).PickedCoins);
        Assert.Null(Game.ReadGrid(picked.Shown));   // a pick shows no grid
    }

    [Fact]
    public void The_grid_an_operators_page_reads_back_is_the_one_the_step_showed()
    {
        var cells = Wire(
            "9", "8", "10", "R", "8",
            "3", "3", "3", "4", "2",
            "4", "6", "6", "7", "10");
        var step = SonTinhThuyTinhGame.Opened(Cheapest, SonTinhThuyTinhSpin.Read(cells), [], OutcomeSource.Drawn);
        var grid = Game.ReadGrid(step.Shown)!;

        Assert.Equal((Reels, Rows, false), (grid.Reels, grid.Rows, grid.Free));
        Assert.Equal(cells, grid.Cells);
        Assert.Empty(grid.Marks);

        // Three elephants on line 1, the middle row of reels 1, 2 and 3: cells 1, 4 and 7 by reel.
        Assert.Equal([1, 4, 7], grid.Lit);
    }

    [Fact]
    public void An_operators_orders_each_do_what_they_say_at_every_bet()
    {
        var random = new Xoshiro(625);
        foreach (var bet in SonTinhThuyTinhGame.Ladder.All)
        {
            foreach (var order in Game.Orders)
            {
                Assert.True(Game.Fits(order, bet));
                for (var attempt = 0; attempt < 20; attempt++)
                {
                    var step = Game.Spin(bet, new Cc30SlotLevers(order, 0), random);
                    var spin = SonTinhThuyTinhGame.ReadShown(step.Shown).Spin!;
                    Assert.Equal(OutcomeSource.Forced, step.Source);
                    switch (order.Kind)
                    {
                        case SonTinhThuyTinhOrders.Jackpot:
                            Assert.True(spin.PopsJackpot);
                            Assert.Equal(new JackpotPop(JackpotTier.Grand, 0), step.Pop);
                            break;
                        case SonTinhThuyTinhOrders.FreeGame:
                            Assert.True(spin.OpensFreeGame);
                            break;
                        case SonTinhThuyTinhOrders.MiniGame:
                            Assert.True(spin.OpensMiniGame);
                            Assert.Equal(PlayCommand.MiniGame, step.Next);
                            break;
                        default:
                            Assert.True(spin.IsBlank);
                            Assert.Equal(0, step.Won);
                            Assert.Null(step.Next);
                            break;
                    }
                }
            }
        }
    }

    [Fact]
    public void An_auto_lose_spin_pays_nothing_and_opens_nothing()
    {
        var random = new Xoshiro(42);
        for (var attempt = 0; attempt < 200; attempt++)
        {
            var step = Game.Spin(Dearest, new Cc30SlotLevers(null, PayRates.Scale), random);
            Assert.Equal(OutcomeSource.AutoLose, step.Source);
            Assert.Equal(0, step.Won);
            Assert.Null(step.Next);
            Assert.Null(step.Pop);
        }
    }

    private static (int Left, int Total) Free(Cc30SlotStep step)
    {
        var session = SonTinhThuyTinhGame.ReadShown(step.Shown).After;
        return (session.FreeLeft, session.FreeTotal);
    }
}
