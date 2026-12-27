using Games.Slots.Cc30;
using Games.Slots.LinhChau;
using static Games.Slots.LinhChau.LinhChauSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// Linh Châu Ất Tỵ's rules: the twenty lines, the money trees that pop, the Linh Châu pearl that climbs and lights the round,
/// and the scroll of multipliers inside it. The recorded session is the measure
/// (Client/hitclub/assets/subgames/ktek_slot_9848/_frompack/TutorialDataVND_9848.json, called the recording below): nine frames
/// of one round at <c>bId</c> "40", each with the grid it showed, the multipliers the pearl gave and what it paid.
/// </summary>
public sealed class LinhChauRulesTests
{
    /// <summary>The bet the recording was staked at: level 4, a coin of 500 on each of the twenty lines, so 10,000 a spin.</summary>
    private static CoinBet Bet() => LinhChauGame.Ladder.At(4, LinhChauGame.Ladder.FirstExtraKey)!.Value;

    [Fact]
    public void The_recorded_bet_is_the_one_the_wallet_paid()
    {
        var bet = Bet();
        Assert.Equal("40", bet.Id);

        // The recording's first frame took the wallet from 100,000,000 to 99,990,000.
        Assert.Equal(10_000, bet.TotalBet);
        Assert.Equal(LinhChauSymbols.Lines, bet.Coins);

        // Its trialJpl named one pool for each of the ten levels, 9848_1_GRAND 500,000 up to 9848_a_GRAND 500,000,000: the seed
        // of 10,000 coins at each level.
        Assert.Equal(
            [500_000, 1_000_000, 2_500_000, 5_000_000, 10_000_000, 25_000_000, 50_000_000, 100_000_000, 250_000_000, 500_000_000],
            LinhChauGame.Ladder.All.Select(level => LinhChauGame.Pools.Seed(JackpotTier.Grand, level)));
    }

    /// <summary>
    /// The eight free spins of the recorded round, each read back from its own grid and multipliers: the lines it paid, and what
    /// they paid in money at the recorded bet. A line's amount is the one-line bet times the coins times the SUMMED multipliers
    /// (9848_Info_7.png), which is what the frames' own <c>pl</c> entries say — "2;3;17500.0000;6;7" is line 2, a run of three
    /// envelopes, 17,500 = 500 × 5 × 7.
    /// </summary>
    [Theory]
    // v2: three runs of three envelopes, ×2 + ×5.
    [InlineData("2,6,2,JP,6,3,6,K,6,6,JP,6,4,K,4", "2,5", "2:3:6:17500,9:3:6:17500,10:3:6:17500", 52_500)]
    // v3: two runs of four and two of five tangerines, ×5 + ×5 + ×10.
    [InlineData("9,9,5,8,9,5,6,9,9,5,9,6,9,8,8", "5,5,10", "2:4:9:50000,4:5:9:80000,10:4:9:50000,12:5:9:80000", 260_000)]
    // v4, v5, v7: nothing.
    [InlineData("4,4,5,8,9,9,8,8,8,3,7,7,2,6,3", "2,2,5", "", 0)]
    [InlineData("4,4,3,5,5,5,6,9,JP,8,7,8,7,8,7", "5,5", "", 0)]
    [InlineData("4,4,4,8,8,4,6,8,8,K,K,K,9,9,9", "5,10", "", 0)]
    // v6: the pop. Three money trees and not one paying line.
    [InlineData("7,7,7,9,JP,9,8,8,JP,6,JP,6,5,5,5", "5,2,2", "", 0)]
    // v8: nine runs of three ingots on the upgraded scroll of four, ×2 + ×10 + ×5 + ×2.
    [InlineData("2,2,2,3,2,3,2,K,2,6,7,6,4,3,4", "2,10,5,2", "2:3:2:190000,4:3:2:190000,5:3:2:190000,9:3:2:190000,10:3:2:190000,12:3:2:190000,15:3:2:190000,16:3:2:190000,19:3:2:190000", 1_710_000)]
    // v9: two runs of four knots, ×2 + ×5 + ×2.
    [InlineData("5,7,7,4,7,6,9,7,9,7,7,9,5,5,5", "2,5,2", "2:4:7:45000,15:4:7:45000", 90_000)]
    public void The_recorded_free_spins_pay_what_their_frames_said(string grid, string multipliers, string lines, long won)
    {
        var bet = Bet();
        var spin = LinhChauSpin.Read(Grid(grid), Multipliers(multipliers), free: true);
        // Line, run, symbol and money: the four the frames' own pl entries carry, besides the multiplier sum.
        Assert.Equal(
            lines,
            string.Join(',', spin.Wins.Select(win => $"{win.Line}:{win.Run}:{NameOf(win.Symbol)}:{bet.Pay(win.Coins) * spin.MultiplierSum}")));
        Assert.Equal(won, bet.Pay(spin.WonCoins));
        Assert.Equal(Multipliers(multipliers).Sum(), spin.MultiplierSum);
    }

    /// <summary>
    /// The recorded round popped on its fifth free spin, which showed three money trees, and on no other: the second showed two
    /// and the fourth one.
    /// </summary>
    [Theory]
    [InlineData("7,7,7,9,JP,9,8,8,JP,6,JP,6,5,5,5", 3, true)]
    [InlineData("2,6,2,JP,6,3,6,K,6,6,JP,6,4,K,4", 2, false)]
    [InlineData("4,4,3,5,5,5,6,9,JP,8,7,8,7,8,7", 1, false)]
    [InlineData("9,9,5,8,9,5,6,9,9,5,9,6,9,8,8", 0, false)]
    public void Three_money_trees_pop_the_jackpot_and_fewer_do_not(string grid, int trees, bool pops)
    {
        var spin = LinhChauSpin.Read(Grid(grid), [2], free: true);
        Assert.Equal((trees, pops), (spin.Trees, spin.PopsJackpot));

        // The money tree pays no line of its own, and stops the run it stands in: the recorded pop paid nothing at all.
        Assert.Equal(0, LinhChauSymbols.Pays.RateOf(LinhChauSymbols.Jackpot, 5));
    }

    /// <summary>The money tree falls in a free spin and nowhere else (9848_Info_4.png, Config9848.js:96-109).</summary>
    [Fact]
    public void A_money_tree_never_falls_on_a_paid_spin()
    {
        var grid = Grid("7,7,7,9,JP,9,8,8,JP,6,JP,6,5,5,5");
        Assert.Throws<ArgumentException>(() => LinhChauSpin.Read(grid, [1], free: false));

        // Nor on reel 1 or reel 5 of a free spin: only the middle three hold it.
        Assert.All(Enumerable.Range(0, Reels), reel =>
            Assert.Equal(LinhChauReels.IsJackpotReel(reel), LinhChauReels.BagOf(reel, free: true).Holds(LinhChauSymbols.Jackpot)));
        Assert.All(Enumerable.Range(0, Reels), reel =>
            Assert.False(LinhChauReels.BagOf(reel, free: false).Holds(LinhChauSymbols.Jackpot)));
    }

    /// <summary>
    /// The Wild stands for every paying symbol and runs on its own for 150 coins; it never stands for the money tree
    /// (9848_Info_5.png "thay thế tất cả biểu tượng khác, trừ JACKPOT").
    /// </summary>
    [Fact]
    public void The_Wild_stands_for_every_symbol_but_the_money_tree()
    {
        // A whole line of Wilds: 150 coins, and no pop, because the pop is read off the grid and not off a line.
        var wilds = LinhChauSpin.Read([.. Enumerable.Repeat(Wild, Cells)], [1], free: false);
        Assert.Equal(LinhChauSymbols.Lines, wilds.Wins.Count);
        Assert.All(wilds.Wins, win => Assert.Equal((Wild, 5, 150L), (win.Symbol, win.Run, win.Coins)));

        // Four ingots and a Wild on the top row: a run of five ingots, which beats the four the ingots make alone.
        var stood = LinhChauSpin.Read(Grid("2,9,9,2,9,9,2,9,9,2,9,9,K,9,9"), [1], free: false);
        var top = Assert.Single(stood.Wins, win => win.Line == 1);
        Assert.Equal((Ingot, 5, 80L), (top.Symbol, top.Run, top.Coins));

        // A money tree on the middle reel of a free spin stops the run: three envelopes, not five.
        var blocked = LinhChauSpin.Read(Grid("6,9,9,6,9,9,6,9,9,JP,9,9,6,9,9"), [1], free: true);
        var line = Assert.Single(blocked.Wins, win => win.Line == 1);
        Assert.Equal((Envelope, 3, 5L), (line.Symbol, line.Run, line.Coins));
    }

    /// <summary>The twenty lines are the client's own, in its own order (T565/Config9848.js:179-200).</summary>
    [Fact]
    public void The_twenty_lines_are_the_clients_own()
    {
        Assert.Equal(LinhChauSymbols.Lines, Table.Count);
        Assert.Equal([0, 0, 0, 0, 0], Table.Of(1));
        Assert.Equal([1, 1, 1, 1, 1], Table.Of(2));
        Assert.Equal([0, 1, 2, 1, 0], Table.Of(4));
        Assert.Equal([1, 2, 1, 2, 1], Table.Of(18));
        Assert.Equal([0, 2, 0, 2, 0], Table.Of(20));
        Assert.Equal(LinhChauSymbols.Lines, LinhChauSymbols.LineRows.Distinct(new RowsEqual()).Count());
    }

    /// <summary>
    /// A paid spin that shows a Wild and wins nothing climbs the pearl one level; one that wins, or shows no Wild, leaves it
    /// where it was; and the pearl stops at its top (9848_Info_1.png).
    /// </summary>
    [Theory]
    [InlineData("K,9,9,2,6,7,3,4,5,6,7,8,9,2,3", 1, 2)]
    [InlineData("K,9,9,2,6,7,3,4,5,6,7,8,9,2,3", 2, 3)]
    [InlineData("K,9,9,2,6,7,3,4,5,6,7,8,9,2,3", 3, 3)]
    [InlineData("2,9,9,2,6,7,3,4,5,6,7,8,9,2,3", 1, 1)]
    [InlineData("K,9,9,K,9,9,K,9,9,2,6,7,3,4,5", 1, 1)]
    public void A_Wild_on_a_paid_spin_that_wins_nothing_climbs_the_pearl(string grid, int pearl, int after)
    {
        var bet = Bet();
        var spin = LinhChauSpin.Read(Grid(grid), LinhChauPearl.NoMultiplier, free: false);
        var step = LinhChauGame.Opened(bet, spin, pearl, lights: false, missed: false, forced: false, OutcomeSource.Drawn);
        var session = LinhChauGame.Read(step.State);
        Assert.Equal(after, session.Pearl);
        Assert.Equal(LinhChauPhase.Finished, session.Phase);
        Assert.Null(step.Next);

        // The carry is written only where the pearl moved: the store leaves the row alone otherwise.
        Assert.Equal(after == pearl, step.Carry is null);
        if (step.Carry is { } carry)
        {
            Assert.Equal(after, LinhChauGame.PearlOf(new Cc30SlotCarries(new Dictionary<int, string> { [bet.BetLevel] = carry }), bet.BetLevel));
        }
    }

    /// <summary>A player carries the pearl by bet level: one climbed on a cheap level is not there on a dearer one.</summary>
    [Fact]
    public void The_pearl_is_carried_by_bet_level()
    {
        var carried = new Cc30SlotCarries(new Dictionary<int, string> { [2] = """{"Pearl":3}""" });
        Assert.Equal(3, LinhChauGame.PearlOf(carried, 2));
        Assert.Equal(LinhChauPearl.FirstLevel, LinhChauGame.PearlOf(carried, 3));
        Assert.Equal(LinhChauPearl.FirstLevel, LinhChauGame.PearlOf(Cc30SlotCarries.None, 2));

        // A carry outside the pearl's levels is a broken row, not a level to play from.
        var broken = new Cc30SlotCarries(new Dictionary<int, string> { [2] = """{"Pearl":4}""" });
        Assert.Throws<InvalidOperationException>(() => LinhChauGame.PearlOf(broken, 2));
    }

    /// <summary>
    /// The round gives eight free spins and takes the pearl back to its first level; it gives no more inside itself, and it ends
    /// after the eighth.
    /// </summary>
    [Fact]
    public void The_round_gives_eight_free_spins_and_takes_the_pearl_back()
    {
        var bet = Bet();
        var random = new Xoshiro(9_848);
        var step = LinhChauGame.Opened(
            bet, LinhChauSpin.Draw(random, free: false), pearl: 3, lights: true, missed: false, forced: false, OutcomeSource.Forced);
        var session = LinhChauGame.Read(step.State);
        Assert.Equal(LinhChauPearl.FirstLevel, session.Pearl);
        Assert.Equal("""{"Pearl":1}""", step.Carry);
        Assert.Equal((LinhChauPhase.FreeGame, 8, 8), (session.Phase, session.FreeLeft, session.FreeTotal));
        Assert.Equal(PlayCommand.FreeSpin, step.Next);

        var game = new LinhChauGame();
        var played = 0;
        while (step.Next is { } next)
        {
            step = game.Advance(step.State, next, 0, random)!;
            played++;
            session = LinhChauGame.Read(step.State);
            Assert.Equal(8, session.FreeTotal);
            Assert.Equal(8 - played, session.FreeLeft);

            // A free spin never charges a bet, never climbs the pearl and never writes a carry.
            Assert.Null(step.Carry);
            Assert.Equal(LinhChauPearl.FirstLevel, session.Pearl);
        }

        Assert.Equal(LinhChauPearl.FreeSpins, played);
        Assert.Equal(LinhChauPhase.Finished, LinhChauGame.Read(step.State).Phase);
    }

    /// <summary>
    /// The scroll upgrades to four multipliers after a free spin that shows a Wild and wins nothing, and closes on the next free
    /// spin that wins (9848_Info_3.png). The recording shows both: its sixth free spin earned the upgrade (<c>neMl</c>), its
    /// seventh played four and won, which closed it (<c>eMl</c>).
    /// </summary>
    [Fact]
    public void The_scroll_upgrades_on_a_Wild_with_no_win_and_closes_on_the_next_win()
    {
        var bet = Bet();
        var session = Opened(bet, forced: false);

        // A free spin that wins nothing and shows no Wild leaves the scroll as it was.
        session = After(session, "4,4,5,8,9,9,8,8,8,3,7,7,2,6,3", "2,2,5");
        Assert.Equal((false, false, false), (session.Expanded, session.NextExpanded, session.Earned));

        // One that shows a Wild and wins nothing earns the upgrade.
        session = After(session, "4,4,4,8,8,4,6,8,8,K,K,K,9,9,9", "5,10");
        Assert.Equal((false, true, true), (session.Expanded, session.NextExpanded, session.Earned));

        // The next free spin plays four, and wins, which closes it.
        session = After(session, "2,2,2,3,2,3,2,K,2,6,7,6,4,3,4", "2,10,5,2");
        Assert.Equal((true, false, false), (session.Expanded, session.NextExpanded, session.Earned));
        Assert.Equal(1_710_000, bet.Pay(LinhChauSpin.Read(Grid("2,2,2,3,2,3,2,K,2,6,7,6,4,3,4"), Multipliers("2,10,5,2"), free: true).WonCoins));

        // An upgraded free spin that wins nothing keeps the upgrade: it lasts until a win.
        session = After(session, "4,4,4,8,8,4,6,8,8,K,K,K,9,9,9", "5,10");
        session = After(session, "4,4,5,8,9,9,8,8,8,3,7,7,2,6,3", "2,2,5,10");
        Assert.Equal((true, true, false), (session.Expanded, session.NextExpanded, session.Earned));
    }

    /// <summary>A free spin carries two or three multipliers, or four on the upgraded scroll, and nothing else is a step of this game.</summary>
    [Fact]
    public void A_free_spin_carries_the_multipliers_its_scroll_gives()
    {
        var session = Opened(Bet(), forced: false);
        Assert.Throws<ArgumentException>(() => After(session, "4,4,5,8,9,9,8,8,8,3,7,7,2,6,3", "5"));
        Assert.Throws<ArgumentException>(() => After(session, "4,4,5,8,9,9,8,8,8,3,7,7,2,6,3", "2,2,5,10"));
        After(session, "4,4,5,8,9,9,8,8,8,3,7,7,2,6,3", "2,5");
        After(session, "4,4,5,8,9,9,8,8,8,3,7,7,2,6,3", "2,5,10");
    }

    /// <summary>
    /// An operator's order for the jackpot opens the round and pops on its FIRST free spin; the rest of the round is drawn as
    /// any other (docs/TINH-NANG-CHO-PHEP.md).
    /// </summary>
    [Fact]
    public void An_ordered_jackpot_pops_on_the_rounds_first_free_spin()
    {
        var game = new LinhChauGame();
        var bet = Bet();
        var random = new Xoshiro(623_1);
        var step = game.Spin(bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(LinhChauOrders.Jackpot, JackpotTier.Grand), 0), random);
        Assert.Equal(OutcomeSource.Forced, step.Source);
        Assert.Null(step.Pop);
        Assert.False(step.OrderWaits);
        Assert.Equal(PlayCommand.FreeSpin, step.Next);

        var first = game.Advance(step.State, PlayCommand.FreeSpin, 0, random)!;
        Assert.Equal(JackpotTier.Grand, first.Pop!.Tier);
        Assert.Equal(0, first.Pop.Boost);
        var session = LinhChauGame.Read(first.State);
        Assert.True(session.Popped);
        Assert.Equal(LinhChauSpin.TreesForJackpot, session.Trees);

        // The round plays on: the recorded round popped on its fifth free spin and played the other three.
        Assert.Equal(PlayCommand.FreeSpin, first.Next);
        Assert.False(session.Forced);
    }

    /// <summary>An operator's "nothing", and an auto-lose, pay nothing, light nothing and do not climb the pearl.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nothing_pays_nothing_and_moves_nothing(bool ordered)
    {
        var game = new LinhChauGame();
        var bet = Bet();
        var random = new Xoshiro(623_2);
        var levers = ordered
            ? new Cc30SlotLevers(new Cc30SlotOrder(LinhChauOrders.Nothing, null), 0)
            : new Cc30SlotLevers(null, PayRates.Scale);
        var carries = new Cc30SlotCarries(new Dictionary<int, string> { [bet.BetLevel] = """{"Pearl":2}""" });
        for (var at = 0; at < 50; at++)
        {
            var step = game.Spin(bet, carries, levers, random);
            Assert.Equal(ordered ? OutcomeSource.Forced : OutcomeSource.AutoLose, step.Source);
            Assert.Equal(0, step.Won);
            Assert.Null(step.Pop);
            Assert.Null(step.Next);
            Assert.Null(step.Carry);
            var session = LinhChauGame.Read(step.State);
            Assert.Equal(2, session.Pearl);
            Assert.Empty(session.Wins);
            Assert.DoesNotContain(Wild, session.Matrix);
        }
    }

    /// <summary>A session of this game waits for a free spin and takes nothing else.</summary>
    [Fact]
    public void A_session_takes_only_the_command_it_waits_for()
    {
        var game = new LinhChauGame();
        var random = new Xoshiro(623_3);
        var open = LinhChauGame.Opened(
            Bet(), LinhChauSpin.Draw(random, free: false), pearl: 1, lights: true, missed: false, forced: false, OutcomeSource.Forced);
        Assert.All(
            new[] { PlayCommand.NormalSpin, PlayCommand.FreeSpinOption, PlayCommand.MiniGame, PlayCommand.Respin },
            command => Assert.Null(game.Advance(open.State, command, 0, random)));
        Assert.NotNull(game.Advance(open.State, PlayCommand.FreeSpin, 0, random));

        var shut = LinhChauGame.Opened(
            Bet(), LinhChauSpin.Draw(random, free: false), pearl: 1, lights: false, missed: false, forced: false, OutcomeSource.Drawn);
        Assert.All(
            Enum.GetValues<PlayCommand>(),
            command => Assert.Null(game.Advance(shut.State, command, 0, random)));
    }

    /// <summary>The grid an operator's page draws is the step's own, with the cells its lines paid on and the trees of a pop.</summary>
    [Fact]
    public void The_page_draws_the_grid_the_step_showed()
    {
        var game = new LinhChauGame();
        var bet = Bet();
        var spin = LinhChauSpin.Read(Grid("2,6,2,8,6,3,6,9,6,6,7,6,4,5,4"), LinhChauPearl.NoMultiplier, free: false);
        var opened = LinhChauGame.Opened(bet, spin, pearl: 1, lights: true, missed: false, forced: true, OutcomeSource.Forced);
        var paid = game.ReadGrid(opened.Shown)!;
        Assert.Equal((Reels, Rows, false), (paid.Reels, paid.Rows, paid.Free));
        Assert.Equal(spin.Matrix, paid.Cells);
        Assert.Equal(spin.Lit(), paid.Lit);
        Assert.Empty(paid.Marks);
        Assert.DoesNotContain(Cc30SlotGrid.NoCell, paid.Cells);

        // A free spin that pops: its three money trees are lit, so the page shows why it popped.
        var free = game.Advance(opened.State, PlayCommand.FreeSpin, 0, new Xoshiro(623_4))!;
        var round = game.ReadGrid(free.Shown)!;
        Assert.True(round.Free);
        Assert.Equal(3, round.Cells.Count(cell => cell == LinhChauSymbols.Jackpot));
        Assert.All(
            Enumerable.Range(0, Cells).Where(cell => round.Cells[cell] == LinhChauSymbols.Jackpot),
            cell => Assert.Contains(cell, round.Lit));
    }

    /// <summary>
    /// 🔴 The measure of the return plays what the game plays: the same draws, in the same order, from the same seed. Without
    /// this, <see cref="LinhChauRtpTests"/> would measure a game of its own.
    /// </summary>
    [Fact]
    public void The_game_itself_plays_what_this_measure_plays()
    {
        const int spins = 20_000;
        var game = new LinhChauGame();
        var bet = LinhChauRtpTests.Bet();
        var pools = LinhChauGame.Pools;

        var random = new Xoshiro(848_848);
        var carries = Cc30SlotCarries.None;
        var pool = pools.Seed(JackpotTier.Grand, bet);
        long paid = 0;
        var pops = 0;
        for (var at = 0; at < spins; at++)
        {
            pool = checked(pool + pools.Contribution(JackpotTier.Grand, bet));
            var step = game.Spin(bet, carries, Cc30SlotLevers.None, random);
            while (true)
            {
                paid = checked(paid + step.Won);
                if (step.Pop is not null)
                {
                    pops++;
                    paid = checked(paid + pool);
                    pool = pools.Seed(JackpotTier.Grand, bet);
                }

                if (step.Carry is { } carry)
                {
                    carries = new Cc30SlotCarries(new Dictionary<int, string> { [bet.BetLevel] = carry });
                }

                if (step.Next is not { } next)
                {
                    break;
                }

                step = game.Advance(step.State, next, 0, random)!;
            }
        }

        var measured = LinhChauRtpTests.Measure(new Xoshiro(848_848), spins);
        Assert.Equal(measured.Pops, pops);
        Assert.Equal(measured.Rtp, (double)paid / (spins * (double)bet.TotalBet), 12);
        Assert.Equal(measured.Pearl, LinhChauGame.PearlOf(carries, bet.BetLevel));
    }

    private static LinhChauSession Opened(CoinBet bet, bool forced) =>
        LinhChauGame.Read(LinhChauGame.Opened(
            bet,
            LinhChauSpin.Read(Grid("2,6,2,8,6,3,6,9,6,6,7,6,4,5,4"), LinhChauPearl.NoMultiplier, free: false),
            pearl: 1,
            lights: true,
            missed: false,
            forced: forced,
            OutcomeSource.Forced).State);

    private static LinhChauSession After(LinhChauSession session, string grid, string multipliers) =>
        LinhChauGame.Read(LinhChauGame.FreeSpun(
            session,
            LinhChauSpin.Read(Grid(grid), Multipliers(multipliers), free: true),
            LinhChauTease.None).State);

    private static short[] Grid(string names) => [.. names.Split(',').Select(Of)];

    private static int[] Multipliers(string values) =>
        [.. values.Split(',').Select(value => int.Parse(value, System.Globalization.CultureInfo.InvariantCulture))];

    private sealed class RowsEqual : IEqualityComparer<IReadOnlyList<int>>
    {
        public bool Equals(IReadOnlyList<int>? left, IReadOnlyList<int>? right) => left is not null && right is not null && left.SequenceEqual(right);

        public int GetHashCode(IReadOnlyList<int> rows) => rows.Aggregate(17, (hash, row) => (hash * 31) + row);
    }
}
