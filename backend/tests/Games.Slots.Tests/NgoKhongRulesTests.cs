using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.NgoKhong;
using static Games.Slots.NgoKhong.NgoKhongSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// Hắc Thoại Ngộ Không's rules (gid 621, the client's bundle ktek_slot_9831): its bets, its pay table, the 1,024 ways, the wild
/// that only three reels take, the small monsters it destroys, the six Yêu Vương of the free game and the jackpot the sixth kill
/// pops. Every number pinned here is read off a rule picture of the bundle (Sprites/9831_Info_1.png … _5.png) or off the recorded
/// session (_frompack/TutorialData9831.json), and the comment says which — a weight chosen for the return is tested by
/// <see cref="NgoKhongRtpTests"/>, not here.
/// </summary>
public sealed class NgoKhongRulesTests
{
    private static readonly NgoKhongGame Game = new();

    private static readonly CoinBet Cheapest = NgoKhongGame.Ladder.Of("10")!.Value;

    private static readonly CoinBet Recorded = NgoKhongGame.Ladder.Of("50")!.Value;

    /// <summary>Info_5.png: "Tổng cược = 50 × [Giá xu]", and the eleven coins it lists; Config9831.js:83-95 STEPS says the same.</summary>
    [Fact]
    public void A_spin_costs_fifty_coins_over_eleven_bet_levels()
    {
        Assert.Equal(11, NgoKhongGame.Ladder.All.Count());
        Assert.Equal(
            [1_000, 2_000, 3_000, 5_000, 10_000, 20_000, 30_000, 50_000, 100_000, 500_000, 1_000_000],
            NgoKhongGame.Ladder.All.Select(bet => bet.TotalBet));
        Assert.All(NgoKhongGame.Ladder.All, bet => Assert.Equal(SpinCoins, bet.Coins));
        Assert.Equal(["10", "20", "30", "40", "50", "60", "70", "80", "90", "a0", "b0"], NgoKhongGame.Ladder.All.Select(bet => bet.Id));
    }

    /// <summary>Info_4.png, the six pay cards: 5/4/3 reels pay 100/50/25, 60/30/15, 40/20/10, 20/10/5, 10/6/3, 8/5/2 coins.</summary>
    [Theory]
    [InlineData(Armour, 25, 50, 100)]
    [InlineData(Helm, 15, 30, 60)]
    [InlineData(Boots, 10, 20, 40)]
    [InlineData(Mask, 5, 10, 20)]
    [InlineData(Beast, 3, 6, 10)]
    [InlineData(Bell, 2, 5, 8)]
    public void A_symbol_pays_what_the_rule_picture_says(short symbol, int three, int four, int five)
    {
        Assert.Equal(three, Table.PayOf(symbol, 3));
        Assert.Equal(four, Table.PayOf(symbol, 4));
        Assert.Equal(five, Table.PayOf(symbol, 5));
        Assert.Equal(0, Table.PayOf(symbol, 2));
    }

    /// <summary>Info_5.png: 1,024 ways on four rows of five reels — a board of one symbol pays every way of it.</summary>
    [Fact]
    public void A_board_of_one_symbol_pays_all_one_thousand_and_twenty_four_ways()
    {
        Assert.Equal(Ways, (int)Math.Pow(Rows, Reels));
        var cells = new short[Cells];
        Array.Fill(cells, Bell);
        var win = Assert.Single(Table.Read(cells, Rows, Wukong));
        Assert.Equal((Bell, 5, Ways, 8), (win.Symbol, win.Reels, win.Ways, win.Pay));
        Assert.Equal(Ways * 8L, win.Coins);
    }

    /// <summary>Info_5.png: a run starts at reel 1 and runs left to right, and a symbol is paid its longest run alone.</summary>
    [Fact]
    public void A_run_starts_at_the_first_reel_and_pays_once()
    {
        // Bell on reels 1, 2 and 3, one cell each: 1 way of three reels. Reel 4 holds none, so the run stops there.
        var cells = Filled(Armour);
        cells[Cell(0, 0)] = Bell;
        cells[Cell(1, 0)] = Bell;
        cells[Cell(2, 0)] = Bell;
        var wins = Table.Read(cells, Rows, Wukong);
        var bell = Assert.Single(wins, win => win.Symbol == Bell);
        Assert.Equal((3, 1, 2), (bell.Reels, bell.Ways, bell.Pay));

        // The same three cells on reels 2, 3 and 4 pay nothing: the run does not reach reel 1.
        cells = Filled(Armour);
        cells[Cell(1, 0)] = Bell;
        cells[Cell(2, 0)] = Bell;
        cells[Cell(3, 0)] = Bell;
        Assert.DoesNotContain(Table.Read(cells, Rows, Wukong), win => win.Symbol == Bell);
    }

    /// <summary>Info_1.png: the wild lands on reels 2, 3 and 4 only, and there is at most one on the board.</summary>
    [Fact]
    public void The_wild_takes_the_three_middle_reels_alone()
    {
        Assert.Equal([false, true, true, true, false], Enumerable.Range(0, Reels).Select(TakesWukong));
        var random = new Xoshiro(9_831_001);
        for (var draw = 0; draw < 20_000; draw++)
        {
            var cells = NgoKhongReels.DrawPaid(random);
            Assert.True(Count(cells, Wukong) <= 1, "a board holds one Wukong at most");
            for (var at = 0; at < Cells; at++)
            {
                if (cells[at] == Wukong)
                {
                    Assert.True(TakesWukong(ReelOf(at)), $"a Wukong stood on reel {ReelOf(at) + 1}");
                }
            }
        }
    }

    /// <summary>Info_4.png: the wild stands for every paying symbol — one on reel 2 carries a run through it.</summary>
    [Fact]
    public void The_wild_stands_for_every_paying_symbol()
    {
        var cells = Filled(Beast);
        for (var row = 0; row < Rows; row++)
        {
            cells[Cell(1, row)] = Wukong;
        }

        var win = Assert.Single(Table.Read(cells, Rows, Wukong), won => won.Symbol == Beast);
        Assert.Equal((5, Ways), (win.Reels, win.Ways));
    }

    /// <summary>Info_2.png: three, four and five Scatters open five, seven and ten free spins; two open none.</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(2, 0)]
    [InlineData(3, 5)]
    [InlineData(4, 7)]
    [InlineData(5, 10)]
    public void Three_four_and_five_scatters_open_five_seven_and_ten_free_spins(int scatters, int free)
    {
        Assert.Equal(free, NgoKhongPlay.FreeSpinsOf(scatters));
    }

    /// <summary>
    /// Info_1.png: Wukong destroys every small monster on the board, each for its credit, and what he destroyed falls — a
    /// respin is owed. A board with no Wukong keeps them all.
    /// </summary>
    [Fact]
    public void Wukong_destroys_every_small_monster_for_its_credit()
    {
        var cells = Filled(Armour);
        cells[Cell(0, 0)] = Imp1;
        cells[Cell(4, 3)] = Imp2;
        cells[Cell(2, 1)] = Wukong;
        var credits = new Dictionary<int, long> { [Cell(0, 0)] = 10, [Cell(4, 3)] = 40 };

        var board = NgoKhongBoard.Read(cells, credits, [new NgoKhongStrike(Cell(2, 1), NgoKhongStrike.Blow, true)], 0);
        Assert.Equal([Cell(0, 0), Cell(4, 3)], board.Destroyed);
        Assert.Equal(50, board.CreditCoins);
        Assert.True(board.Cascades);

        var standing = NgoKhongBoard.Read(Without(cells, Cell(2, 1), Armour), credits, [], 0);
        Assert.Empty(standing.Destroyed);
        Assert.Equal(0, standing.CreditCoins);
        Assert.False(standing.Cascades);
    }

    /// <summary>
    /// 🔴 A board that KILLS pays what it killed and not one way besides, while a board whose blow only took a life pays its
    /// ways as usual. Read off the recorded session, which never once sends pl and tw together: v 3 holds Boots on three reels
    /// and Beast on five and v 5 holds Helm on three, and for both the vendor's server sent no pl at all and a wa of just the
    /// credits; v 2, whose Wukong struck a Yêu Vương down to two lives without killing it, paid its Beast of five.
    /// </summary>
    [Fact]
    public void A_board_that_kills_pays_the_kill_and_no_ways_at_all()
    {
        // Beast on all five reels, which is 1,024 ways of it, and a small monster in the corner for Wukong to destroy.
        var cells = Filled(Beast);
        cells[Cell(2, 1)] = Wukong;
        var paying = NgoKhongBoard.Read(cells, new Dictionary<int, long>(), [], 0);
        Assert.NotEmpty(paying.Wins);
        Assert.Equal(0, paying.CreditCoins);

        cells[Cell(0, 0)] = Imp1;
        var killing = NgoKhongBoard.Read(
            cells,
            new Dictionary<int, long> { [Cell(0, 0)] = 10 },
            [new NgoKhongStrike(Cell(2, 1), NgoKhongStrike.Blow, true)],
            0);
        Assert.Empty(killing.Wins);
        Assert.Equal(10, killing.CreditCoins);
        Assert.Equal(10, killing.WonCoins);

        // A blow that only wounds is not a kill: the ways stand.
        var boss = Filled(Beast);
        boss[Cell(2, 1)] = Wukong;
        boss[Cell(4, 3)] = Demon1;
        var wounded = NgoKhongBoard.Read(
            boss,
            new Dictionary<int, long>(),
            [new NgoKhongStrike(Cell(2, 1), NgoKhongStrike.Blow, true)],
            NgoKhongReels.BossHp);
        Assert.Empty(wounded.Destroyed);
        Assert.Equal(NgoKhongReels.BossHp - 1, wounded.BossHpAfter);
        Assert.NotEmpty(wounded.Wins);
    }

    /// <summary>
    /// Info_2.png: a Yêu Vương has three lives; a blow takes one, a "Chí Mạng" takes them all. A Wukong that misses leaves
    /// the three (TutorialData9831.json shows such boards: rFw with the lives unchanged).
    /// </summary>
    [Fact]
    public void A_boss_has_three_lives_and_a_critical_takes_them_all()
    {
        Assert.Equal(3, NgoKhongReels.BossHp);
        Assert.Equal(2, Struck(NgoKhongStrike.Blow, lands: true).BossHpAfter);
        Assert.Equal(0, Struck(NgoKhongStrike.Critical, lands: true).BossHpAfter);
        Assert.Equal(3, Struck(NgoKhongStrike.Blow, lands: false).BossHpAfter);
        Assert.True(Struck(NgoKhongStrike.Critical, lands: true).KilledBoss);
        Assert.False(Struck(NgoKhongStrike.Blow, lands: true).KilledBoss);
    }

    /// <summary>Info_2.png, the multipliers down the left of the mission: ×10, ×14, ×24, ×50, ×70, ×100 of the spin.</summary>
    [Theory]
    [InlineData(Demon1, 10)]
    [InlineData(Demon2, 14)]
    [InlineData(Demon3, 24)]
    [InlineData(Demon4, 50)]
    [InlineData(Demon5, 70)]
    [InlineData(Demon6, 100)]
    public void A_dead_yeu_vuong_pays_its_own_multiple_of_the_spin(short boss, int times)
    {
        Assert.Equal(times * SpinCoins, PrizeCoins(boss));

        // The recorded session stakes 10,000 a spin and its iCs pays exactly these (D5 700,000, D6 1,000,000).
        Assert.Equal(times * 10_000L, Recorded.Pay(PrizeCoins(boss)));
    }

    /// <summary>Info_3.png: Erlang Shen pays nothing of his own — what he gives is the jackpot's seed, three times over.</summary>
    [Fact]
    public void Erlang_shen_pays_nothing_of_his_own_and_trebles_the_seed()
    {
        Assert.Equal(0, PrizeCoins(Erlang));
        Assert.Equal(2, NgoKhongPlay.ErlangSeeds);
        foreach (var bet in NgoKhongGame.Ladder.All)
        {
            // The pool is one seed, and the house adds two: the player is paid three times the seed, as the picture says.
            var seed = NgoKhongGame.Pools.Seed(JackpotTier.Grand, bet);
            Assert.Equal(seed * 3, seed + (NgoKhongPlay.ErlangSeeds * seed));
        }
    }

    /// <summary>
    /// Info_2.png: every kill of the free game awards three more free spins. The recorded session counts them —
    /// fta runs 5 → 8 → 11 → 14 → 17 → 20 → 23 as its six Yêu Vương die.
    /// </summary>
    [Fact]
    public void A_kill_awards_three_more_free_spins()
    {
        Assert.Equal(3, NgoKhongPlay.FreeSpinsPerKill);
        Assert.Equal([5, 8, 11, 14, 17, 20, 23], Enumerable.Range(0, 7).Select(kills => 5 + (kills * NgoKhongPlay.FreeSpinsPerKill)));
    }

    /// <summary>
    /// Info_3.png: the jackpot is the sixth kill — "Thu thập đủ Lục Căn: NỔ HỦ". An ordered jackpot plays the whole free game
    /// out and pops once, never on an ordinary spin.
    ///
    /// 🔴 Run over FIFTY draws, not one. An order is a promise, and this one is kept by a chain — the free game has to
    /// meet all six Yêu Vương and kill each one before its spins run out — so a single seed only ever says that one draw
    /// managed it. Lowering the monsters on a free board (the recorded census, 2026-12-27) shortened the free game enough that
    /// the ordered jackpot stopped popping on some seeds while this test, on its one seed, stayed green.
    /// </summary>
    [Fact]
    public void The_sixth_yeu_vuong_pops_the_jackpot_and_nothing_else_does()
    {
        var slot = (ICc30Slot)Game;
        var order = new Cc30SlotLevers(new Cc30SlotOrder(NgoKhongOrders.Jackpot, JackpotTier.Grand), 0);
        for (var seed = 0; seed < 50; seed++)
        {
            var random = new Xoshiro(9_831_002 + (ulong)seed);
            var step = slot.Spin(Cheapest, Cc30SlotCarries.None, order, random);
            Assert.Null(step.Pop);

            var pops = 0;
            while (step.Next is { } next)
            {
                step = slot.Advance(step.State, next, 0, random)!;
                Assert.NotNull(step);
                if (step.Pop is { } pop)
                {
                    pops++;
                    Assert.Equal(JackpotTier.Grand, pop.Tier);
                    Assert.Equal(6, NgoKhongGame.Read(step.State).Killed.Count);
                }
            }

            var session = NgoKhongGame.Read(step.State);
            Assert.True(pops == 1, $"The ordered jackpot popped {pops} times on seed {seed}, killing {session.Killed.Count}.");
            Assert.Equal(Demons, session.Killed);
        }
    }

    /// <summary>An order of a free game opens one and pops nothing; an order of nothing pays nothing and opens nothing.</summary>
    [Fact]
    public void An_ordered_free_game_opens_one_and_an_ordered_loss_opens_none()
    {
        var slot = (ICc30Slot)Game;
        var random = new Xoshiro(9_831_003);
        for (var round = 0; round < 50; round++)
        {
            var free = slot.Spin(Cheapest, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(NgoKhongOrders.FreeGame, null), 0), random);
            Assert.True(NgoKhongGame.ReadShown(free.Shown).FreeAwarded > 0);
            Assert.Null(free.Pop);

            var nothing = slot.Spin(Cheapest, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(NgoKhongOrders.Nothing, null), 0), random);
            Assert.Equal(0, nothing.Won);
            Assert.Null(nothing.Next);
            Assert.Null(nothing.Pop);
        }
    }

    /// <summary>The pools: one GRAND a bet level, seeded 20,000 coins of the level and fed 1 % — the eleven of trialJpl.</summary>
    [Fact]
    public void A_pool_is_twenty_thousand_coins_of_its_own_bet_level()
    {
        Assert.Equal(
            [400_000, 800_000, 1_200_000, 2_000_000, 4_000_000, 8_000_000, 12_000_000, 20_000_000, 40_000_000, 200_000_000, 400_000_000],
            NgoKhongGame.Ladder.All.Select(bet => NgoKhongGame.Pools.Seed(JackpotTier.Grand, bet)));
        Assert.All(
            NgoKhongGame.Ladder.All,
            bet => Assert.Equal(bet.TotalBet / 100, NgoKhongGame.Pools.Contribution(JackpotTier.Grand, bet)));

        // The seed is the same number of spins at every level: the return the pool gives does not move along the ladder.
        Assert.All(NgoKhongGame.Ladder.All, bet => Assert.Equal(400, NgoKhongGame.Pools.Seed(JackpotTier.Grand, bet) / bet.TotalBet));
    }

    /// <summary>The version says who it is: gid 621, service "9831", and the family knows it by that gid.</summary>
    [Fact]
    public void The_version_is_the_family_member_six_hundred_and_twenty_one()
    {
        Assert.Equal((short)621, Game.GameId);
        Assert.Equal("9831", Game.ServiceId);
        Assert.IsType<NgoKhongGame>(Cc30Slots.Of(621));
        Assert.Same(Cc30SlotCarries.None, Game.TrialCarries);
    }

    /// <summary>Every grid the version reads back for the admin page is its own shape, with no cell missing.</summary>
    [Fact]
    public void A_grid_read_back_is_five_reels_of_four()
    {
        var slot = (ICc30Slot)Game;
        var random = new Xoshiro(9_831_004);
        for (var round = 0; round < 500; round++)
        {
            var step = slot.Spin(Cheapest, Cc30SlotCarries.None, Cc30SlotLevers.None, random);
            while (true)
            {
                var grid = slot.ReadGrid(step.Shown)!;
                Assert.Equal((Reels, Rows, Cells), (grid.Reels, grid.Rows, grid.Cells.Count));
                Assert.DoesNotContain(Cc30SlotGrid.NoCell, grid.Cells);

                // And no marks: every monster here is a symbol of its own, which the cell draws. A mark is for a sub-symbol laid
                // over another (the Witcher's swords); the admin page draws one only for a version whose art names it, and 621's
                // does not - a grid that marked its monsters drew a cell the page could not (e2e/cc30slot-admin.mjs, step 8).
                Assert.Empty(grid.Marks);

                // \U0001f534 And the same grid off a step CUT the way the admin page is served one of a session still open:
                // game.slot_admin_seen (V470, through V963's grids) takes After, Winner and Reveals out, so a reader that went
                // looking in After would read a null here and the page would 500 on every open session.
                var cut = Cut(step.Shown);
                Assert.DoesNotContain("\"After\"", cut, StringComparison.Ordinal);
                var seen = slot.ReadGrid(cut)!;
                Assert.Equal(grid.Cells, seen.Cells);
                Assert.Equal(grid.Lit, seen.Lit);
                Assert.Equal(grid.Marks, seen.Marks);
                Assert.Equal(grid.Free, seen.Free);

                if (step.Next is not { } next)
                {
                    break;
                }

                step = slot.Advance(step.State, next, 0, random)!;
            }
        }
    }

    /// <summary>A step's shown as the admin page is served it while the session is open: without After, Winner or Reveals.</summary>
    private static string Cut(string shown)
    {
        var seen = JsonNode.Parse(shown)!.AsObject();
        foreach (var key in new[] { "After", "Winner", "Reveals" })
        {
            seen.Remove(key);
        }

        return seen.ToJsonString();
    }

    private static NgoKhongBoard Struck(int kind, bool lands)
    {
        var cells = Filled(Armour);
        cells[Cell(4, 0)] = Demon1;
        cells[Cell(2, 0)] = Wukong;
        return NgoKhongBoard.Read(cells, new Dictionary<int, long>(), [new NgoKhongStrike(Cell(2, 0), kind, lands)], NgoKhongReels.BossHp);
    }

    private static short[] Filled(short symbol)
    {
        var cells = new short[Cells];
        Array.Fill(cells, symbol);
        return cells;
    }

    private static short[] Without(short[] cells, int at, short symbol)
    {
        var copy = (short[])cells.Clone();
        copy[at] = symbol;
        return copy;
    }

    private static int Cell(int reel, int row) => (reel * Rows) + row;
}
