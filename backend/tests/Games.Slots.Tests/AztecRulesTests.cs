using Games.Slots.Aztec;
using Games.Slots.Cc30;
using static Games.Slots.Aztec.AztecSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// The rules of Kho Báu Aztec as the eight rule pages state them
/// (assets/resources/c6-resources/c6-aztec/textures/i18n/vi/): what the board's ways are, what a win pays, what a tall box
/// turns into when it wins, how the multiplier climbs, and what four Scatters buy. The money these rules move is
/// <c>AztecRtpTests</c>'s business; here only the rules, played by a seeded generator so that nothing is flaky.
/// </summary>
public sealed class AztecRulesTests
{
    /// <summary>How many sessions the properties below are read off.</summary>
    private const int Sessions = 5_000;

    /// <summary>A cell no run can start from and no Wild stands in for, so that a built board pays exactly one thing.</summary>
    private const short Blocker = Scatter;

    /// <summary>
    /// The board's ways: the product of what each reel shows, from 5·3·3·3·3·5 = 2,025 when all four middle reels carry a box
    /// four cells high to 5·6·6·6·6·5 = 32,400 when none of them does. Both ends are the rule page's own numbers.
    /// </summary>
    [Fact]
    public void A_boards_ways_run_from_two_thousand_and_twenty_five_to_thirty_two_thousand_four_hundred()
    {
        Assert.Equal(32_400, AztecWays.Count(Built([], [])));

        var tallest = Enumerable
            .Range(AztecBoard.FirstBoxReel, AztecBoard.LastBoxReel - AztecBoard.FirstBoxReel + 1)
            .Select(reel => new AztecBox(reel, 0, AztecBoard.TallestBox, AztecBox.Silver))
            .ToArray();
        Assert.Equal(2_025, AztecWays.Count(Built([], tallest)));
        Assert.Equal([5, 3, 3, 3, 3, 5], AztecWays.PerReel(Built([], tallest)));

        var random = new Xoshiro(63_5_101);
        for (var draw = 0; draw < 20_000; draw++)
        {
            var board = AztecFill.Opening(random, draw % 2 == 0);
            var ways = AztecWays.Count(board);
            Assert.InRange(ways, 2_025, 32_400);
            Assert.Equal(AztecWays.PerReel(board).Aggregate(1, (all, one) => all * one), ways);
        }
    }

    /// <summary>
    /// A win pays <c>table × ways × multiplier</c> in coins, over the reels its run covered from the leftmost, and lights
    /// every cell of them that carries the symbol. Queen three reels deep pays 1 a way; two ways of it at ×5 is ten coins.
    /// </summary>
    [Fact]
    public void A_win_pays_the_table_times_the_ways_times_the_multiplier()
    {
        var board = Built([(0, 0, Queen), (1, 0, Queen), (1, 1, Queen), (2, 0, Queen)], []);

        var plain = Assert.Single(AztecWays.Read(board, 1));
        Assert.Equal(Queen, plain.Symbol);
        Assert.Equal(3, plain.Reels);
        Assert.Equal(2, plain.Ways);
        Assert.Equal(Pay(Queen, 3) * 2, plain.Coins);
        Assert.Equal([0, 5, 6, 10], plain.Cells);
        Assert.Empty(plain.TopCells);

        var raised = Assert.Single(AztecWays.Read(board, 5));
        Assert.Equal(Pay(Queen, 3) * 2 * 5, raised.Coins);
        Assert.Equal(10, raised.Coins);
        Assert.Equal(plain.Cells, raised.Cells);
    }

    /// <summary>
    /// A run is counted from the leftmost reel and over reels side by side: a symbol the first reel does not carry pays
    /// nothing however much of it stands further right, and a gap ends the run where it falls.
    /// </summary>
    [Fact]
    public void A_run_starts_on_the_leftmost_reel_and_stops_at_the_first_reel_that_misses()
    {
        // Queen on reels 1, 2, 3 but not on reel 0: three reels of it, and nothing paid.
        Assert.Empty(AztecWays.Read(Built([(1, 0, Queen), (2, 0, Queen), (3, 0, Queen)], []), 1));

        // Queen on reels 0, 1, 2, then a gap on 3 and more of it on 4: paid for three, not for five.
        var stopped = Assert.Single(AztecWays.Read(
            Built([(0, 0, Queen), (1, 0, Queen), (2, 0, Queen), (4, 0, Queen)], []), 1));
        Assert.Equal(3, stopped.Reels);
        Assert.DoesNotContain(20, stopped.Cells);

        // Two reels of it pay nothing at all: the shortest run is three.
        Assert.Empty(AztecWays.Read(Built([(0, 0, Queen), (1, 0, Queen)], []), 1));
        Assert.Equal(3, ShortestRun);
    }

    /// <summary>
    /// The Wild stands in for every symbol but the Scatter and pays nothing of its own
    /// (T776/C6_AZTEC_SymbolDefinitions.ts, the rule page on the Wild).
    /// </summary>
    [Fact]
    public void A_wild_stands_in_for_every_symbol_but_the_scatter_and_pays_nothing_of_its_own()
    {
        var board = Built([(0, 0, Queen), (1, 0, Wild), (2, 0, Queen)], []);

        var win = Assert.Single(AztecWays.Read(board, 1));
        Assert.Equal(Queen, win.Symbol);
        Assert.Equal(3, win.Reels);
        Assert.Contains(5, win.Cells);          // the Wild's own cell is lit with the run it carried

        Assert.NotEqual(Wild, win.Symbol);      // and it is paid as the Queen it stood for, never as a Wild of its own
        Assert.True(SubstitutedBy(Queen));
        Assert.False(SubstitutedBy(Scatter));
        Assert.False(SubstitutedBy(Wild));

        // 🔴 The Wild stands on the middle four reels only (the rule page: Wild on reels 2-5), so it never starts a run by
        // itself: every run of Kho Báu Aztec is anchored by a real symbol on reel 0. A board that could show a Wild there
        // would pay EVERY symbol of the table at once, each counted on its own as a ways game counts them.
        Assert.False(AztecOdds.OuterOpening.Holds(Wild));
        Assert.False(AztecOdds.FreeOuterOpening.Holds(Wild));
        Assert.False(AztecOdds.OuterRefill.Holds(Wild));
        Assert.False(AztecOdds.FreeOuterRefill.Holds(Wild));
        Assert.False(AztecOdds.BoxSymbols.Holds(Wild));     // a box turns INTO one, it is never drawn as one
        Assert.True(AztecOdds.MiddleOpening.Holds(Wild));
        Assert.True(AztecOdds.MiddleRefill.Holds(Wild));

        // A board of nothing but Scatters pays nothing: no run of them is a run at all.
        Assert.Empty(AztecWays.Read(Built([], []), 1));
    }

    /// <summary>
    /// A tall box counts as ONE symbol however many cells it fills — which is what takes a middle reel from six symbols to
    /// three — and the win it takes part in lights every one of its cells.
    /// </summary>
    [Fact]
    public void A_tall_box_counts_as_one_symbol_however_many_cells_it_fills()
    {
        var board = Boxed(AztecBox.Silver, Queen);

        Assert.Equal([5, 3, 6, 6, 6, 5], AztecWays.PerReel(board));
        Assert.Equal(5 * 3 * 6 * 6 * 6 * 5, AztecWays.Count(board));

        var win = Assert.Single(AztecWays.Read(board, 1));
        Assert.Equal(1, win.Ways);                      // the four cells of the box are one symbol, not four
        Assert.Equal(3, win.Reels);
        Assert.Equal([0, 5, 6, 7, 8, 10], win.Cells);   // and all four are lit
    }

    /// <summary>
    /// 🔴 A silver box that takes part in a win turns gold on a fresh symbol, a gold one turns into a Wild, and a gold one
    /// that already shows the Wild has nowhere left to climb and BURSTS. Each turn is told to the client as a transition
    /// keyed by the box's lowest cell, without which it cannot carry its block over (T778/C6_AZTEC_FullApiAdapter.ts:394-443).
    /// </summary>
    [Fact]
    public void A_silver_box_that_wins_turns_gold_and_a_gold_one_turns_wild_and_a_wild_one_bursts()
    {
        var random = new Xoshiro(63_5_102);

        var silver = Boxed(AztecBox.Silver, Queen);
        var turned = AztecFill.Next(silver, AztecWays.Read(silver, 1), free: false, random);
        var toGold = Assert.Single(turned.Transforms);
        Assert.Equal(5, toGold.Position);
        Assert.Equal(Queen, toGold.OldSymbol);
        Assert.Equal(AztecBox.Silver, toGold.OldBoxType);
        Assert.Equal(AztecBox.Gold, toGold.NewBoxType);
        Assert.True(Pays(toGold.NewSymbol), "a silver box turns onto a symbol that pays, never onto a Wild or a Scatter");
        Assert.Equal([0, 10], turned.Replaced);         // only the cells OUTSIDE the box burst
        var standing = Assert.Single(turned.Board.Boxes);
        Assert.Equal(new AztecBox(1, 0, AztecBoard.TallestBox, AztecBox.Gold), standing);
        Assert.All(Enumerable.Range(5, AztecBoard.TallestBox), at => Assert.Equal(toGold.NewSymbol, turned.Board.Main[at]));

        var gold = Boxed(AztecBox.Gold, Queen);
        var wilded = AztecFill.Next(gold, AztecWays.Read(gold, 1), free: false, random);
        var toWild = Assert.Single(wilded.Transforms);
        Assert.Equal(Queen, toWild.OldSymbol);
        Assert.Equal(Wild, toWild.NewSymbol);
        Assert.Equal(AztecBox.Gold, toWild.OldBoxType);
        Assert.Equal(AztecBox.Gold, toWild.NewBoxType);
        Assert.Equal(AztecBox.Gold, Assert.Single(wilded.Board.Boxes).BoxType);

        var already = Boxed(AztecBox.Gold, Wild);
        var burst = AztecFill.Next(already, AztecWays.Read(already, 1), free: false, random);
        Assert.Empty(burst.Transforms);
        Assert.Empty(burst.Board.Boxes);
        Assert.Equal([0, 5, 6, 7, 8, 10], burst.Replaced);
    }

    /// <summary>
    /// A box that took no part in a win is left exactly as it was: no turn, no transition, and not one of its cells burst.
    /// </summary>
    [Fact]
    public void A_box_that_won_nothing_is_left_exactly_as_it_was()
    {
        // The box shows Ten, which stands nowhere else; Queen pays over the reels around it.
        var board = Built(
            [(0, 0, Queen), (1, 4, Queen), (2, 0, Queen)],
            [new AztecBox(1, 0, AztecBoard.TallestBox, AztecBox.Silver)],
            boxSymbol: Ten);

        var win = Assert.Single(AztecWays.Read(board, 1));
        Assert.Equal(Queen, win.Symbol);
        Assert.DoesNotContain(5, win.Cells);

        var next = AztecFill.Next(board, [win], free: false, new Xoshiro(63_5_103));
        Assert.Empty(next.Transforms);
        Assert.Equal(new AztecBox(1, 0, AztecBoard.TallestBox, AztecBox.Silver), Assert.Single(next.Board.Boxes));
        Assert.Equal([0, 9, 10], next.Replaced);
        Assert.All(Enumerable.Range(5, AztecBoard.TallestBox), at => Assert.Equal(Ten, next.Board.Main[at]));
    }

    /// <summary>
    /// What is left after a burst falls to the bottom of its own stretch of the reel, the stretches being what a box splits
    /// the reel into; the holes are filled from the top. A box neither falls nor moves.
    /// </summary>
    [Fact]
    public void What_survives_falls_to_the_bottom_of_its_own_stretch_of_the_reel()
    {
        // Reel 0 pays with Queen at the bottom; Ten sits above it and must land where Queen stood.
        var board = Built([(0, 0, Queen), (0, 1, Ten), (1, 0, Queen), (2, 0, Queen)], []);
        var next = AztecFill.Next(board, AztecWays.Read(board, 1), free: false, new Xoshiro(63_5_104));
        Assert.Equal(Ten, next.Board.Main[AztecBoard.At(0, 0)]);
        Assert.Equal(Blocker, next.Board.Main[AztecBoard.At(0, 1)]);  // the Scatter that stood above it came down too

        // With a box on reel 1 the cells below it and the cells above it fall on their own, and the box stays put.
        var split = Built(
            [(0, 0, Queen), (1, 0, Queen), (1, 4, Ten), (2, 0, Queen)],
            [new AztecBox(1, 1, AztecBoard.ShortestBox, AztecBox.Silver)],
            boxSymbol: Ten);
        var fell = AztecFill.Next(split, AztecWays.Read(split, 1), free: false, new Xoshiro(63_5_105));
        Assert.Equal(new AztecBox(1, 1, AztecBoard.ShortestBox, AztecBox.Silver), Assert.Single(fell.Board.Boxes));
        Assert.Equal(Ten, fell.Board.Main[AztecBoard.At(1, 1)]);
        Assert.Equal(Ten, fell.Board.Main[AztecBoard.At(1, 2)]);
        Assert.Equal(Ten, fell.Board.Main[AztecBoard.At(1, 4)]);  // above the box: nothing burst there, nothing moved
    }

    /// <summary>
    /// 🔴 A Scatter never comes out of a cascade's filling and never stands in the top row: the free round is bought by the
    /// Scatters of a spin's OPENING board, and one that appeared later would stand on a board the player can count and buy
    /// nothing.
    /// </summary>
    [Fact]
    public void A_scatter_never_comes_out_of_a_cascades_filling_nor_stands_in_the_top_row()
    {
        Assert.False(AztecOdds.MiddleRefill.Holds(Scatter));
        Assert.False(AztecOdds.OuterRefill.Holds(Scatter));
        Assert.False(AztecOdds.FreeOuterRefill.Holds(Scatter));
        Assert.False(AztecOdds.TopOpening.Holds(Scatter));
        Assert.False(AztecOdds.BoxSymbols.Holds(Scatter));
        Assert.True(AztecOdds.OuterOpening.Holds(Scatter));
        Assert.True(AztecOdds.MiddleOpening.Holds(Scatter));

        var seen = 0;
        foreach (var steps in Rounds(new Xoshiro(63_5_106), AztecGame.BuyExtraLevel, Sessions))
        {
            foreach (var step in steps)
            {
                Assert.DoesNotContain(Scatter, step.Stage.Top);
                seen++;
            }

            // Within one spin's cascade no Scatter is ever added: what fills a hole never carries one.
            for (var at = 1; at < steps.Count; at++)
            {
                if (Cascading(steps[at]))
                {
                    Assert.True(
                        Scatters(steps[at]) <= Scatters(steps[at - 1]),
                        "a cascade of Kho Báu Aztec put a Scatter on the board");
                }
            }
        }

        Assert.True(seen > 50_000, $"only {seen} steps were read: the property looked at too little to mean anything");
    }

    /// <summary>
    /// Four Scatters on a spin's opening board buy ten free spins and each Scatter over the fourth buys two more; a cascade
    /// buys none, and a free spin's own board retriggers on the same count.
    /// </summary>
    [Fact]
    public void Four_scatters_buy_ten_free_spins_and_each_over_the_fourth_buys_two_more()
    {
        Assert.Equal(4, AztecOdds.ScattersForFree);
        Assert.Equal(10, AztecOdds.FreeSpins);
        Assert.Equal(2, AztecOdds.ExtraSpinsPerScatter);

        var counts = new Dictionary<int, int>();
        var retriggers = 0;
        foreach (var steps in Rounds(new Xoshiro(63_5_107), AztecGame.BuyExtraLevel, Sessions))
        {
            var total = 0;
            foreach (var step in steps)
            {
                if (Cascading(step))
                {
                    Assert.Equal(0, step.Stage.Scatters);
                    Assert.Equal(0, step.Stage.Awarded);
                    continue;
                }

                var scatters = step.Stage.Scatters;
                var wanted = scatters >= AztecOdds.ScattersForFree
                    ? AztecOdds.FreeSpins + ((scatters - AztecOdds.ScattersForFree) * AztecOdds.ExtraSpinsPerScatter)
                    : 0;
                Assert.Equal(wanted, step.Stage.Awarded);
                Assert.Equal(Math.Max(0, scatters - AztecOdds.ScattersForFree) * AztecOdds.ExtraSpinsPerScatter, step.Stage.ExtraFromScatter);
                counts[scatters] = counts.GetValueOrDefault(scatters) + 1;
                if (step.Stage.Awarded > 0)
                {
                    total += step.Stage.Awarded;
                    if (step.Stage.SpinType == AztecSpinTypes.FreeSpin)
                    {
                        retriggers++;
                    }
                }

                Assert.Equal(total, step.After.FreeTotal);
            }
        }

        // 🔴 The property has to have SEEN the counts it claims to check: a run that never drew a fifth Scatter proves
        // nothing about what a fifth Scatter buys (CLAUDE.md §4).
        Assert.True(counts.GetValueOrDefault(4) > 1_000, $"four Scatters came up {counts.GetValueOrDefault(4)} times");
        Assert.True(counts.GetValueOrDefault(5) > 10, $"five Scatters came up {counts.GetValueOrDefault(5)} times");
        Assert.True(retriggers > 10, $"the round retriggered {retriggers} times");
    }

    /// <summary>
    /// The multiplier: a paid spin starts at ×1 and climbs by one a win, a free round starts at ×2 and climbs by two — and
    /// 🔴 the round KEEPS what it climbs to, spin after spin, where a paid spin drops back to ×1.
    /// </summary>
    [Fact]
    public void The_multiplier_climbs_by_one_a_win_in_a_paid_spin_and_by_two_in_the_free_round_which_keeps_it()
    {
        Assert.Equal(1, AztecOdds.BaseMultiplier);
        Assert.Equal(1, AztecOdds.BaseMultiplierStep);
        Assert.Equal(2, AztecOdds.FreeMultiplier);
        Assert.Equal(2, AztecOdds.FreeMultiplierStep);

        var kept = 0;
        var climbed = 0;
        foreach (var steps in Rounds(new Xoshiro(63_5_108), AztecGame.BuyExtraLevel, Sessions)
            .Concat(Rounds(new Xoshiro(63_5_109), AztecGame.PlainExtraLevel, Sessions)))
        {
            Assert.Equal(AztecOdds.BaseMultiplier, steps[0].Stage.Multiplier);
            for (var at = 0; at < steps.Count; at++)
            {
                var step = steps[at];
                var climb = step.Stage.WonCoins > 0
                    ? step.After.Free ? AztecOdds.FreeMultiplierStep : AztecOdds.BaseMultiplierStep
                    : 0;
                Assert.Equal(
                    Math.Min(step.Stage.Multiplier + climb, AztecOdds.MostMultiplier),
                    step.After.Multiplier);
                if (at == 0)
                {
                    continue;
                }

                var before = steps[at - 1];
                if (step.Stage.SpinType == AztecSpinTypes.FreeSpin && !before.After.Free)
                {
                    Assert.Equal(AztecOdds.FreeMultiplier, step.Stage.Multiplier);   // the round opens at two
                }
                else
                {
                    Assert.Equal(before.After.Multiplier, step.Stage.Multiplier);    // and never drops inside it
                    if (step.Stage.SpinType == AztecSpinTypes.FreeSpin && step.Stage.Multiplier > AztecOdds.FreeMultiplier)
                    {
                        kept++;
                    }
                }

                if (step.Stage.Multiplier > AztecOdds.FreeMultiplier)
                {
                    climbed++;
                }
            }
        }

        Assert.True(kept > 100, $"only {kept} free spins opened above ×2: the round's multiplier was never seen to be kept");
        Assert.True(climbed > 100, $"the multiplier climbed past ×2 only {climbed} times");
    }

    /// <summary>
    /// 🔴 A bought spin opens the round it was paid for whatever else happens to it, the auto-lose included (the lesson of
    /// 633): the Scatters are laid on its board, every spin of the round is played, and not one of them pays.
    /// </summary>
    [Fact]
    public void A_bought_spin_opens_the_round_even_when_the_auto_lose_catches_it()
    {
        var game = new AztecGame();
        var bet = Bet(AztecGame.BuyExtraLevel);
        var steps = Play(game, bet, new Cc30SlotLevers(null, AztecOdds.Scale), new Xoshiro(63_5_110), out var won);

        Assert.True(steps[0].After.Starved);
        Assert.True(steps[0].Stage.Scatters >= AztecOdds.ScattersForFree);
        Assert.Equal(AztecOdds.FreeSpins, steps[0].Stage.Awarded);
        Assert.Equal(0L, won);
        Assert.All(steps, step => Assert.Equal(0L, step.Stage.WonCoins));
        Assert.Equal(AztecOdds.FreeSpins, steps.Count(step => step.Stage.SpinType == AztecSpinTypes.FreeSpin));
        Assert.Equal(AztecOdds.FreeSpins, steps[^1].After.FreeTotal);
        Assert.Equal(0, steps[^1].After.FreeLeft);
        Assert.Equal(AztecPhase.Finished, steps[^1].After.Phase);

        // A bought spin that nothing catches pays its round out as drawn, and still opens it.
        var drawn = Play(game, bet, Cc30SlotLevers.None, new Xoshiro(63_5_111), out _);
        Assert.False(drawn[0].After.Starved);
        Assert.Equal(AztecOdds.FreeSpins, drawn[0].Stage.Awarded);
    }

    /// <summary>
    /// A bought spin costs fifty times the plain bet, which is the price the client's own popup charges
    /// (T785/C6_AZTEC_PopupFeatureBuy.ts:43,:56), and the ladder is the lead's ten steps with ten thousand the default.
    /// </summary>
    [Fact]
    public void A_bought_spin_costs_fifty_times_the_plain_bet()
    {
        Assert.Equal(50, AztecGame.BuyPrice);
        Assert.Equal(20, AztecGame.CoinsASpin);
        Assert.Equal(
            new[] { 1_000L, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000 },
            Levels().Select(level => Bet(AztecGame.PlainExtraLevel, level).TotalBet).ToArray());
        Assert.Equal(10_000L, Bet(AztecGame.PlainExtraLevel).TotalBet);
        Assert.All(
            Levels(),
            level => Assert.Equal(
                AztecGame.BuyPrice * Bet(AztecGame.PlainExtraLevel, level).TotalBet,
                Bet(AztecGame.BuyExtraLevel, level).TotalBet));
    }

    /// <summary>
    /// No order fits a bought bet — a round that was paid for is not an operator's to arrange — and one laid on it anyway is
    /// refused rather than quietly dropped (CLAUDE.md §3.2 rule 16).
    /// </summary>
    [Fact]
    public void No_order_fits_a_bought_bet_and_one_laid_on_it_is_refused()
    {
        var game = new AztecGame();
        var bought = Bet(AztecGame.BuyExtraLevel);
        var plain = Bet(AztecGame.PlainExtraLevel);
        Assert.NotEmpty(game.Orders);
        Assert.All(game.Orders, order =>
        {
            Assert.Null(order.Tier);
            Assert.True(game.Fits(order, plain));
            Assert.False(game.Fits(order, bought));
        });

        Assert.Throws<InvalidOperationException>(() => game.Spin(
            bought, Cc30SlotCarries.None, new Cc30SlotLevers(game.Orders[0], 0), new Xoshiro(63_5_112)));
    }

    /// <summary>An order to open the free round opens it on the next paid spin; an order to pay nothing pays nothing and opens none.</summary>
    [Fact]
    public void An_operators_orders_open_the_round_and_hold_a_spin_to_nothing()
    {
        var game = new AztecGame();
        var bet = Bet(AztecGame.PlainExtraLevel);

        var opened = Play(game, bet, new Cc30SlotLevers(new Cc30SlotOrder(AztecOrders.FreeGame, null), 0), new Xoshiro(63_5_113), out _);
        Assert.True(opened[0].Stage.Scatters >= AztecOdds.ScattersForFree);
        Assert.Equal(AztecOdds.FreeSpins, opened[0].Stage.Awarded);
        // The ordered board is drawn, not held down, so it may pay, cascade and retrigger: ten spins at the least.
        Assert.True(
            opened.Count(step => step.Stage.SpinType == AztecSpinTypes.FreeSpin) >= AztecOdds.FreeSpins,
            "an ordered free round of Kho Báu Aztec ran fewer than ten spins");

        var nothing = Play(game, bet, new Cc30SlotLevers(new Cc30SlotOrder(AztecOrders.Nothing, null), 0), new Xoshiro(63_5_114), out var won);
        var only = Assert.Single(nothing);
        Assert.Equal(0L, won);
        Assert.Equal(0L, only.Stage.WonCoins);
        Assert.Equal(0, only.Stage.Awarded);
        Assert.True(only.Stage.Scatters < AztecOdds.ScattersForFree);
        Assert.Equal(AztecPhase.Finished, only.After.Phase);
    }

    /// <summary>
    /// 🔴 A box never moves while a cascade runs: it may turn, and a Wild one may burst, but the reel, the height and the row
    /// it stands on are the ones the client last drew. One that moved would leave the client unable to match its block and
    /// printing "[C6_AZTEC] Skip …" (T778/C6_AZTEC_FullApiAdapter.ts:337-392).
    /// </summary>
    [Fact]
    public void A_box_never_moves_while_a_cascade_runs()
    {
        var seen = 0;
        foreach (var steps in Rounds(new Xoshiro(63_5_115), AztecGame.BuyExtraLevel, Sessions))
        {
            for (var at = 1; at < steps.Count; at++)
            {
                if (!Cascading(steps[at]))
                {
                    continue;
                }

                var standing = steps[at - 1].Stage.Boxes.Select(Place).ToHashSet();
                Assert.All(steps[at].Stage.Boxes, box => Assert.Contains(Place(box), standing));
                seen += steps[at].Stage.Boxes.Count;
            }

            Assert.All(steps, step => Assert.All(step.Stage.Boxes, box =>
            {
                Assert.InRange(box.Reel, AztecBoard.FirstBoxReel, AztecBoard.LastBoxReel);
                Assert.InRange(box.Height, AztecBoard.ShortestBox, AztecBoard.TallestBox);
                Assert.InRange(box.Bottom, 0, AztecBoard.Rows - box.Height);
                Assert.Contains(box.BoxType, new[] { AztecBox.Silver, AztecBox.Gold });
            }));
        }

        Assert.True(seen > 5_000, $"only {seen} boxes stood through a cascade: the property looked at too little");
    }

    /// <summary>
    /// What the client is told of a step adds up: the ways are the product of the ways a reel, the coins are the wins' own
    /// coins, and the session's running total is what the steps paid.
    /// </summary>
    [Fact]
    public void What_a_step_shows_adds_up_to_what_it_paid()
    {
        foreach (var steps in Rounds(new Xoshiro(63_5_116), AztecGame.BuyExtraLevel, Sessions / 5))
        {
            var session = 0L;
            foreach (var step in steps)
            {
                Assert.Equal(step.Stage.WaysPerReel.Aggregate(1, (all, one) => all * one), step.Stage.Ways);
                Assert.Equal(AztecBoard.Reels, step.Stage.WaysPerReel.Count);
                Assert.Equal(step.Stage.Wins.Sum(win => win.Coins), step.Stage.WonCoins);
                Assert.Equal(step.Stage.Wins.Count > 0, step.Stage.WonCoins > 0);
                session += step.Stage.WonCoins;
                Assert.Equal(session, step.After.WonCoins);
                Assert.All(step.Stage.Wins, win =>
                {
                    Assert.NotEqual(Wild, win.Symbol);
                    Assert.NotEqual(Scatter, win.Symbol);
                    Assert.InRange(win.Reels, ShortestRun, LongestRun);
                });
            }

            Assert.InRange(session, 0, AztecOdds.MostSessionCoins);
        }
    }

    /// <summary>
    /// The grid an operator's page is given (<see cref="ICc30Slot.ReadGrid"/>): six reels of SIX rows, row 0 the top row — which
    /// only the middle four reels have, the outer two carrying <see cref="Cc30SlotGrid.NoCell"/> there — every cell of a tall box
    /// marked, and the cells of a GOLD box marked a second time, which is how the page frames the two apart.
    /// </summary>
    [Fact]
    public void The_grid_an_operators_page_draws_marks_every_box_and_gilds_the_gold_ones()
    {
        var game = new AztecGame();
        var bet = Bet(AztecGame.BuyExtraLevel);
        var random = new Xoshiro(63_5_117);
        var silvers = 0;
        var golds = 0;
        for (var session = 0; session < 200 && (silvers == 0 || golds == 0); session++)
        {
            var step = game.Spin(bet, Cc30SlotCarries.None, Cc30SlotLevers.None, random);
            while (true)
            {
                var stage = AztecGame.ReadShown(step.Shown).Stage;
                var grid = game.ReadGrid(step.Shown)!;
                Assert.Equal((AztecBoard.Reels, AztecBoard.Rows + 1), (grid.Reels, grid.Rows));

                // The top row is the middle four reels' alone.
                for (var reel = 0; reel < AztecBoard.Reels; reel++)
                {
                    var top = grid.Cells[reel * grid.Rows];
                    Assert.Equal(AztecBoard.HasTop(reel), top != Cc30SlotGrid.NoCell);
                }

                var marked = stage.Boxes.Sum(box => box.Height);
                var gilded = stage.Boxes.Where(box => box.BoxType == AztecBox.Gold).Sum(box => box.Height);
                Assert.Equal(marked, grid.Marks.Count);
                Assert.Equal(gilded, (grid.Gilt ?? []).Count);
                Assert.All(grid.Gilt ?? [], cell => Assert.Contains(cell, grid.Marks));

                // Every marked cell carries the symbol of the box it belongs to, which is what makes the frame read as a block.
                foreach (var box in stage.Boxes)
                {
                    var symbol = stage.Main[AztecBoard.At(box.Reel, box.Bottom)];
                    for (var row = box.Bottom; row < box.Bottom + box.Height; row++)
                    {
                        var at = (box.Reel * grid.Rows) + 1 + (AztecBoard.Rows - 1 - row);
                        Assert.Contains(at, grid.Marks);
                        Assert.Equal(symbol, grid.Cells[at]);
                        Assert.Equal(box.BoxType == AztecBox.Gold, (grid.Gilt ?? []).Contains(at));
                    }
                }

                silvers += stage.Boxes.Count(box => box.BoxType == AztecBox.Silver);
                golds += stage.Boxes.Count(box => box.BoxType == AztecBox.Gold);
                if (step.Next is not { } next)
                {
                    break;
                }

                step = game.Advance(step.State, next, 0, random)!;
            }
        }

        // Both kinds were actually seen, or the test above has only been reading empty boards.
        Assert.True(silvers > 0 && golds > 0, $"Boxes seen: {silvers} silver, {golds} gold.");
    }

    // ----- the plumbing these properties are read through -------------------------------------------------------------

    /// <summary>Every bet level of the ladder, one-based as the ladder counts them.</summary>
    private static IEnumerable<int> Levels() => Enumerable.Range(1, AztecGame.Ladder.Coins.Count);

    private static CoinBet Bet(int extraLevel, int betLevel = AztecGame.DefaultBetLevel) =>
        AztecGame.Ladder.At(betLevel, extraLevel) ?? throw new InvalidOperationException("No such bet of Kho Báu Aztec.");

    /// <summary>Where a box stands, which is what a cascade may never change.</summary>
    private static (int Reel, int Bottom, int Height) Place(AztecBox box) => (box.Reel, box.Bottom, box.Height);

    /// <summary>Whether this step is a step of a cascade rather than a spin's own opening board.</summary>
    private static bool Cascading(AztecShown step) =>
        step.Stage.SpinType is AztecSpinTypes.NormalCascade or AztecSpinTypes.FreeCascade;

    private static int Scatters(AztecShown step) =>
        new AztecBoard(step.Stage.Main, step.Stage.Top, step.Stage.Boxes).Scatters();

    /// <summary>Plays whole sessions one after another, each as the store would drive it.</summary>
    private static IEnumerable<List<AztecShown>> Rounds(IRandomSource random, int extraLevel, int sessions)
    {
        var game = new AztecGame();
        var bet = Bet(extraLevel);
        for (var session = 0; session < sessions; session++)
        {
            yield return Play(game, bet, Cc30SlotLevers.None, random, out _);
        }
    }

    /// <summary>One whole session: the paid spin and every step it leads to, with what the house paid into the wallet.</summary>
    private static List<AztecShown> Play(
        AztecGame game, CoinBet bet, Cc30SlotLevers levers, IRandomSource random, out long won)
    {
        var steps = new List<AztecShown>();
        var step = game.Spin(bet, Cc30SlotCarries.None, levers, random);
        won = 0;
        while (true)
        {
            won += step.Won;
            steps.Add(AztecGame.ReadShown(step.Shown));
            if (step.Next is not { } next)
            {
                return steps;
            }

            step = game.Advance(step.State, next, 0, random)
                ?? throw new InvalidOperationException($"A session of Kho Báu Aztec that would not go on from {next}.");
        }
    }

    /// <summary>
    /// A board of nothing but Scatters — which no run starts from and no Wild stands in for — with the given cells and boxes
    /// laid on it, so that a built board pays exactly one thing and the test can say what.
    /// </summary>
    private static AztecBoard Built(
        IReadOnlyList<(int Reel, int Row, short Symbol)> cells, IReadOnlyList<AztecBox> boxes, short boxSymbol = Queen)
    {
        var main = new short[AztecBoard.Reels * AztecBoard.Rows];
        Array.Fill(main, Blocker);
        var top = new short[AztecBoard.TopCells];
        Array.Fill(top, Blocker);
        foreach (var box in boxes)
        {
            for (var row = box.Bottom; row < box.Bottom + box.Height; row++)
            {
                main[AztecBoard.At(box.Reel, row)] = boxSymbol;
            }
        }

        foreach (var (reel, row, symbol) in cells)
        {
            main[AztecBoard.At(reel, row)] = symbol;
        }

        return new AztecBoard(main, top, boxes);
    }

    /// <summary>
    /// A board whose reel 1 carries one box four cells high, showing <paramref name="symbol"/>, inside a run of Queen over
    /// the reels around it: the shape every test of a box's turn stands on.
    /// </summary>
    private static AztecBoard Boxed(short boxType, short symbol) => Built(
        [(0, 0, Queen), (2, 0, Queen)],
        [new AztecBox(1, 0, AztecBoard.TallestBox, boxType)],
        boxSymbol: symbol);
}
