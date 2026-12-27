using Games.Slots.Cc30;
using Games.Slots.Witcher;
using static Games.Slots.Tests.WitcherCells;
using static Games.Slots.Witcher.WitcherSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// The Witcher's rules (gid 620, the client's bundle ktek_slot_9985): its bets, its pay table, the 243 ways, the twin swords and
/// the free game. The four rule images of the bundle are the source — Sprites/Info_1.png (243 ways, the coin), Info_2.png (the pay
/// table), Info_3.png (the free game) and Sprites/_4/Info_4.png (the jackpot) — and docs/cong/go88/THIET-KE-SLOT-WITCHER.md says
/// where each number comes from.
/// </summary>
public sealed class WitcherRulesTests
{
    private static readonly WitcherGame Game = new();

    /// <summary>The same game through the family's interface, whose Spin takes what the player carries.</summary>
    private static readonly ICc30Slot Slot = Game;

    // ---------------------------------------------------------------------------------------------------------------------------
    // The bets and the jackpot
    // ---------------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("10", 50, 1_000)]
    [InlineData("20", 250, 5_000)]
    [InlineData("30", 500, 10_000)]
    [InlineData("40", 1_500, 30_000)]
    [InlineData("50", 5_000, 100_000)]
    public void A_bet_id_names_a_coin_a_twentieth_of_the_spin(string id, long coin, long totalBet)
    {
        var bet = WitcherGame.Ladder.Of(id)!.Value;

        // Config9985.js TOTAL_BET_CREDIT 20: Info_1.png's mocs "50 | 250 | 500" against its bets "1,000 | 5,000 | 10,000".
        Assert.Equal((coin, 20, totalBet, id), (bet.Coin, bet.Coins, bet.TotalBet, bet.Id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("100")]
    [InlineData("60")]
    [InlineData("11")]
    [InlineData("00")]
    [InlineData("a0")]
    public void A_bet_id_that_is_not_a_level_of_this_ladder_names_nothing(string? id) => Assert.Null(WitcherGame.Ladder.Of(id));

    [Fact]
    public void The_one_jackpot_seeds_at_ten_thousand_coins_and_takes_one_percent_of_every_paid_spin()
    {
        Assert.Equal([JackpotTier.Grand], WitcherGame.Pools.Tiers);           // Config9985.js JP_NAMES ["GRAND"]
        Assert.Equal(100, WitcherGame.Pools.ContributionBp(JackpotTier.Grand));
        foreach (var bet in WitcherGame.Ladder.All)
        {
            // TDATA: the pool rises 300 on a spin of 30,000 and 1,000 on one of 100,000, and falls back to 50,000,000 after the pop.
            Assert.Equal(bet.TotalBet / 100, WitcherGame.Pools.Contribution(JackpotTier.Grand, bet));
            Assert.Equal(10_000 * bet.Coin, WitcherGame.Pools.Seed(JackpotTier.Grand, bet));
        }

        // Config9985.js DEFAULT_TRIAL_JACKPOT GRAND 5e7, at the top bet level.
        Assert.Equal(50_000_000, WitcherGame.Pools.Seed(JackpotTier.Grand, WitcherGame.Ladder.Of("50")!.Value));
    }

    [Fact]
    public void The_version_is_the_gid_and_the_service_the_client_asks_for()
    {
        Assert.Equal((short)620, Game.GameId);
        Assert.Equal("9985", Game.ServiceId);                                  // Config9985.js GAME_ID
        Assert.Same(WitcherGame.Ladder, Game.Bets);
        Assert.Same(WitcherGame.Pools, Game.Jackpots);
        Assert.Empty(Game.TrialCarries.BetLevels);
        Assert.IsType<WitcherGame>(Cc30Slots.Of(620));
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The symbols and the pay table (Info_2.png)
    // ---------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_pay_table_is_the_one_the_rule_image_prints()
    {
        (short Symbol, string Name, int Three, int Four, int Five)[] printed =
        [
            (Ciri, "2", 88, 218, 688),
            (Renfri, "3", 68, 168, 388),
            (Sabrina, "4", 38, 80, 188),
            (Jaskier, "5", 30, 40, 88),
            (Gem, "6", 16, 32, 60),
            (Pouch, "7", 12, 24, 50),
            (Scroll, "8", 10, 20, 40),
            (Book, "9", 8, 16, 32),
            (Wolf, "10", 6, 12, 24),
            (Claw, "J", 4, 8, 16),
            (Caltrop, "Q", 2, 4, 8),
        ];

        Assert.Equal([.. printed.Select(entry => entry.Symbol)], Table.Symbols);
        Assert.Equal([.. printed.Select(entry => entry.Symbol)], Paying);
        foreach (var (symbol, name, three, four, five) in printed)
        {
            Assert.Equal(name, NameOf(symbol));
            Assert.Equal((0, three, four, five), (Table.PayOf(symbol, 2), Table.PayOf(symbol, 3), Table.PayOf(symbol, 4), Table.PayOf(symbol, 5)));
            Assert.True(Pays(symbol));
        }

        // The three that pay nothing by themselves, and the names the client reads them by.
        Assert.Equal(["A", "K", "K1"], new[] { Scatter, Geralt, Magic }.Select(NameOf));
        Assert.All(new[] { Scatter, Geralt, Magic }, symbol => Assert.False(Pays(symbol)));
        Assert.All(new[] { Scatter, Geralt, Magic }, symbol => Assert.Equal(0, Table.PayOf(symbol, 5)));
    }

    [Fact]
    public void A_grid_of_one_symbol_takes_all_two_hundred_and_forty_three_ways()
    {
        var matrix = new short[Cells];
        Array.Fill(matrix, Ciri);
        var spin = WitcherSpin.Read(matrix, []);

        Assert.Equal([new WayWin(Ciri, 5, 243, 688)], spin.Wins);               // Info_1.png, "Game 243"
        Assert.Equal(243L * 688, spin.WonCoins);
    }

    [Fact]
    public void A_symbol_pays_only_its_longest_run_from_the_first_reel()
    {
        // Gem on every reel but the fourth: the run is three reels, and the fifth reel's two do not join it.
        var matrix = Grid("6", "J", "J", "6", "J", "J", "6", "J", "J", "J", "J", "J", "6", "6", "J");
        var spin = WitcherSpin.Read(matrix, []);

        Assert.Equal([new WayWin(Gem, 3, 1, 16), new WayWin(Claw, 5, 2 * 2 * 2 * 3 * 1, 16)], spin.Wins);
    }

    [Fact]
    public void A_run_that_misses_the_first_reel_pays_nothing()
    {
        // The Gem fills reels 2 to 5 and never reel 1: the ways are read from the first reel, so it wins nothing.
        var matrix = Grid("J", "J", "J", "6", "6", "6", "6", "6", "6", "6", "6", "6", "6", "6", "6");

        Assert.Empty(WitcherSpin.Read(matrix, []).Wins);
    }

    [Fact]
    public void Geralt_stands_for_every_paying_symbol_but_a_run_of_him_alone_pays_nothing()
    {
        // Three reels of Geralt and no paying symbol beyond them: nothing was ever shown, so nothing pays. The grid is a made-up
        // one — the reels never lay Geralt past the first — because the family's rule is what is under test here.
        var bare = Grid("K", "K", "K", "K", "K", "K", "K", "K", "K", "A", "A", "A", "A", "A", "A");
        Assert.Empty(WitcherSpin.Read(bare, []).Wins);

        // The same three reels with one Claw on the fourth: 3 × 3 × 3 × 1 ways of the Claw, and of nothing else.
        var shown = Grid("K", "K", "K", "K", "K", "K", "K", "K", "K", "J", "A", "A", "A", "A", "A");
        Assert.Equal([new WayWin(Claw, 4, 27, 8)], WitcherSpin.Read(shown, []).Wins);
    }

    [Fact]
    public void The_magic_wild_stands_for_nothing_in_the_paid_game()
    {
        // Info_3.png puts the wild of Triss and Yennefer in the free game alone: on a paid spin it is a cell that runs with nothing.
        var matrix = Grid("K1", "K1", "K1", "J", "J", "J", "J", "J", "J", "6", "6", "6", "2", "3", "4");

        Assert.Empty(WitcherSpin.Read(matrix, []).Wins);
    }

    [Fact]
    public void A_grid_that_is_not_five_reels_of_three_is_refused()
    {
        Assert.Throws<ArgumentException>(() => WitcherSpin.Read(new short[Cells - 1], []));
        Assert.Throws<ArgumentException>(() => WitcherFreeSpin.Read(new short[Cells + 1], 2, 0, 0));
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The Scatter, the twin swords (Info_3.png, Info_4.png)
    // ---------------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void Three_scatters_open_the_free_game_and_fewer_open_nothing(int scatters, bool opens)
    {
        var matrix = Grid("J", "J", "J", "6", "6", "6", "7", "7", "7", "2", "2", "2", "3", "3", "3");
        for (var reel = 1; reel <= scatters; reel++)
        {
            matrix[reel * Rows] = Scatter;
        }

        var spin = WitcherSpin.Read(matrix, []);

        Assert.Equal(scatters, spin.Scatters);
        Assert.Equal(opens, spin.OpensFreeGame);
        Assert.Equal(8, WitcherSpin.FreeSpins);                                 // Info_3.png, "thưởng 8 lần quay miễn phí"
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(4, false)]
    [InlineData(5, true)]
    public void The_twin_swords_pop_the_jackpot_only_on_all_five_reels(int swords, bool pops)
    {
        var matrix = Grid("J", "J", "J", "6", "6", "6", "7", "7", "7", "2", "2", "2", "3", "3", "3");
        var spin = WitcherSpin.Read(matrix, [.. Enumerable.Range(0, swords).Select(reel => reel * Rows)]);

        Assert.Equal(pops, spin.PopsJackpot);
        Assert.Equal(5, WitcherSpin.SwordsForJackpot);
        Assert.Equal(!pops, spin.IsBlank);                                      // these cells pay nothing: the swords alone decide
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // What the reels may lay
    // ---------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_paid_spin_puts_geralt_on_the_first_reel_whole_the_scatter_on_the_middle_three_and_no_magic()
    {
        var random = new Xoshiro(9_985);
        var geralt = 0;
        var scatters = 0;
        for (var spin = 0; spin < 20_000; spin++)
        {
            var cells = WitcherReels.DrawPaid(random);
            Assert.Equal(Cells, cells.Length);
            Assert.DoesNotContain(Magic, cells);

            var first = cells.Take(Rows).ToArray();
            Assert.True(first.All(cell => cell == Geralt) || first.All(Pays), "Reel 1 is Geralt's whole, or paying symbols.");
            geralt += first[0] == Geralt ? 1 : 0;

            for (var reel = 1; reel < Reels; reel++)
            {
                var count = Count(cells.Skip(reel * Rows).Take(Rows).ToArray(), Scatter);
                Assert.InRange(count, 0, reel <= 3 ? 1 : 0);
                Assert.DoesNotContain(Geralt, cells.Skip(reel * Rows).Take(Rows));
                scatters += count;
            }
        }

        // 1 in 8 and 7 in 50, over 20,000 spins: far outside the noise of either.
        Assert.InRange(geralt, 2_300, 2_700);
        Assert.InRange(scatters, 8_000, 8_800);
    }

    [Fact]
    public void A_free_spin_fills_the_third_reel_with_geralt_keeps_the_magic_to_the_edges_and_shows_no_scatter()
    {
        var random = new Xoshiro(620);
        var magic = 0;
        for (var spin = 0; spin < 20_000; spin++)
        {
            var cells = WitcherReels.DrawFree(random);
            Assert.DoesNotContain(Scatter, cells);                              // no retrigger: TDATA's eight free spins show none
            for (var reel = 0; reel < Reels; reel++)
            {
                for (var row = 0; row < Rows; row++)
                {
                    var cell = cells[(reel * Rows) + row];
                    if (reel == 2)
                    {
                        Assert.Equal(Geralt, cell);
                    }
                    else if (reel is 0 or 4)
                    {
                        Assert.True(cell == Magic || Pays(cell));
                        magic += cell == Magic ? 1 : 0;
                    }
                    else
                    {
                        Assert.True(Pays(cell));
                    }
                }
            }
        }

        // 7 in 50 on each of six cells, over 20,000 spins.
        Assert.InRange(magic, 16_300, 17_300);
    }

    [Fact]
    public void The_twin_swords_land_once_a_reel_on_a_paying_cell_and_never_where_geralt_stands()
    {
        var random = new Xoshiro(12);
        var landed = 0;
        var spins = 0;
        for (var spin = 0; spin < 20_000; spin++)
        {
            var cells = WitcherReels.DrawPaid(random);
            var swords = WitcherReels.DrawSwords(cells, random);
            Assert.Equal([.. swords.Order()], swords);
            Assert.Equal(swords.Length, swords.Select(cell => cell / Rows).Distinct().Count());
            Assert.All(swords, cell => Assert.True(Pays(cells[cell]), "The twin swords land beside an ordinary symbol."));
            landed += swords.Length;
            spins += cells[0] == Geralt && swords.Any(cell => cell < Rows) ? 1 : 0;
        }

        Assert.Equal(0, spins);
        Assert.InRange(landed, 7_800, 8_450);                                   // 1 in 12 on each of five reels, less Geralt's
    }

    [Fact]
    public void An_operators_jackpot_spin_lays_the_swords_on_all_five_reels()
    {
        var random = new Xoshiro(5);
        for (var spin = 0; spin < 2_000; spin++)
        {
            var drawn = WitcherSpin.DrawJackpot(random);

            Assert.True(drawn.PopsJackpot);
            Assert.Equal(5, drawn.Swords.Count);
            Assert.NotEqual(Geralt, drawn.Matrix[0]);                           // reel 1 must keep a paying cell for its sword
        }
    }

    [Fact]
    public void An_operators_free_game_spin_lays_a_scatter_on_each_of_the_middle_three_reels()
    {
        var random = new Xoshiro(3);
        for (var spin = 0; spin < 2_000; spin++)
        {
            var drawn = WitcherSpin.DrawFreeGame(random);

            Assert.True(drawn.OpensFreeGame);
            Assert.Equal(3, drawn.Scatters);
        }
    }

    [Fact]
    public void An_operators_blank_spin_pays_nothing_opens_nothing_and_pops_nothing()
    {
        var random = new Xoshiro(7);
        for (var spin = 0; spin < 2_000; spin++)
        {
            var drawn = WitcherSpin.DrawBlank(random);

            Assert.True(drawn.IsBlank);
            Assert.Empty(drawn.Wins);
            Assert.False(drawn.OpensFreeGame);
            Assert.False(drawn.PopsJackpot);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The free game's multiplier and bar (Info_3.png)
    // ---------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void One_magic_wild_counts_for_the_multiplier_of_the_spin()
    {
        // One wild of Triss and Yennefer on reel 1, the Claw on the rest: the ways are the multiplier × 3 (Geralt) × 1 × 1 × 1.
        var matrix = Grid("K1", "J", "J", "J", "J", "J", "K", "K", "K", "J", "J", "J", "J", "J", "J");
        for (var multiplier = 2; multiplier <= 6; multiplier++)
        {
            var free = WitcherFreeSpin.Read(matrix, multiplier, bar: 0, left: 0);

            Assert.Equal([new WayWin(Claw, 5, (2 + multiplier) * 3 * 3 * 3 * 3, 16)], free.Wins);
            Assert.True(free.Multiplied(free.Wins[0]));
        }
    }

    [Theory]
    [InlineData(2, 0, 0, 2, 0)]
    [InlineData(2, 3, 1, 3, 0)]
    [InlineData(2, 0, 4, 3, 0)]
    [InlineData(3, 2, 6, 5, 0)]
    [InlineData(2, 1, 6, 3, 3)]
    public void Every_four_marks_of_the_bar_raise_the_multiplier_by_one(int multiplier, int bar, int landed, int after, int barAfter)
    {
        var matrix = Grid("J", "J", "J", "J", "J", "J", "K", "K", "K", "J", "J", "J", "J", "J", "J");
        for (var at = 0; at < landed; at++)
        {
            matrix[at < Rows ? at : (4 * Rows) + at - Rows] = Magic;
        }

        var free = WitcherFreeSpin.Read(matrix, multiplier, bar, left: 1);

        Assert.Equal((landed, after, barAfter), (free.Landed, free.MultiplierAfter, free.BarAfter));
        Assert.Equal(4, WitcherFreeSpin.BarMarks);
        Assert.Equal(2, WitcherFreeSpin.FirstMultiplier);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 0)]
    [InlineData(2, 4)]
    [InlineData(2, -1)]
    public void A_free_spin_outside_its_multiplier_or_bar_is_refused(int multiplier, int bar) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => WitcherFreeSpin.Read(new short[Cells], multiplier, bar, 0));

    // ---------------------------------------------------------------------------------------------------------------------------
    // The session
    // ---------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_paid_spin_that_opens_nothing_finishes_its_session_at_once()
    {
        var bet = WitcherGame.Ladder.Of("30")!.Value;
        var matrix = Grid("7", "7", "J", "J", "7", "6", "7", "7", "7", "6", "8", "6", "7", "4", "10");
        var step = Game.Spin(bet, Cc30SlotLevers.None, new WitcherExactly(new WitcherDraws().Paid(matrix).Swords(matrix).ToArray()));
        var session = WitcherGame.Read(step.State);

        Assert.Null(step.Next);
        Assert.Equal(WitcherPhase.Finished, session.Phase);
        Assert.Equal((0, 0, 0L), (session.FreeLeft, session.FreeTotal, session.FreeWonCoins));
        Assert.Null(session.LastFree);
        Assert.Null(step.Carry);                                                // the Witcher carries nothing
        Assert.False(step.OrderWaits);
        Assert.Equal(bet.Pay(6L * 12), step.Won);
    }

    [Fact]
    public void A_finished_session_advances_no_further_and_takes_no_other_command()
    {
        var bet = WitcherGame.Ladder.Of("10")!.Value;
        var matrix = Grid("7", "7", "J", "J", "7", "6", "7", "7", "7", "6", "8", "6", "7", "4", "10");
        var step = Game.Spin(bet, Cc30SlotLevers.None, new WitcherExactly(new WitcherDraws().Paid(matrix).Swords(matrix).ToArray()));

        Assert.Null(Game.Advance(step.State, PlayCommand.FreeSpin, 0, new WitcherExactly([])));

        var opening = Grid("8", "7", "6", "7", "A", "5", "9", "A", "J", "4", "3", "A", "6", "2", "7");
        var open = Game.Spin(bet, Cc30SlotLevers.None, new WitcherExactly(new WitcherDraws().Paid(opening).Swords(opening).ToArray()));
        foreach (var command in new[] { PlayCommand.NormalSpin, PlayCommand.FreeSpinOption, PlayCommand.MiniGame, PlayCommand.Respin })
        {
            Assert.Null(Game.Advance(open.State, command, 0, new WitcherExactly([])));
        }
    }

    [Fact]
    public void A_free_game_runs_its_eight_spins_and_then_finishes()
    {
        var bet = WitcherGame.Ladder.Of("20")!.Value;
        var random = new Xoshiro(4_242);
        var opening = WitcherSpin.DrawFreeGame(random);
        var step = WitcherGame.Opened(bet, opening, OutcomeSource.Forced);
        long free = 0;
        for (var at = 0; at < WitcherSpin.FreeSpins; at++)
        {
            var session = WitcherGame.Read(step.State);
            Assert.Equal(WitcherPhase.FreeGame, session.Phase);
            Assert.Equal(PlayCommand.FreeSpin, step.Next);
            Assert.Equal(WitcherSpin.FreeSpins - at, session.FreeLeft);

            step = Game.Advance(step.State, PlayCommand.FreeSpin, 0, random)!;
            free += step.Won;
            Assert.Null(step.Pop);                                              // a free spin never pops the jackpot
            Assert.Equal(OutcomeSource.Drawn, step.Source);
        }

        var last = WitcherGame.Read(step.State);
        Assert.Null(step.Next);
        Assert.Equal(WitcherPhase.Finished, last.Phase);
        Assert.Equal((0, 8), (last.FreeLeft, last.FreeTotal));
        Assert.Equal(free, bet.Pay(last.FreeWonCoins));
        Assert.Equal(opening.Matrix, last.Matrix);                              // the paid grid rides on every step
    }

    [Fact]
    public void A_session_and_a_step_come_back_whole_from_their_own_json()
    {
        var bet = WitcherGame.Ladder.Of("50")!.Value;
        var random = new Xoshiro(620_985);
        var opened = WitcherGame.Opened(bet, WitcherSpin.DrawFreeGame(random), OutcomeSource.Drawn);
        var step = Game.Advance(opened.State, PlayCommand.FreeSpin, 0, random)!;
        var shown = WitcherGame.ReadShown(step.Shown);
        var session = WitcherGame.Read(step.State);

        Assert.Equal(PlayCommand.FreeSpin, shown.Command);
        Assert.Null(shown.Spin);
        Assert.NotNull(shown.Free);

        // Two readings of the same session: a record of lists is not equal to itself across a round trip, so compare what it holds.
        Assert.Equal(
            (shown.After.Phase, shown.After.FreeLeft, shown.After.FreeTotal, shown.After.Multiplier, shown.After.Bar, shown.After.FreeWonCoins),
            (session.Phase, session.FreeLeft, session.FreeTotal, session.Multiplier, session.Bar, session.FreeWonCoins));
        Assert.Equal(shown.After.Matrix, session.Matrix);
        Assert.Equal(shown.After.Wins, session.Wins);
        Assert.Equal(shown.After.Swords, session.Swords);
        Assert.Equal(shown.Free!.Matrix, session.LastFree!.Matrix);
        Assert.Equal(shown.Free.Wins, session.LastFree.Wins);
        Assert.Equal(
            (shown.Free.Multiplier, shown.Free.Landed, shown.Free.MultiplierAfter, shown.Free.BarAfter, shown.Free.Left),
            (session.LastFree.Multiplier, session.LastFree.Landed, session.LastFree.MultiplierAfter, session.LastFree.BarAfter, session.LastFree.Left));
        Assert.Equal((bet.BetLevel, bet.ExtraLevel), (session.BetLevel, session.ExtraLevel));
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The operator's levers (docs/TINH-NANG-CHO-PHEP.md)
    // ---------------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(WitcherOrders.Jackpot, JackpotTier.Grand, true)]
    [InlineData(WitcherOrders.Jackpot, null, false)]
    [InlineData(WitcherOrders.Jackpot, JackpotTier.Mini, false)]
    [InlineData(WitcherOrders.FreeGame, null, true)]
    [InlineData(WitcherOrders.FreeGame, JackpotTier.Grand, false)]
    [InlineData(WitcherOrders.Nothing, null, true)]
    [InlineData((short)4, null, false)]
    [InlineData((short)0, null, false)]
    public void An_order_fits_every_bet_of_the_version_and_no_tier_but_its_own(short kind, JackpotTier? tier, bool fits)
    {
        var order = new Cc30SlotOrder(kind, tier);

        Assert.All(WitcherGame.Ladder.All, bet => Assert.Equal(fits, Game.Fits(order, bet)));
    }

    [Theory]
    [InlineData(WitcherOrders.Jackpot)]
    [InlineData(WitcherOrders.FreeGame)]
    [InlineData(WitcherOrders.Nothing)]
    public void An_order_lays_the_spin_it_names_and_marks_the_outcome_forced(short kind)
    {
        var bet = WitcherGame.Ladder.Of("40")!.Value;
        var tier = kind == WitcherOrders.Jackpot ? JackpotTier.Grand : (JackpotTier?)null;
        var levers = new Cc30SlotLevers(new Cc30SlotOrder(kind, tier), AutoLoseBp: 0);
        var step = Slot.Spin(bet, Cc30SlotCarries.None, levers, new Xoshiro(11));
        var spin = WitcherGame.ReadShown(step.Shown).Spin!;

        Assert.Equal(OutcomeSource.Forced, step.Source);
        Assert.Equal(kind == WitcherOrders.Jackpot, spin.PopsJackpot);
        Assert.Equal(kind == WitcherOrders.Jackpot ? new JackpotPop(JackpotTier.Grand, 0) : null, step.Pop);
        Assert.Equal(kind == WitcherOrders.FreeGame, spin.OpensFreeGame);
        Assert.Equal(kind == WitcherOrders.Nothing, spin.IsBlank);
    }

    [Fact]
    public void An_order_that_does_not_fit_the_bet_is_never_laid_on_it()
    {
        var bet = WitcherGame.Ladder.Of("10")!.Value;
        var levers = new Cc30SlotLevers(new Cc30SlotOrder(WitcherOrders.Jackpot, JackpotTier.Mini), AutoLoseBp: 0);

        Assert.Throws<InvalidOperationException>(() => Slot.Spin(bet, Cc30SlotCarries.None, levers, new Xoshiro(1)));
    }

    [Fact]
    public void A_bet_that_is_not_of_this_ladder_is_refused()
    {
        var levers = Cc30SlotLevers.None;

        Assert.Throws<ArgumentException>(() => Slot.Spin(new CoinBet(1, 0, 51, 20), Cc30SlotCarries.None, levers, new Xoshiro(1)));
        Assert.Throws<ArgumentException>(() => Slot.Spin(new CoinBet(6, 0, 5_000, 20), Cc30SlotCarries.None, levers, new Xoshiro(1)));
    }

    [Fact]
    public void An_auto_lose_of_the_whole_scale_leaves_every_paid_spin_blank()
    {
        var bet = WitcherGame.Ladder.Of("30")!.Value;
        var random = new Xoshiro(99);
        for (var spin = 0; spin < 500; spin++)
        {
            var step = Slot.Spin(bet, Cc30SlotCarries.None, new Cc30SlotLevers(null, PayRates.Scale), random);

            Assert.Equal(OutcomeSource.AutoLose, step.Source);
            Assert.Equal(0, step.Won);
            Assert.Null(step.Pop);
            Assert.Null(step.Next);
            Assert.True(WitcherGame.ReadShown(step.Shown).Spin!.IsBlank);
        }
    }

    [Fact]
    public void No_auto_lose_leaves_every_paid_spin_drawn()
    {
        var bet = WitcherGame.Ladder.Of("30")!.Value;
        var random = new Xoshiro(100);
        for (var spin = 0; spin < 500; spin++)
        {
            Assert.Equal(OutcomeSource.Drawn, Slot.Spin(bet, Cc30SlotCarries.None, new Cc30SlotLevers(null, 0), random).Source);
        }
    }
}
