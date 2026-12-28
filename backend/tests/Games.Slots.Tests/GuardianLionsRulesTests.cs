using Games.Slots.Cc30;
using Games.Slots.GuardianLions;
using static Games.Slots.GuardianLions.GuardianLionsSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// Sư Tử Hộ Vệ's rules, each read from the client or from the vendor's recording — the comment on every test says which.
/// What the recording itself proves (the pay table, the lines, the per-line multiplier, the free round's counters) is in
/// <see cref="GuardianLionsRecordedTests"/>; what the odds return is in <see cref="GuardianLionsRtpTests"/>.
/// </summary>
public sealed class GuardianLionsRulesTests
{
    /// <summary>
    /// 🔴 The client's lines come in the board's own order (GameConfig9775.ts:11-110): a board of any height plays the first
    /// <see cref="LineCount"/> of them, and not one of those ever names a row above the window. Were the order otherwise, a
    /// short board would pay on cells the player cannot see.
    /// </summary>
    [Theory]
    [InlineData(4, 40)]
    [InlineData(5, 55)]
    [InlineData(6, 70)]
    [InlineData(7, 85)]
    [InlineData(8, 100)]
    public void The_lines_of_a_board_keep_to_the_rows_it_shows(int rowSize, int lines)
    {
        Assert.Equal(lines, LineCount(rowSize));
        var table = LinesOf(rowSize);
        Assert.Equal(lines, table.Count);
        var first = FirstSeenRow(rowSize);
        for (var line = 1; line <= lines; line++)
        {
            Assert.All(table.Of(line), row => Assert.InRange(row, first, Rows - 1));
        }

        // And the line after the last reaches higher, so the count is the client's and not a cut that happens to fit.
        if (lines < LineRows.Count)
        {
            Assert.Contains(LineRows[lines], row => row < first);
        }
    }

    /// <summary>
    /// How a spin cuts its reels (TutorialData9775_VND.json: a reel outside a GigaBlox group runs 3-3-2, 2-3-3 or 1-3-3-1 and
    /// never a run of four; a group of five runs 3-5, a group of six 2-6). Every cell belongs to exactly one block.
    /// </summary>
    [Fact]
    public void Every_cell_belongs_to_one_block_as_tall_as_its_group_is_wide()
    {
        var random = new Xoshiro(9_775);
        for (var at = 0; at < 2_000; at++)
        {
            var blocks = GuardianLionsReels.DrawBlocks(random);
            var seen = new int[Cells];
            foreach (var block in blocks)
            {
                var band = block.Width > 1 ? block.Width : GuardianLionsReels.LoneReelBand;
                Assert.InRange(block.Height, 1, band);
                Assert.InRange(block.Width, 1, Reels);
                Assert.InRange(block.Reel, 0, Reels - block.Width);

                // Only the topmost and bottommost bands may be cut: a band inside the grid is whole.
                Assert.True(block.Height == band || block.Row == 0 || block.Row + block.Height == Rows);
                foreach (var cell in block.CellsOf())
                {
                    seen[cell]++;
                }
            }

            Assert.All(seen, count => Assert.Equal(1, count));
            foreach (var (reel, width) in GuardianLionsReels.GroupsOf(blocks))
            {
                Assert.InRange(width, 2, Reels);
                Assert.InRange(reel, 0, Reels - width);
            }
        }
    }

    /// <summary>
    /// Every board merges at least once, and a second group is rare: a board of six lone reels throws inside the client, which
    /// reads its map of merged reels unguarded on every reel that stops (T489/SlotTableModule9775.ts:147-152) and builds that map
    /// only when the frame names them (GameDataStore9775v3.ts:39). The recorded session agrees: 25 boards of one group, one of two.
    /// </summary>
    [Fact]
    public void Every_board_merges_at_least_one_group()
    {
        var random = new Xoshiro(775_001);
        var two = 0;
        for (var at = 0; at < 20_000; at++)
        {
            var groups = GuardianLionsReels.GroupsOf(GuardianLionsReels.DrawBlocks(random));
            Assert.InRange(groups.Count, 1, 2);
            two += groups.Count - 1;
        }

        // One board in GuardianLionsReels.SecondGroupIn draws a second, and the side it draws in must hold two reels, which all but
        // the widest first groups leave: 20,000 boards give about 760 of them.
        Assert.InRange(two, 500, 1_000);
    }

    /// <summary>
    /// How the lion throws the panel's multiplier (TutorialData9775_VND.json, 25 free spins): two badged units, three one time in
    /// three. A unit is a whole GigaBlox block — one symbol on the screen — or ONE cell of a lone reel's band, which the player
    /// sees as its own symbols. Outside the free round no cell is badged at all.
    /// </summary>
    [Fact]
    public void A_free_spin_badges_two_or_three_units_whole_blocks_and_lone_cells()
    {
        var random = new Xoshiro(775_002);
        var third = 0;
        for (var at = 0; at < 20_000; at++)
        {
            var spin = GuardianLionsSpin.DrawFree(random, collected: 0);
            var badged = new HashSet<int>(spin.Badges);
            Assert.Equal(spin.Badges.Count, badged.Count);

            var units = 0;
            var left = new HashSet<int>(badged);
            foreach (var block in spin.Blocks)
            {
                var cells = block.CellsOf();
                var on = cells.Count(left.Contains);
                if (on == 0)
                {
                    continue;
                }

                // A GigaBlox block wears it whole; a lone reel's band wears it on one cell of itself.
                Assert.Equal(block.IsGiga ? cells.Count : 1, on);
                units++;
                left.ExceptWith(cells);
            }

            Assert.Empty(left);
            Assert.InRange(units, 2, 3);
            third += units - 2;

            Assert.Empty(GuardianLionsSpin.Draw(random, ShortBoard).Badges);
        }

        Assert.InRange(third, 20_000 / 4, 20_000 / 2);
    }

    /// <summary>
    /// 🔴 A Scatter of the paid game never lands where the player cannot see it. The client's own animation scans all 48 cells
    /// for Scatters (parseScatterList) while the win counts only the window, so a Scatter above the window would fly at the
    /// lion and collect nothing.
    /// </summary>
    [Fact]
    public void A_paid_spin_shows_no_scatter_above_the_window()
    {
        var random = new Xoshiro(775_4);
        var scattered = 0;
        for (var at = 0; at < 20_000; at++)
        {
            var spin = GuardianLionsSpin.Draw(random, ShortBoard);
            for (var cell = 0; cell < Cells; cell++)
            {
                if (spin.Cells[cell] == Scatter)
                {
                    scattered++;
                    Assert.True(IsSeen(cell, ShortBoard), $"A Scatter at cell {cell}, above the four rows the player sees.");
                }
            }
        }

        // It looked at Scatters, and plenty of them: a run that drew none would pass the loop above without seeing anything.
        Assert.InRange(scattered, 1_000, 20_000 * Cells);
    }

    /// <summary>
    /// A paying spin of the paid chain wins a respin, which shows one row more and fifteen lines more (Info_8.png); the board
    /// stops at eight rows and a hundred lines, and a spin that pays nothing ends the chain
    /// (NormalGameDirectorModule9775.ts:138, where the rows added are capped at four).
    /// </summary>
    [Fact]
    public void A_paying_spin_wins_a_respin_until_the_board_is_full()
    {
        var game = new GuardianLionsGame();
        var random = new Xoshiro(634_634);
        var bet = GuardianLionsRtpTests.Bet();
        var chains = 0;
        var grown = 0;
        for (var at = 0; at < 5_000 && (chains < 50 || grown < 5); at++)
        {
            var step = game.Spin(bet, Cc30SlotCarries.None, Cc30SlotLevers.None, random);
            var shown = GuardianLionsGame.ReadShown(step.Shown);
            Assert.Equal(ShortBoard, shown.Spin.RowSize);
            var rowSize = ShortBoard;
            var length = 0;
            while (step.Next == PlayCommand.Respin)
            {
                Assert.True(shown.Spin.Pays, "A respin is won by a spin that paid.");
                Assert.True(rowSize < TallBoard, "The board stops at eight rows.");
                step = game.Advance(step.State, PlayCommand.Respin, 0, random)!;
                shown = GuardianLionsGame.ReadShown(step.Shown);
                rowSize++;
                length++;
                Assert.Equal(rowSize, shown.Spin.RowSize);
                Assert.Equal(LineCount(rowSize), LineCount(rowSize - 1) + LinesARow);
            }

            Assert.True(!shown.Spin.Pays || rowSize == TallBoard, "The chain ends on a spin that paid nothing, or on a full board.");
            chains += length > 0 ? 1 : 0;
            grown += rowSize == TallBoard ? 1 : 0;
        }

        Assert.True(chains >= 50, $"Only {chains} chains of respins in 5,000 spins.");
        Assert.True(grown >= 5, $"Only {grown} chains grew the board to eight rows.");
    }

    /// <summary>The bar's four steps and the multiplier each gives (Info_6.png; ProgressBarFree9775.ts:12 <c>[0, 2, 6, 12, 20]</c>).</summary>
    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    [InlineData(5, 3)]
    [InlineData(6, 5)]
    [InlineData(11, 5)]
    [InlineData(12, 10)]
    [InlineData(20, 10)]
    public void The_panel_multiplies_by_what_the_lion_holds(int collected, int multiplier) =>
        Assert.Equal(multiplier, GuardianLionsSpin.MultiplierAt(collected));

    /// <summary>
    /// An operator's jackpot order: the paid spin opens the free round and the round runs until the lion holds twenty and
    /// pours the GRAND out, whatever the draw would have done (docs/TINH-NANG-CHO-PHEP.md).
    /// </summary>
    [Fact]
    public void An_ordered_jackpot_pours_the_grand_out()
    {
        var game = new GuardianLionsGame();
        var random = new Xoshiro(634_1);
        var bet = GuardianLionsRtpTests.Bet();
        for (var round = 0; round < 20; round++)
        {
            var step = game.Spin(bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(GuardianLionsOrders.Jackpot, JackpotTier.Grand), 0), random);
            Assert.Equal(OutcomeSource.Forced, step.Source);
            Assert.False(step.OrderWaits);
            var pops = 0;
            var spins = 0;
            while (step.Next is { } next)
            {
                step = game.Advance(step.State, next, 0, random)!;
                spins += next == PlayCommand.FreeSpin ? 1 : 0;
                pops += step.Pop is not null ? 1 : 0;
                Assert.True(spins < 200, "An ordered round that never ends.");
            }

            Assert.Equal(1, pops);
            var session = GuardianLionsGame.Read(step.State);
            Assert.True(session.Popped);
            Assert.True(session.Collected >= GuardianLionsSpin.ScattersForJackpot);
            Assert.Equal(GuardianLionsPhase.Finished, session.Phase);
        }
    }

    /// <summary>
    /// A bought spin (the Buy Feature button: an ordinary spin command whose <c>bId</c> carries the extra level 1,
    /// C/T259/BuyFeatureModule.ts onBtnConfirm and L:5375-5393) always opens the free round - that is what its 360 coins
    /// paid for - and auto-lose never takes it away, however hard the lever is pulled.
    /// </summary>
    [Fact]
    public void A_bought_spin_always_opens_the_free_round()
    {
        var game = new GuardianLionsGame();
        var random = new Xoshiro(634_9);
        var bought = GuardianLionsGame.Ladder.At(GuardianLionsRtpTests.Bet().BetLevel, GuardianLionsGame.BoughtLevel)!.Value;
        Assert.Equal(9 * GuardianLionsRtpTests.Bet().TotalBet, bought.TotalBet);
        for (var at = 0; at < 300; at++)
        {
            var step = game.Spin(bought, Cc30SlotCarries.None, Cc30SlotLevers.None, random);
            var shown = GuardianLionsGame.ReadShown(step.Shown);
            Assert.True(shown.Spin.Scatters >= GuardianLionsSpin.ScattersForFreeGame, $"only {shown.Spin.Scatters} Scatters");
            Assert.True(shown.After.FreeOwed);
            Assert.False(shown.After.Silent);
            Assert.Equal(OutcomeSource.Drawn, step.Source);
            Assert.Contains(step.Next, new PlayCommand?[] { PlayCommand.Respin, PlayCommand.FreeSpin });
        }
    }

    /// <summary>
    /// 🔴 Auto-lose reads a bought spin as it reads any other, but it cannot take away the round the spin has already paid
    /// for: the round opens and plays, and the session is SILENT, so every respin and every free spin of it shows nothing -
    /// no pay, no Scatter, so no spin added and no GRAND. Each session then pays far less than the 360 coins it cost: all
    /// that is left to pay is the lines of the opening spin itself, which must show the five Scatters.
    /// </summary>
    [Fact]
    public void Auto_lose_leaves_a_bought_round_open_and_silent()
    {
        var game = new GuardianLionsGame();
        var random = new Xoshiro(634_10);
        var bought = GuardianLionsGame.Ladder.At(GuardianLionsRtpTests.Bet().BetLevel, GuardianLionsGame.BoughtLevel)!.Value;
        long staked = 0;
        long paid = 0;
        var freeSpins = 0;
        for (var at = 0; at < 2_000; at++)
        {
            staked = checked(staked + bought.TotalBet);
            var step = game.Spin(bought, Cc30SlotCarries.None, new Cc30SlotLevers(null, PayRates.Scale), random);
            Assert.Equal(OutcomeSource.AutoLose, step.Source);
            var session = GuardianLionsGame.Read(step.State);
            Assert.True(session.Silent);
            Assert.True(session.FreeOwed);

            var round = step.Won;
            while (step.Next is { } next)
            {
                step = game.Advance(step.State, next, 0, random)!;
                var shown = GuardianLionsGame.ReadShown(step.Shown);
                Assert.Equal(0, step.Won);
                Assert.Null(step.Pop);
                Assert.Equal(0, shown.Spin.Scatters);
                Assert.Empty(shown.Spin.Wins);
                if (next == PlayCommand.FreeSpin)
                {
                    freeSpins++;
                }

                round = checked(round + step.Won);
            }

            // The whole purchase paid less than it cost, every time.
            Assert.True(round < bought.TotalBet, $"a silent purchase paid {round} of {bought.TotalBet}");
            paid = checked(paid + round);
        }

        // The round still ran: five free spins or more apiece, all of them empty.
        Assert.True(freeSpins >= 5 * 2_000, $"only {freeSpins} free spins");
        Assert.InRange(paid / (double)staked, 0.0, 0.05);
    }

    /// <summary>
    /// An order that would pay nothing does not fit a bought spin, so it waits for an ordinary one instead of being spent on
    /// a spin whose round is already paid for; every other order fits both.
    /// </summary>
    [Fact]
    public void An_order_that_pays_nothing_waits_for_a_spin_that_was_not_bought()
    {
        var game = new GuardianLionsGame();
        var ordinary = GuardianLionsRtpTests.Bet();
        var bought = GuardianLionsGame.Ladder.At(ordinary.BetLevel, GuardianLionsGame.BoughtLevel)!.Value;
        var blank = new Cc30SlotOrder(GuardianLionsOrders.Nothing, null);
        Assert.True(game.Fits(blank, ordinary));
        Assert.False(game.Fits(blank, bought));
        foreach (var order in game.Orders.Where(order => order.Kind != GuardianLionsOrders.Nothing))
        {
            Assert.True(game.Fits(order, ordinary));
            Assert.True(game.Fits(order, bought));
        }

        // And every order still fits a bet of the version, which is what the family asks of the list.
        Assert.All(game.Orders, order => Assert.Contains(GuardianLionsGame.Ladder.All, bet => game.Fits(order, bet)));
    }

    /// <summary>An operator's blank spin pays nothing, shows no Scatter and wins no respin; the order is finished by it.</summary>
    [Fact]
    public void An_ordered_blank_spin_pays_nothing()
    {
        var game = new GuardianLionsGame();
        var random = new Xoshiro(634_3);
        var bet = GuardianLionsRtpTests.Bet();
        for (var at = 0; at < 500; at++)
        {
            var step = game.Spin(bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(GuardianLionsOrders.Nothing, null), 0), random);
            Assert.Equal(0, step.Won);
            Assert.Null(step.Next);
            Assert.Null(step.Pop);
            Assert.False(step.OrderWaits);
            var spin = GuardianLionsGame.ReadShown(step.Shown).Spin;
            Assert.Equal(0, spin.Scatters);
            Assert.Empty(spin.Wins);
            Assert.DoesNotContain(Wild, spin.Cells);
        }
    }

    /// <summary>
    /// An operator's page is shown the rows the player saw and no others: a paid spin draws four rows, a free spin eight, and
    /// the cells a win lit are named in the grid that is drawn.
    /// </summary>
    [Fact]
    public void The_operator_page_sees_the_board_the_player_saw()
    {
        var game = new GuardianLionsGame();
        var random = new Xoshiro(634_2);
        var bet = GuardianLionsRtpTests.Bet();
        var frees = 0;
        for (var at = 0; at < 4_000 && frees < 20; at++)
        {
            var step = game.Spin(bet, Cc30SlotCarries.None, Cc30SlotLevers.None, random);
            while (true)
            {
                var shown = GuardianLionsGame.ReadShown(step.Shown);
                var grid = game.ReadGrid(step.Shown)!;
                Assert.Equal(Reels, grid.Reels);
                Assert.Equal(shown.Spin.RowSize, grid.Rows);
                Assert.Equal(Reels * shown.Spin.RowSize, grid.Cells.Count);
                Assert.DoesNotContain(Cc30SlotGrid.NoCell, grid.Cells);
                Assert.All(grid.Lit, cell => Assert.InRange(cell, 0, grid.Cells.Count - 1));
                Assert.All(grid.Marks, cell => Assert.InRange(cell, 0, grid.Cells.Count - 1));
                Assert.Equal(shown.Spin.Free, grid.Free);
                frees += grid.Free ? 1 : 0;

                // The bottom row of the drawn grid is the bottom row of the board.
                Assert.Equal(shown.Spin.Cells[Rows - 1], grid.Cells[grid.Rows - 1]);
                if (step.Next is not { } next)
                {
                    break;
                }

                step = game.Advance(step.State, next, 0, random)!;
            }
        }

        Assert.True(frees >= 20, $"Only {frees} free spins drawn.");
    }

    /// <summary>
    /// The loop <see cref="GuardianLionsRtpTests.Measure"/> runs is the one the game plays: the same seed through
    /// <see cref="GuardianLionsGame.Spin"/> and <see cref="GuardianLionsGame.Advance"/> returns the same, to the coin.
    /// </summary>
    [Fact]
    public void The_game_itself_plays_what_this_measure_plays()
    {
        const int spins = 20_000;
        var game = new GuardianLionsGame();
        var bet = GuardianLionsRtpTests.Bet();
        var pools = GuardianLionsGame.Pools;

        var random = new Xoshiro(775_775);
        var pool = pools.Seed(JackpotTier.Grand, bet);
        long paid = 0;
        var pops = 0;
        for (var at = 0; at < spins; at++)
        {
            pool = checked(pool + pools.Contribution(JackpotTier.Grand, bet));
            var step = game.Spin(bet, Cc30SlotCarries.None, Cc30SlotLevers.None, random);
            while (true)
            {
                paid = checked(paid + step.Won);
                if (step.Pop is not null)
                {
                    pops++;
                    paid = checked(paid + pool);
                    pool = pools.Seed(JackpotTier.Grand, bet);
                }

                Assert.Null(step.Carry);
                if (step.Next is not { } next)
                {
                    break;
                }

                step = game.Advance(step.State, next, 0, random)!;
            }
        }

        var measured = GuardianLionsRtpTests.Measure(new Xoshiro(775_775), spins);
        Assert.Equal(measured.Pops, pops);
        Assert.Equal(measured.Rtp, (double)paid / (spins * (double)bet.TotalBet), 12);
    }
}
