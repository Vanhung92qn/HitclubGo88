using Games.Slots.Cc30;
using Games.Slots.Cleopatra;
using static Games.Slots.Cleopatra.CleopatraSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// What Bí Mật Cleopatra's rules read, held against the frames the original server sent
/// (_frompack/TutorialData9988_VND.json of bundle ktek_slot_9988) and against its rule pages. Pure: no store, no clock.
/// </summary>
public sealed class CleopatraRulesTests
{
    /// <summary>
    /// The recorded paid spin of TDATA step 1: the ways read "5" over four reels, two ways, at 32 coins — which the frame
    /// told as "5;32000.00;4;2;32" at a coin of 500.
    /// </summary>
    [Fact]
    public void The_recorded_paid_spin_reads_the_ways_the_frame_told()
    {
        var spin = CleopatraSpin.Read(Grid("5 4 J  J 5 6  7 5 5  6 5 6  7 4 10"), false);
        var win = Assert.Single(spin.Wins);
        Assert.Equal(Pyramid, win.Symbol);
        Assert.Equal(4, win.Reels);
        Assert.Equal(2, win.Ways);
        Assert.Equal(32, win.Pay);
        Assert.Equal(64, win.Coins);

        var bet = CleopatraGame.Ladder.Of("40")!.Value;
        Assert.Equal(500, bet.Coin);
        Assert.Equal(10_000, bet.TotalBet);
        Assert.Equal(32_000, bet.Pay(spin.WonCoins));
        Assert.False(spin.OpensFreeGame);
        Assert.False(spin.OpensBonus);
        Assert.False(spin.PopsJackpot);
    }

    /// <summary>
    /// The recorded free spin of TDATA step 10, the sixth of its free game: the wild stands for every symbol, the four wins
    /// are the four the frame told with the ways it told, each multiplied by six, and the wild on all five reels pops the
    /// GRAND — the frame's "AICAP_JP_5_GRAND;50002000.00".
    /// </summary>
    [Fact]
    public void The_recorded_free_spin_reads_its_four_wins_and_pops_the_jackpot()
    {
        var spin = CleopatraSpin.Read(Grid("K 4 5  K 6 6  7 K K  K K K  7 K K"), true, 6);
        Assert.True(spin.PopsJackpot);

        var told = spin.Wins.ToDictionary(win => win.Symbol);
        Assert.Equal(4, told.Count);
        Assert.Equal((5, 27, 40), Shape(told[AceCard]));
        Assert.Equal((5, 36, 50), Shape(told[Ankh]));
        Assert.Equal((5, 24, 88), Shape(told[Anubis]));
        Assert.Equal((5, 24, 68), Shape(told[Pyramid]));

        // 32,400,000 + 54,000,000 + 63,360,000 + 48,960,000 at a coin of 5,000, the frame's four payLines.
        var bet = CleopatraGame.Ladder.Of("50")!.Value;
        Assert.Equal(5_000, bet.Coin);
        Assert.Equal(198_720_000, bet.Pay(spin.WonCoins));
    }

    /// <summary>A run of wilds alone pays nothing: the symbol must show itself at least once (the family's rule).</summary>
    [Fact]
    public void A_run_of_wilds_alone_pays_nothing()
    {
        var spin = CleopatraSpin.Read(Grid("K K K  K K K  K K K  K K K  K K K"), true, 1);
        Assert.Empty(spin.Wins);
        Assert.Equal(0, spin.WonCoins);
        Assert.True(spin.PopsJackpot);
    }

    /// <summary>The pay table of Sprites/Info_Page2.png, symbol by symbol, for a run of three, four and five reels.</summary>
    [Theory]
    [InlineData(Pharaoh, 88, 188, 388)]
    [InlineData(Horus, 48, 80, 188)]
    [InlineData(Anubis, 30, 40, 88)]
    [InlineData(Pyramid, 18, 32, 68)]
    [InlineData(Ankh, 14, 24, 50)]
    [InlineData(AceCard, 12, 20, 40)]
    [InlineData(KingCard, 10, 16, 32)]
    [InlineData(QueenCard, 8, 14, 24)]
    [InlineData(JackCard, 6, 8, 12)]
    [InlineData(TenCard, 3, 6, 8)]
    public void The_pay_table_is_the_rule_pages(short symbol, int three, int four, int five)
    {
        Assert.Equal(three, Table.PayOf(symbol, 3));
        Assert.Equal(four, Table.PayOf(symbol, 4));
        Assert.Equal(five, Table.PayOf(symbol, 5));

        // A run of two pays nothing in this game, and nothing but the ten paying symbols pays at all.
        Assert.Equal(0, Table.PayOf(symbol, 2));
        Assert.Equal(0, Table.PayOf(Scatter, 5));
        Assert.Equal(0, Table.PayOf(Scarab, 5));
        Assert.Equal(0, Table.PayOf(Wild, 5));
    }

    /// <summary>Three Scatters open ten free spins, and no free spin opens another.</summary>
    [Fact]
    public void Three_scatters_open_ten_free_spins_and_a_free_spin_opens_none()
    {
        var opened = CleopatraSpin.Read(Grid("2 3 4  A 5 6  7 A 8  9 10 A  J 2 3"), false);
        Assert.Equal(3, opened.Scatters);
        Assert.True(opened.OpensFreeGame);
        Assert.Equal(10, opened.FreeSpins);

        var two = CleopatraSpin.Read(Grid("2 3 4  A 5 6  7 A 8  9 10 J  J 2 3"), false);
        Assert.False(two.OpensFreeGame);
        Assert.Equal(0, two.FreeSpins);

        var random = new Xoshiro(630_1);
        for (var at = 0; at < 20_000; at++)
        {
            var free = CleopatraSpin.DrawFree(random, 1 + (at % 10));
            Assert.Equal(0, free.Scatters);
            Assert.Equal(0, free.Scarabs);
            Assert.False(free.OpensFreeGame);
            Assert.False(free.OpensBonus);
        }
    }

    /// <summary>A paid spin never holds the wild, so it can never pop the jackpot; the Scatter never lands on reel 1 or 5.</summary>
    [Fact]
    public void A_paid_spin_holds_no_wild_and_scatters_only_on_the_middle_three_reels()
    {
        var random = new Xoshiro(630_2);
        for (var at = 0; at < 20_000; at++)
        {
            var spin = CleopatraSpin.Draw(random);
            Assert.Equal(0, Count(spin.Matrix, Wild));
            Assert.False(spin.PopsJackpot);
            for (var row = 0; row < Rows; row++)
            {
                Assert.NotEqual(Scatter, spin.Matrix[row]);
                Assert.NotEqual(Scatter, spin.Matrix[(4 * Rows) + row]);
            }

            // At most one Scatter a reel: the client's cutscene counts one for each of the middle three.
            for (var reel = CleopatraReels.FirstScatterReel; reel <= CleopatraReels.LastScatterReel; reel++)
            {
                var scatters = 0;
                for (var row = 0; row < Rows; row++)
                {
                    scatters += spin.Matrix[(reel * Rows) + row] == Scatter ? 1 : 0;
                }

                Assert.InRange(scatters, 0, 1);
            }
        }
    }

    /// <summary>
    /// The recorded bonus of TDATA step 15: five scarabs worth 68, 68, 18, 88 and 68 open a board worth 310, which is the
    /// frame's totalBonusCredit.
    /// </summary>
    [Fact]
    public void The_recorded_bonus_opens_the_board_the_frame_told()
    {
        var matrix = Grid("2 5 J  R R R  7 R 8  R 2 4  4 5 10");
        var spin = CleopatraSpin.Read(matrix, false);
        Assert.Equal(5, spin.Scarabs);
        Assert.True(spin.OpensBonus);

        var board = CleopatraBonus.Opened(matrix, Values((3, 68), (4, 68), (5, 18), (7, 88), (9, 68)));
        Assert.Equal(310, board.Total);
        Assert.Equal(5, board.Filled);
        Assert.Equal(5, board.Scarabs);
        Assert.False(board.Full);
    }

    /// <summary>
    /// The recorded respin of TDATA step 16: three more scarabs land, worth 8, 88 and 18, and two Ra land with them. Each Ra
    /// takes the whole 424 of the eight scarabs then on the board, every scarab goes, and the board is worth 848 — the frame's
    /// bonusTransform, bonus1 and totalBonusCredit.
    /// </summary>
    [Fact]
    public void The_recorded_respin_gives_each_landing_ra_the_whole_sum()
    {
        var board = CleopatraBonus.Opened(
            Grid("2 5 J  R R R  7 R 8  R 2 4  4 5 10"), Values((3, 68), (4, 68), (5, 18), (7, 88), (9, 68)));
        var respin = CleopatraBonus.Laid(board, [(0, Ra, 0), (1, Scarab, 8), (10, Ra, 0), (11, Scarab, 88), (12, Scarab, 18)]);

        Assert.Equal(424, respin.Landed.Holding(Scarab).Sum(held => held.Value));
        Assert.Equal<int[]>([0, 1, 10, 11, 12], [.. respin.Landing]);
        Assert.Equal(848, respin.Board.Total);
        Assert.Equal(0, respin.Board.Scarabs);
        Assert.Equal<(int, int)[]>([(0, 424), (10, 424)], [.. respin.Board.Holding(Ra)]);

        // A later respin's scarabs are not collected again: the two Ra keep their 424 (TDATA steps 17 to 27).
        var later = CleopatraBonus.Laid(respin.Board, [(13, Scarab, 18)]);
        Assert.Equal<(int, int)[]>([(0, 424), (10, 424)], [.. later.Board.Holding(Ra)]);
        Assert.Equal(866, later.Board.Total);
    }

    /// <summary>
    /// The board's respins go back to three whenever one lands a symbol and run down when none does, and the board pays all
    /// it is worth on the respin that ends it — the only step of the bonus that pays anything (TDATA steps 15 to 27, where
    /// bonusGameRemain went 3, 3, 3, 3, 3, 3, 3, 3, 2, 3, 2, 1 and only the last frame told a winAmount).
    /// </summary>
    [Fact]
    public void The_board_pays_once_on_the_respin_that_ends_it()
    {
        var bet = CleopatraGame.Ladder.Of("50")!.Value;
        var matrix = Grid("2 5 J  R R R  7 R 8  R 2 4  4 5 10");
        var opened = CleopatraGame.Opened(
            bet,
            CleopatraSpin.Read(matrix, false),
            CleopatraBonus.Opened(matrix, Values((3, 68), (4, 68), (5, 18), (7, 88), (9, 68))),
            false,
            OutcomeSource.Drawn);
        Assert.Equal(0, opened.Won);
        Assert.Equal(PlayCommand.MiniGame, opened.Next);

        var session = CleopatraGame.Read(opened.State);
        Assert.Equal(CleopatraBonus.Respins, session.BonusLeft);

        // One that lands something gives the three back.
        var caught = CleopatraGame.Respun(session, CleopatraBonus.Laid(session.Board, [(1, Scarab, 8)]));
        Assert.Equal(0, caught.Won);
        session = CleopatraGame.Read(caught.State);
        Assert.Equal(CleopatraBonus.Respins, session.BonusLeft);
        Assert.Equal(318, session.Board.Total);

        // Three that land nothing end it, and the last of them pays the board.
        for (var left = CleopatraBonus.Respins - 1; left >= 1; left--)
        {
            var quiet = CleopatraGame.Respun(session, CleopatraBonus.Laid(session.Board, []));
            Assert.Equal(0, quiet.Won);
            session = CleopatraGame.Read(quiet.State);
            Assert.Equal(left, session.BonusLeft);
            Assert.Equal(CleopatraPhase.BonusGame, session.Phase);
        }

        var last = CleopatraGame.Respun(session, CleopatraBonus.Laid(session.Board, []));
        Assert.Equal(bet.Pay(318), last.Won);
        Assert.Null(last.Next);
        Assert.Equal(CleopatraPhase.Finished, CleopatraGame.Read(last.State).Phase);
    }

    /// <summary>
    /// A free game runs ten spins and its multiplier climbs one a spin, the client's freeGameTotal − freeGameRemain + 1
    /// (T511/SlotGameWriter9988.js:717-719); the frames' sixth payline field ran 1, 3, 6, 8, 9 and 10 over the recorded game.
    /// </summary>
    [Fact]
    public void A_free_game_runs_ten_spins_and_its_multiplier_climbs_one_a_spin()
    {
        var bet = CleopatraGame.Ladder.Of("50")!.Value;
        var game = new CleopatraGame();
        var random = new Xoshiro(630_3);
        var step = Spun(bet, CleopatraSpin.DrawFreeGame(random), random);
        Assert.Equal(PlayCommand.FreeSpin, step.Next);

        for (var spin = 1; spin <= CleopatraSpin.FreeSpinsGiven; spin++)
        {
            Assert.Equal(spin, CleopatraGame.MultiplierOf(CleopatraGame.Read(step.State)));
            step = game.Advance(step.State, PlayCommand.FreeSpin, 0, random)!;
            var after = CleopatraGame.Read(step.State);
            Assert.Equal(spin, after.Multiplier);
            Assert.Equal(CleopatraSpin.FreeSpinsGiven - spin, after.FreeLeft);
            Assert.Equal(spin == CleopatraSpin.FreeSpinsGiven ? null : (PlayCommand?)PlayCommand.FreeSpin, step.Next);
        }

        Assert.Null(game.Advance(step.State, PlayCommand.FreeSpin, 0, random));
    }

    /// <summary>Each of the four orders lays what it says, and every one of them fits every bet.</summary>
    [Fact]
    public void An_operators_order_lays_what_it_says()
    {
        var game = (ICc30Slot)new CleopatraGame();
        var random = new Xoshiro(630_4);
        foreach (var bet in CleopatraGame.Ladder.All)
        {
            foreach (var order in game.Orders)
            {
                Assert.True(game.Fits(order, bet));
            }
        }

        var top = CleopatraGame.Ladder.Of("50")!.Value;
        var free = game.Spin(top, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(CleopatraOrders.FreeGame, null), 0), random);
        Assert.Equal(PlayCommand.FreeSpin, free.Next);
        Assert.Equal(OutcomeSource.Forced, free.Source);
        Assert.False(free.OrderWaits);

        var bonus = game.Spin(top, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(CleopatraOrders.BonusGame, null), 0), random);
        Assert.Equal(PlayCommand.MiniGame, bonus.Next);
        Assert.Equal(CleopatraBonus.ScarabsForBonus, CleopatraGame.ReadShown(bonus.Shown).Spin!.Scarabs);

        var nothing = game.Spin(top, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(CleopatraOrders.Nothing, null), 0), random);
        Assert.Equal(0, nothing.Won);
        Assert.Null(nothing.Next);
        Assert.Null(nothing.Pop);

        // The wild is only in the free game, so a jackpot order opens the free game and the FIRST free spin pops.
        var jackpot = game.Spin(top, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(CleopatraOrders.Jackpot, JackpotTier.Grand), 0), random);
        Assert.Null(jackpot.Pop);
        Assert.Equal(PlayCommand.FreeSpin, jackpot.Next);
        Assert.True(CleopatraGame.Read(jackpot.State).PopsNext);

        var popped = game.Advance(jackpot.State, PlayCommand.FreeSpin, 0, random)!;
        Assert.Equal(JackpotTier.Grand, popped.Pop!.Tier);
        Assert.Equal(0, popped.Pop.Boost);
        Assert.False(CleopatraGame.Read(popped.State).PopsNext);
    }

    /// <summary>The auto-lose draws a paid spin that pays nothing and opens nothing, and says so in the step.</summary>
    [Fact]
    public void The_auto_lose_pays_nothing_and_opens_nothing()
    {
        var game = (ICc30Slot)new CleopatraGame();
        var random = new Xoshiro(630_5);
        var bet = CleopatraGame.Ladder.Of("30")!.Value;
        for (var at = 0; at < 2_000; at++)
        {
            var step = game.Spin(bet, Cc30SlotCarries.None, new Cc30SlotLevers(null, PayRates.Scale), random);
            Assert.Equal(OutcomeSource.AutoLose, step.Source);
            Assert.Equal(0, step.Won);
            Assert.Null(step.Pop);
            Assert.Null(step.Next);
        }
    }

    /// <summary>
    /// The gamble runs at most five rounds, a win keeps twice the stake and a loss ends it, and the game's auto-lose reaches
    /// it (lead, 2026-12-27).
    /// </summary>
    [Fact]
    public void The_gamble_runs_five_rounds_and_a_loss_ends_it()
    {
        var bet = CleopatraGame.Ladder.Of("30")!.Value;
        var random = new Xoshiro(630_6);
        var finished = Finished(bet);

        // A hand that is neither, and a stake that cannot be doubled inside the JavaScript-safe range, are refused.
        Assert.Null(CleopatraGame.Gamble(bet, bet.TotalBet, finished, Cc30SlotLevers.None, 0, random));
        Assert.Null(CleopatraGame.Gamble(bet, bet.TotalBet, finished, Cc30SlotLevers.None, 3, random));
        Assert.Null(CleopatraGame.Gamble(bet, 0, finished, Cc30SlotLevers.None, CleopatraGame.LeftHand, random));
        Assert.Null(CleopatraGame.Gamble(
            bet, (CleopatraGame.MostAmount / 2) + 1, finished, Cc30SlotLevers.None, CleopatraGame.LeftHand, random));

        // Five rounds won in a row leave none, and the sixth is refused.
        var state = finished;
        var stake = bet.TotalBet;
        var rounds = 0;
        while (rounds < CleopatraGame.GambleRounds)
        {
            var step = CleopatraGame.Gamble(bet, stake, state, Cc30SlotLevers.None, CleopatraGame.RightHand, random);
            Assert.NotNull(step);
            Assert.Null(step.Next);
            var round = CleopatraGame.Read(step.State).Gamble!;
            Assert.Equal(stake, round.Stake);
            Assert.Equal(CleopatraGame.RightHand, round.Option);
            if (!round.Won)
            {
                Assert.Equal(0, step.Won);
                Assert.Equal(0, round.RoundsLeft);
                Assert.Null(CleopatraGame.Gamble(bet, stake, step.State, Cc30SlotLevers.None, CleopatraGame.LeftHand, random));
                return;
            }

            Assert.Equal(2 * stake, step.Won);
            rounds++;
            Assert.Equal(CleopatraGame.GambleRounds - rounds, round.RoundsLeft);
            stake = step.Won;
            state = step.State;
        }

        Assert.Null(CleopatraGame.Gamble(bet, stake, state, Cc30SlotLevers.None, CleopatraGame.LeftHand, random));
    }

    /// <summary>The auto-lose reaches the gamble, and a waiting order never does.</summary>
    [Fact]
    public void The_auto_lose_reaches_the_gamble_and_an_order_never_does()
    {
        var bet = CleopatraGame.Ladder.Of("30")!.Value;
        var random = new Xoshiro(630_7);
        var finished = Finished(bet);
        for (var at = 0; at < 500; at++)
        {
            var step = CleopatraGame.Gamble(
                bet, bet.TotalBet, finished, new Cc30SlotLevers(null, PayRates.Scale), CleopatraGame.LeftHand, random)!;
            Assert.Equal(OutcomeSource.AutoLose, step.Source);
            Assert.Equal(0, step.Won);
        }

        Assert.Throws<ArgumentException>(() => CleopatraGame.Gamble(
            bet,
            bet.TotalBet,
            finished,
            new Cc30SlotLevers(new Cc30SlotOrder(CleopatraOrders.Jackpot, JackpotTier.Grand), 0),
            CleopatraGame.LeftHand,
            random));
    }

    /// <summary>An operator's page reads back the grid of every kind of step, and no cell that is not there.</summary>
    [Fact]
    public void An_operators_page_reads_back_every_kind_of_step()
    {
        var game = (ICc30Slot)new CleopatraGame();
        var random = new Xoshiro(630_8);
        var bet = CleopatraGame.Ladder.Of("20")!.Value;

        var bonus = game.Spin(bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(CleopatraOrders.BonusGame, null), 0), random);
        var paid = game.ReadGrid(bonus.Shown)!;
        Assert.Equal(Reels, paid.Reels);
        Assert.Equal(Rows, paid.Rows);
        Assert.Equal(Cells, paid.Cells.Count);
        Assert.False(paid.Free);
        Assert.DoesNotContain(Cc30SlotGrid.NoCell, paid.Cells);

        var respin = game.Advance(bonus.State, PlayCommand.MiniGame, 0, random)!;
        var board = game.ReadGrid(respin.Shown)!;
        Assert.Equal(Cells, board.Cells.Count);
        Assert.All(board.Cells, cell => Assert.Contains(cell, (short[])[Empty, Scarab, Ra]));
        Assert.All(board.Marks, cell => Assert.Equal(Ra, board.Cells[cell]));

        var free = game.Spin(bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(CleopatraOrders.FreeGame, null), 0), random);
        var spun = game.Advance(free.State, PlayCommand.FreeSpin, 0, random)!;
        var grid = game.ReadGrid(spun.Shown)!;
        Assert.True(grid.Free);
        Assert.All(grid.Lit, cell => Assert.InRange(cell, 0, Cells - 1));

        // A gamble round shows no grid.
        var round = CleopatraGame.Gamble(bet, bet.TotalBet, Finished(bet), Cc30SlotLevers.None, CleopatraGame.LeftHand, random)!;
        Assert.Null(game.ReadGrid(round.Shown));
    }

    /// <summary>The ladder and the pools the client's config and the recorded pools say.</summary>
    [Fact]
    public void The_ladder_and_the_pools_are_the_clients()
    {
        var game = (ICc30Slot)new CleopatraGame();
        Assert.Equal("9988", game.ServiceId);
        Assert.Equal(630, game.GameId);
        Assert.Equal<long[]>([500, 1_000, 5_000, 10_000, 100_000], [.. CleopatraGame.Ladder.All.Select(bet => bet.TotalBet)]);
        Assert.Equal<string[]>(["10", "20", "30", "40", "50"], [.. CleopatraGame.Ladder.All.Select(bet => bet.Id)]);
        Assert.Equal([JackpotTier.Grand], CleopatraGame.Pools.Tiers);
        Assert.Equal(10_000, CleopatraGame.Pools.SeedCoins(JackpotTier.Grand));
        Assert.Equal(100, CleopatraGame.Pools.ContributionBp(JackpotTier.Grand));

        // DEFAULT_TRIAL_JACKPOT of T511/Config9988.js:127-133, which is the seed of each level.
        Assert.Equal<long[]>(
            [250_000, 500_000, 2_500_000, 5_000_000, 50_000_000],
            [.. CleopatraGame.Ladder.All.Select(bet => CleopatraGame.Pools.Seed(JackpotTier.Grand, bet))]);

        // Each bet level plays for its own pool, keyed by that level: AICAP_JP_<level>_GRAND.
        foreach (var bet in CleopatraGame.Ladder.All)
        {
            Assert.Equal(bet, game.PoolBet(bet));
        }
    }

    /// <summary>A session of a plain paid spin that opened nothing, so it is finished and leaves a win to gamble.</summary>
    private static string Finished(CoinBet bet)
    {
        var random = new Xoshiro(630_9);
        while (true)
        {
            var spin = CleopatraSpin.Draw(random);
            if (spin.OpensBonus || spin.OpensFreeGame)
            {
                continue;
            }

            return Spun(bet, spin, random).State;
        }
    }

    /// <summary>A paid spin's step, its scarabs — however many — laid and drawn as the game lays them.</summary>
    private static Cc30SlotStep Spun(CoinBet bet, CleopatraSpin spin, IRandomSource random) =>
        CleopatraGame.Opened(bet, spin, CleopatraBonus.Open(spin.Matrix, random), false, OutcomeSource.Drawn);

    private static (int Reels, int Ways, int Pay) Shape(WayWin win) => (win.Reels, win.Ways, win.Pay);

    private static int[] Values(params (int Cell, int Value)[] scarabs)
    {
        var values = new int[Cells];
        foreach (var (cell, value) in scarabs)
        {
            values[cell] = value;
        }

        return values;
    }

    /// <summary>A grid written as the client writes it, reel by reel, row 0 first.</summary>
    private static short[] Grid(string names)
    {
        short[] cells = [.. names.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Of)];
        Assert.Equal(Cells, cells.Length);
        return cells;
    }

    private static short Of(string name) => name switch
    {
        "2" => Pharaoh,
        "3" => Horus,
        "4" => Anubis,
        "5" => Pyramid,
        "6" => Ankh,
        "7" => AceCard,
        "8" => KingCard,
        "9" => QueenCard,
        "J" => JackCard,
        "10" => TenCard,
        "A" => Scatter,
        "R" => Scarab,
        "K" => Wild,
        "R1" => Ra,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Not a symbol of the client's grid."),
    };
}
