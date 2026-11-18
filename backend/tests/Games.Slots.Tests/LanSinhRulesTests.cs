using Games.Slots.Cc30;
using Games.Slots.LanSinh;
using static Games.Slots.LanSinh.LanSinhSymbols;

namespace Games.Slots.Tests;

/// <summary>Lân Sinh Phú Quý's rules as approved (docs/THIET-KE-SLOT-CC30-WAYS.md §3, LS1-LS11), beyond the recorded session.</summary>
public sealed class LanSinhRulesTests
{
    private static readonly LanSinhGame Game = new();

    private static readonly CoinBet Bet = LanSinhGame.Ladder.Of("50")!.Value;

    private static Cc30SlotLevers Order(short kind, JackpotTier? tier = null) => new(new Cc30SlotOrder(kind, tier), 0);

    [Theory]
    [InlineData(LanSinhOrders.FreeSpins8, 3, 8)]
    [InlineData(LanSinhOrders.FreeSpins12, 4, 12)]
    [InlineData(LanSinhOrders.FreeSpins20, 5, 20)]
    public void An_order_of_free_spins_runs_the_scatter_exactly_so_far_and_opens_nothing_else(short kind, int reels, int spins)
    {
        var random = new Xoshiro((ulong)kind);
        for (var draw = 0; draw < 2_000; draw++)
        {
            var step = Game.Spin(Bet, Cc30SlotCarries.None, Order(kind), random);
            var shown = LanSinhGame.ReadShown(step.Shown);
            Assert.Equal(reels, shown.Spin!.ScatterReels);
            Assert.Equal(spins, shown.Spin.FreeSpinsWon);
            Assert.False(shown.Spin.Envelopes);
            Assert.Equal((PlayCommand?)PlayCommand.FreeSpin, step.Next);
            Assert.Equal(OutcomeSource.Forced, step.Source);
        }
    }

    [Theory]
    [InlineData(JackpotTier.Mini)]
    [InlineData(JackpotTier.Minor)]
    [InlineData(JackpotTier.Major)]
    [InlineData(JackpotTier.Grand)]
    public void An_order_of_li_xi_opens_it_on_a_wild_and_the_board_is_won_with_its_tier(JackpotTier tier)
    {
        var random = new Xoshiro(100 + (ulong)tier);
        for (var draw = 0; draw < 500; draw++)
        {
            var step = Game.Spin(Bet, Cc30SlotCarries.None, Order(LanSinhOrders.Envelopes, tier), random);
            var shown = LanSinhGame.ReadShown(step.Shown);
            Assert.True(shown.Spin!.Envelopes);
            Assert.True(shown.Spin.Wilds > 0);
            Assert.Equal(PlayCommand.MiniGame, step.Next);
            Assert.Equal(tier, shown.After.Envelopes!.Board.Winner);
            Assert.True(LuckyEnvelopes.Fits(shown.After.Envelopes.Board));
            Assert.Equal(LanSinhCarry.Starting, shown.After.Lion);             // the spin that opens Lì Xì empties the Lân
        }
    }

    [Fact]
    public void Nothing_and_the_auto_lose_pay_nothing_and_open_nothing()
    {
        var random = new Xoshiro(5);
        for (var draw = 0; draw < 2_000; draw++)
        {
            var ordered = Game.Spin(Bet, Cc30SlotCarries.None, Order(LanSinhOrders.Nothing), random);
            var lost = Game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(null, PayRates.Scale), random);
            foreach (var step in new[] { ordered, lost })
            {
                Assert.Equal(0, step.Won);
                Assert.Null(step.Pop);
                Assert.Null(step.Next);
                Assert.True(LanSinhGame.ReadShown(step.Shown).Spin!.IsBlank);
            }

            Assert.Equal(OutcomeSource.AutoLose, lost.Source);
        }
    }

    [Fact]
    public void An_order_fits_a_bet_of_the_game_with_a_tier_for_li_xi_only()
    {
        Assert.True(Game.Fits(new Cc30SlotOrder(LanSinhOrders.Envelopes, JackpotTier.Grand), Bet));
        Assert.False(Game.Fits(new Cc30SlotOrder(LanSinhOrders.Envelopes, null), Bet));
        Assert.True(Game.Fits(new Cc30SlotOrder(LanSinhOrders.FreeSpins20, null), Bet));
        Assert.False(Game.Fits(new Cc30SlotOrder(LanSinhOrders.FreeSpins8, JackpotTier.Mini), Bet));
        Assert.True(Game.Fits(new Cc30SlotOrder(LanSinhOrders.Nothing, null), Bet));
        Assert.False(Game.Fits(new Cc30SlotOrder(6, null), Bet));
        Assert.False(Game.Fits(new Cc30SlotOrder(LanSinhOrders.Nothing, null), new CoinBet(5, 0, 999, 20)));
    }

    [Fact]
    public void A_board_is_won_by_its_drawn_tier_and_each_pick_reveals_the_next_tier_once()
    {
        var random = new Xoshiro(12);
        foreach (var tier in LanSinhGame.Pools.Tiers)
        {
            for (var draw = 0; draw < 1_000; draw++)
            {
                var board = LuckyEnvelopes.Draw(tier, random);
                Assert.True(LuckyEnvelopes.Fits(board));
                Assert.Equal(tier, board.Winner);
                Assert.InRange(board.Reveals.Count, 3, 9);
            }
        }

        var state = LuckyEnvelopes.Open(new EnvelopeBoard(JackpotTier.Grand, [JackpotTier.Grand, JackpotTier.Grand, JackpotTier.Grand]));
        var first = LuckyEnvelopes.Pick(state, 11)!;
        Assert.Null(LuckyEnvelopes.Pick(first.After, 11));                    // open already
        Assert.Null(LuckyEnvelopes.Pick(first.After, 12));                    // no such envelope
        var won = LuckyEnvelopes.Pick(LuckyEnvelopes.Pick(first.After, 0)!.After, 3)!;
        Assert.True(won.Won);
        Assert.Null(LuckyEnvelopes.Pick(won.After, 4));                       // the pick is over
        Assert.Equal(1_000, won.After.ExtraCoins(JackpotTier.Grand));         // two extras, the third adds none
        Assert.Equal(1_000, LuckyEnvelopes.BoostCoins(JackpotTier.Grand));
        Assert.False(LuckyEnvelopes.Fits(new EnvelopeBoard(JackpotTier.Mini, [JackpotTier.Mini, JackpotTier.Major, JackpotTier.Major, JackpotTier.Major])));
    }

    [Fact]
    public void A_paid_spin_that_opens_both_plays_li_xi_first_then_its_free_spins()
    {
        var random = new Xoshiro(2);
        var run = LanSinhSpin.DrawScatterRun(3, free: false, random);
        var spin = LanSinhSpin.Read(run.Stopped, run.Stack, run.Turns, free: false, envelopes: true);
        var step = LanSinhGame.Opened(Bet, LanSinhCarry.Starting, spin, JackpotTier.Major, OutcomeSource.Forced, random);
        Assert.Equal(PlayCommand.MiniGame, step.Next);
        var session = LanSinhGame.Read(step.State);
        Assert.Equal(new LanSinhFree(8, 8, 0), session.Free);

        foreach (var _ in session.Envelopes!.Board.Reveals)
        {
            step = LanSinhGame.Picked(session, LuckyEnvelopes.Pick(session.Envelopes!, session.Envelopes!.Closed[0])!);
            session = LanSinhGame.Read(step.State);
        }

        Assert.Equal(new JackpotPop(JackpotTier.Major, Bet.Pay(500)), step.Pop);
        Assert.Equal(PlayCommand.FreeSpin, step.Next);
        Assert.Equal(LanSinhPhase.FreeGame, session.Phase);
    }

    [Fact]
    public void Li_xi_on_the_last_free_spin_finishes_the_session_once_it_is_won()
    {
        var random = new Xoshiro(3);
        var session = new LanSinhSession(5, LanSinhPhase.FreeGame, new short[20], null, new LanSinhFree(1, 8, 40), null, null, null, LanSinhCarry.Starting);
        var spin = LanSinhSpin.Read(LanSinhSpin.DrawBlank(free: true, random).Stopped, null, [], free: true, envelopes: true);
        var step = LanSinhGame.Played(session, spin, random);
        Assert.Equal(PlayCommand.MiniGame, step.Next);
        session = LanSinhGame.Read(step.State);
        Assert.Equal(0, session.Free!.Left);
        while (step.Next == PlayCommand.MiniGame)
        {
            step = LanSinhGame.Picked(session, LuckyEnvelopes.Pick(session.Envelopes!, session.Envelopes!.Closed[^1])!);
            session = LanSinhGame.Read(step.State);
        }

        Assert.NotNull(step.Pop);
        Assert.Null(step.Next);
        Assert.Equal(LanSinhPhase.Finished, session.Phase);
    }

    [Fact]
    public void A_free_spins_scatter_run_adds_five_spins_whatever_its_length()
    {
        var random = new Xoshiro(55);
        foreach (var reels in new[] { 3, 4, 5 })
        {
            var run = LanSinhSpin.DrawScatterRun(reels, free: false, random);
            var spin = LanSinhSpin.Read(run.Stopped, null, run.Turns, free: true, envelopes: false);
            var session = new LanSinhSession(5, LanSinhPhase.FreeGame, new short[20], null, new LanSinhFree(3, 8, 0), null, null, null, LanSinhCarry.Starting);
            var after = LanSinhGame.Read(LanSinhGame.Played(session, spin, random).State).Free!;
            Assert.Equal((7, 13), (after.Left, after.Total));                  // 3 − 1 + 5, 8 + 5
        }
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(29, 0)]
    [InlineData(30, 1)]
    [InlineData(99, 1)]
    [InlineData(100, 2)]
    [InlineData(250, 3)]
    [InlineData(10_000, 3)]
    public void The_lion_shows_a_level_for_the_wilds_its_bet_level_gathered(int wilds, int level) =>
        Assert.Equal(level, new LanSinhCarry(wilds).Level);

    [Fact]
    public void A_bet_level_carries_its_wilds_from_session_to_session_and_li_xi_empties_it()
    {
        var random = new Xoshiro(30);
        var carries = new Dictionary<int, string>();
        var gathered = 0;
        for (var paid = 0; paid < 3_000; paid++)
        {
            var step = Game.Spin(Bet, new Cc30SlotCarries(carries), Cc30SlotLevers.None, random);
            var spin = LanSinhGame.ReadShown(step.Shown).Spin!;
            gathered = spin.Envelopes ? 0 : gathered + spin.Wilds;
            if (step.Carry is { } carry)
            {
                carries[Bet.BetLevel] = carry;
            }

            Assert.Equal(gathered, LanSinhGame.CarryOf(new Cc30SlotCarries(carries), Bet.BetLevel).Wilds);
            Assert.Equal(0, LanSinhGame.CarryOf(new Cc30SlotCarries(carries), 6).Wilds);
        }
    }

    [Fact]
    public void Every_session_drawn_plays_to_its_end_through_the_game()
    {
        var random = new Xoshiro(330);
        var envelopes = 0;
        var frees = 0;
        for (var paid = 0; paid < 20_000; paid++)
        {
            var step = Game.Spin(Bet, Cc30SlotCarries.None, Cc30SlotLevers.None, random);
            var steps = 1;
            var pops = 0;
            var picks = 0;
            frees += step.Next == PlayCommand.FreeSpin ? 1 : 0;
            while (step.Next is { } next)
            {
                var session = LanSinhGame.Read(step.State);
                Assert.Null(Game.Advance(step.State, next == PlayCommand.FreeSpin ? PlayCommand.MiniGame : PlayCommand.FreeSpin, 0, random));
                var argument = next == PlayCommand.MiniGame ? session.Envelopes!.Closed[random.NextBelow(session.Envelopes.Closed.Count)] : 0;
                step = Game.Advance(step.State, next, argument, random)!;
                Assert.True(step.Won >= 0);
                pops += step.Pop is null ? 0 : 1;
                picks += next == PlayCommand.MiniGame ? 1 : 0;
                Assert.True(++steps < 2_000, "A session ends.");
            }

            envelopes += pops;
            Assert.True(pops == 0 || picks >= 3);
            Assert.Equal(LanSinhPhase.Finished, LanSinhGame.Read(step.State).Phase);
        }

        Assert.True(envelopes > 0 && frees > 0, "The run met both features.");
    }

    [Fact]
    public void A_turned_wild_fills_its_reel_with_gold_and_the_gold_never_stands_for_the_scatter()
    {
        var stopped = new short[20];
        Array.Fill(stopped, Nine);
        stopped[0] = Scatter;
        stopped[4] = Scatter;
        stopped[10] = Wild;
        var spin = LanSinhSpin.Read(stopped, null, [new WildTurn(10, true)], free: false, envelopes: false);
        Assert.Equal([GoldWild, GoldWild, PurpleWild, GoldWild], spin.Matrix.Skip(8).Take(4));
        Assert.Equal(3, spin.ScatterReels);                                    // the purple Wild stands for it
        Assert.Equal(4, spin.Wilds);

        spin = LanSinhSpin.Read(stopped, null, [new WildTurn(10, false)], free: false, envelopes: false);
        Assert.Equal(3, spin.ScatterReels);                                    // so does the red one
        stopped[10] = GoldWild;
        spin = LanSinhSpin.Read(stopped, null, [], free: false, envelopes: false);
        Assert.Equal(0, spin.ScatterReels);                                    // the gold does not: a run of two pays nothing
        Assert.Throws<ArgumentException>(() => LanSinhSpin.Read(stopped, null, [new WildTurn(9, true)], free: false, envelopes: false));
    }
}
