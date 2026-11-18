using Games.Slots.Cc30;
using Games.Slots.TuThanThu;

namespace Games.Slots.Tests;

/// <summary>
/// Tứ Thần Thú's rules beyond the recording (docs/THIET-KE-SLOT-CC30-CASCADE.md §3.2, §7): the family's tumble, the clusters, the
/// paytable's tiers, the order of a chain's steps as the client draws them, the orders and the soft cap.
/// </summary>
public sealed class TuThanThuRulesTests
{
    private const short G = TuThanThuSymbols.Green;
    private const short B = TuThanThuSymbols.Blue;
    private const short W = TuThanThuSymbols.Wild;
    private const short T = TuThanThuSymbols.Turtle;
    private const short X = TuThanThuSymbols.Dragon;

    private static readonly CoinBet Bet = TuThanThuGame.Ladder.Of("40")!.Value;

    [Fact]
    public void A_tumble_takes_the_cells_away_drops_what_is_left_in_order_and_fills_each_reel_from_the_top()
    {
        // Two reels of four: reel 0 loses rows 1 and 3, reel 1 nothing.
        short[] grid = [1, 2, 3, 4, 5, 6, 7, 8];
        bool[] taken = [false, true, false, true, false, false, false, false];
        var asked = new List<(int Reel, int Row)>();
        var after = Tumble.Drop(grid, 4, taken, (reel, row) =>
        {
            asked.Add((reel, row));
            return (short)(90 + row);
        });

        Assert.Equal([90, 91, 1, 3, 5, 6, 7, 8], after);
        Assert.Equal([(0, 0), (0, 1)], asked);
        Assert.Equal(2, Tumble.FreshOf(taken, 4, 0));
        Assert.Equal(0, Tumble.FreshOf(taken, 4, 1));
    }

    [Fact]
    public void A_wild_joins_every_cluster_it_touches_and_wilds_alone_pay_nothing()
    {
        // On a checkerboard of no cluster, reel 0 G G W B B and reel 1 G X T B: the Wild at 2 is in the green cluster and in the blue one.
        var grid = Checkered();
        Set(grid, (0, G), (1, G), (2, W), (3, B), (4, B), (5, G), (8, B));
        var lines = TuThanThuClusters.Read(grid);
        Assert.Equal(2, lines.Count);
        Assert.Equal([0, 1, 5, 2], lines.Single(line => line.Symbol == G).Cells);
        Assert.Equal([3, 2, 4, 8], lines.Single(line => line.Symbol == B).Cells);

        // A grid of Wilds holds no symbol's cell: no cluster, nothing to pay (TT2).
        Assert.Empty(TuThanThuClusters.Read(Fill(W)));
        Assert.Empty(TuThanThuClusters.Read(Checkered()));
    }

    [Fact]
    public void Two_regions_of_one_symbol_are_two_lines_and_fewer_than_four_cells_pay_nothing()
    {
        var grid = Checkered();
        Set(grid, (0, G), (1, G), (2, G), (3, G), (20, G), (21, G), (22, G), (23, G), (10, B), (11, B), (12, B));
        var lines = TuThanThuClusters.Read(grid);
        Assert.Equal(2, lines.Count(line => line.Symbol == G));
        Assert.DoesNotContain(lines, line => line.Symbol == B);
    }

    [Theory]
    [InlineData(TuThanThuSymbols.Phoenix, 3, 0)]
    [InlineData(TuThanThuSymbols.Phoenix, 4, 30)]
    [InlineData(TuThanThuSymbols.Phoenix, 9, 200)]
    [InlineData(TuThanThuSymbols.Phoenix, 10, 400)]
    [InlineData(TuThanThuSymbols.Phoenix, 12, 400)]
    [InlineData(TuThanThuSymbols.Phoenix, 13, 600)]
    [InlineData(TuThanThuSymbols.Phoenix, 24, 8_000)]
    [InlineData(TuThanThuSymbols.Phoenix, 25, 15_000)]
    [InlineData(TuThanThuSymbols.Green, 4, 2)]
    [InlineData(TuThanThuSymbols.Green, 25, 300)]
    [InlineData(TuThanThuSymbols.Turtle, 7, 40)]
    [InlineData(TuThanThuSymbols.Wild, 25, 0)]
    public void The_paytable_pays_a_cluster_by_its_tier(short symbol, int cells, int coins) =>
        Assert.Equal(coins, TuThanThuPaytable.CoinsOf(symbol, cells));

    /// <summary>
    /// Thousands of chains as drawn, and chains an order leads to the GRAND so that every guardian acts: every step is one the client
    /// draws as the recording does — a tumble after a grid that pays, a guardian only after one that pays nothing, in order, each once.
    /// </summary>
    [Fact]
    public void Every_chain_steps_as_the_client_draws_it()
    {
        var game = new TuThanThuGame();
        var random = new Xoshiro(411);
        var guardians = new int[5];
        var pops = 0;
        var tumbles = 0;
        for (var at = 0; at < 6_000; at++)
        {
            var levers = at % 20 == 0 ? new Cc30SlotLevers(new Cc30SlotOrder(TuThanThuOrders.Jackpot, JackpotTier.Grand), 0) : Cc30SlotLevers.None;
            var step = game.Spin(Bet, Cc30SlotCarries.None, levers, random);
            var shown = TuThanThuGame.ReadShown(step.Shown);
            Assert.Null(step.Pop);
            var popped = false;
            while (step.Next is { } next)
            {
                Assert.Equal(PlayCommand.FreeSpin, next);
                var previous = shown;
                step = game.Advance(step.State, next, 0, random)!;
                shown = TuThanThuGame.ReadShown(step.Shown);
                if (previous.Lines.Count > 0)
                {
                    tumbles++;
                    var fallen = shown.Before ?? shown.Grid;
                    var dropped = Tumble.Drop([.. previous.Grid], TuThanThuSymbols.Rows, TuThanThuGame.Taken(previous.Lines), (reel, row) => fallen[(reel * TuThanThuSymbols.Rows) + row]);
                    Assert.Equal(fallen, dropped);
                    Assert.Equal(previous.After.Ran, shown.After.Ran);
                    Assert.Equal(previous.After.Ran >= 4 ? 4 : 0, shown.Feature);
                    Assert.Equal(previous.After.Ran >= 4, shown.Before is not null);
                    if (shown.Before is { } before)
                    {
                        AssertTurned(before, shown.Grid);
                    }
                }
                else
                {
                    Assert.Equal(previous.After.Ran + 1, previous.Next);
                    Assert.Equal(previous.Next, shown.Feature);
                    Assert.Equal(shown.Feature, shown.After.Ran);
                    AssertActed(shown.Feature, [.. previous.Grid], [.. shown.Grid], shown.Before);
                    guardians[shown.Feature]++;
                }

                var waiting = TuThanThuGame.FreedBy(shown.After.Collected) - shown.After.Ran;
                Assert.Equal((shown.Lines.Count > 0 ? 1 : 0) + waiting, shown.Remaining);
                Assert.Equal(shown.Remaining == 0, step.Next is null);
                Assert.Equal(!popped && shown.After.Collected >= TuThanThuGame.JackpotAt, step.Pop is not null);
                Assert.Equal(Bet.Pay(shown.WonCoins), step.Won);
                popped |= step.Pop is not null;
                pops += step.Pop is null ? 0 : 1;
            }
        }

        // Every guardian acted, in its order, and the GRAND popped: a walk that saw none of them would prove nothing.
        Assert.All(guardians.Skip(1), count => Assert.True(count > 0));
        Assert.True(pops >= 300 * 9 / 10, $"{pops} pops");
        Assert.True(tumbles > 6_000);
    }

    [Theory]
    [InlineData(TuThanThuOrders.Turtle, 10)]
    [InlineData(TuThanThuOrders.Dragon, 30)]
    [InlineData(TuThanThuOrders.Tiger, 50)]
    [InlineData(TuThanThuOrders.Phoenix, 70)]
    [InlineData(TuThanThuOrders.Jackpot, 350)]
    public void An_order_leads_the_chain_to_its_bar(short kind, int bar)
    {
        var game = new TuThanThuGame();
        var random = new Xoshiro((ulong)kind);
        for (var at = 0; at < 50; at++)
        {
            var step = game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(kind, null), 0), random);
            Assert.Equal(OutcomeSource.Forced, step.Source);
            var pops = 0;
            while (step.Next is { } next)
            {
                step = game.Advance(step.State, next, 0, random)!;
                pops += step.Pop is null ? 0 : 1;
            }

            var end = TuThanThuGame.Read(step.State);
            Assert.True(end.Collected >= bar, $"{end.Collected} < {bar}");
            Assert.Equal(TuThanThuGame.FreedBy(end.Collected), end.Ran);
            // A session pops once at the most; an order to the GRAND's bar pops it.
            Assert.InRange(pops, bar >= TuThanThuGame.JackpotAt ? 1 : 0, 1);
        }
    }

    [Fact]
    public void Nothing_and_the_auto_lose_end_the_session_at_the_paid_spin()
    {
        var game = new TuThanThuGame();
        var random = new Xoshiro(6);
        for (var at = 0; at < 200; at++)
        {
            var ordered = game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(TuThanThuOrders.Nothing, null), 0), random);
            var lost = game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(null, PayRates.Scale), random);
            Assert.All([ordered, lost], step =>
            {
                Assert.Equal(0, step.Won);
                Assert.Null(step.Next);
                Assert.Empty(TuThanThuGame.ReadShown(step.Shown).Lines);
            });
            Assert.Equal((OutcomeSource.Forced, OutcomeSource.AutoLose), (ordered.Source, lost.Source));
        }
    }

    /// <summary>
    /// Chains led to Chu Tước run long (twenty steps and more); with a cap of 3 the same chains end a few steps past it. A tumble from the
    /// cap on is drawn to leave no cluster, but what the clusters left may cluster again as it falls — no draw stops that — so the cap is
    /// soft: it ends a chain soon, not at once.
    /// </summary>
    /// <summary>
    /// The paid spin draws a lever's grid inside its ledger transaction: odds under which that grid cannot be drawn (every cell green, every
    /// grid one cluster) give up after their tries — the grid is the draw's, the lever laid nothing, an order waits for the next paid spin.
    /// </summary>
    [Fact]
    public void A_grid_the_odds_cannot_draw_is_tried_so_often_and_the_lever_lays_nothing()
    {
        var game = new TuThanThuGame(TuThanThuOdds.Approved with { Cells = new WeightedSymbols((G, 1)), Tries = 50 });
        var random = new Xoshiro(7);
        var lost = game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(null, PayRates.Scale), random);
        var ordered = game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(TuThanThuOrders.Nothing, null), 0), random);
        Assert.All([lost, ordered], step =>
        {
            Assert.Equal(OutcomeSource.Drawn, step.Source);
            Assert.Equal(Bet.Pay(TuThanThuPaytable.CoinsOf(G, 25)), step.Won);
        });
        Assert.Equal((false, true), (lost.OrderWaits, ordered.OrderWaits));
        Assert.Null(TuThanThuGame.Read(ordered.State).Target);
    }

    [Fact]
    public void The_soft_cap_ends_a_chain_the_draws_would_carry_on()
    {
        var (uncapped, _) = Lengths(new TuThanThuGame());
        var (capped, longest) = Lengths(new TuThanThuGame(TuThanThuOdds.Approved with { StepCap = 3 }));
        Assert.True(uncapped > 15, $"{uncapped:N1} steps a chain with no cap");
        Assert.True(capped < 3 + 3, $"{capped:N1} steps a chain capped at 3");
        Assert.InRange(longest, 3, 3 + 15);

        static (double Mean, int Longest) Lengths(TuThanThuGame game)
        {
            var random = new Xoshiro(100);
            var longest = 0;
            var all = 0;
            for (var at = 0; at < 300; at++)
            {
                var step = game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(TuThanThuOrders.Phoenix, null), 0), random);
                var steps = 0;
                while (step.Next is { } next)
                {
                    step = game.Advance(step.State, next, 0, random)!;
                    steps++;
                }

                longest = Math.Max(longest, steps);
                all += steps;
            }

            return (all / 300.0, longest);
        }
    }

    [Fact]
    public void An_order_fits_only_a_bet_of_the_game_and_a_tier_it_names()
    {
        var game = new TuThanThuGame();
        Assert.True(game.Fits(new Cc30SlotOrder(TuThanThuOrders.Jackpot, JackpotTier.Grand), Bet));
        Assert.True(game.Fits(new Cc30SlotOrder(TuThanThuOrders.Turtle, null), Bet));
        Assert.False(game.Fits(new Cc30SlotOrder(TuThanThuOrders.Turtle, JackpotTier.Grand), Bet));
        Assert.False(game.Fits(new Cc30SlotOrder(7, null), Bet));
        Assert.False(game.Fits(new Cc30SlotOrder(TuThanThuOrders.Nothing, null), new CoinBet(4, 1, 1_000, 20)));

        // A later step is a free spin of no argument; a respin or a pick is none of Tứ Thần Thú's.
        var spun = game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(TuThanThuOrders.Turtle, null), 0), new Xoshiro(1));
        Assert.Null(game.Advance(spun.State, PlayCommand.Respin, 0, new Xoshiro(1)));
        Assert.Null(game.Advance(spun.State, PlayCommand.FreeSpin, 1, new Xoshiro(1)));
        Assert.NotNull(game.Advance(spun.State, PlayCommand.FreeSpin, 0, new Xoshiro(1)));
    }

    /// <summary>A guardian's grid as the client draws it from the grid before (FreeGameWriter9948.ts:48-62; SlotTableAnimalSkills9948.ts).</summary>
    private static void AssertActed(int guardian, short[] before, short[] after, IReadOnlyList<short>? turned)
    {
        switch (guardian)
        {
            case 1:
                // The gems go, what is left falls, new cells fill from the top.
                var gems = before.Select(TuThanThuSymbols.IsPlain).ToArray();
                Assert.Equal(after, Tumble.Drop(before, TuThanThuSymbols.Rows, gems, (reel, row) => after[(reel * TuThanThuSymbols.Rows) + row]));
                Assert.Null(turned);
                break;
            case 2:
                // Four Wilds on cells 6, 8, 16, 18 and nothing else changed.
                Assert.All(Enumerable.Range(0, TuThanThuSymbols.Cells), cell =>
                    Assert.Equal(TuThanThuGame.DragonCells.Contains(cell) ? TuThanThuSymbols.Wild : before[cell], after[cell]));
                Assert.Null(turned);
                break;
            case 3:
                // One special symbol on the thirteen even cells, the odd ones as they were.
                var laid = after[0];
                Assert.Contains(laid, TuThanThuSymbols.Special);
                Assert.All(Enumerable.Range(0, TuThanThuSymbols.Cells), cell =>
                    Assert.Equal(cell % 2 == 0 ? laid : before[cell], after[cell]));
                Assert.Null(turned);
                break;
            default:
                // Chu Tước's first step turns the grid as it stands: mx0 is mx.
                Assert.Equal(after, turned);
                AssertTurned(before, after);
                break;
        }
    }

    /// <summary>Chu Tước turns each gem into one special symbol, the same for every cell of that gem, and leaves every other cell (REEL:127-146).</summary>
    private static void AssertTurned(IReadOnlyList<short> before, IReadOnlyList<short> after)
    {
        var into = new Dictionary<short, short>();
        for (var cell = 0; cell < before.Count; cell++)
        {
            if (TuThanThuSymbols.IsPlain(before[cell]))
            {
                Assert.Contains(after[cell], TuThanThuSymbols.Special);
                Assert.Equal(after[cell], into.TryAdd(before[cell], after[cell]) ? after[cell] : into[before[cell]]);
            }
            else
            {
                Assert.Equal(before[cell], after[cell]);
            }
        }
    }

    private static short[] Fill(short symbol) => [.. Enumerable.Repeat(symbol, TuThanThuSymbols.Cells)];

    // A grid of no cluster at all: two symbols on a checkerboard.
    private static short[] Checkered() => [.. Enumerable.Range(0, TuThanThuSymbols.Cells).Select(cell => cell % 2 == 0 ? X : T)];

    private static void Set(short[] grid, params (int Cell, short Symbol)[] cells)
    {
        foreach (var (cell, symbol) in cells)
        {
            grid[cell] = symbol;
        }
    }
}
