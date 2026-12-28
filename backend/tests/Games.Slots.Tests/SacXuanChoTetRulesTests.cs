using Games.Slots.Cc30;
using Games.Slots.SacXuanChoTet;
using static Games.Slots.SacXuanChoTet.SacXuanChoTetSymbols;
using static Games.Slots.Tests.SacXuanChoTetRecordedTests;

namespace Games.Slots.Tests;

/// <summary>
/// The rules of Sắc Xuân Chợ Tết (gid 622, bundle ktek_slot_9906), read off its own rule pages: the diamond of six reels, the
/// ways read from both ends, the snake's and the horse's multipliers, the fall a win causes, the free game and the GRAND.
/// What the vendor's own server did is held to in <see cref="SacXuanChoTetRecordedTests"/>; this holds the parts the one
/// recording never showed.
/// </summary>
public sealed class SacXuanChoTetRulesTests
{
    private static readonly CoinBet Cheapest = SacXuanChoTetGame.Ladder.Of("10")!.Value;

    private static readonly CoinBet Dearest = SacXuanChoTetGame.Ladder.Of("70")!.Value;

    // ---------------------------------------------------------------------------------------------------------------------
    // The grid
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_grid_is_the_diamond_the_client_draws()
    {
        Assert.Equal([2, 3, 4, 4, 3, 2], Heights);
        Assert.Equal(18, Shown);
        Assert.Equal(18, Heights.Sum());
        Assert.Equal(24, SacXuanChoTetSymbols.Cells);
        Assert.Equal(25, SpinCoins);
    }

    [Fact]
    public void A_cell_a_reel_does_not_have_is_the_familys_empty_cell()
    {
        var cells = Wire("4", "5", "6", "7", "8", "9", "J", "Q", "4", "5", "6", "7", "8", "9", "J", "Q", "4", "5");
        Assert.Equal(Cc30SlotGrid.NoCell, cells[2]);     // reel 1 shows two rows
        Assert.Equal(Cc30SlotGrid.NoCell, cells[3]);
        Assert.Equal(Cc30SlotGrid.NoCell, cells[7]);     // reel 2 shows three
        Assert.NotEqual(Cc30SlotGrid.NoCell, cells[11]); // reel 3 shows four
        Assert.Equal(Cc30SlotGrid.NoCell, cells[19]);    // reel 5 shows three
        Assert.Equal(Cc30SlotGrid.NoCell, cells[22]);    // reel 6 shows two
        Assert.Equal(Cc30SlotGrid.NoCell, cells[23]);

        // No symbol of the version may take that code, or a cell that is not there would read as one that is.
        Assert.DoesNotContain(Cc30SlotGrid.NoCell, All);
    }

    [Fact]
    public void A_grid_whose_empty_cells_are_in_the_wrong_place_is_refused()
    {
        var cells = Wire("4", "5", "6", "7", "8", "9", "J", "Q", "4", "5", "6", "7", "8", "9", "J", "Q", "4", "5");
        Assert.Equal(24, cells.Length);

        var short1 = cells.ToArray();
        short1[1] = Cc30SlotGrid.NoCell;                                     // a cell reel 1 does have, left empty
        Assert.Throws<ArgumentException>(() => SacXuanChoTetBoard.Read(short1, 1, 1));

        var long1 = cells.ToArray();
        long1[2] = Queen;                                                    // a cell reel 1 does not have, filled
        Assert.Throws<ArgumentException>(() => SacXuanChoTetBoard.Read(long1, 1, 1));

        Assert.Throws<ArgumentException>(() => SacXuanChoTetBoard.Read(new short[18], 1, 1));
    }

    [Fact]
    public void The_wire_and_the_rectangle_say_the_same_grid()
    {
        var byReel = new[] { "4", "5", "6", "7", "8", "9", "J", "Q", "4", "5", "6", "7", "8", "9", "J", "Q", "4", "5" };
        var cells = Wire(byReel);
        Assert.Equal([.. byReel.Select(SacXuanChoTetSymbols.Of)], Pack(cells));
        Assert.Equal(cells, Unpack(Pack(cells)));
    }

    [Fact]
    public void The_mirror_turns_the_reels_round_and_is_its_own_reverse()
    {
        var cells = Wire("4", "5", "6", "7", "8", "9", "J", "Q", "4", "5", "6", "7", "8", "9", "J", "Q", "2", "3");
        var mirror = Mirror(cells);
        Assert.Equal([Envelope, Pouch], new[] { mirror[0], mirror[1] });     // reel 6 of the grid is reel 1 of the mirror
        Assert.Equal(cells, Mirror(mirror));
        for (var cell = 0; cell < SacXuanChoTetSymbols.Cells; cell++)
        {
            Assert.Equal(cell, MirrorOf(MirrorOf(cell)));
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The ways, from both ends
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_run_of_three_from_the_left_pays_and_one_that_starts_on_reel_two_pays_nothing()
    {
        var left = Board("Q", "8", "Q", "4", "5", "Q", "6", "7", "8", "4", "5", "6", "7", "8", "9", "J", "4", "5");
        Assert.Equal([new WayWin(Queen, 3, 1, 4)], left.Left);
        Assert.Empty(left.Right);

        // The very same run moved one reel along: all ways begins at an END, never in the middle (Info_5.png).
        var middle = Board("4", "5", "Q", "8", "9", "Q", "6", "7", "8", "Q", "5", "6", "7", "8", "9", "J", "4", "5");
        Assert.Empty(middle.Left);
        Assert.Empty(middle.Right);
        Assert.Equal(0, middle.WonCoins);
    }

    [Fact]
    public void A_run_of_three_from_the_right_pays_as_one_from_the_left_does()
    {
        var board = Board("4", "5", "6", "7", "8", "9", "J", "8", "4", "5", "6", "Q", "7", "8", "Q", "J", "Q", "5");
        Assert.Empty(board.Left);
        Assert.Equal([new WayWin(Queen, 3, 1, 4)], board.Right);
        Assert.Equal((0L, 4L), (board.LeftCoins, board.RightCoins));
    }

    [Fact]
    public void A_run_over_all_six_reels_pays_at_both_ends()
    {
        var board = Board("Q", "5", "Q", "7", "8", "Q", "J", "8", "4", "Q", "6", "7", "8", "Q", "J", "9", "Q", "5");
        Assert.Equal([new WayWin(Queen, 6, 1, 10)], board.Left);
        Assert.Equal([new WayWin(Queen, 6, 1, 10)], board.Right);
        Assert.Equal(20L, board.LeftCoins + board.RightCoins);
    }

    [Fact]
    public void A_cell_a_reel_does_not_have_neither_takes_a_way_nor_breaks_a_run()
    {
        // The Q stands on every reel once. Reel 1 shows two cells, so it takes one way and not four.
        var board = Board("Q", "5", "Q", "7", "8", "Q", "J", "8", "4", "Q", "6", "7", "8", "Q", "J", "9", "Q", "5");
        Assert.Equal(1, Assert.Single(board.Left).Ways);

        // 🔴 The empty cells carry no symbol, so a run crosses the short reels without a break: six reels, not three.
        Assert.Equal(6, Assert.Single(board.Left).Reels);
    }

    [Fact]
    public void The_wild_carries_a_run_over_a_reel_that_missed_the_symbol()
    {
        // The bánh tét stands on reels 1 and 3; reel 2 shows none, and the wild stands in for it.
        var board = Board("4", "5", "K", "7", "8", "4", "J", "8", "9", "5", "6", "7", "8", "9", "J", "Q", "6", "5");
        Assert.Equal([new WayWin(BanhTet, 3, 1, 10)], board.Left);
        Assert.Empty(board.Right);

        // 🔴 The family refuses a run of WILDS ALONE, and this version can never show one: the wild lands on reels 2 to 5
        // only (Info_4.png) and every run begins on reel 1 or on reel 6, so the symbol itself always stands where a run
        // starts. The rule is kept all the same, because the table is read by the family's code.
        Assert.False(TakesWild(0));
        Assert.False(TakesWild(Reels - 1));
    }

    [Fact]
    public void The_wild_never_stands_for_the_scatter_nor_for_the_jackpot_symbol()
    {
        // Two Scatters and a wild where a third Scatter would open the free game: it stays shut (Info_4.png, "trừ Scatter và Jackpot").
        var board = Board("A", "5", "A", "7", "8", "K", "J", "8", "4", "5", "6", "7", "8", "9", "J", "4", "6", "5");
        Assert.Equal(2, board.Scatters);
        Assert.Equal(0, SacXuanChoTetPlay.FreeSpinsOf(board.Scatters));

        var jackpot = Board("JP", "5", "JP", "7", "8", "K", "J", "8", "4", "5", "6", "7", "8", "9", "J", "4", "6", "5");
        Assert.Equal(2, jackpot.Jackpots);
        Assert.False(jackpot.Pops);
    }

    [Fact]
    public void Each_way_of_a_run_pays_the_tables_coins_for_its_length()
    {
        // Two queens on reel 2 and two on reel 3: four ways over three reels, at four coins each.
        var board = Board("Q", "5", "Q", "Q", "8", "Q", "Q", "8", "4", "5", "6", "7", "8", "9", "J", "4", "6", "5");
        Assert.Equal([new WayWin(Queen, 3, 4, 4)], board.Left);
        Assert.Equal(16L, board.LeftCoins);
    }

    [Fact]
    public void The_pay_table_is_the_five_cards_of_the_rule_page()
    {
        (short Symbol, int[] Pays)[] cards =
        [
            (Envelope, [15, 20, 25, 30]),
            (Pouch, [15, 20, 25, 30]),
            (BanhTet, [10, 12, 18, 20]),
            (BanhChung, [10, 12, 18, 20]),
            (Tangerine, [6, 10, 12, 15]),
            (Chrysanthemum, [6, 10, 12, 15]),
            (Eight, [5, 8, 10, 12]),
            (Nine, [5, 8, 10, 12]),
            (Jack, [4, 6, 8, 10]),
            (Queen, [4, 6, 8, 10]),
        ];

        Assert.Equal(10, Paying.Count);
        foreach (var (symbol, pays) in cards)
        {
            Assert.Equal(0, Table.PayOf(symbol, 2));
            Assert.Equal(pays, new[] { Table.PayOf(symbol, 3), Table.PayOf(symbol, 4), Table.PayOf(symbol, 5), Table.PayOf(symbol, 6) });
        }

        // The wild, the Scatter and the jackpot symbol pay no run of their own.
        foreach (var symbol in (short[])[Wild, Scatter, Jackpot])
        {
            Assert.False(Pays(symbol));
            Assert.Equal(0, Table.PayOf(symbol, 6));
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The two multipliers
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_paid_games_multiplier_is_the_boards_own_and_stops_at_five()
    {
        Assert.Equal(1, SacXuanChoTetPlay.Raise(1, 0, free: false));
        Assert.Equal(3, SacXuanChoTetPlay.Raise(1, 2, free: false));
        Assert.Equal(5, SacXuanChoTetPlay.Raise(1, 4, free: false));
        Assert.Equal(5, SacXuanChoTetPlay.Raise(1, 9, free: false));

        // 🔴 What the paid game carried is never read: the client starts its count from 1 on every step of it.
        Assert.Equal(2, SacXuanChoTetPlay.Raise(5, 1, free: false));
    }

    [Fact]
    public void The_free_games_multiplier_climbs_by_two_and_is_kept_to_the_end()
    {
        Assert.Equal(2, SacXuanChoTetPlay.Raise(2, 0, free: true));
        Assert.Equal(6, SacXuanChoTetPlay.Raise(2, 2, free: true));
        Assert.Equal(8, SacXuanChoTetPlay.Raise(6, 1, free: true));
        Assert.Equal(20, SacXuanChoTetPlay.Raise(18, 1, free: true));
        Assert.Equal(20, SacXuanChoTetPlay.Raise(20, 4, free: true));

        // Each side counts its own symbol: the envelope is the snake's, the pouch the horse's.
        var board = Board("2", "3", "2", "7", "8", "3", "J", "8", "4", "5", "6", "7", "8", "9", "J", "4", "6", "5");
        Assert.Equal((2, 2), (Count(board.Cells, Envelope), Count(board.Cells, Pouch)));
    }

    [Fact]
    public void A_win_on_one_side_takes_that_sides_multiplier_and_a_win_on_both_takes_them_added()
    {
        // Three queens from the left and nothing from the right, at the paid game's flat 1: the table's coins, once.
        var left = SacXuanChoTetBoard.Read(
            Wire("Q", "5", "Q", "4", "8", "Q", "J", "8", "4", "5", "6", "7", "8", "9", "J", "4", "6", "7"), 3, 4);
        Assert.Equal(3, left.Multiply);
        Assert.Equal(12L, left.WonCoins);                                   // 4 coins × 3

        // 🔴 A win at BOTH ends is multiplied by the two added, so the smallest multiplier of all still doubles it. That is
        // the version's own arithmetic (MultiplyResult9906.js:258-299), and four frames of the recording are exactly this.
        var both = SacXuanChoTetBoard.Read(
            Wire("Q", "5", "Q", "4", "8", "Q", "J", "8", "4", "Q", "6", "7", "8", "Q", "J", "9", "Q", "5"), 3, 4);
        Assert.Equal(7, both.Multiply);
        Assert.Equal(20L, both.LeftCoins + both.RightCoins);
        Assert.Equal(140L, both.WonCoins);                                  // (10 + 10) × (3 + 4)
    }

    [Fact]
    public void A_board_that_pays_nothing_is_multiplied_by_nothing()
    {
        var board = SacXuanChoTetBoard.Read(
            Wire("4", "5", "6", "7", "8", "9", "J", "8", "4", "5", "6", "7", "8", "9", "J", "4", "6", "5"), 5, 5);
        Assert.Equal(0, board.Multiply);
        Assert.Equal(0L, board.WonCoins);
        Assert.True(board.IsBlank);
    }

    [Fact]
    public void A_multiplier_below_one_is_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => SacXuanChoTetPlay.Raise(0, 1, free: true));

    // ---------------------------------------------------------------------------------------------------------------------
    // The fall
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_win_takes_its_cells_away_and_what_stood_above_them_drops_to_the_foot()
    {
        var board = Board("Q", "5", "Q", "4", "8", "Q", "J", "8", "4", "5", "6", "7", "8", "9", "J", "4", "6", "7");
        Assert.True(board.Cascades);
        Assert.Equal([0, 4, 8], board.Destroyed);                           // the queen of reels 1, 2 and 3

        var fallen = SacXuanChoTetReels.Cascade(board.Cells, board.Destroyed, new Xoshiro(7));
        Assert.Equal(BanhChung, fallen[1]);                                 // reel 1: the 5 drops to the foot
        Assert.Equal((short)Eight, fallen[6]);                            // reel 2: the 4 and the 8 drop by one
        Assert.Equal(BanhTet, fallen[5]);
        Assert.Equal([Jack, Eight, BanhTet], new[] { fallen[9], fallen[10], fallen[11] });
        Assert.Equal(Cc30SlotGrid.NoCell, fallen[2]);                       // and the reels keep their heights
        Assert.Equal(Cc30SlotGrid.NoCell, fallen[23]);
    }

    [Fact]
    public void Nothing_that_falls_in_is_a_scatter_or_a_jackpot_symbol()
    {
        var random = new Xoshiro(9_906);
        var every = Enumerable.Range(0, SacXuanChoTetSymbols.Cells).ToArray();
        for (var round = 0; round < 500; round++)
        {
            var fallen = SacXuanChoTetReels.Cascade(SacXuanChoTetReels.DrawFree(random), every, random);
            Assert.Equal(0, Count(fallen, Scatter));
            Assert.Equal(0, Count(fallen, Jackpot));
        }
    }

    [Fact]
    public void A_board_that_pays_nothing_owes_no_respin()
    {
        var board = Board("4", "5", "6", "7", "8", "9", "J", "8", "4", "5", "6", "7", "8", "9", "J", "4", "6", "5");
        Assert.False(board.Cascades);
        Assert.Empty(board.Destroyed);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The free game and the jackpot
    // ---------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 0)]
    [InlineData(3, 10)]
    [InlineData(4, 10)]
    [InlineData(5, 10)]
    [InlineData(6, 10)]
    public void Three_scatters_or_more_give_ten_free_spins_and_fewer_give_none(int scatters, int spins) =>
        Assert.Equal(spins, SacXuanChoTetPlay.FreeSpinsOf(scatters));

    [Fact]
    public void A_scatter_inside_the_free_game_adds_one_spin_and_a_respin_adds_nothing()
    {
        var step = Opened("A", "5", "A", "7", "8", "A", "J", "8", "4", "Q", "6", "7", "8", "9", "J", "4", "6", "5");
        Assert.Equal(10, SacXuanChoTetGame.Read(step.State).FreeLeft);
        Assert.Null(step.Pop);
        Assert.Equal(0, step.Won);

        // One free spin that shows two Scatters and pays nothing: nine left, and two more.
        step = Free(step, "A", "5", "A", "7", "8", "9", "J", "8", "4", "5", "6", "7", "8", "9", "J", "4", "6", "5");
        var after = SacXuanChoTetGame.Read(step.State);
        Assert.Equal(11, after.FreeLeft);
        Assert.Equal(12, after.FreeTotal);

        // 🔴 A free spin that wins keeps its Scatters standing through the whole fall — no win ever takes one away — so the
        // respin must award nothing, or one Scatter would be paid as many spins as the fall is long.
        step = Free(step, "Q", "A", "Q", "7", "9", "Q", "J", "8", "4", "5", "6", "7", "8", "9", "J", "4", "6", "5");
        after = SacXuanChoTetGame.Read(step.State);
        Assert.Equal(SacXuanChoTetPhase.Respin, after.Phase);
        Assert.Equal(11, after.FreeLeft);                                   // 11 − 1 spent + 1 for the Scatter
        var respun = SacXuanChoTetGame.Respun(after, SacXuanChoTetGame.Board(after.Cells, after, after.Fell));
        Assert.Equal(1, SacXuanChoTetGame.ReadShown(respun.Shown).Board.Scatters);
        Assert.Equal(0, SacXuanChoTetGame.ReadShown(respun.Shown).FreeAwarded);
        Assert.Equal(11, SacXuanChoTetGame.Read(respun.State).FreeLeft);
    }

    [Fact]
    public void A_respin_spends_no_free_spin_and_belongs_to_the_game_the_spin_before_it_did()
    {
        // A paid spin that pays and opens the free game: the fall runs FIRST, in the paid game (subState 81), and the free
        // spins wait behind it.
        var step = Opened("Q", "5", "Q", "A", "8", "Q", "J", "8", "A", "5", "6", "7", "8", "9", "J", "4", "A", "7");
        var after = SacXuanChoTetGame.Read(step.State);
        Assert.Equal(SacXuanChoTetPhase.Respin, after.Phase);
        Assert.Equal(10, after.FreeLeft);
        Assert.False(after.Free);
        Assert.False(SacXuanChoTetGame.ReadShown(step.Shown).Free);

        var respun = SacXuanChoTetGame.Respun(after, SacXuanChoTetGame.Board(after.Cells, carried: null, after.Fell));
        Assert.False(SacXuanChoTetGame.ReadShown(respun.Shown).Free);
        Assert.Equal(10, SacXuanChoTetGame.Read(respun.State).FreeLeft);
    }

    [Fact]
    public void Three_jackpot_symbols_pop_the_grand_once_in_a_session()
    {
        var step = Opened("A", "5", "A", "7", "8", "A", "J", "8", "4", "5", "6", "7", "8", "9", "J", "4", "6", "5");
        Assert.Null(step.Pop);

        step = Free(step, "JP", "5", "JP", "7", "8", "9", "J", "8", "4", "5", "6", "7", "8", "9", "JP", "4", "6", "5");
        Assert.Equal(new JackpotPop(JackpotTier.Grand, 0), step.Pop);
        Assert.True(SacXuanChoTetGame.Read(step.State).Popped);

        // A second board of three does not pop again: one pop a session.
        step = Free(step, "JP", "5", "JP", "7", "8", "9", "J", "8", "4", "5", "6", "7", "8", "9", "JP", "4", "6", "5");
        Assert.Null(step.Pop);
    }

    [Fact]
    public void A_paid_spin_never_shows_the_jackpot_symbol()
    {
        var random = new Xoshiro(622);
        for (var spin = 0; spin < 20_000; spin++)
        {
            Assert.Equal(0, Count(SacXuanChoTetReels.DrawPaid(random), Jackpot));
        }
    }

    [Fact]
    public void The_wild_lands_on_reels_two_to_five_and_nowhere_else()
    {
        Assert.Equal([false, true, true, true, true, false], Enumerable.Range(0, Reels).Select(TakesWild));
        var random = new Xoshiro(9_906_1);
        var seen = 0;
        for (var spin = 0; spin < 20_000; spin++)
        {
            var cells = SacXuanChoTetReels.DrawPaid(random);
            for (var cell = 0; cell < SacXuanChoTetSymbols.Cells; cell++)
            {
                if (cells[cell] == Wild)
                {
                    Assert.True(TakesWild(ReelOf(cell)));
                    seen++;
                }
            }
        }

        // And the draw did show the thing it is meant to keep off the ends: a test that saw none would prove nothing.
        Assert.True(seen > 1_000, $"the draw laid {seen} wilds");
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The bets, the pools and an operator's orders
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_ladder_is_the_seven_bets_the_clients_pools_name()
    {
        Assert.Equal([40, 200, 400, 2_000, 4_000, 20_000, 40_000], SacXuanChoTetGame.Ladder.Coins);
        Assert.Equal([25], SacXuanChoTetGame.Ladder.ExtraCoins);
        Assert.Equal(0, SacXuanChoTetGame.Ladder.FirstExtraKey);
        Assert.Equal(
            [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000],
            SacXuanChoTetGame.Ladder.All.Select(bet => bet.TotalBet));
        Assert.Equal(["10", "20", "30", "40", "50", "60", "70"], SacXuanChoTetGame.Ladder.All.Select(bet => bet.Id));
        Assert.Null(SacXuanChoTetGame.Ladder.Of("80"));
        Assert.Null(SacXuanChoTetGame.Ladder.Of("71"));
    }

    [Fact]
    public void Every_bet_level_has_a_grand_pool_seeded_in_its_own_coins()
    {
        var slot = (ICc30Slot)new SacXuanChoTetGame();
        Assert.Equal("9906", slot.ServiceId);
        Assert.Equal(622, slot.GameId);
        Assert.Equal([JackpotTier.Grand], SacXuanChoTetGame.Pools.Tiers);
        Assert.Equal(20_000, SacXuanChoTetGame.Pools.SeedCoins(JackpotTier.Grand));
        Assert.Equal(100, SacXuanChoTetGame.Pools.ContributionBp(JackpotTier.Grand));

        // The seeds the client's own trial numbers name, level for level (Config9906.js DEFAULT_TRIAL_JACKPOT).
        Assert.Equal(
            [800_000L, 4_000_000L, 8_000_000L, 40_000_000L, 80_000_000L, 400_000_000L, 800_000_000L],
            SacXuanChoTetGame.Ladder.All.Select(bet => SacXuanChoTetGame.Pools.Seed(JackpotTier.Grand, bet)));

        // And one spin of the dearest feeds 10,000, which is what trialJpl's 9906_7_GRAND holds over its seed.
        Assert.Equal(10_000, SacXuanChoTetGame.Pools.Contribution(JackpotTier.Grand, Dearest));
        Assert.Equal(10, SacXuanChoTetGame.Pools.Contribution(JackpotTier.Grand, Cheapest));

        // The pool a spin plays for is its own level's: seven pools, not one.
        foreach (var bet in SacXuanChoTetGame.Ladder.All)
        {
            Assert.Equal(bet, slot.PoolBet(bet));
        }
    }

    [Fact]
    public void An_order_fits_every_bet_and_only_the_tier_it_names()
    {
        var slot = new SacXuanChoTetGame();
        Assert.Equal(3, slot.Orders.Count);
        foreach (var order in slot.Orders)
        {
            foreach (var bet in SacXuanChoTetGame.Ladder.All)
            {
                Assert.True(slot.Fits(order, bet));
            }
        }

        Assert.False(slot.Fits(new Cc30SlotOrder(SacXuanChoTetOrders.Jackpot, JackpotTier.Mini), Dearest));
        Assert.False(slot.Fits(new Cc30SlotOrder(SacXuanChoTetOrders.FreeGame, JackpotTier.Grand), Dearest));
        Assert.False(slot.Fits(new Cc30SlotOrder(99, null), Dearest));
        Assert.False(slot.Fits(new Cc30SlotOrder(SacXuanChoTetOrders.Nothing, null), new CoinBet(9, 0, 1, 25)));
    }

    [Fact]
    public void An_order_of_nothing_pays_nothing_and_opens_nothing()
    {
        var slot = new SacXuanChoTetGame();
        var random = new Xoshiro(3);
        for (var spin = 0; spin < 500; spin++)
        {
            var step = slot.Spin(Dearest, new Cc30SlotLevers(new Cc30SlotOrder(SacXuanChoTetOrders.Nothing, null), 0), random);
            Assert.Equal(0, step.Won);
            Assert.Null(step.Next);
            Assert.Null(step.Pop);
            Assert.Equal(OutcomeSource.Forced, step.Source);
        }
    }

    [Fact]
    public void An_auto_lose_of_the_whole_scale_pays_nothing()
    {
        var slot = new SacXuanChoTetGame();
        var random = new Xoshiro(4);
        for (var spin = 0; spin < 500; spin++)
        {
            var step = slot.Spin(Dearest, new Cc30SlotLevers(null, PayRates.Scale), random);
            Assert.Equal(0, step.Won);
            Assert.Null(step.Next);
            Assert.Equal(OutcomeSource.AutoLose, step.Source);
        }
    }

    [Fact]
    public void An_order_of_the_free_game_opens_it()
    {
        var slot = new SacXuanChoTetGame();
        var random = new Xoshiro(5);
        for (var spin = 0; spin < 200; spin++)
        {
            var step = slot.Spin(Dearest, new Cc30SlotLevers(new Cc30SlotOrder(SacXuanChoTetOrders.FreeGame, null), 0), random);
            Assert.True(SacXuanChoTetGame.ReadShown(step.Shown).Board.Scatters >= 3);
            Assert.Equal(10, SacXuanChoTetGame.Read(step.State).FreeTotal);
        }
    }

    [Fact]
    public void An_order_of_the_jackpot_plays_a_free_game_out_and_pops_the_grand()
    {
        var slot = (ICc30Slot)new SacXuanChoTetGame();
        var random = new Xoshiro(6);
        for (var session = 0; session < 200; session++)
        {
            var step = slot.Spin(Dearest, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(SacXuanChoTetOrders.Jackpot, JackpotTier.Grand), 0), random);
            var popped = step.Pop is not null;
            var steps = 0;
            while (step.Next is { } next)
            {
                step = slot.Advance(step.State, next, 0, random)!;
                popped |= step.Pop is not null;
                Assert.True(++steps < 10_000);
            }

            Assert.True(popped, $"session {session} never popped");
            Assert.Equal(OutcomeSource.Forced, step.Source);
        }
    }

    [Fact]
    public void An_order_that_does_not_fit_the_bet_is_never_laid_on_the_spin()
    {
        var slot = new SacXuanChoTetGame();
        Assert.Throws<InvalidOperationException>(() => slot.Spin(
            Dearest, new Cc30SlotLevers(new Cc30SlotOrder(SacXuanChoTetOrders.Jackpot, JackpotTier.Mini), 0), new Xoshiro(8)));
    }

    [Fact]
    public void A_bet_that_is_not_of_the_ladder_is_refused() =>
        Assert.Throws<ArgumentException>(() => new SacXuanChoTetGame().Spin(new CoinBet(1, 0, 41, 25), Cc30SlotLevers.None, new Xoshiro(9)));

    // ---------------------------------------------------------------------------------------------------------------------
    // What the store and the operator's page read back
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_session_waits_only_for_the_command_its_phase_names()
    {
        var slot = new SacXuanChoTetGame();
        var step = Opened("Q", "5", "Q", "7", "8", "Q", "J", "8", "4", "5", "6", "7", "8", "9", "J", "4", "6", "7");
        Assert.Equal(PlayCommand.Respin, step.Next);
        Assert.Null(slot.Advance(step.State, PlayCommand.FreeSpin, 0, new Xoshiro(1)));
        Assert.Null(slot.Advance(step.State, PlayCommand.MiniGame, 0, new Xoshiro(1)));
        Assert.NotNull(slot.Advance(step.State, PlayCommand.Respin, 0, new Xoshiro(1)));

        var finished = Opened("4", "5", "6", "7", "8", "9", "J", "8", "4", "5", "6", "7", "8", "9", "J", "4", "6", "5");
        Assert.Null(finished.Next);
        Assert.Null(slot.Advance(finished.State, PlayCommand.Respin, 0, new Xoshiro(1)));
        Assert.Null(slot.Advance(finished.State, PlayCommand.FreeSpin, 0, new Xoshiro(1)));
    }

    [Fact]
    public void The_operators_page_is_shown_the_diamond_and_the_cells_the_win_covered()
    {
        var slot = new SacXuanChoTetGame();
        var step = Opened("Q", "5", "Q", "4", "8", "Q", "J", "8", "4", "5", "6", "7", "8", "9", "J", "4", "6", "7");
        var grid = slot.ReadGrid(step.Shown)!;
        Assert.Equal((6, 4), (grid.Reels, grid.Rows));
        Assert.Equal(24, grid.Cells.Count);
        Assert.Equal([0, 4, 8], grid.Lit);
        Assert.Empty(grid.Marks);
        Assert.False(grid.Free);
        Assert.Equal(Cc30SlotGrid.NoCell, grid.Cells[2]);

        // Every lit cell is a cell the grid really has.
        foreach (var at in grid.Lit)
        {
            Assert.NotEqual(Cc30SlotGrid.NoCell, grid.Cells[at]);
        }

        // A free spin's grid says so, which is how the page knows to draw it as one.
        var free = Opened("A", "5", "A", "7", "8", "A", "J", "8", "4", "5", "6", "7", "8", "9", "J", "4", "6", "5");
        free = Free(free, "Q", "5", "Q", "7", "8", "Q", "J", "8", "4", "5", "6", "7", "8", "9", "J", "4", "6", "7");
        Assert.True(slot.ReadGrid(free.Shown)!.Free);
    }

    [Fact]
    public void The_version_is_one_of_the_family_and_carries_nothing_between_sessions()
    {
        var slot = Assert.Single(Cc30Slots.All, version => version.GameId == SacXuanChoTetGame.Gid);
        Assert.IsType<SacXuanChoTetGame>(slot);
        Assert.Same(slot, Cc30Slots.Of(622));
        Assert.Empty(slot.TrialCarries.BetLevels);
        Assert.Equal(SacXuanChoTetGame.Ladder, slot.Bets);
        Assert.Equal(SacXuanChoTetGame.Pools, slot.Jackpots);
    }

    [Fact]
    public void A_steps_money_is_its_coins_times_the_coin_at_every_bet_level()
    {
        foreach (var bet in SacXuanChoTetGame.Ladder.All)
        {
            var board = SacXuanChoTetGame.Board(
                Wire("Q", "5", "Q", "4", "8", "Q", "J", "8", "4", "Q", "6", "7", "8", "Q", "J", "9", "Q", "5"), carried: null);
            var step = SacXuanChoTetGame.Opened(bet, board, OutcomeSource.Drawn);
            Assert.Equal(board.WonCoins * bet.Coin, step.Won);
            Assert.True(step.Won > 0);
        }
    }

    [Fact]
    public void Every_symbol_has_one_name_and_one_code()
    {
        Assert.Equal(13, All.Count);
        Assert.Equal(All.Count, All.Distinct().Count());
        Assert.Equal(All.Count, All.Select(NameOf).Distinct().Count());
        foreach (var symbol in All)
        {
            Assert.Equal(symbol, SacXuanChoTetSymbols.Of(NameOf(symbol)));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => SacXuanChoTetSymbols.Of("X"));
        Assert.Throws<ArgumentOutOfRangeException>(() => NameOf(99));
    }

    private static SacXuanChoTetBoard Board(params string[] names) =>
        SacXuanChoTetGame.Board(Wire(names), carried: null);

    private static Cc30SlotStep Opened(params string[] names) =>
        SacXuanChoTetGame.Opened(Dearest, Board(names), OutcomeSource.Drawn);

    private static Cc30SlotStep Free(Cc30SlotStep step, params string[] names)
    {
        var session = SacXuanChoTetGame.Read(step.State);
        return SacXuanChoTetGame.FreeSpun(session, SacXuanChoTetGame.Board(Wire(names), session));
    }
}
