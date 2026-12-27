using Games.Slots.AnKheTraVang;
using Games.Slots.Cc30;
using static Games.Slots.AnKheTraVang.AnKheTraVangSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// What Ăn Khế Trả Vàng's rules must hold whatever it draws, beside the two recorded sessions
/// (<see cref="AnKheTraVangRecordedTests"/>): its bets, its pay table, what each reel may hold, and the two features' bounds.
/// </summary>
public sealed class AnKheTraVangRulesTests
{
    private static readonly AnKheTraVangGame Game = new();

    /// <summary>
    /// The five bets the client offers (Config9998b.js:81-87 STEPS), each 25 coins a spin (9998_Info_4.png): the coin is what a
    /// win of one coin pays, and the client shows the player the bet divided by the 250 of a pay line (Bet.js:170-173), which is
    /// why the pools are keyed 1, 4, 20, 100 and 400 rather than 1 to 5.
    /// </summary>
    [Fact]
    public void The_five_bets_are_the_amounts_the_client_offers()
    {
        Assert.Equal(
            [("10", 250L, 10L), ("20", 1_000L, 40L), ("30", 5_000L, 200L), ("40", 25_000L, 1_000L), ("50", 100_000L, 4_000L)],
            AnKheTraVangGame.Ladder.All.Select(bet => (bet.Id, bet.TotalBet, bet.Coin)).ToArray());
        Assert.All(AnKheTraVangGame.Ladder.All, bet => Assert.Equal(25, bet.Coins));
        Assert.Equal(0, AnKheTraVangGame.Ladder.FirstExtraKey);
    }

    /// <summary>The ten rows of 9998_Info_3.png, in the order they are drawn there: 5, 4 and 3 of a kind.</summary>
    [Fact]
    public void The_pay_table_is_the_one_the_rule_image_draws()
    {
        Assert.Equal(
            [
                ("10", 388, 168, 68), ("J", 188, 80, 40), ("7", 88, 40, 30), ("9", 60, 32, 16), ("3", 50, 24, 12),
                ("6", 40, 20, 10), ("5", 32, 16, 8), ("2", 24, 12, 6), ("8", 16, 8, 4), ("4", 8, 4, 2),
            ],
            Paying.Select(symbol => (NameOf(symbol), Table.PayOf(symbol, 5), Table.PayOf(symbol, 4), Table.PayOf(symbol, 3))).ToArray());

        // A run of two pays nothing, and neither the wild nor the Scatter nor the Bonus pays by itself.
        Assert.All(Paying, symbol => Assert.Equal(0, Table.PayOf(symbol, 2)));
        Assert.All(new[] { Phoenix, Scatter, Bonus }, symbol => Assert.Equal(0, Table.PayOf(symbol, 5)));
        Assert.Equal(Ways, (int)Math.Pow(Rows, Reels));
    }

    /// <summary>Every name the rules write is one the client maps to a sprite, and nothing else (Config9998b.js:21-74).</summary>
    [Fact]
    public void Every_cell_is_named_as_the_client_names_it()
    {
        string[] names = ["2", "3", "4", "5", "6", "7", "8", "9", "10", "J", "K", "A", "R"];
        Assert.Equal(names.Order(), names.Select(name => NameOf(AnKheTraVangSymbols.Of(name)!.Value)).Order());
        Assert.Null(AnKheTraVangSymbols.Of("Q"));
        Assert.Null(AnKheTraVangSymbols.Of("K1"));
    }

    /// <summary>
    /// What a reel may hold is the client's, not ours: reel 1 holds the ten paying names only, reels 2, 3 and 4 add the wild, the
    /// Scatter and the Bonus, and reel 5 adds the wild alone (Config9998b.js:21-74). A reel holds one special at most, so a spin
    /// never opens both features.
    /// </summary>
    [Fact]
    public void No_reel_shows_a_symbol_the_client_does_not_hold_for_it()
    {
        var random = new Xoshiro(624);
        for (var at = 0; at < 20_000; at++)
        {
            var free = at % 2 == 0;
            var cells = free ? AnKheTraVangReels.DrawFree(random) : AnKheTraVangReels.DrawPaid(random);
            for (var reel = 0; reel < Reels; reel++)
            {
                var specials = 0;
                for (var row = 0; row < Rows; row++)
                {
                    var cell = cells[(reel * Rows) + row];
                    Assert.True(Pays(cell) || cell == Phoenix || cell == Scatter || cell == Bonus, "A cell the client cannot draw.");
                    if (reel == 0)
                    {
                        Assert.True(Pays(cell), "Reel 1 holds paying symbols only.");
                    }

                    if (cell is Scatter or Bonus)
                    {
                        specials++;
                        Assert.Contains(reel, AnKheTraVangReels.SpecialReels);
                    }

                    if (free)
                    {
                        Assert.NotEqual(Bonus, cell);
                    }
                }

                Assert.InRange(specials, 0, 1);
            }

            var spin = AnKheTraVangSpin.Read(cells);
            Assert.False(spin.OpensFreeGame && spin.OpensMiniGame, "A spin opens one feature at most.");
        }
    }

    /// <summary>The three birds of 9998_Info_2.png: 37 spins at ×2 to ×4, 20 at ×4 to ×6, 12 at ×6 to ×8.</summary>
    [Fact]
    public void The_three_birds_give_what_the_rule_image_says()
    {
        Assert.Equal([37, 20, 12], AnKheTraVangFreeOptions.All.Select(option => AnKheTraVangFreeOptions.Of(option)!.Value.Spins).ToArray());
        Assert.Equal(
            [[2, 3, 4], [4, 5, 6], [6, 7, 8]],
            AnKheTraVangFreeOptions.All.Select(option => AnKheTraVangFreeOptions.Of(option)!.Value.Multipliers.ToArray()).ToArray());
        Assert.Null(AnKheTraVangFreeOptions.Of(0));
        Assert.Null(AnKheTraVangFreeOptions.Of(4));

        var random = new Xoshiro(37);
        foreach (var option in AnKheTraVangFreeOptions.All)
        {
            var (spins, multipliers) = AnKheTraVangFreeOptions.Of(option)!.Value;
            for (var at = 0; at < 300; at++)
            {
                var drawn = AnKheTraVangFreeOptions.Draw(option, random)!.Value;
                Assert.Equal(spins, drawn.Spins);
                Assert.Contains(drawn.Multiplier, multipliers);
            }
        }
    }

    /// <summary>
    /// The mini game's twelve coins: three of each jackpot, opened until three of one are out. So it takes three picks at least and
    /// nine at most, no jackpot ever shows a fourth coin, and each is as likely as the others to be the one won.
    /// </summary>
    [Fact]
    public void The_mini_game_finishes_on_three_of_one_jackpot_and_never_a_fourth()
    {
        var random = new Xoshiro(12);
        for (var at = 0; at < 20_000; at++)
        {
            var picks = new List<short>();
            while (AnKheTraVangMiniGame.Won(picks) is null)
            {
                picks.Add(AnKheTraVangMiniGame.Next(picks, random));
                Assert.All(JackpotTiers.All, tier => Assert.InRange(AnKheTraVangMiniGame.Opened(picks, tier), 0, AnKheTraVangMiniGame.OfEachTier));
            }

            Assert.InRange(picks.Count, AnKheTraVangMiniGame.ForJackpot, AnKheTraVangMiniGame.MostPicks);
            Assert.Single(JackpotTiers.All, tier => AnKheTraVangMiniGame.Opened(picks, tier) >= AnKheTraVangMiniGame.ForJackpot);
            Assert.Throws<InvalidOperationException>(() => AnKheTraVangMiniGame.Next(picks, random));
        }
    }

    /// <summary>
    /// The four pools: the seeds the client's own trial numbers give, in coins of the level, and the shares that add to two parts
    /// in a hundred of the bet (Config9998b.js:134-193).
    /// </summary>
    [Fact]
    public void The_four_pools_are_seeded_as_the_clients_trial_numbers_say()
    {
        Assert.Equal(JackpotTiers.All, AnKheTraVangGame.Pools.Tiers);
        Assert.Equal(
            [(200L, 2), (600L, 8), (5_000L, 30), (100_000L, 160)],
            JackpotTiers.All.Select(tier => (AnKheTraVangGame.Pools.SeedCoins(tier), AnKheTraVangGame.Pools.ContributionBp(tier))).ToArray());

        // Level 400's Grand: 100,000 coins of 4,000, the 400,000,000 the recorded frame paid over its 600 of takings.
        var dearest = AnKheTraVangGame.Ladder.Of("50")!.Value;
        Assert.Equal(400_000_000, AnKheTraVangGame.Pools.Seed(JackpotTier.Grand, dearest));
        Assert.Equal(2_000, AnKheTraVangGame.Pools.Seed(JackpotTier.Mini, AnKheTraVangGame.Ladder.Of("10")!.Value));
        Assert.Equal(1_600, AnKheTraVangGame.Pools.Contribution(JackpotTier.Grand, dearest));
        Assert.Equal(2_000, JackpotTiers.All.Sum(tier => AnKheTraVangGame.Pools.Contribution(tier, dearest)));
    }

    /// <summary>
    /// Every order an operator may give does what it names, at every bet: the rigged mini game pops the jackpot it names and
    /// nothing else, the free game opens the three birds, the plain mini game opens a board nobody rigged, and "nothing" pays
    /// nothing.
    /// </summary>
    [Fact]
    public void Every_order_does_what_it_names()
    {
        var random = new Xoshiro(7);
        foreach (var bet in AnKheTraVangGame.Ladder.All)
        {
            foreach (var order in Game.Orders)
            {
                Assert.True(Game.Fits(order, bet));
                var step = Game.Spin(bet, new Cc30SlotLevers(order, 0), random);
                Assert.Equal(OutcomeSource.Forced, step.Source);
                var spin = AnKheTraVangGame.ReadShown(step.Shown).Spin!;
                switch (order.Kind)
                {
                    case AnKheTraVangOrders.FreeGame:
                        Assert.True(spin.OpensFreeGame);
                        Assert.Equal(PlayCommand.FreeSpinOption, step.Next);
                        break;
                    case AnKheTraVangOrders.Nothing:
                        Assert.True(spin.IsBlank);
                        Assert.Equal(0, step.Won);
                        Assert.Null(step.Next);
                        break;
                    default:
                        Assert.True(spin.OpensMiniGame);
                        Assert.Equal(PlayCommand.MiniGame, step.Next);
                        var popped = PlayOutTheBoard(step, random);
                        if (order.Kind == AnKheTraVangOrders.Jackpot)
                        {
                            Assert.Equal(new JackpotPop(order.Tier!.Value, 0), popped);
                        }
                        else
                        {
                            Assert.Contains(popped!.Tier, JackpotTiers.All);
                        }

                        break;
                }
            }
        }
    }

    /// <summary>An order of a bet the version does not have fits nothing, and an order of a kind it does not read fits nothing.</summary>
    [Fact]
    public void An_order_the_version_cannot_read_fits_no_bet()
    {
        var bet = AnKheTraVangGame.Ladder.Of("10")!.Value;
        Assert.False(Game.Fits(new Cc30SlotOrder(99, null), bet));
        Assert.False(Game.Fits(new Cc30SlotOrder(AnKheTraVangOrders.Jackpot, null), bet));
        Assert.False(Game.Fits(new Cc30SlotOrder(AnKheTraVangOrders.FreeGame, JackpotTier.Grand), bet));
        Assert.False(Game.Fits(new Cc30SlotOrder(AnKheTraVangOrders.Nothing, null), bet with { BetLevel = 9 }));
    }

    /// <summary>An auto-lose of the whole bet draws a spin that pays nothing and opens nothing, and says so.</summary>
    [Fact]
    public void An_auto_lose_pays_nothing_and_opens_nothing()
    {
        var random = new Xoshiro(21);
        var bet = AnKheTraVangGame.Ladder.Of("30")!.Value;
        for (var at = 0; at < 200; at++)
        {
            var step = Game.Spin(bet, new Cc30SlotLevers(null, PayRates.Scale), random);
            Assert.Equal(OutcomeSource.AutoLose, step.Source);
            Assert.Equal(0, step.Won);
            Assert.Null(step.Pop);
            Assert.Null(step.Next);
            Assert.True(AnKheTraVangGame.ReadShown(step.Shown).Spin!.IsBlank);
        }
    }

    /// <summary>
    /// A session goes nowhere on a command it is not waiting for, nor on an argument it does not take: a bird that is not one of
    /// the three, a coin outside the board.
    /// </summary>
    [Fact]
    public void A_session_refuses_a_command_it_does_not_wait_for()
    {
        var random = new Xoshiro(3);
        var bet = AnKheTraVangGame.Ladder.Of("20")!.Value;
        var opened = Game.Spin(bet, new Cc30SlotLevers(new Cc30SlotOrder(AnKheTraVangOrders.FreeGame, null), 0), random);

        Assert.Null(Game.Advance(opened.State, PlayCommand.FreeSpin, 0, random));
        Assert.Null(Game.Advance(opened.State, PlayCommand.MiniGame, 0, random));
        Assert.Null(Game.Advance(opened.State, PlayCommand.NormalSpin, 0, random));
        Assert.Null(Game.Advance(opened.State, PlayCommand.FreeSpinOption, 0, random));
        Assert.Null(Game.Advance(opened.State, PlayCommand.FreeSpinOption, 4, random));

        var chosen = Game.Advance(opened.State, PlayCommand.FreeSpinOption, AnKheTraVangFreeOptions.White, random)!;
        Assert.Null(Game.Advance(chosen.State, PlayCommand.FreeSpinOption, AnKheTraVangFreeOptions.Red, random));
        Assert.Null(Game.Advance(chosen.State, PlayCommand.MiniGame, 0, random));

        var mini = Game.Spin(bet, new Cc30SlotLevers(new Cc30SlotOrder(AnKheTraVangOrders.MiniGame, null), 0), random);
        Assert.Null(Game.Advance(mini.State, PlayCommand.MiniGame, -1, random));
        Assert.Null(Game.Advance(mini.State, PlayCommand.MiniGame, AnKheTraVangMiniGame.Coins, random));
        Assert.NotNull(Game.Advance(mini.State, PlayCommand.MiniGame, AnKheTraVangMiniGame.Coins - 1, random));
    }

    /// <summary>
    /// The grid a page draws: the cells the ways covered, and nothing at all for a bird pressed or a coin opened. A free spin's
    /// grid lights the wild that carried the run, because one cell of it stood for the whole multiplier.
    /// </summary>
    [Fact]
    public void The_grid_a_page_draws_lights_the_cells_the_ways_covered()
    {
        var random = new Xoshiro(5);
        var bet = AnKheTraVangGame.Ladder.Of("50")!.Value;
        var opened = Game.Spin(bet, new Cc30SlotLevers(new Cc30SlotOrder(AnKheTraVangOrders.FreeGame, null), 0), random);
        Assert.NotNull(((ICc30Slot)Game).ReadGrid(opened.Shown));

        // A bird pressed shows no grid of its own.
        var chosen = Game.Advance(opened.State, PlayCommand.FreeSpinOption, AnKheTraVangFreeOptions.Red, random)!;
        Assert.Null(((ICc30Slot)Game).ReadGrid(chosen.Shown));

        // The free spin the vendor's server recorded: 324 ways of the top symbol over all five reels, at ×8.
        var matrix = AnKheTraVangCells.Wire("10", "10", "J", "3", "10", "J", "10", "K", "K", "10", "8", "7", "10", "10", "5");
        var session = AnKheTraVangGame.Read(chosen.State) with { Multiplier = 8 };
        var step = AnKheTraVangGame.FreeSpun(session, AnKheTraVangFreeSpin.Read(matrix, 8, session.FreeLeft - 1));
        var grid = ((ICc30Slot)Game).ReadGrid(step.Shown)!;

        Assert.Equal((Reels, Rows, true), (grid.Reels, grid.Rows, grid.Free));
        Assert.Equal(matrix, grid.Cells);
        Assert.Empty(grid.Marks);
        Assert.All(grid.Lit, at => Assert.True(matrix[at] == Farmer || matrix[at] == Phoenix, NameOf(matrix[at])));
        Assert.Equal(Count(matrix, Farmer) + Count(matrix, Phoenix), grid.Lit.Count);

        // A coin opened shows no grid either.
        var mini = Game.Spin(bet, new Cc30SlotLevers(new Cc30SlotOrder(AnKheTraVangOrders.MiniGame, null), 0), random);
        Assert.Null(((ICc30Slot)Game).ReadGrid(Game.Advance(mini.State, PlayCommand.MiniGame, 0, random)!.Shown));
    }

    private static JackpotPop? PlayOutTheBoard(Cc30SlotStep step, IRandomSource random)
    {
        while (step.Next == PlayCommand.MiniGame)
        {
            step = Game.Advance(step.State, PlayCommand.MiniGame, 0, random)!;
        }

        Assert.Null(step.Next);
        return step.Pop;
    }
}
