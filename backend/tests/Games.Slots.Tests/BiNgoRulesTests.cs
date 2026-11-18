using Games.Slots.BiNgo;
using Games.Slots.Cc30;

namespace Games.Slots.Tests;

/// <summary>Bí Ngô's rules as approved (docs/THIET-KE-SLOT-CC30-RESPIN.md §3.2 BN1–BN7, §7; wire docs/HOP-DONG-SLOT-CC30-RESPIN.md §2).</summary>
public sealed class BiNgoRulesTests
{
    private static readonly BiNgoGame Game = new();
    private static readonly CoinBet Seventy = BiNgoGame.Ladder.Of("70")!.Value;

    [Fact]
    public void Ten_bets_of_fifteen_lines_keyed_1_to_9_then_a_each_with_a_grand_of_10000_line_bets()
    {
        long[] totals = [1_500, 3_000, 6_000, 15_000, 30_000, 60_000, 150_000, 300_000, 600_000, 1_500_000];
        Assert.Equal(totals, BiNgoGame.Ladder.All.Select(bet => bet.TotalBet));
        Assert.Equal(["10", "20", "30", "40", "50", "60", "70", "80", "90", "a0"], BiNgoGame.Ladder.All.Select(bet => bet.Id));
        Assert.All(BiNgoGame.Ladder.All, bet => Assert.Equal((0, 15), (bet.ExtraLevel, bet.Coins)));
        Assert.Equal([JackpotTier.Grand], BiNgoGame.Pools.Tiers);

        // DEFAULT_TRIAL_JACKPOT and the recorded trialJpl: 1,000,000 at level 1 … 1,000,000,000 at "a"; fed 1%.
        long[] seeds = [1_000_000, 2_000_000, 4_000_000, 10_000_000, 20_000_000, 40_000_000, 100_000_000, 200_000_000, 400_000_000, 1_000_000_000];
        Assert.Equal(seeds, BiNgoGame.Ladder.All.Select(bet => BiNgoGame.Pools.Seed(JackpotTier.Grand, bet)));
        Assert.Equal(100, BiNgoGame.Pools.ContributionBp(JackpotTier.Grand));
        Assert.Same(BiNgoGame.Pools, Cc30Slots.Of(BiNgoGame.Gid)!.Jackpots);
        Assert.Equal("9801", Cc30Slots.Of(429)!.ServiceId);
    }

    [Fact]
    public void The_table_and_the_fifteen_lines_are_the_clients()
    {
        // PAY_LINE_MATRIX (Config9801.ts:159-175): each reel's row, the cell reel × 3 + row.
        int[][] rows =
        [
            [1, 1, 1, 1, 1], [0, 0, 0, 0, 0], [2, 2, 2, 2, 2], [1, 0, 0, 0, 1], [1, 2, 2, 2, 1], [0, 1, 1, 1, 0], [2, 1, 1, 1, 2], [0, 1, 0, 1, 0],
            [1, 0, 1, 0, 1], [1, 2, 1, 2, 1], [2, 1, 2, 1, 2], [2, 1, 0, 1, 2], [0, 1, 2, 1, 0], [2, 2, 1, 0, 0], [0, 0, 1, 2, 2],
        ];
        Assert.Equal(15, BiNgoSymbols.Lines.Count);
        Assert.All(Enumerable.Range(1, 15), line => Assert.Equal(rows[line - 1].Select((row, reel) => (reel * 3) + row), BiNgoSymbols.Lines.CellsOf(line)));

        // BNIMG 5, in line bets for 3, 4, 5.
        Assert.Equal([30, 60, 150], Pays(BiNgoSymbol.Wild));
        Assert.Equal([25, 50, 100], Pays(BiNgoSymbol.Spider));
        Assert.Equal([20, 40, 80], Pays(BiNgoSymbol.Cat));
        Assert.Equal([20, 40, 80], Pays(BiNgoSymbol.Bat));
        Assert.Equal([15, 30, 60], Pays(BiNgoSymbol.Frog));
        Assert.Equal([8, 15, 40], Pays(BiNgoSymbol.Bird));
        Assert.Equal([5, 10, 25], Pays(BiNgoSymbol.Ace));
        Assert.All([BiNgoSymbol.King, BiNgoSymbol.Queen, BiNgoSymbol.Jack], symbol => Assert.Equal([3, 8, 15], Pays(symbol)));
        Assert.Equal([2, 5, 10], Pays(BiNgoSymbol.Ten));
        Assert.Equal([0, 0, 0], Pays(BiNgoSymbol.Scatter));
        Assert.Equal(0, BiNgoSymbols.Pays(BiNgoSymbol.Spider, 2));
    }

    [Fact]
    public void A_line_pays_its_best_run_and_its_wilds_add_their_multipliers()
    {
        // Line 1 (the middle row): K-2, K-3, Spider, Spider, Ten ⇒ four Spiders × (2 + 3) = 50 × 5; three Wilds alone would not be read.
        var grid = Grid("8 K-2 8", "9 K-3 9", "J 2 J", "Q 2 Q", "7 Q 7");
        var line = Assert.Single(BiNgoSpin.LinesOf(grid), pay => pay.Line == 1);
        Assert.Equal((4, BiNgoSymbol.Spider, 5, 250L), (line.Count, line.Symbol, line.Multiplier, line.Coins));

        // Wilds then a symbol that pays less than the Wilds alone: the Wilds' run (K × 3 = 30 > three Tens).
        var wilds = Assert.Single(BiNgoSpin.LinesOf(Grid("8 K 8", "9 K 9", "J K J", "7 Q 9", "8 9 J")), pay => pay.Line == 1);
        Assert.Equal((3, BiNgoSymbol.Wild, 1, 30L), (wilds.Count, wilds.Symbol, wilds.Multiplier, wilds.Coins));

        // A Scatter ends the line; it stands in for nothing.
        Assert.DoesNotContain(BiNgoSpin.LinesOf(Grid("8 2 8", "9 A 9", "J 2 J", "Q 2 Q", "7 2 7")), pay => pay.Line == 1);
    }

    [Fact]
    public void A_grid_drops_one_wild_a_reel_at_most_and_two_scatters_one_a_reel_and_the_free_game_none()
    {
        var random = new Xoshiro(1);
        for (var draw = 0; draw < 20_000; draw++)
        {
            var paid = BiNgoDraw.Grid(null, free: false, BiNgoOdds.Approved, random);
            var drawn = paid.Before ?? paid.Matrix;
            Assert.All(Enumerable.Range(0, 5), reel => Assert.True(Reel(drawn, reel).Count(cell => cell.IsWild) <= 1));
            Assert.All(Enumerable.Range(0, 5), reel => Assert.True(Reel(drawn, reel).Count(cell => cell.Symbol == BiNgoSymbol.Scatter) <= 1));
            Assert.True(drawn.Count(cell => cell.Symbol == BiNgoSymbol.Scatter) <= 2);
            Assert.All(drawn.Where(cell => cell.IsWild), cell => Assert.Equal(0, cell.Mark));

            var free = BiNgoDraw.Grid(paid.Matrix, free: true, BiNgoOdds.Approved, random);
            Assert.DoesNotContain(free.Matrix, cell => cell.Symbol == BiNgoSymbol.Scatter);
        }
    }

    [Fact]
    public void A_respin_holds_every_wild_of_the_grid_before_it_and_draws_the_rest()
    {
        var random = new Xoshiro(2);
        var held = Grid("K-3 8 9", "J Q 7", "8 K 9", "J Q 7", "K 9 8");
        for (var draw = 0; draw < 2_000; draw++)
        {
            var spin = BiNgoDraw.Grid(held, free: false, BiNgoOdds.Approved, random);
            Assert.All([0, 7, 12], cell => Assert.Equal(held[cell], spin.Matrix[cell]));
            Assert.Equal(spin.Wilds - 3, spin.NewWilds);
        }
    }

    [Fact]
    public void A_paid_spin_with_a_wild_waits_for_a_respin_and_one_without_a_new_wild_ends_the_chain()
    {
        var plain = BiNgoSpin.Read(Grid("8 9 J", "Q 7 8", "9 J Q", "7 8 9", "J Q 7"), Grid("8 9 J", "Q 7 8", "9 J Q", "7 8 9", "J Q 7"), 0);
        var nothing = BiNgoGame.PaidGame(Seventy, PlayCommand.NormalSpin, 1, plain, OutcomeSource.Drawn, false, false, new Xoshiro(3));
        Assert.Null(nothing.Next);
        Assert.Null(nothing.Carry);                                                                     // the moon as it was

        var wild = Grid("8 K J", "Q 7 8", "9 J Q", "7 8 9", "J Q 7");
        var held = BiNgoGame.PaidGame(Seventy, PlayCommand.NormalSpin, 1, BiNgoSpin.Read(wild, wild, 0), OutcomeSource.Drawn, false, false, new Xoshiro(3));
        Assert.Equal(PlayCommand.Respin, held.Next);
        Assert.Equal(BiNgoPhase.Respin, BiNgoGame.Read(held.State).Phase);

        // The respin brought no Wild: the chain ends; one that did waits for the next.
        var again = BiNgoSpin.Read(Grid("8 K 9", "Q 7 J", "9 J Q", "7 8 9", "J Q 7"), Grid("8 K 9", "Q 7 J", "9 J Q", "7 8 9", "J Q 7"), held: 1);
        Assert.Null(BiNgoGame.PaidGame(Seventy, PlayCommand.Respin, 1, again, OutcomeSource.Drawn, false, false, new Xoshiro(3)).Next);
        var more = BiNgoSpin.Read(Grid("8 K 9", "Q 7 J", "K J Q", "7 8 9", "J Q 7"), Grid("8 K 9", "Q 7 J", "K J Q", "7 8 9", "J Q 7"), held: 1);
        Assert.Equal(PlayCommand.Respin, BiNgoGame.PaidGame(Seventy, PlayCommand.Respin, 1, more, OutcomeSource.Drawn, false, false, new Xoshiro(3)).Next);

        // Out of its phase a command is no step: a fg while the Wilds wait, an rg once the chain ended, an argument.
        Assert.Null(Game.Advance(held.State, PlayCommand.FreeSpin, 0, new Xoshiro(3)));
        Assert.Null(Game.Advance(held.State, PlayCommand.Respin, 1, new Xoshiro(3)));
        Assert.Null(Game.Advance(nothing.State, PlayCommand.Respin, 0, new Xoshiro(3)));
        Assert.NotNull(Game.Advance(held.State, PlayCommand.Respin, 0, new Xoshiro(3)));
    }

    [Fact]
    public void The_moon_takes_each_push_to_four_and_the_chains_last_step_opens_the_free_game_its_level_back_at_0()
    {
        var pushes = Grid("8 A-1 J", "Q 7 8", "9 J Q", "7 A-1 9", "J Q 7");
        var one = BiNgoGame.PaidGame(Seventy, PlayCommand.NormalSpin, 1, BiNgoSpin.Read(pushes, pushes, 0), OutcomeSource.Drawn, false, false, new Xoshiro(4));
        Assert.Equal(new BiNgoCarry(3), Carry(one));
        Assert.Null(one.Next);

        // From 3, two pushes fill it — the rest is lost; a chain that goes on keeps the moon and opens nothing yet.
        var full = BiNgoGame.PaidGame(Seventy, PlayCommand.NormalSpin, 3, BiNgoSpin.Read(pushes, pushes, 0), OutcomeSource.Drawn, false, false, new Xoshiro(4));
        Assert.Equal((PlayCommand.FreeSpin, new BiNgoCarry(0)), (full.Next!.Value, Carry(full)));
        var shown = BiNgoGame.ReadShown(full.Shown);
        Assert.Equal((8, 8, 8, 4), (shown.FreeSpinsWon, shown.After.Free!.Left, shown.After.Free.Total, shown.After.Moon));

        var withWild = Grid("8 A-1 J", "Q K 8", "9 J Q", "7 A-1 9", "J Q 7");
        var chain = BiNgoGame.PaidGame(Seventy, PlayCommand.NormalSpin, 3, BiNgoSpin.Read(withWild, withWild, 0), OutcomeSource.Drawn, false, false, new Xoshiro(4));
        Assert.Equal((PlayCommand.Respin, new BiNgoCarry(4)), (chain.Next!.Value, Carry(chain)));
        Assert.Null(BiNgoGame.Read(chain.State).Free);

        // The chain's last respin opens the free game.
        var last = Grid("8 7 J", "Q K 8", "9 J Q", "7 9 9", "J Q 7");
        var opened = BiNgoGame.PaidGame(Seventy, PlayCommand.Respin, 4, BiNgoSpin.Read(last, last, 1), OutcomeSource.Drawn, false, false, new Xoshiro(4));
        Assert.Equal((PlayCommand.FreeSpin, new BiNgoCarry(0)), (opened.Next!.Value, Carry(opened)));
    }

    [Fact]
    public void A_free_game_holds_its_wilds_adds_two_spins_a_reel_they_fill_and_ends_when_its_spins_are_played()
    {
        var random = new Xoshiro(5);
        for (var game = 0; game < 500; game++)
        {
            var session = new BiNgoSession(7, BiNgoPhase.FreeGame, 4, Grid("8 9 J", "Q 7 8", "9 J Q", "7 8 9", "J Q 7"),
                new BiNgoFree(8, 8, 0, Grid("8 9 J", "Q 7 8", "9 J Q", "7 8 9", "J Q 7"), 0, 0, null));
            var state = Write(session);
            var played = 0;
            while (true)
            {
                var step = Game.Advance(state, PlayCommand.FreeSpin, 0, random)!;
                var before = BiNgoGame.Read(state).Free!;
                var after = BiNgoGame.Read(step.State);
                var shown = BiNgoGame.ReadShown(step.Shown);
                played++;
                Assert.All(Enumerable.Range(0, 15).Where(cell => before.Matrix[cell].IsWild), cell => Assert.Equal(before.Matrix[cell], after.Free!.Matrix[cell]));
                if (shown.Jackpot)
                {
                    Assert.True(shown.Spin.IsFull);
                    Assert.Empty(shown.Spin.Lines);
                    Assert.Equal(0, step.Won);
                    Assert.Equal(new JackpotPop(JackpotTier.Grand, 0), step.Pop);
                }
                else
                {
                    Assert.Equal(2 * shown.FullReels.Count, shown.FreeSpinsWon);
                    Assert.Equal(before.Left - 1 + shown.FreeSpinsWon, after.Free!.Left);
                }

                if (step.Next is null)
                {
                    Assert.Equal(BiNgoPhase.Finished, after.Phase);
                    Assert.Equal(played, after.Free!.Played);
                    Assert.True(after.Free.Total >= 8 && after.Free.Total <= 8 + 10);
                    break;
                }

                state = step.State;
            }
        }
    }

    [Fact]
    public void An_order_of_a_free_game_lays_two_pushes_never_moves_the_moon_seen_and_waits_from_0_or_1()
    {
        var random = new Xoshiro(6);
        var order = new Cc30SlotLevers(new Cc30SlotOrder(BiNgoOrders.FreeGame, null), 0);
        // A spin that waits drops no Wild: no respin of it pushes the moon on to a free game the order did not make (the lane's review).
        for (var spin = 0; spin < 300; spin++)
        {
            var waits = Game.Spin(Seventy, Carries(spin % 2), order, random);
            Assert.True(waits.OrderWaits);
            Assert.Equal(OutcomeSource.Forced, waits.Source);
            Assert.Equal(2, BiNgoGame.ReadShown(waits.Shown).Spin.Pushes);
            Assert.Equal(0, BiNgoGame.ReadShown(waits.Shown).Spin.Wilds);
            Assert.Null(waits.Next);
            Assert.Equal(new BiNgoCarry((spin % 2) + 2), Carry(waits));
        }

        // From 2 it fills: the free game opens at the chain's end, and the order is done.
        for (var spin = 0; spin < 200; spin++)
        {
            var step = Game.Spin(Seventy, Carries(2), order, random);
            Assert.False(step.OrderWaits);
            while (step.Next == PlayCommand.Respin)
            {
                step = Game.Advance(step.State, PlayCommand.Respin, 0, random)!;
            }

            Assert.Equal(PlayCommand.FreeSpin, step.Next);
            Assert.Null(BiNgoGame.Read(step.State).Free!.JackpotAt);
        }
    }

    [Fact]
    public void An_order_of_the_grand_fills_the_free_games_grid_at_a_spin_among_its_first_eight()
    {
        var random = new Xoshiro(7);
        var order = new Cc30SlotLevers(new Cc30SlotOrder(BiNgoOrders.FreeGame, JackpotTier.Grand), 0);
        for (var game = 0; game < 100; game++)
        {
            var step = Game.Spin(Seventy, Carries(3), order, random);
            while (step.Next == PlayCommand.Respin)
            {
                step = Game.Advance(step.State, PlayCommand.Respin, 0, random)!;
            }

            var at = BiNgoGame.Read(step.State).Free!.JackpotAt!.Value;
            Assert.InRange(at, 1, 8);
            var spins = 0;
            while (step.Next == PlayCommand.FreeSpin && step.Pop is null)
            {
                step = Game.Advance(step.State, PlayCommand.FreeSpin, 0, random)!;
                spins++;
            }

            Assert.Equal(new JackpotPop(JackpotTier.Grand, 0), step.Pop);
            Assert.True(spins <= at);
            Assert.Null(step.Next);
        }

        Assert.False(Game.Fits(new Cc30SlotOrder(BiNgoOrders.FreeGame, JackpotTier.Major), Seventy));
        Assert.False(Game.Fits(new Cc30SlotOrder(BiNgoOrders.Respin, JackpotTier.Grand), Seventy));
        Assert.False(Game.Fits(new Cc30SlotOrder(9, null), Seventy));
    }

    [Fact]
    public void An_order_of_nothing_and_the_auto_lose_pay_nothing_drop_no_wild_and_push_no_moon_and_an_order_of_a_respin_drops_one()
    {
        var random = new Xoshiro(8);
        foreach (var levers in new[] { new Cc30SlotLevers(new Cc30SlotOrder(BiNgoOrders.Nothing, null), 0), new Cc30SlotLevers(null, PayRates.Scale) })
        {
            for (var spin = 0; spin < 500; spin++)
            {
                var step = Game.Spin(Seventy, Carries(3), levers, random);
                var shown = BiNgoGame.ReadShown(step.Shown);
                Assert.Equal((0L, 0, 0), (step.Won, shown.Spin.Wilds, shown.Spin.Pushes));
                Assert.Null(step.Next);
                Assert.Null(step.Carry);
                Assert.Equal(levers.Order is null ? OutcomeSource.AutoLose : OutcomeSource.Forced, step.Source);
            }
        }

        for (var spin = 0; spin < 500; spin++)
        {
            var step = Game.Spin(Seventy, Carries(0), new Cc30SlotLevers(new Cc30SlotOrder(BiNgoOrders.Respin, null), 0), random);
            Assert.Equal(PlayCommand.Respin, step.Next);
        }
    }

    [Fact]
    public void A_session_and_what_a_level_carries_read_back_as_written()
    {
        var random = new Xoshiro(9);
        for (var spin = 0; spin < 300; spin++)
        {
            var step = Game.Spin(Seventy, Carries(spin % 4), Cc30SlotLevers.None, random);
            while (step.Next is { } next)
            {
                Assert.Equal(step.State, Write(BiNgoGame.Read(step.State)));
                step = Game.Advance(step.State, next, 0, random)!;
            }
        }

        Assert.Equal(new BiNgoCarry(3), BiNgoGame.CarryOf(Carries(3), 7));
        Assert.Equal(BiNgoCarry.Starting, BiNgoGame.CarryOf(Cc30SlotCarries.None, 7));
        Assert.Equal([0, 0, 0, 0, 0, 0, 3, 0, 0, 0], BiNgoGame.MoonsOf(Carries(3)));
        Assert.Empty(Game.TrialCarries.BetLevels);
    }

    private static int[] Pays(BiNgoSymbol symbol) => [.. Enumerable.Range(3, 3).Select(count => BiNgoSymbols.Pays(symbol, count))];

    private static IEnumerable<BiNgoCell> Reel(IReadOnlyList<BiNgoCell> grid, int reel) => grid.Skip(reel * 3).Take(3);

    // A grid by its reels, each top to bottom: "8 K-2 8" is a reel.
    private static BiNgoCell[] Grid(params string[] reels) => [.. reels.SelectMany(reel => reel.Split(' ')).Select(BiNgoCell.Parse)];

    private static Cc30SlotCarries Carries(int moon) => new(new Dictionary<int, string> { [7] = BiNgoGame.Write(new BiNgoCarry(moon)) });

    private static BiNgoCarry Carry(Cc30SlotStep step) => BiNgoGame.CarryOf(new Cc30SlotCarries(new Dictionary<int, string> { [7] = step.Carry! }), 7);

    private static readonly System.Text.Json.JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    private static string Write(BiNgoSession session) => System.Text.Json.JsonSerializer.Serialize(session, Json);
}
