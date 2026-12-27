using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.CungHyPhatTai;
using static Games.Slots.CungHyPhatTai.CungHyPhatTaiSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// Cung Hỷ Phát Tài read against the client itself: the five spins recorded in the bundle's own
/// _frompack/TutorialData9968.json, the two jackpot cells the normal round cannot reach, and the one order that reaches one.
/// </summary>
public sealed class CungHyPhatTaiRulesTests
{
    /// <summary>
    /// Every spin of the recorded session, replayed through the rules: the grid exactly as the wire carried it (by reel, three
    /// cells a reel, row 0 at the top), the bonus bar and the multiplier the same frame told, and then the lines and the coins
    /// the frame itself paid. A pay table, a line table, a reading order or a credit rule that is off by anything fails here.
    /// </summary>
    /// <param name="wire">The frame's <c>matrix</c>, cell by cell.</param>
    /// <param name="bar">The frame's <c>bRoll</c>.</param>
    /// <param name="multiplier">The frame's <c>mul</c>.</param>
    /// <param name="free">Whether the frame was a <c>freeGameResult</c>.</param>
    /// <param name="lines">The frame's <c>pLines</c>, as "line;run;symbol", in its own order.</param>
    /// <param name="lineCoins">What those lines came to in coins: the frame's <c>wAmt</c> less its <c>crAmt</c>, over the bet level's coin.</param>
    /// <param name="creditCoins">The frame's <c>crAmt</c>.</param>
    [Theory]
    // [0][0], betId "40": three lines of the sceptre, wAmt 60,000 at coin 2,000 = 30 coins, no Gong.
    [InlineData("7,5,4,9,5,Q,3,5,7,Q,4,2,2,7,5", "200,JP,FR,JP,100", 1, false, "1;3;5|40;3;5|41;3;5", 30, 0)]
    // [1][3]: stacks on reel 0 (with the Gong) and reel 4; bar cell 0 is 1,000 and mul is 1, so crAmt is 1,000.
    [InlineData("K,K,L,2,Q,5,Q,6,8,4,Q,7,K,K,K", "1000,JP,500,JP,250", 1, true, "5;5;Q|12;5;Q|16;5;Q|37;3;Q|44;3;Q", 85, 1_000)]
    // [1][4]: the Gong on reel 4 over a cell of 500, mul 4 → 2,000; a full line of the sceptre pays 100.
    [InlineData("5,7,7,4,7,5,7,5,7,5,3,Q,K,K,L", "1250,JP,100,JP,500", 4, true, "5;3;7|13;3;7|16;3;7|17;3;7|26;3;5|32;5;5|37;3;7|45;3;7", 140, 2_000)]
    // [1][7]: the Gong on reel 0 over a cell of 1,000, mul 2 → 2,000.
    [InlineData("K,L,K,2,6,4,4,5,6,3,4,2,3,5,2", "1000,JP,750,JP,400", 2, true, "4;3;6|13;3;6|17;3;6|18;3;4|21;3;4|23;3;4|35;4;4|36;3;6|42;4;4|45;3;6|47;4;4", 160, 2_000)]
    // [1][8]: no Gong at all, so no credits — wAmt 450,000 at coin 10,000 is 45 coins of lines alone.
    [InlineData("6,4,Q,2,Q,4,4,5,6,3,4,2,3,5,2", "500,JP,1000,JP,300", 1, true, "21;3;4|35;4;4", 45, 0)]
    public void A_recorded_spin_reads_as_its_own_frame_told_it(
        string wire, string bar, int multiplier, bool free, string lines, long lineCoins, long creditCoins)
    {
        var spin = CungHyPhatTaiSpin.Read(Matrix(wire), Bar(bar), multiplier, free);

        Assert.Equal(lines, string.Join('|', spin.Wins.Select(win =>
            string.Create(CultureInfo.InvariantCulture, $"{win.Line};{win.Run};{NameOf(win.Symbol)}"))));
        Assert.Equal(lineCoins, spin.LineCoins);
        Assert.Equal(creditCoins, spin.CreditCoins);
        Assert.Equal(lineCoins + creditCoins, spin.WonCoins);
    }

    /// <summary>
    /// The recorded free spin that reached the jackpot: its Gong landed on reel 2, whose bar cell was "JP", and the frame owed
    /// one spin of the wheel (<c>bg</c> 1) while paying 500,000 of lines alone at coin 10,000.
    /// </summary>
    [Fact]
    public void The_recorded_free_spin_that_reached_the_jackpot_owes_one_spin_of_the_wheel()
    {
        var spin = CungHyPhatTaiSpin.Read(
            Matrix("5,2,4,4,Q,6,L,K,K,5,9,Q,2,7,9"), Bar("FR,JP,JP,JP,300"), 1, free: true);

        Assert.Equal([2], spin.GongReels);
        Assert.Equal(1, spin.WheelsWon);
        Assert.Equal(0, spin.FreeSpinsWon);
        Assert.Equal(0, spin.CreditCoins);
        Assert.Equal(50, spin.LineCoins);
    }

    /// <summary>
    /// The recorded paid spin that opened the free round: its Gong landed on reel 2 over "FR", and the frame gave ten free
    /// spins (<c>fg</c> 10) and paid nothing besides.
    /// </summary>
    [Fact]
    public void The_recorded_paid_spin_that_opened_the_free_round_gives_ten()
    {
        var spin = CungHyPhatTaiSpin.Read(
            Matrix("7,8,4,9,6,Q,K,L,K,Q,4,2,2,7,5"), Bar("100,JP,FR,JP,100"), 1, free: false);

        Assert.Equal([2], spin.GongReels);
        Assert.Equal(CungHyPhatTaiSpin.FreeSpinsGranted, spin.FreeSpinsWon);
        Assert.Equal(0, spin.WonCoins);
        Assert.Equal(0, spin.WheelsWon);
    }

    /// <summary>A free spin's Gong on the free cell retriggers two, where a paid spin's gives ten.</summary>
    [Fact]
    public void A_free_spin_retriggers_two_where_a_paid_spin_gives_ten()
    {
        const string Wire = "K,K,L,2,Q,5,Q,6,8,4,Q,7,8,9,2";
        const string TheBar = "FR,JP,500,JP,250";
        Assert.Equal(CungHyPhatTaiSpin.FreeSpinsGranted, CungHyPhatTaiSpin.Read(Matrix(Wire), Bar(TheBar), 1, free: false).FreeSpinsWon);
        Assert.Equal(CungHyPhatTaiSpin.FreeSpinsRetriggered, CungHyPhatTaiSpin.Read(Matrix(Wire), Bar(TheBar), 1, free: true).FreeSpinsWon);
    }

    /// <summary>
    /// 🔴 The normal round never reaches a jackpot. Two things keep it out, and both are checked here over a quarter of a
    /// million paid spins: a paid spin stacks reels 0, 2 and 4 only, so its Gong never lands over a locked cell; and a paid
    /// spin's three open cells are drawn from a bag that holds no jackpot at all.
    /// </summary>
    [Fact]
    public void The_normal_round_never_reaches_a_jackpot()
    {
        var random = new Xoshiro(629_1);
        var gongs = 0;
        for (var at = 0; at < 250_000; at++)
        {
            var matrix = CungHyPhatTaiReels.DrawPaid(random);
            var bar = CungHyPhatTaiReels.DrawPaidBar(random);
            var spin = CungHyPhatTaiSpin.Read(matrix, bar, CungHyPhatTaiReels.PaidMultiplier, free: false);
            gongs += spin.GongReels.Count;
            Assert.Equal(0, spin.WheelsWon);
            foreach (var reel in spin.GongReels)
            {
                Assert.True(CungHyPhatTaiReels.IsPaidStackReel(reel));
                Assert.False(CungHyPhatTaiBar.IsLocked(reel));
            }
        }

        // The count proves the sweep saw what it was looking at, and not an empty board (CLAUDE.md §4).
        Assert.InRange(gongs, 15_000, 30_000);
        Assert.DoesNotContain(CungHyPhatTaiBar.Jackpot, CungHyPhatTaiReels.PaidBar.Select(entry => entry.Cell));
    }

    /// <summary>The two cells the client locks are the jackpot on every bar, paid and free alike.</summary>
    [Fact]
    public void The_two_locked_cells_are_always_the_jackpot()
    {
        var random = new Xoshiro(629_2);
        for (var at = 0; at < 2_000; at++)
        {
            foreach (var bar in new[] { CungHyPhatTaiReels.DrawPaidBar(random), CungHyPhatTaiReels.DrawFreeBar(random) })
            {
                Assert.Equal(CungHyPhatTaiBar.Cells, bar.Length);
                Assert.Equal(CungHyPhatTaiBar.Jackpot, bar[1]);
                Assert.Equal(CungHyPhatTaiBar.Jackpot, bar[3]);
            }
        }
    }

    /// <summary>
    /// The auto-lose ends the whole session, not only the first grid: a blank paid spin collects nothing, so it opens no free
    /// round and owes no spin of the wheel, and the session is finished the moment it is written.
    /// </summary>
    [Fact]
    public void The_auto_lose_leaves_no_free_round_and_no_wheel()
    {
        var game = new CungHyPhatTaiGame();
        var random = new Xoshiro(629_3);
        var bet = CungHyPhatTaiRtpTests.Bet();
        for (var at = 0; at < 500; at++)
        {
            var step = game.Spin(bet, new Cc30SlotLevers(null, PayRates.Scale), random);
            var session = CungHyPhatTaiGame.Read(step.State).Session;

            Assert.Equal(OutcomeSource.AutoLose, step.Source);
            Assert.Equal(0, step.Won);
            Assert.Null(step.Pop);
            Assert.Null(step.Next);
            Assert.Equal(CungHyPhatTaiPhase.Finished, session.Phase);
            Assert.Equal(0, session.FreeTotal);
            Assert.Equal(0, session.WheelsTotal);
            Assert.Empty(CungHyPhatTaiGame.ReadShown(step.Shown).Spin!.GongReels);
        }
    }

    /// <summary>
    /// An operator's jackpot: the paid spin opens the free round, the first free spin of it lands the Gong on a locked cell,
    /// and the wheel that turns when the free spins are done pops the tier ordered — not one drawn.
    /// </summary>
    [Theory]
    [InlineData(JackpotTier.Mini)]
    [InlineData(JackpotTier.Minor)]
    [InlineData(JackpotTier.Major)]
    [InlineData(JackpotTier.Grand)]
    public void An_ordered_jackpot_pops_the_tier_it_names(JackpotTier tier)
    {
        var game = new CungHyPhatTaiGame();
        var random = new Xoshiro((ulong)(629_4 + (int)tier));
        var bet = CungHyPhatTaiRtpTests.Bet();
        var order = new Cc30SlotOrder(CungHyPhatTaiOrders.Jackpot, tier);
        Assert.True(game.Fits(order, bet));

        var step = game.Spin(bet, new Cc30SlotLevers(order, 0), random);
        Assert.Equal(OutcomeSource.Forced, step.Source);
        Assert.False(step.OrderWaits);
        Assert.Equal(PlayCommand.FreeSpin, step.Next);
        Assert.Null(step.Pop);

        var pops = new List<JackpotTier>();
        for (var at = 0; step.Next is { } next; at++)
        {
            Assert.True(at < 200, "The ordered session should end well inside two hundred steps.");
            step = game.Advance(step.State, next, 1, random)!;
            Assert.NotNull(step);
            if (step.Pop is { } pop)
            {
                pops.Add(pop.Tier);
            }
        }

        Assert.Equal(tier, pops[0]);
        var session = CungHyPhatTaiGame.Read(step.State).Session;
        Assert.Equal(CungHyPhatTaiPhase.Finished, session.Phase);
        Assert.Equal(tier, session.Popped[0]);
        Assert.Null(CungHyPhatTaiGame.Read(step.State).Forced);
    }

    /// <summary>
    /// 🔴 The wheel draws its tier once, in the step that pops, and writes it into both the state it keeps and what it shows.
    /// A player who leaves and comes back, or whose command reaches the server twice, reads that tier back off the step already
    /// written: the wheel never draws a second one.
    /// </summary>
    [Fact]
    public void The_wheel_keeps_the_tier_it_drew()
    {
        var bet = CungHyPhatTaiRtpTests.Bet();
        var held = CungHyPhatTaiGame.Read(CungHyPhatTaiGame.Opened(
            bet,
            CungHyPhatTaiSpin.Read(Matrix("7,8,4,9,6,Q,K,L,K,Q,4,2,2,7,5"), Bar("100,JP,FR,JP,100"), 1, free: false),
            forced: null,
            OutcomeSource.Drawn).State);
        Assert.Equal(CungHyPhatTaiPhase.FreeRound, held.Session.Phase);

        // The recorded free spin that reached the jackpot, then nine that reach nothing: the round ends owing one wheel.
        var reaches = CungHyPhatTaiSpin.Read(Matrix("5,2,4,4,Q,6,L,K,K,5,9,Q,2,7,9"), Bar("FR,JP,JP,JP,300"), 1, free: true);
        var quiet = CungHyPhatTaiSpin.Read(Matrix("6,4,Q,2,Q,4,4,5,6,3,4,2,3,5,2"), Bar("500,JP,1000,JP,300"), 1, free: true);
        held = CungHyPhatTaiGame.Read(CungHyPhatTaiGame.FreeSpun(held, reaches).State);
        for (var at = 0; at < 9; at++)
        {
            Assert.Equal(CungHyPhatTaiPhase.FreeRound, held.Session.Phase);
            held = CungHyPhatTaiGame.Read(CungHyPhatTaiGame.FreeSpun(held, quiet).State);
        }

        Assert.Equal(CungHyPhatTaiPhase.Wheel, held.Session.Phase);
        Assert.Equal(1, held.Session.WheelsLeft);

        var turned = CungHyPhatTaiGame.Turned(held, new Xoshiro(629_5));
        var tier = turned.Pop!.Tier;

        // The tier the wheel drew is in what the step shows AND in the state it leaves: a resend reads it, and draws nothing.
        Assert.Equal(tier, CungHyPhatTaiGame.ReadShown(turned.Shown).Wheel);
        Assert.Equal([tier], CungHyPhatTaiGame.Read(turned.State).Session.Popped);
        Assert.Equal(0, turned.Won);
        Assert.Null(turned.Next);
        Assert.Equal(CungHyPhatTaiPhase.Finished, CungHyPhatTaiGame.Read(turned.State).Session.Phase);
    }

    /// <summary>An ordered wheel pops the tier the order names, whatever the draw would have said.</summary>
    [Fact]
    public void An_ordered_wheel_reads_its_tier_off_the_order_and_not_the_draw()
    {
        var game = new CungHyPhatTaiGame();
        var random = new Xoshiro(629_9);
        var bet = CungHyPhatTaiRtpTests.Bet();
        var step = game.Spin(bet, new Cc30SlotLevers(new Cc30SlotOrder(CungHyPhatTaiOrders.Jackpot, JackpotTier.Major), 0), random);
        while (step.Next is PlayCommand.FreeSpin)
        {
            step = game.Advance(step.State, PlayCommand.FreeSpin, 0, random)!;
        }

        Assert.Equal(PlayCommand.MiniGame, step.Next);
        var before = step.State;
        var turned = game.Advance(before, PlayCommand.MiniGame, 1, random)!;
        var again = game.Advance(before, PlayCommand.MiniGame, 1, new Xoshiro(1))!;

        Assert.Equal(JackpotTier.Major, turned.Pop!.Tier);
        Assert.Equal(turned.Pop!.Tier, again.Pop!.Tier);
        Assert.Equal(turned.Shown, again.Shown);
    }

    /// <summary>The bets the client names: its <c>betId</c> is the bet level's key and the one extra level's, "11" to "61".</summary>
    [Theory]
    [InlineData("11", 1, 1_000)]
    [InlineData("21", 2, 5_000)]
    [InlineData("31", 3, 25_000)]
    [InlineData("41", 4, 100_000)]
    [InlineData("51", 5, 500_000)]
    [InlineData("61", 6, 1_000_000)]
    public void A_bet_id_of_the_client_names_a_bet(string betId, int betLevel, long totalBet)
    {
        var bet = CungHyPhatTaiGame.Ladder.Of(betId);

        Assert.NotNull(bet);
        Assert.Equal(betLevel, bet!.Value.BetLevel);
        Assert.Equal(totalBet, bet.Value.TotalBet);
        Assert.Equal(CungHyPhatTaiSymbols.Lines, bet.Value.Coins);
        Assert.Equal(betId, bet.Value.Id);
    }

    /// <summary>
    /// The pools take the same share of every bet, to the coin: the shares are whole tenths of a percent and the smallest bet is
    /// 1,000, so no level loses a coin to the rounding, and a measure taken at one level is the measure of all six.
    /// </summary>
    [Fact]
    public void Every_bet_level_feeds_and_seeds_its_pools_in_the_same_proportion()
    {
        foreach (var bet in CungHyPhatTaiGame.Ladder.All)
        {
            Assert.Equal(CungHyPhatTaiSymbols.Lines, bet.Coins);
            Assert.Equal(bet.Coin * CungHyPhatTaiSymbols.Lines, bet.TotalBet);
            foreach (var tier in CungHyPhatTaiGame.Pools.Tiers)
            {
                var share = CungHyPhatTaiGame.Pools.ContributionBp(tier);
                Assert.Equal(bet.TotalBet * share / PayRates.Scale, CungHyPhatTaiGame.Pools.Contribution(tier, bet));
                Assert.Equal(0, bet.TotalBet * share % PayRates.Scale);
                Assert.Equal(CungHyPhatTaiGame.Pools.SeedCoins(tier) * bet.Coin, CungHyPhatTaiGame.Pools.Seed(tier, bet));
            }
        }

        // The recorded pop: FTGONG_JP_5_GRAND paid 1,000,002,500, a seed of 100,000 coins of bet level 5 plus 2,500 fed on top.
        var level5 = CungHyPhatTaiGame.Ladder.At(5, 1)!.Value;
        Assert.Equal(1_000_000_000, CungHyPhatTaiGame.Pools.Seed(JackpotTier.Grand, level5));
        Assert.Equal(2_500, CungHyPhatTaiGame.Pools.Contribution(JackpotTier.Grand, level5));
    }

    internal static short[] Matrix(string wire) => [.. wire.Split(',').Select(CungHyPhatTaiSymbols.Of)];

    internal static int[] Bar(string wire) => [.. wire.Split(',').Select(CungHyPhatTaiBar.Of)];
}
