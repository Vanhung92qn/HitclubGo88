using Games.Slots.Cc30;
using Games.Slots.NaTra;
using static Games.Slots.NaTra.NaTraSymbols;

namespace Games.Slots.Tests;

/// <summary>Na Tra's rules and the cc30 family's shared parts (docs/THIET-KE-SLOT-CC30.md §3, Q2–Q11).</summary>
public sealed class NaTraRulesTests
{
    private static readonly NaTraGame Game = new();
    private static readonly System.Text.Json.JsonSerializerOptions StateJson = new() { IgnoreReadOnlyProperties = true };

    [Theory]
    [InlineData("11", 25, 8)]
    [InlineData("15", 25, 88)]
    [InlineData("55", 2_500, 88)]
    [InlineData("71", 25_000, 8)]
    [InlineData("75", 25_000, 88)]
    public void A_bet_id_names_the_coin_and_the_coins(string id, long coin, int coins)
    {
        var bet = NaTraGame.Ladder.Of(id)!.Value;
        Assert.Equal((coin, coins, coin * coins, id), (bet.Coin, bet.Coins, bet.TotalBet, bet.Id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("5")]
    [InlineData("555")]
    [InlineData("85")]
    [InlineData("56")]
    [InlineData("05")]
    [InlineData("a5")]
    [InlineData("５５")]
    public void A_bet_id_that_is_not_two_keys_of_the_ladder_names_nothing(string? id) => Assert.Null(NaTraGame.Ladder.Of(id));

    [Fact]
    public void The_seeds_are_the_clients_and_a_spin_feeds_the_pools_as_the_recorded_server_did()
    {
        // DEFAULT_TRIAL_JACKPOT (Config9929.ts:46-75): every one of the 28 pools.
        long[] multiples = [1, 5, 10, 50, 100, 500, 1_000];
        for (var level = 1; level <= 7; level++)
        {
            var bet = NaTraGame.Ladder.At(level, 5)!.Value;
            Assert.Equal(5_000 * multiples[level - 1], NaTraGame.Pools.Seed(JackpotTier.Mini, bet));
            Assert.Equal(50_000 * multiples[level - 1], NaTraGame.Pools.Seed(JackpotTier.Minor, bet));
            Assert.Equal(500_000 * multiples[level - 1], NaTraGame.Pools.Seed(JackpotTier.Major, bet));
            Assert.Equal(5_000_000 * multiples[level - 1], NaTraGame.Pools.Seed(JackpotTier.Grand, bet));
        }

        // TDATA trialJpl at "55": +1,100, +440, +220, +440 a spin of 220,000 — 1% in all.
        var fiftyFive = NaTraGame.Ladder.Of("55")!.Value;
        Assert.Equal([1_100L, 440L, 220L, 440L], JackpotTiers.All.Select(tier => NaTraGame.Pools.Contribution(tier, fiftyFive)));

        // The cheapest spin (200) feeds what rounds to whole amounts; the rest stays with the house.
        var cheapest = NaTraGame.Ladder.Of("11")!.Value;
        Assert.Equal([1L, 0L, 0L, 0L], JackpotTiers.All.Select(tier => NaTraGame.Pools.Contribution(tier, cheapest)));
    }

    [Fact]
    public void The_example_of_the_rules_pays_fifteen_thousand()
    {
        // IMG 1: (2 x 1 x 3) x 10 = 60 coins x (25 x 10) = 15,000 — the Ribbon on two cells of reel 1, one of reel 2, three of reel 3.
        short[] cells = [Ribbon, Ribbon, Ace, King, Ribbon, Queen, Ribbon, Ribbon, Ribbon, Ace, King, Queen, Ace, King, Queen];
        var spin = NaTraSpin.Read(cells, [], null);
        Assert.Equal([new WayWin(Ribbon, 3, 6, 10)], spin.Wins);
        Assert.Equal(15_000, NaTraGame.Ladder.At(3, 1)!.Value.Pay(spin.WonCoins));
    }

    [Fact]
    public void The_wild_stands_in_but_a_run_of_wilds_alone_pays_nothing()
    {
        // Base: the Wild on reel 2 carries Fat over to reel 3.
        short[] wild = [Fat, Ace, Ace, Wild, King, King, Fat, Queen, Queen, Ace, King, Queen, Ace, King, Queen];
        Assert.Equal([new WayWin(Fat, 3, 1, 5)], NaTraSpin.Read(wild, [], null).Wins);

        // Free game: Spirits alone on reels 1 to 3 run for no symbol; one Ribbon on reel 4 makes the run the Ribbon's.
        short[] alone = [Spirit, Fat, Tower, Spirit, Fat, Tower, Spirit, Woman, Woman, Ring, Ring, Ring, Ring, Ring, Ring];
        var free = FreeGame.Read(FreeGame.Open(10), alone, false);
        Assert.DoesNotContain(free.Wins, win => win.Symbol == Ribbon);
        Assert.Contains(new WayWin(Fat, 3, 4, 5), free.Wins);
        short[] own = [Spirit, Fat, Tower, Spirit, Fat, Tower, Spirit, Woman, Woman, Ribbon, Ring, Ring, Ring, Ring, Ring];
        Assert.Contains(new WayWin(Ribbon, 4, 1, 15), FreeGame.Read(FreeGame.Open(10), own, false).Wins);
    }

    [Fact]
    public void Each_level_shows_its_upgrades_scatter_values_and_board()
    {
        short[][] characters = [[Fat, Tower, Woman, Ring], [Fat, Tower, Woman, GoldRing], [Fat, Tower, GoldWoman, GoldRing], [Fat, GoldTower, GoldWoman, GoldRing], [GoldFat, GoldTower, GoldWoman, GoldRing]];
        short[][] values = [[8], [8, 18], [8, 18, 38], [8, 18, 38, 68], [8, 18, 38, 68, 168]];
        foreach (var level in NaTraLevel.Levels)
        {
            Assert.Equal(characters[level.Extra - 1], level.Characters);
            Assert.Equal(NaTraGame.Ladder.ExtraCoins[level.Extra - 1], level.Coins);
            Assert.Equal(values[level.Extra - 1], level.ScatterValues.Weights.Select(entry => entry.Symbol));
            short[] edge = [Ribbon, .. level.Characters, Ace, King, Queen, Scatter];
            Assert.Equal(edge.Order(), level.Edge.Weights.Select(entry => entry.Symbol).Order());
            Assert.Equal(edge.Append(Wild).Order(), level.Middle.Weights.Select(entry => entry.Symbol).Order());
            short[] free = [Ribbon, .. level.Characters, Spirit];
            Assert.Equal(free.Order(), level.Free.Weights.Select(entry => entry.Symbol).Order());
            Assert.All(new[] { level.Edge, level.Middle, level.Free, level.TopUpCell }, table => Assert.Equal(PayRates.Scale, table.Total));
            Assert.All(level.PickWinners.Weights, entry => Assert.True(level.Unlocks((JackpotTier)entry.Symbol)));
            Assert.Equal(level.Extra <= 2 ? JackpotTier.Minor : JackpotTier.Grand, level.TopTier);
            Assert.Equal(15, level.PickBoard.Count);
            Assert.All(JackpotTiers.All, tier => Assert.Equal(3, level.PickBoard.Count(value => NaTraLevel.TierOf(value) == tier)));
        }

        // MiniTable9929.updateCurrentMatrix, extra level by extra level.
        Assert.Equal([1, 1, 1, 2, 2, 2, 33, 33, 33, 44, 44, 44, 55, 66, 77], NaTraLevel.Of(2)!.PickBoard);
        Assert.Equal([1, 1, 1, 2, 2, 2, 3, 3, 3, 4, 4, 4, 5, 66, 77], NaTraLevel.Of(3)!.PickBoard);
        Assert.Equal([1, 1, 1, 2, 2, 2, 3, 3, 3, 4, 4, 4, 5, 6, 77], NaTraLevel.Of(4)!.PickBoard);
        Assert.Equal([1, 1, 1, 2, 2, 2, 3, 3, 3, 4, 4, 4, 5, 6, 7], NaTraLevel.Of(5)!.PickBoard);
    }

    [Fact]
    public void A_drawn_board_ends_on_the_drawn_winner_with_the_levels_odds()
    {
        var random = new Xoshiro(421);
        foreach (var level in NaTraLevel.Levels)
        {
            var won = new Dictionary<JackpotTier, int>();
            const int Boards = 40_000;
            for (var draw = 0; draw < Boards; draw++)
            {
                var board = JackpotPick.Draw(level, random);
                Assert.True(JackpotPick.Fits(level, board), string.Join(",", board.Reveals));
                won[board.Winner] = won.GetValueOrDefault(board.Winner) + 1;
            }

            foreach (var (tier, weight) in level.PickWinners.Weights)
            {
                var expected = Boards * weight / (double)level.PickWinners.Total;
                var deviation = Math.Sqrt(expected);
                Assert.InRange(won.GetValueOrDefault((JackpotTier)tier), expected - (5 * deviation) - 1, expected + (5 * deviation) + 1);
            }

            Assert.All(won.Keys, tier => Assert.True(level.Unlocks(tier)));
        }

        // A board that does not end on its winner, or reveals a locked tier as won, is not one a level draws.
        Assert.False(JackpotPick.Fits(NaTraLevel.Of(5)!, new PickBoard(JackpotTier.Mini, [1, 1, 4, 4, 4, 1])));
        Assert.False(JackpotPick.Fits(NaTraLevel.Of(1)!, new PickBoard(JackpotTier.Grand, [44, 44, 44])));
        Assert.True(JackpotPick.Fits(NaTraLevel.Of(1)!, new PickBoard(JackpotTier.Mini, [44, 44, 44, 1, 1, 1])));
        Assert.False(JackpotPick.Fits(NaTraLevel.Of(5)!, new PickBoard(JackpotTier.Mini, [7, 7, 1, 1, 1])));
    }

    [Fact]
    public void A_pick_reveals_the_next_value_wherever_it_lands_and_refuses_a_cell_twice()
    {
        var state = JackpotPick.Open(new PickBoard(JackpotTier.Minor, [5, 2, 6, 1, 2, 7, 2]));
        Assert.Null(JackpotPick.Pick(state, -1));
        Assert.Null(JackpotPick.Pick(state, 15));
        var first = JackpotPick.Pick(state, 14)!;
        Assert.Equal((14, (short)5, 25), (first.Cell, first.Value, first.After.BonusPercent));
        Assert.Null(JackpotPick.Pick(first.After, 14));
        var second = JackpotPick.Pick(first.After, 0)!;
        Assert.Equal((short)2, second.Value);
        Assert.Equal(13, second.After.PicksLeft);
        var after = second.After;
        foreach (var cell in new[] { 3, 9, 1, 2, 7 })
        {
            after = JackpotPick.Pick(after, cell)!.After;
        }

        Assert.True(after.Won);
        Assert.Equal(25 + 50 + 100, after.BonusPercent);
        Assert.Null(JackpotPick.Pick(after, 4));
        Assert.Equal([2, 2, 7, 6, 0, 0, 0, 2, 0, 1, 0, 0, 0, 0, 5], after.Cells);
    }

    [Fact]
    public void Every_bonus_of_every_seed_is_a_whole_amount()
    {
        foreach (var bet in Enumerable.Range(1, 7).Select(level => NaTraGame.Ladder.At(level, 5)!.Value))
        {
            foreach (var tier in JackpotTiers.All)
            {
                foreach (var percent in new[] { 0, 25, 50, 75, 100, 125, 150, 175 })
                {
                    Assert.Equal(NaTraGame.Pools.Seed(tier, bet) * percent / 100, NaTraGame.Boost(bet, tier, percent));
                }
            }
        }
    }

    [Fact]
    public void A_top_up_counts_greens_and_blues_as_the_recording_does_and_ends_on_a_full_board()
    {
        var state = TopUp.Open([new CellValue(0, 10), new CellValue(1, 20)]);
        Assert.Equal((6, 6, 30L), (state.Left, state.Total, state.Coins));

        // Two greens and two blues at once: greens are worth the purples; blues every fire, this spin's greens too.
        var landed = Landings((2, TopUpLanding.Green), (3, TopUpLanding.Green), (4, TopUpLanding.Blue), (5, TopUpLanding.Blue), (6, TopUpLanding.PlusSpin));
        var spin = TopUp.Read(state, landed);
        Assert.Equal([new CellValue(2, 30), new CellValue(3, 30)], spin.Greens);
        Assert.Equal([new CellValue(4, 90), new CellValue(5, 90)], spin.Blues);
        Assert.Equal([6], spin.Pluses);
        Assert.Equal((6, 7), (spin.After.Left, spin.After.Total));   // −1, +1 SPIN
        Assert.False(spin.After.Holds(6));                           // the +1 SPIN leaves its cell empty
        Assert.Equal(0, spin.WonCoins);                              // nothing paid before the last spin

        // Fill the rest at once: the board is full, the top-up ends with spins left, and the top jackpot pops.
        var rest = Enumerable.Range(0, 15).Where(cell => !spin.After.Holds(cell)).Select(cell => (cell, TopUpLanding.Green)).ToArray();
        var full = TopUp.Read(spin.After, Landings(rest));
        Assert.True(full.Finished);
        Assert.True(full.Pops);
        Assert.Equal(0, full.After.Left);
        Assert.Equal(full.After.Coins, full.WonCoins);
        Assert.Equal(30 + 60 + 180 + (9 * 30), full.WonCoins);
        Assert.Throws<InvalidOperationException>(() => TopUp.Read(full.After, Landings()));
        Assert.Throws<ArgumentException>(() => TopUp.Read(state, Landings((0, TopUpLanding.Green))));
    }

    [Fact]
    public void Three_spirits_award_three_spins_and_a_pop_needs_a_spirit()
    {
        var state = FreeGame.Open(100);
        short[] three = [Spirit, Fat, Fat, Spirit, Tower, Tower, Spirit, Woman, Woman, Ring, Ring, Ring, Ring, Ring, Ring];
        var spin = FreeGame.Read(state, three, true);
        Assert.True(spin.Retriggers);
        Assert.True(spin.Pops);
        Assert.Equal((10, 11, 300L), (spin.After.Left, spin.After.Total, spin.After.Credit));
        Assert.Equal(300 + spin.Wins.Sum(win => win.Coins), spin.WonCoins);

        short[] none = [Fat, Fat, Fat, Tower, Tower, Tower, Woman, Woman, Woman, Ring, Ring, Ring, Ribbon, Ribbon, Ribbon];
        Assert.False(FreeGame.Read(state, none, true).Pops);
        Assert.Throws<InvalidOperationException>(() => FreeGame.Read(state with { Left = 0 }, none, false));
    }

    [Fact]
    public void A_session_takes_only_the_command_it_waits_for()
    {
        var bet = NaTraGame.Ladder.Of("55")!.Value;
        var random = new SeededRandom(9929);
        var option = Game.Spin(bet, new Cc30SlotLevers(new Cc30SlotOrder(NaTraOrders.FreeOption, null), 0), random);
        Assert.Equal(PlayCommand.FreeSpinOption, option.Next);
        Assert.Null(Game.Advance(option.State, PlayCommand.FreeSpin, 0, random));
        Assert.Null(Game.Advance(option.State, PlayCommand.MiniGame, 0, random));
        Assert.Null(Game.Advance(option.State, PlayCommand.FreeSpinOption, 0, random));
        Assert.Null(Game.Advance(option.State, PlayCommand.FreeSpinOption, 3, random));
        Assert.Null(Game.Advance(option.State, PlayCommand.NormalSpin, 0, random));

        var pick = Game.Spin(bet, new Cc30SlotLevers(new Cc30SlotOrder(NaTraOrders.JackpotPick, JackpotTier.Major), 0), random);
        Assert.Equal(PlayCommand.MiniGame, pick.Next);
        Assert.Null(Game.Advance(pick.State, PlayCommand.MiniGame, 15, random));
        Assert.Null(Game.Advance(pick.State, PlayCommand.FreeSpin, 0, random));

        var blank = Game.Spin(bet, new Cc30SlotLevers(new Cc30SlotOrder(NaTraOrders.Nothing, null), 0), random);
        Assert.Null(blank.Next);
        Assert.Null(Game.Advance(blank.State, PlayCommand.FreeSpin, 0, random));
        Assert.Equal(NaTraPhase.Finished, NaTraGame.Read(blank.State).Phase);
    }

    [Fact]
    public void An_order_lays_what_it_names_and_only_on_a_bet_it_fits()
    {
        var random = new SeededRandom(1);
        var low = NaTraGame.Ladder.Of("32")!.Value;
        var high = NaTraGame.Ladder.Of("34")!.Value;
        Assert.False(Game.Fits(new Cc30SlotOrder(NaTraOrders.JackpotPick, JackpotTier.Grand), low));   // locked below 38 coins
        Assert.True(Game.Fits(new Cc30SlotOrder(NaTraOrders.JackpotPick, JackpotTier.Minor), low));
        Assert.True(Game.Fits(new Cc30SlotOrder(NaTraOrders.JackpotPick, JackpotTier.Grand), high));
        Assert.False(Game.Fits(new Cc30SlotOrder(NaTraOrders.JackpotPick, null), high));
        Assert.False(Game.Fits(new Cc30SlotOrder(NaTraOrders.FreeOption, JackpotTier.Mini), high));
        Assert.False(Game.Fits(new Cc30SlotOrder(99, null), high));
        Assert.Throws<InvalidOperationException>(() => Game.Spin(low, new Cc30SlotLevers(new Cc30SlotOrder(NaTraOrders.JackpotPick, JackpotTier.Grand), 0), random));

        for (var round = 0; round < 200; round++)
        {
            foreach (var bet in new[] { low, high })
            {
                var level = NaTraLevel.Of(bet.ExtraLevel)!;
                var tier = bet == low ? JackpotTier.Minor : JackpotTier.Grand;
                var picked = Spun(bet, new Cc30SlotOrder(NaTraOrders.JackpotPick, tier), random);
                Assert.Equal(tier, picked.Spin!.Pick!.Winner);
                Assert.True(picked.Spin.Wilds > 0);
                Assert.True(JackpotPick.Fits(level, picked.Spin.Pick));

                var option = Spun(bet, new Cc30SlotOrder(NaTraOrders.FreeOption, null), random).Spin!;
                Assert.True(option.OpensOption && !option.PopsAtOnce && option.Pick is null);

                var fifteen = Game.Spin(bet, new Cc30SlotLevers(new Cc30SlotOrder(NaTraOrders.FifteenScatters, null), 0), random);
                Assert.Equal(new JackpotPop(level.TopTier, 0), fifteen.Pop);
                Assert.Equal(PlayCommand.FreeSpinOption, fifteen.Next);
                Assert.Equal(OutcomeSource.Forced, fifteen.Source);

                Assert.True(Spun(bet, new Cc30SlotOrder(NaTraOrders.Nothing, null), random).Spin!.IsBlank);

                var lost = Game.Spin(bet, new Cc30SlotLevers(null, PayRates.Scale), random);
                Assert.Equal(OutcomeSource.AutoLose, lost.Source);
                Assert.True(NaTraGame.ReadShown(lost.Shown).Spin!.IsBlank);
                Assert.Equal((0L, (JackpotPop?)null, (PlayCommand?)null), (lost.Won, lost.Pop, lost.Next));
            }
        }
    }

    [Fact]
    public void Tens_of_thousands_of_sessions_play_to_their_end_and_book_only_what_they_show()
    {
        var random = new SeededRandom(20261106);
        var picks = 0;
        var options = 0;
        for (var session = 0; session < 40_000; session++)
        {
            var bet = NaTraGame.Ladder.At(1 + (session % 7), 1 + (session % 5))!.Value;
            var level = NaTraLevel.Of(bet.ExtraLevel)!;
            var step = Game.Spin(bet, Cc30SlotLevers.None, random);
            var shown = NaTraGame.ReadShown(step.Shown);
            Assert.Equal(bet.Pay(shown.Spin!.WonCoins), step.Won);
            Assert.Equal(shown.Spin.PopsAtOnce, step.Pop is not null);
            picks += shown.Spin.Pick is null ? 0 : 1;
            options += shown.Spin.OpensOption ? 1 : 0;
            var steps = 1;
            while (step.Next is { } next)
            {
                Assert.True(steps++ < 500, "A session ends.");
                Assert.Equal(step.State, System.Text.Json.JsonSerializer.Serialize(NaTraGame.Read(step.State), StateJson));
                var argument = next switch
                {
                    PlayCommand.FreeSpinOption => 1 + random.NextBelow(2),
                    PlayCommand.MiniGame => Enumerable.Range(0, 15).Where(cell => NaTraGame.Read(step.State).Pick!.Cells[cell] == 0).ElementAt(random.NextBelow(NaTraGame.Read(step.State).Pick!.PicksLeft)),
                    _ => 0,
                };
                step = Game.Advance(step.State, next, argument, random)!;
                shown = NaTraGame.ReadShown(step.Shown);
                Assert.True(step.Won >= 0);
                if (step.Pop is { } pop)
                {
                    Assert.True(level.Unlocks(pop.Tier));
                    Assert.True(pop.Boost == 0 || next == PlayCommand.MiniGame);
                    Assert.True(pop.Tier == level.TopTier || next == PlayCommand.MiniGame);
                }

                Assert.True(step.Won == 0 || next == PlayCommand.FreeSpin, "Only free spins pay after the paid spin.");
            }

            Assert.Equal(NaTraPhase.Finished, NaTraGame.Read(step.State).Phase);
        }

        Assert.InRange(picks, 1, 40_000);
        Assert.InRange(options, 1, 40_000);
    }

    private static NaTraShown Spun(CoinBet bet, Cc30SlotOrder order, IRandomSource random)
    {
        var step = Game.Spin(bet, new Cc30SlotLevers(order, 0), random);
        Assert.Equal(OutcomeSource.Forced, step.Source);
        return NaTraGame.ReadShown(step.Shown);
    }

    private static TopUpLanding[] Landings(params (int Cell, TopUpLanding Landing)[] landings)
    {
        var all = new TopUpLanding[15];
        foreach (var (cell, landing) in landings)
        {
            all[cell] = landing;
        }

        return all;
    }
}
