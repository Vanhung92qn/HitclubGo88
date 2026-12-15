using Games.Slots.HaiTac;
using Games.Slots.ThanTai.Classic;
using static Games.Slots.HaiTac.HaiTacMachine;

namespace Games.Slots.Tests;

/// <summary>
/// Hải Tặc's rules as approved (docs/THIET-KE-SLOT-LON.md §18, HT1–HT12): the paid table of haitac_bangthuong_1_1.png read on a line from its first
/// reel, the Jackpot, A, K, Q from two; the 25 lines of the line picker, line 1 the middle row; the Wild of reels 2, 3, 4 covering its reel whole
/// and standing for A to 8 but never the Jackpot; five Jackpots popping once a spin; Free and Bonus symbols counted on the covered grid; the chain of
/// free spins with its own set and table, its Wilds sticking to the end, doubled for five Free symbols; X2 of three picks.
/// </summary>
public sealed class HaiTacMachineTests
{
    private const long Stake = 1_000;

    private static readonly HaiTacMachine Machine = new();
    private static readonly int[] EveryLine = [.. Enumerable.Range(0, LineCount)];
    private static readonly int[] MiddleLine = [0];

    /// <summary>A paid grid whose middle row is <paramref name="middle"/>; the rows above and below hold Nines and Tens, never a Wild, Free or Bonus.</summary>
    private static short[] Grid(params short[] middle)
    {
        short[] filler = [Nine, Ten, Nine, Ten, Nine];
        return [.. filler, .. middle, .. filler];
    }

    /// <summary>A free spin's grid whose middle row is <paramref name="middle"/>; the rows above and below hold coins and pouches.</summary>
    private static short[] FreeGrid(params short[] middle)
    {
        short[] filler = [Coin, Pouch, Coin, Pouch, Coin];
        return [.. filler, .. middle, .. filler];
    }

    /// <summary>The reel turned whole into the Wild, as the cover leaves it.</summary>
    private static short[] Covered(short[] grid, params int[] reels)
    {
        foreach (var reel in reels)
        {
            for (var row = 0; row < LineGrid.Rows; row++)
            {
                grid[row * 5 + reel] = Wild;
            }
        }

        return grid;
    }

    /// <summary>The draws that lay this grid cell by cell, in the order <see cref="LineGrid.Draw"/> takes them (row by row, as <c>sbs</c> runs).</summary>
    private static Scripted Laying(IReadOnlyList<WeightedSymbols> reels, short[] grid) =>
        new([.. grid.Select((symbol, at) => IndexOf(reels[at % 5], symbol))]);

    private static int IndexOf(WeightedSymbols table, short symbol)
    {
        var index = 0;
        foreach (var (each, weight) in table.Weights)
        {
            if (each == symbol)
            {
                return index;
            }

            index += weight;
        }

        throw new ArgumentException($"The reel holds no {symbol}.", nameof(symbol));
    }

    [Theory]
    [InlineData(Jackpot, 2, 5)]
    [InlineData(Jackpot, 3, 50)]
    [InlineData(Jackpot, 4, 200)]
    [InlineData(Ace, 2, 2)]
    [InlineData(Ace, 3, 15)]
    [InlineData(Ace, 4, 100)]
    [InlineData(Ace, 5, 200)]
    [InlineData(King, 2, 2)]
    [InlineData(King, 3, 10)]
    [InlineData(King, 4, 55)]
    [InlineData(King, 5, 150)]
    [InlineData(Queen, 2, 2)]
    [InlineData(Queen, 3, 10)]
    [InlineData(Queen, 4, 40)]
    [InlineData(Queen, 5, 100)]
    [InlineData(Jack, 2, 0)]
    [InlineData(Jack, 3, 5)]
    [InlineData(Jack, 4, 30)]
    [InlineData(Jack, 5, 70)]
    [InlineData(Ten, 2, 0)]
    [InlineData(Ten, 3, 5)]
    [InlineData(Ten, 4, 20)]
    [InlineData(Ten, 5, 55)]
    [InlineData(Nine, 3, 3)]
    [InlineData(Nine, 4, 15)]
    [InlineData(Nine, 5, 40)]
    [InlineData(Eight, 2, 0)]
    [InlineData(Eight, 3, 2)]
    [InlineData(Eight, 4, 10)]
    [InlineData(Eight, 5, 30)]
    public void Each_symbol_pays_its_table_on_line_one_the_middle_row_from_the_first_reel(short symbol, int run, int multiple)
    {
        var other = symbol == Eight ? Nine : Eight;
        short[] middle = [.. Enumerable.Repeat(symbol, run), .. Enumerable.Repeat(other, 5 - run)];

        var outcome = Machine.Evaluate(Grid(middle), Stake, MiddleLine);

        List<LineWin> expected = multiple == 0 ? [] : [new LineWin(0, multiple * Stake, false)];
        Assert.Equal(expected, outcome.Lines);
        Assert.Equal(multiple * Stake, outcome.Won);
        Assert.False(outcome.Jackpot);

        // A run that does not start on reel 1 pays nothing.
        Assert.Equal(0, Machine.Evaluate(Grid([other, .. middle.Take(4)]), Stake, MiddleLine).Won);
    }

    [Fact]
    public void The_lines_are_the_line_pickers_line_one_the_middle_row_and_twenty_two_the_m()
    {
        Assert.Equal(LineCount, Machine.Lines.Count);
        Assert.Equal([1, 1, 1, 1, 1], Machine.Lines[0]);
        Assert.Equal([2, 2, 2, 2, 2], Machine.Lines[1]);
        Assert.Equal([0, 0, 0, 0, 0], Machine.Lines[2]);
        Assert.Equal([1, 2, 0, 2, 1], Machine.Lines[21]);
        Assert.Equal([1, 0, 2, 0, 1], Machine.Lines[22]);

        // Thần Tài's table but for two pairs the line picker numbers the other way round (docs/HOP-DONG-SLOT-LON.md §12.4).
        var thanTai = new ThanTaiClassicMachine().Lines;
        for (var lid = 0; lid < LineCount; lid++)
        {
            var same = lid switch { 3 => 4, 4 => 3, 9 => 10, 10 => 9, _ => lid };
            Assert.Equal(thanTai[same], Machine.Lines[lid]);
        }

        Assert.Equal(LineCount, Machine.Lines.Select(line => string.Join(',', line)).Distinct().Count());
    }

    [Fact]
    public void A_wild_reel_stands_for_a_to_eight_on_every_line_through_it_never_for_the_jackpot()
    {
        // The Wild covers reel 2: Ace runs four on the middle row.
        Assert.Equal(100 * Stake, Machine.Evaluate(Covered(Grid(Ace, Eight, Ace, Ace, Nine), 1), Stake, MiddleLine).Won);

        // Reels 2 and 3 covered, reel 1 all Nines, reel 4 all Tens: every one of the 25 lines runs Nine · Wild · Wild, three Nines.
        var nines = Covered(Grid(Nine, Eight, Eight, Ten, Ten), 1, 2);
        var outcome = Machine.Evaluate(nines, Stake, EveryLine);
        Assert.Equal(EveryLine.Select(lid => new LineWin(lid, 3 * Stake, false)), outcome.Lines);
        Assert.Equal(LineCount * 3 * Stake, outcome.Won);

        // The Wild never stands for the Jackpot: Jackpot · Wild · Jackpot · Jackpot · Jackpot is a run of one, and no pop.
        var jackpots = Machine.Evaluate(Covered(Grid(Jackpot, Ten, Jackpot, Jackpot, Jackpot), 1), Stake, MiddleLine);
        Assert.Equal(0, jackpots.Won);
        Assert.False(jackpots.Jackpot);

        // Nor for the Free and Bonus symbols, which pay nothing on a line.
        Assert.Equal(0, Machine.Evaluate(Covered(Grid(Free, Ten, Free, Free, Free), 1), Stake, MiddleLine).Won);
        Assert.Equal(0, Machine.Evaluate(Covered(Grid(Flask, Ten, Flask, Flask, Flask), 1), Stake, MiddleLine).Won);
    }

    [Fact]
    public void A_drawn_wild_covers_its_reel_whole_and_hides_what_lay_under_it()
    {
        // Laid as drawn: a Wild on the top row of reel 2 above a Free and a Bonus, a Wild in the middle of reel 4; four Free elsewhere.
        short[] raw =
        [
            Free, Free, Ten, Nine, Free,
            Free, Flask, Ten, Wild, Nine,
            Ten, Wild, Free, Nine, Ten,
        ];
        Assert.False(Machine.Accepts(raw));

        var drawn = Machine.Draw(Laying(Reels, raw));

        Assert.True(Machine.Accepts(drawn));
        Assert.Equal(Covered([.. raw], 1, 3), drawn);

        // Five Free were laid; one lay under the Wild of reel 2: four count, a chain of 8 at ×1, and the Bonus under it is gone.
        var outcome = Machine.Evaluate(drawn, Stake, EveryLine);
        Assert.Equal(ChainSpins, outcome.FreeSpins);
        Assert.Equal(1, outcome.FreeSpinMultiplier);
        Assert.Equal(0, LineGrid.Count(drawn, Flask));
    }

    [Fact]
    public void Five_jackpots_pop_once_a_spin_and_a_second_line_of_them_pays_as_four()
    {
        // The middle row and the top row both all Jackpots: line 1 (lid 0) pops, line 2 (lid 1) pays as four.
        short[] grid = [.. Enumerable.Repeat(Nine, 5), .. Enumerable.Repeat(Jackpot, 5), .. Enumerable.Repeat(Jackpot, 5)];
        var outcome = Machine.Evaluate(grid, Stake, [1, 0]);

        Assert.True(outcome.Jackpot);
        Assert.Equal([new LineWin(0, 0, true), new LineWin(1, 200 * Stake, false)], outcome.Lines);
        Assert.Equal(200 * Stake, outcome.Won);
    }

    [Theory]
    [InlineData(2, 0, 1)]
    [InlineData(3, 0, 1)]
    [InlineData(4, ChainSpins, 1)]
    [InlineData(5, ChainSpins, 2)]
    [InlineData(6, ChainSpins, 2)]
    public void Four_free_symbols_award_a_chain_of_eight_five_double_it_three_award_nothing(int frees, int spins, int multiplier)
    {
        Assert.Equal(spins, FreeSpinsFor(frees));
        var grid = Grid(Ten, Eight, Nine, Eight, Ten);
        int[] cells = [0, 2, 4, 10, 12, 14];
        foreach (var cell in cells.Take(frees))
        {
            grid[cell] = Free;
        }

        var outcome = Machine.Evaluate(grid, Stake, EveryLine);
        Assert.Equal(spins, outcome.FreeSpins);
        Assert.Equal(multiplier, outcome.FreeSpinMultiplier);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(3, 3)]
    [InlineData(4, 4)]
    [InlineData(6, 6)]
    public void Three_bonus_symbols_anywhere_open_the_treasure_hunt(int flasks, int opens)
    {
        var grid = Grid(Ten, Eight, Nine, Eight, Ten);
        int[] cells = [0, 2, 4, 10, 12, 14];
        foreach (var cell in cells.Take(flasks))
        {
            grid[cell] = Flask;
        }

        Assert.Equal(opens, Machine.Evaluate(grid, Stake, EveryLine).BonusSymbols);
        Assert.Equal([1, 2, 3], TreasureHunt.MultipliersFor(3));
        Assert.Equal([2, 3, 4], TreasureHunt.MultipliersFor(4));
        Assert.Equal([3, 4, 5], TreasureHunt.MultipliersFor(5));
        Assert.Equal([3, 4, 5], TreasureHunt.MultipliersFor(7));
    }

    [Fact]
    public void The_treasure_hunt_ends_on_its_skull_within_twelve_chests_and_pays_the_clients_sum()
    {
        var random = new SeededRandom(217);
        for (var i = 0; i < 5_000; i++)
        {
            var round = TreasureHunt.Draw(random, 3 + (i % 4));
            Assert.Equal(Skull, round.Items[^1]);
            Assert.DoesNotContain(Skull, round.Items.Take(round.Items.Count - 1));
            Assert.InRange(round.Items.Count, 3, 12);
            Assert.InRange(round.Multiplier, 1, 5);
        }

        // m = rate × total bet × Σ b2 (BigCityBonusView.ts:176-178): 2 × (1,000 × 25) × (1 + 5).
        Assert.Equal(300_000, Machine.Bonus.Pays(new PickBonusRound(2, [1, 4, Skull]), Stake, LineCount));
        Assert.Equal(0, TreasureHunt.PrizeOf(Skull));
    }

    [Fact]
    public void A_bet_is_a_room_stake_on_any_lines_named_once()
    {
        Assert.Equal([1_000L, 10_000L, 100_000L], Machine.Stakes);
        Assert.Equal(25_000, Machine.TotalBet(1_000, EveryLine));
        Assert.Equal(100_000, Machine.TotalBet(100_000, [7]));
        Assert.Equal(30_000, Machine.TotalBet(10_000, [0, 12, 24]));
        Assert.Null(Machine.TotalBet(1_000, []));
        Assert.Null(Machine.TotalBet(1_000, [3, 3]));
        Assert.Null(Machine.TotalBet(1_000, [25]));
        Assert.Null(Machine.TotalBet(100, EveryLine));
    }

    [Fact]
    public void A_paid_grid_is_covered_and_holds_no_wild_on_reels_one_and_five()
    {
        var random = new SeededRandom(2017);
        for (var i = 0; i < 20_000; i++)
        {
            Assert.True(Machine.Accepts(Machine.Draw(random)));
        }

        var halfWild = Grid(Ten, Eight, Nine, Eight, Ten);
        halfWild[6] = Wild;
        Assert.False(Machine.Accepts(halfWild));
        Assert.True(Machine.Accepts(Covered(halfWild, 1)));
        Assert.False(Machine.Accepts(Covered(Grid(Ten, Eight, Nine, Eight, Ten), 0)));
        Assert.False(Machine.Accepts(Covered(Grid(Ten, Eight, Nine, Eight, Ten), 4)));
        Assert.False(Machine.Accepts(Grid(Ten, Eight, Nine, Eight, 11)));
        Assert.False(Machine.Accepts([.. Grid(Ten, Eight, Nine, Eight, Ten).Take(14)]));
    }

    [Fact]
    public void A_forced_pop_lays_five_jackpots_on_a_line_played_and_no_wild_to_cover_them()
    {
        var random = new SeededRandom(5000);
        int[][] played = [EveryLine, [7], [3, 21, 22]];
        foreach (var lines in played)
        {
            for (var i = 0; i < 200; i++)
            {
                var grid = Machine.DrawJackpot(random, lines);
                Assert.True(Machine.Accepts(grid));
                var outcome = Machine.Evaluate(grid, Stake, lines);
                Assert.True(outcome.Jackpot);
                Assert.Contains(outcome.Lines.Single(line => line.Jackpot).Line, lines);
                Assert.DoesNotContain(Wild, grid);
            }
        }
    }

    [Theory]
    [InlineData(Horn, 300, 500, 5000)]
    [InlineData(Ruby, 200, 250, 300)]
    [InlineData(Ring, 100, 200, 250)]
    [InlineData(Book, 85, 125, 175)]
    [InlineData(Emerald, 80, 100, 150)]
    [InlineData(Coin, 50, 80, 100)]
    [InlineData(Pouch, 25, 35, 45)]
    [InlineData(Scimitar, 20, 30, 40)]
    public void A_free_spin_pays_its_own_table_three_to_five(short symbol, int three, int four, int five)
    {
        var other = symbol == Scimitar ? Pouch : Scimitar;
        Assert.Equal(0, Machine.EvaluateFree(FreeGrid(symbol, symbol, other, other, other), Stake, MiddleLine, 1).Won);
        Assert.Equal(three * Stake, Machine.EvaluateFree(FreeGrid(symbol, symbol, symbol, other, other), Stake, MiddleLine, 1).Won);
        Assert.Equal(four * Stake, Machine.EvaluateFree(FreeGrid(symbol, symbol, symbol, symbol, other), Stake, MiddleLine, 1).Won);
        Assert.Equal(five * Stake, Machine.EvaluateFree(FreeGrid(symbol, symbol, symbol, symbol, symbol), Stake, MiddleLine, 1).Won);

        // The Wild stands for every symbol of the set, the horn too: code 1 is no Jackpot in a free spin.
        Assert.Equal(five * Stake, Machine.EvaluateFree(Covered(FreeGrid(symbol, other, other, other, symbol), 1, 2, 3), Stake, MiddleLine, 1).Won);
    }

    [Fact]
    public void Five_free_symbols_double_every_line_of_the_chain_and_nothing_else()
    {
        var grid = Covered(FreeGrid(Ruby, Coin, Coin, Pouch, Book), 1, 2);
        var once = Machine.EvaluateFree(grid, Stake, EveryLine, 1);
        var twice = Machine.EvaluateFree(grid, Stake, EveryLine, 2);

        Assert.NotEmpty(once.Lines);
        Assert.Equal(once.Lines.Select(line => line with { Amount = 2 * line.Amount }), twice.Lines);
        Assert.Equal(2 * once.Won, twice.Won);
        Assert.Equal(0, twice.FreeSpins);
        Assert.False(twice.Jackpot);
        Assert.False(twice.OpensBonus);
        Assert.Throws<ArgumentOutOfRangeException>(() => Machine.EvaluateFree(grid, Stake, EveryLine, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => Machine.EvaluateFree(grid, Stake, EveryLine, 0));
    }

    [Fact]
    public void A_wild_in_a_free_spin_covers_its_reel_and_sticks_to_the_end_of_the_chain()
    {
        // The first spin of a chain: a Wild drawn in the top row of reel 3 covers it.
        short[] raw =
        [
            Coin, Pouch, Scimitar, Pouch, Coin,
            Scimitar, Coin, Pouch, Book, Ruby,
            Pouch, Scimitar, Wild, Coin, Pouch,
        ];
        var start = ChainState.Opened(2);
        var first = Machine.DrawFree(Laying(FreeReels, raw), start);
        Assert.Equal(Covered([.. raw], 2), first);
        Assert.True(Machine.AcceptsFree(first, start));

        var after = Machine.After(start, first);
        Assert.Equal(new ChainState(1 << 2, 2), after);

        // The next spin draws no Wild, yet reel 3 is Wild whole; the multiplier stays.
        short[] plain = [.. Enumerable.Repeat(Scimitar, 15)];
        plain[2] = Coin;
        var second = Machine.DrawFree(Laying(FreeReels, plain), after);
        Assert.Equal(Covered([.. plain], 2), second);
        Assert.Equal(after, Machine.After(after, second));

        // A spin that shows reel 3 unstuck is not one this chain can show.
        Assert.False(Machine.AcceptsFree(plain, after));
        Assert.True(Machine.AcceptsFree(plain, ChainState.Opened(1)));
    }

    [Fact]
    public void A_free_spin_shows_only_the_free_set_and_awards_nothing_more()
    {
        Assert.All(FreeReels, reel => Assert.All(reel.Weights, entry => Assert.InRange(entry.Symbol, Wild, Scimitar)));
        Assert.False(FreeReels[0].Holds(Wild));
        Assert.False(FreeReels[4].Holds(Wild));

        var random = new SeededRandom(8);
        var state = ChainState.Opened(1);
        for (var i = 0; i < 20_000; i++)
        {
            // Every state a chain can reach, in turn; a chain ends after eight spins.
            if (i % ChainSpins == 0)
            {
                state = new ChainState((i / ChainSpins % 8) << 1, 1 + (i / (ChainSpins * 8) % 2));
            }

            var grid = Machine.DrawFree(random, state);
            Assert.True(Machine.AcceptsFree(grid, state));
            var outcome = Machine.EvaluateFree(grid, Stake, EveryLine, state.Multiplier);
            Assert.Equal(0, outcome.FreeSpins);
            Assert.False(outcome.Jackpot);
            Assert.False(outcome.OpensBonus);

            var next = Machine.After(state, grid);
            Assert.Equal(state.StickyReels, next.StickyReels & state.StickyReels);
            Assert.Equal(state.Multiplier, next.Multiplier);
            state = next;
        }
    }

    [Fact]
    public void A_state_no_chain_of_this_version_reaches_is_refused()
    {
        var grid = FreeGrid(Coin, Pouch, Coin, Pouch, Coin);
        Assert.False(Machine.AcceptsFree(grid, new ChainState(1 << 0, 1)));
        Assert.False(Machine.AcceptsFree(grid, new ChainState(1 << 4, 1)));
        Assert.False(Machine.AcceptsFree(grid, new ChainState(0, 3)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Machine.DrawFree(new SeededRandom(1), new ChainState(1 << 4, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Machine.After(new ChainState(0, 0), grid));

        // A free spin's grid never holds the Free, Bonus or a Wild on reels 1 and 5.
        var free = FreeGrid(Coin, Pouch, Coin, Pouch, Coin);
        free[0] = Free;
        Assert.False(Machine.AcceptsFree(free, ChainState.None));
        free[0] = Flask;
        Assert.False(Machine.AcceptsFree(free, ChainState.None));
        Assert.False(Machine.AcceptsFree(Covered(FreeGrid(Coin, Pouch, Coin, Pouch, Coin), 0), ChainState.None));
    }

    [Fact]
    public void The_version_joins_the_family_with_its_bonus_its_chain_and_an_x2_of_three()
    {
        Assert.Same(Machine.GetType(), SlotMachines.Of(Gid)!.GetType());
        var version = (ISlotMachine)Machine;
        Assert.Same(TreasureHunt, version.Bonus);
        Assert.Same(X2, version.Gamble);
        Assert.Equal(3, X2.MostPicks);
        Assert.True(version.HasFreeSpins);
        Assert.Same(Machine, version.Chain);
        Assert.True(version.JackpotBots);
        Assert.Null(((ISlotMachine)new ThanTaiClassicMachine()).Chain);

        var grid = Grid(Ten, Eight, Nine, Eight, Ten);
        Assert.Equal("Nổ Hũ", Machine.Describe(grid, jackpot: true));
        Assert.Equal("Thắng", Machine.Describe(grid, jackpot: false));
        Assert.Equal(grid, Machine.HistorySymbols(grid));
    }
}
