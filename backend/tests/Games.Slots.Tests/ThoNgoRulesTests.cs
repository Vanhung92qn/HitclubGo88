using Games.Slots.Cc30;
using Games.Slots.ThoNgo;
using static Games.Slots.ThoNgo.ThoNgoSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// Thỏ Ngố's rules, one at a time, against the rules screens of the client's bundle (ktek_slotv3_9697,
/// _autoatlas/trang_197cfd098/9697_Info_1.png … _Info_5.png and _Info_7.png). The whole recorded session is played in
/// <see cref="ThoNgoRecordedTests"/>; what is here is each rule on its own, with the cells laid by hand.
/// </summary>
public sealed class ThoNgoRulesTests
{
    private static readonly CoinBet Bet = ThoNgoGame.Ladder.Of("70")!.Value;

    [Fact]
    public void A_spin_costs_twenty_five_coins_and_pays_on_twenty_five_lines()
    {
        Assert.Equal(25, CoinsASpin);
        Assert.Equal(25, Lines.Count);
        Assert.Equal((5, 4), (Reels, Rows));
        Assert.Equal("9697", new ThoNgoGame().ServiceId);
        Assert.Equal(632, new ThoNgoGame().GameId);
        Assert.Same(ThoNgoGame.Pools, new ThoNgoGame().Jackpots);
        Assert.Equal([JackpotTier.Grand], new ThoNgoGame().Jackpots.Tiers);
    }

    /// <summary>Info_2.png: "Nếu không, hộp sẽ biến mất ở lượt quay tiếp theo."</summary>
    [Fact]
    public void A_gift_box_that_caught_nothing_is_gone()
    {
        var before = new ThoNgoBoard([new ThoNgoBox(0, [])], [], [], []);
        var spin = ThoNgoSpin.Read(Bet, before, free: false, luckyReel: -1, Plain(), [], [], []);

        Assert.Empty(spin.Slide.Collected);
        Assert.Empty(spin.Slide.Boxes);
        Assert.Empty(spin.After.Boxes);
    }

    /// <summary>Info_2.png: "Nếu Hộp Quà thu thập được ít nhất 1 Bánh Trung Thu, hộp sẽ ở lại cho đến khi đầy."</summary>
    [Fact]
    public void A_gift_box_that_caught_one_stays_until_it_is_full()
    {
        var caught = ThoNgoSpin.Read(
            Bet,
            new ThoNgoBoard([new ThoNgoBox(0, [])], [], [], [new ThoNgoCake(1, Snow, Carried: false)]),
            free: false,
            luckyReel: -1,
            Plain(),
            [],
            [],
            []);
        Assert.Equal(["0_K4"], Spell(caught.Slide.Collected));
        Assert.Equal(["0_K4"], Spell(caught.Slide.Boxes));

        // The next spin catches nothing at all, and the box is still there with its one mooncake.
        var kept = ThoNgoSpin.Read(Bet, caught.After, free: false, luckyReel: -1, Plain(), [], [], []);
        Assert.Empty(kept.Slide.Collected);
        Assert.Equal(["0_K4"], Spell(kept.Slide.Boxes));
    }

    /// <summary>
    /// Info_2.png: four mooncakes fill the box, the reel becomes a WILD column, each Matcha adds one to its multiplier, each
    /// Khoai Môn one spin it stands, and each Thập Cẩm half a total bet.
    /// </summary>
    [Fact]
    public void Four_mooncakes_turn_the_reel_into_a_wild_column()
    {
        var before = new ThoNgoBoard(
            [new ThoNgoBox(0, [Mixed, Taro, Matcha])],
            [],
            [],
            [new ThoNgoCake(1, Matcha, Carried: false)]);
        var spin = ThoNgoSpin.Read(Bet, before, free: false, luckyReel: -1, Plain(), [], [], []);

        var column = Assert.Single(spin.Formed);
        Assert.Equal(0, column.Reel);
        Assert.Equal(3, column.Multiplier);                       // one over the two Matcha
        Assert.Equal(1, column.Left);                             // the one Khoai Môn
        Assert.False(column.Lucky);
        Assert.Equal([Mixed, Taro, Matcha, Matcha], column.Recipe);
        Assert.Equal(Enumerable.Repeat(Column, Rows), spin.Matrix.Take(Rows));
        Assert.Equal([new ThoNgoCash(TopOf(0), 50_000)], spin.Cash);   // the one Thập Cẩm, half of a 100,000 spin
        Assert.Equal(50_000, spin.CashMoney);
        Assert.Empty(spin.Slide.Boxes);                            // the paid game's box is gone with the column it made

        // It stands on the next spin too, and is told as paying nothing a second time.
        var next = ThoNgoSpin.Read(Bet, spin.After, free: false, luckyReel: -1, Plain(), [], [], []);
        Assert.Equal([0], next.Slide.Standing.Select(standing => standing.Reel));
        Assert.Empty(next.Formed);
        Assert.Equal([new ThoNgoCash(TopOf(0), 0)], next.Cash);
        Assert.Equal(0, next.CashMoney);

        // And it is gone on the one after.
        var gone = ThoNgoSpin.Read(Bet, next.After, free: false, luckyReel: -1, Plain(), [], [], []);
        Assert.Empty(gone.Slide.Standing);
    }

    /// <summary>Info_1.png: a Thập Cẩm on the grid pays half a total bet, and Info_2.png pays it again out of the box.</summary>
    [Fact]
    public void A_thap_cam_pays_half_a_total_bet_on_the_grid_and_again_from_the_box()
    {
        var thrown = ThoNgoSpin.Read(
            Bet,
            new ThoNgoBoard([new ThoNgoBox(0, [Snow, Snow, Snow])], [], [], []),
            free: false,
            luckyReel: -1,
            Plain(),
            [],
            [new ThoNgoCake(2, Mixed, Carried: false)],
            []);
        Assert.Equal([new ThoNgoCash(2, 50_000)], thrown.Cash);

        var filled = ThoNgoSpin.Read(Bet, thrown.After, free: false, luckyReel: -1, Plain(), [], [], []);
        Assert.Equal([Snow, Snow, Snow, Mixed], Assert.Single(filled.Formed).Recipe);
        Assert.Equal([new ThoNgoCash(TopOf(0), 50_000)], filled.Cash);
    }

    /// <summary>Info_4.png: filling the Lucky Box pops the jackpot; its column is ×10, stands to the end of the round and pays no hot bonus.</summary>
    [Fact]
    public void The_lucky_box_pops_the_jackpot_and_stands_to_the_end_of_the_round()
    {
        var before = ThoNgoBoard.FreeRound with
        {
            Boxes = [.. ThoNgoBoard.FreeRound.Boxes.Select(box => box.Reel == 3 ? box with { Cakes = [Mixed, Mixed, Mixed] } : box)],
            Pending = [new ThoNgoCake(CellAt(3, 0), Mixed, Carried: false)],
        };
        var spin = ThoNgoSpin.Read(Bet, before, free: true, luckyReel: 3, Plain(), [], [], []);

        var column = Assert.Single(spin.Formed);
        Assert.True(column.Lucky);
        Assert.Equal(ThoNgoBoard.LuckyMultiplier, column.Multiplier);
        Assert.Equal(ThoNgoBoard.LuckyHold, column.Left);
        Assert.True(spin.PopsJackpot);
        Assert.Equal(0, spin.CashMoney);                                  // no hot bonus, for all three Thập Cẩm in it
        Assert.Equal([new ThoNgoCash(TopOf(3), 0)], spin.Cash);
        Assert.Equal(1, spin.FreeSpinsGiven);                             // "Cột này cũng thưởng +1 Lượt quay miễn phí"
        Assert.Equal(5, spin.Slide.Boxes.Count);                          // the free round keeps all five, this one emptied

        // It never counts down: ten spins later it is still there, still ×10.
        var standing = spin;
        for (var at = 0; at < 10; at++)
        {
            standing = ThoNgoSpin.Read(Bet, standing.After, free: true, luckyReel: 3, Plain(), [], [], []);
        }

        var still = Assert.Single(standing.Slide.Standing);
        Assert.Equal((3, ThoNgoBoard.LuckyMultiplier, ThoNgoBoard.LuckyHold, true), (still.Reel, still.Multiplier, still.Left, still.Lucky));
    }

    /// <summary>Info_3.png: 3 / 4 / 5 Scatters open six free spins; four pay 3 total bets on top and five pay 10.</summary>
    [Theory]
    [InlineData(2, 0, 0)]
    [InlineData(3, 6, 0)]
    [InlineData(4, 6, 300_000)]
    [InlineData(5, 6, 1_000_000)]
    public void Scatters_open_the_free_game_and_the_fourth_and_fifth_pay_on_top(int scatters, int free, long onTop)
    {
        var spin = ThoNgoSpin.Read(
            Bet,
            ThoNgoBoard.Empty,
            free: false,
            luckyReel: -1,
            Plain(),
            [.. Enumerable.Range(0, scatters).Select(reel => CellAt(reel, 0))],
            [],
            []);

        Assert.Equal(scatters, spin.Scatters);
        Assert.Equal(free, spin.FreeSpinsGiven);
        Assert.Equal(free > 0, spin.OpensFreeGame);
        Assert.Equal(onTop, spin.ScatterMoney);
        Assert.Equal(onTop, spin.WonMoney);   // the plain grid under them pays nothing
    }

    /// <summary>Info_3.png: "SCATTER không xuất hiện lại trong Free Game."</summary>
    [Fact]
    public void The_scatter_never_shows_inside_the_free_game()
    {
        Assert.Throws<ArgumentException>(() =>
            ThoNgoSpin.Read(Bet, ThoNgoBoard.FreeRound, free: true, luckyReel: 0, Plain(), [0], [], []));
    }

    /// <summary>Info_3.png: the round ends the moment it reaches ten thousand total bets, and the spin that reaches it pays only up to there.</summary>
    [Fact]
    public void The_free_round_stops_at_ten_thousand_total_bets_and_the_jackpot_is_not_counted()
    {
        var ceiling = ThoNgoSpin.MaxWinTotalBets * Bet.TotalBet;
        var before = ThoNgoBoard.FreeRound with
        {
            Boxes = [.. ThoNgoBoard.FreeRound.Boxes.Select(box => box.Reel == 3 ? box with { Cakes = [Mixed, Mixed, Mixed] } : box)],
            Pending = [new ThoNgoCake(CellAt(3, 0), Mixed, Carried: false)],
        };
        // A grid of lions everywhere but the Lucky Box's reel: five of them, ×10, on every one of the twenty-five lines.
        var spin = ThoNgoSpin.Read(Bet, before, free: true, luckyReel: 3, All(Lion), [], [], []);
        Assert.True(spin.PopsJackpot);
        Assert.Equal(300_000_000, spin.WonMoney);   // 25 lines × 300 coins × 4,000 × the Lucky Box's ×10

        var session = Session(ceiling - 1_000_000, before);
        var step = ThoNgoGame.FreeSpun(session, spin);
        var after = ThoNgoGame.Read(step.State);

        Assert.Equal(1_000_000, step.Won);                 // lmW: all that was left under the ceiling
        Assert.Equal(ceiling, after.FreeWon);
        Assert.True(after.Maxed);
        Assert.Equal(0, after.FreeLeft);
        Assert.Equal(ThoNgoPhase.Finished, after.Phase);
        Assert.Null(step.Next);
        Assert.Equal(JackpotTier.Grand, step.Pop!.Tier);   // the pop still happens, and is paid beside the ceiling
        Assert.Equal(session.FreeTotal + spin.FreeSpinsGiven, after.FreeTotal);
    }

    /// <summary>A player carries the paid game's boxes from one session to the next, by bet level.</summary>
    [Fact]
    public void A_player_carries_the_paid_games_boxes_between_sessions()
    {
        var game = new ThoNgoGame();
        var carries = Cc30SlotCarries.None;
        var random = new Xoshiro(9_697);
        ThoNgoBoard? board = null;
        for (var at = 0; at < 40; at++)
        {
            var step = game.Spin(Bet, carries, Cc30SlotLevers.None, random);
            board = ThoNgoGame.ReadShown(step.Shown).Spin.After;
            carries = step.Carry is null ? carries : new Cc30SlotCarries(new Dictionary<int, string> { [Bet.BetLevel] = step.Carry });
            var carried = ThoNgoGame.BoardOf(carries, Bet.BetLevel);
            Assert.Equal(Spell(board.Boxes), Spell(carried.Boxes));
            Assert.Equal(
                board.Pending.Select(cake => (cake.Cell, cake.Code, cake.Carried)),
                carried.Pending.Select(cake => (cake.Cell, cake.Code, cake.Carried)));
            Assert.Equal(board.Sticky, carried.Sticky);
        }

        // Another bet level has nothing of it: a box filled cheaply is never cashed at a dearer level.
        Assert.True(ThoNgoGame.BoardOf(carries, 1).IsEmpty);
        Assert.NotNull(board);
    }

    /// <summary>Every order fits every bet of the ladder, and names the one jackpot where it names one.</summary>
    [Fact]
    public void Every_order_fits_every_bet()
    {
        var game = new ThoNgoGame();
        Assert.Equal(3, game.Orders.Count);
        foreach (var order in game.Orders)
        {
            foreach (var bet in ThoNgoGame.Ladder.All)
            {
                Assert.True(game.Fits(order, bet));
            }
        }

        Assert.False(game.Fits(new Cc30SlotOrder(ThoNgoOrders.Jackpot, null), Bet));
        Assert.False(game.Fits(new Cc30SlotOrder(ThoNgoOrders.Nothing, JackpotTier.Grand), Bet));
        Assert.False(game.Fits(new Cc30SlotOrder(99, null), Bet));
    }

    /// <summary>An operator's jackpot order opens the round and throws the rabbit's mooncakes at the Lucky Box until it pops.</summary>
    [Fact]
    public void An_order_for_the_jackpot_fills_the_lucky_box()
    {
        var game = new ThoNgoGame();
        var random = new Xoshiro(632);
        var step = game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(ThoNgoOrders.Jackpot, JackpotTier.Grand), 0), random);
        Assert.Equal(OutcomeSource.Forced, step.Source);
        Assert.False(step.OrderWaits);
        Assert.Equal(PlayCommand.FreeSpin, step.Next);

        var popped = false;
        var played = 0;
        var state = step.State;
        while (ThoNgoGame.Read(state).Phase == ThoNgoPhase.FreeGame)
        {
            var free = game.Advance(state, PlayCommand.FreeSpin, 0, random)!;
            played++;
            state = free.State;
            if (free.Pop is not null)
            {
                Assert.Equal(JackpotTier.Grand, free.Pop.Tier);
                popped = true;
            }

            Assert.True(played < 40, "an ordered jackpot must pop inside the round it opens");
        }

        Assert.True(popped);
        // The Lucky Box starts empty and takes four mooncakes, which the order throws four at a time: the second spin pops it.
        Assert.True(played >= 2);
    }

    /// <summary>An order the spin did not finish waits for the next paid spin, and the auto-lose draws a spin that does nothing.</summary>
    [Fact]
    public void An_order_for_nothing_pays_nothing_and_is_finished_by_the_spin()
    {
        var game = new ThoNgoGame();
        var step = game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(ThoNgoOrders.Nothing, null), 0), new Xoshiro(7));
        Assert.Equal(0, step.Won);
        Assert.Null(step.Next);
        Assert.False(step.OrderWaits);
        var spin = ThoNgoGame.ReadShown(step.Shown).Spin;
        Assert.True(spin.IsBlank);
        Assert.Empty(spin.Thrown);
        Assert.Equal(0, spin.Scatters);
    }

    /// <summary>
    /// 🔴 A forced loss still loses, whatever the board already promised: the WILD column a filled box made stands, and the
    /// other four reels are drawn again until not one of the twenty-five lines pays (lead, 2026-12-28).
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void An_ordered_loss_pays_no_line_however_a_wild_column_stands(int reel)
    {
        var before = new ThoNgoBoard([], [Standing(reel, 2)], [], []);
        var spin = ThoNgoSpin.DrawNothing(Bet, before, free: false, luckyReel: -1, new Xoshiro((ulong)(9_697_000 + reel)));

        Assert.Empty(spin.Wins);
        Assert.Equal(0, spin.LineMoney);
        Assert.Equal(0, spin.WonMoney);
        Assert.True(spin.IsBlank);
        Assert.Equal([reel], spin.Slide.Standing.Select(column => column.Reel));   // and the column is still standing
        Assert.Equal(Enumerable.Repeat(Column, Rows), spin.Matrix.Skip(reel * Rows).Take(Rows));
    }

    /// <summary>
    /// 🔴 Two WILD columns over the first two reels leave every line one cell of its own to show, so the run reaches three
    /// whatever it is and no grid pays nothing. The forced loss then lays the grid that pays LEAST: the cheapest symbol,
    /// a run of three, and the two columns' multipliers over it.
    /// </summary>
    [Fact]
    public void An_ordered_loss_under_two_columns_on_the_first_reels_pays_the_least_a_grid_can()
    {
        var before = new ThoNgoBoard([], [Standing(0, 2), Standing(1, 3)], [], []);
        var spin = ThoNgoSpin.DrawNothing(Bet, before, free: false, luckyReel: -1, new Xoshiro(9_697_611));

        Assert.Equal(Lines.Count, spin.Wins.Count);
        Assert.All(spin.Wins, win => Assert.Equal((Jack, 3, 2L, 5), (win.Symbol, win.Run, win.Coins, win.Multiplier)));
        Assert.Equal(Lines.Count * 2 * 5 * Bet.Coin, spin.LineMoney);

        // Nothing cheaper exists: every other symbol's three pays more, and the run cannot be held under three.
        foreach (var symbol in Paying.Where(symbol => symbol != Jack))
        {
            Assert.True(Pays.RateOf(symbol, 3) > Pays.RateOf(Jack, 3));
        }
    }

    /// <summary>A WILD column of this multiplier standing over a reel, with two more spins to go and no Thập Cẩm in its box.</summary>
    private static ThoNgoColumn Standing(int reel, int multiplier) =>
        new(reel, multiplier, 3, Lucky: false, [Snow, Snow, Snow, Snow]);

    /// <summary>The operator's page reads the grid a step showed back out of the step's own record.</summary>
    [Fact]
    public void The_admin_grid_reads_back_the_cells_a_step_showed()
    {
        var game = new ThoNgoGame();
        var step = game.Spin(Bet, Cc30SlotCarries.None, Cc30SlotLevers.None, new Xoshiro(4_242));
        var shown = ThoNgoGame.ReadShown(step.Shown);
        var grid = game.ReadGrid(step.Shown)!;

        Assert.Equal((Reels, Rows, false), (grid.Reels, grid.Rows, grid.Free));
        Assert.Equal(shown.Spin.Matrix, grid.Cells);
        Assert.Equal(Lit(shown.Spin.Wins), grid.Lit);
        Assert.Empty(grid.Marks);
        Assert.DoesNotContain(Cc30SlotGrid.NoCell, grid.Cells);
    }

    /// <summary>Trial play starts from no gift box at all, which is what the recorded trial session's first frame shows.</summary>
    [Fact]
    public void Trial_play_starts_from_no_gift_box()
    {
        Assert.Empty(new ThoNgoGame().TrialCarries.BetLevels);
    }

    /// <summary>
    /// 🔴 The loop of <see cref="ThoNgoRtpTests.Measure"/> is the game itself: the same seed through
    /// <see cref="ThoNgoGame.Spin"/> and <see cref="ThoNgoGame.Advance"/> must pay the same, or the measured return is a
    /// measure of something nobody plays.
    /// </summary>
    [Fact]
    public void The_game_itself_plays_what_this_measure_plays()
    {
        const int spins = 20_000;
        var game = new ThoNgoGame();
        var bet = ThoNgoRtpTests.Bet();
        var pools = ThoNgoGame.Pools;
        var pool = pools.Seed(JackpotTier.Grand, bet);
        var carries = Cc30SlotCarries.None;
        var random = new Xoshiro(1_632);
        long staked = 0;
        long paid = 0;
        for (var at = 0; at < spins; at++)
        {
            staked = checked(staked + bet.TotalBet);
            pool = checked(pool + pools.Contribution(JackpotTier.Grand, bet));
            var step = game.Spin(bet, carries, Cc30SlotLevers.None, random);
            while (true)
            {
                paid = checked(paid + step.Won);
                if (step.Pop is not null)
                {
                    paid = checked(paid + pool);
                    pool = pools.Seed(JackpotTier.Grand, bet);
                }

                if (step.Carry is not null)
                {
                    carries = new Cc30SlotCarries(new Dictionary<int, string> { [bet.BetLevel] = step.Carry });
                }

                if (step.Next is null)
                {
                    break;
                }

                step = game.Advance(step.State, step.Next.Value, 0, random)!;
            }
        }

        var measured = ThoNgoRtpTests.Measure(new Xoshiro(1_632), spins);
        Assert.Equal(measured.Rtp, (double)paid / staked, 12);
    }

    /// <summary>The gift boxes as the wire spells them, so a test compares what is in them and not which list holds it.</summary>
    private static string[] Spell(IReadOnlyList<ThoNgoBox> boxes) =>
        [.. boxes.Select(box => $"{box.Reel}_{string.Join(';', box.Cakes.Select(NameOf))}")];

    /// <summary>What each box took, as the wire spells it.</summary>
    private static string[] Spell(IReadOnlyList<ThoNgoCollected> collected) =>
        [.. collected.Select(entry => $"{entry.Reel}_{string.Join(';', entry.Taken.Select(NameOf))}")];

    /// <summary>A session of the free round with this much already won, built straight so a single spin can be put against the ceiling.</summary>
    private static ThoNgoSession Session(long won, ThoNgoBoard free) =>
        new(Bet.BetLevel, Bet.ExtraLevel, ThoNgoPhase.FreeGame, Paid(), 4, 6, 3, won, false, false, free, null);

    private static ThoNgoSpin Paid() =>
        ThoNgoSpin.Read(Bet, ThoNgoBoard.Empty, free: false, luckyReel: -1, Plain(), [CellAt(0, 0), CellAt(1, 0), CellAt(2, 0)], [], []);

    /// <summary>
    /// A grid that pays nothing by itself: a different paying symbol on each reel, so no run ever reaches three and a test
    /// reads only what it laid on top.
    /// </summary>
    private static short[] Plain()
    {
        short[] byReel = [Jack, Queen, King, Ace, Teapot];
        var cells = new short[Cells];
        for (var reel = 0; reel < Reels; reel++)
        {
            for (var row = 0; row < Rows; row++)
            {
                cells[CellAt(reel, row)] = byReel[reel];
            }
        }

        return cells;
    }

    /// <summary>Twenty cells of one paying symbol: a line of five on every one of the twenty-five lines.</summary>
    private static short[] All(short symbol)
    {
        var cells = new short[Cells];
        Array.Fill(cells, symbol);
        return cells;
    }
}
