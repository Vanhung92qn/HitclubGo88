using Games.Slots.Cc30;
using Games.Slots.Witcher;
using static Games.Slots.Tests.WitcherCells;
using static Games.Slots.Witcher.WitcherSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// The five sessions the vendor's server played for the client's tutorial (ktek_slot_9985/_frompack/TutorialDataSpin9985.json,
/// user167; docs/cong/go88/HOP-DONG-WITCHER.md §5), played again through <see cref="WitcherGame"/> with draws scripted to lay the
/// same cells: every way, count and amount must come out as that server sent it. CI has no client repository, so the recorded
/// cells and numbers are copied here.
///
/// The recording's own <c>betId</c> is the client's trial ladder (Config9985.js STEPS, keyed 2…7); the server sends its own ladder
/// in <c>mBet</c> (Director.js:325-330), so the same amounts are keyed 1…5 here: the recording's "60" (30,000) is this ladder's
/// level 4, and its "50" (100,000) is level 5, which is "50" on both.
/// </summary>
public sealed class WitcherRecordedTests
{
    private static readonly WitcherGame Game = new();

    /// <summary>The recording's "60": a spin of 30,000, a coin of 1,500.</summary>
    private static readonly CoinBet Bet30K = WitcherGame.Ladder.Of("40")!.Value;

    /// <summary>The recording's "50": a spin of 100,000, a coin of 5,000.</summary>
    private static readonly CoinBet Bet100K = WitcherGame.Ladder.Of("50")!.Value;

    [Fact]
    public void The_recordings_two_bets_are_the_amounts_the_vendors_server_charged()
    {
        Assert.Equal((30_000L, 1_500L), (Bet30K.TotalBet, Bet30K.Coin));
        Assert.Equal((100_000L, 5_000L), (Bet100K.TotalBet, Bet100K.Coin));
    }

    [Fact]
    public void Session_0_pays_six_ways_of_the_pouch_over_three_reels()
    {
        var matrix = Grid("7", "7", "J", "J", "7", "6", "7", "7", "7", "6", "8", "6", "7", "4", "10");
        var step = Play(new WitcherDraws().Paid(matrix).Swords(matrix, 6), random => Game.Spin(Bet30K, Cc30SlotLevers.None, random));
        var spin = WitcherGame.ReadShown(step.Shown).Spin!;

        Assert.Equal(matrix, spin.Matrix);
        Assert.Equal([new WayWin(Pouch, 3, 6, 12)], spin.Wins);   // payLines ["7;108000.00;3;6;12"]
        Assert.Equal(108_000, step.Won);                          // winAmount 108000
        Assert.Equal([6], spin.Swords);                           // extend.subSym1 [6]
        Assert.False(spin.PopsJackpot);
        Assert.Null(step.Pop);
        Assert.Null(step.Next);                                   // isFinished true
        Assert.Equal(OutcomeSource.Drawn, step.Source);
    }

    [Fact]
    public void Session_1_pays_nothing_and_shows_no_twin_swords()
    {
        var matrix = Grid("7", "6", "9", "8", "6", "Q", "7", "2", "8", "6", "4", "3", "10", "6", "3");
        var step = Play(new WitcherDraws().Paid(matrix).Swords(matrix), random => Game.Spin(Bet30K, Cc30SlotLevers.None, random));
        var spin = WitcherGame.ReadShown(step.Shown).Spin!;

        Assert.Empty(spin.Wins);                                  // no payLines, no winAmount
        Assert.Empty(spin.Swords);
        Assert.True(spin.IsBlank);
        Assert.Equal(0, step.Won);
        Assert.Null(step.Next);
    }

    [Fact]
    public void Session_2_pops_the_jackpot_with_the_twin_swords_on_all_five_reels()
    {
        var matrix = Grid("2", "Q", "8", "6", "7", "6", "9", "J", "9", "5", "A", "4", "4", "8", "6");
        var step = Play(
            new WitcherDraws().Paid(matrix).Swords(matrix, 0, 5, 8, 9, 13),
            random => Game.Spin(Bet100K, Cc30SlotLevers.None, random));
        var spin = WitcherGame.ReadShown(step.Shown).Spin!;

        Assert.Equal([0, 5, 8, 9, 13], spin.Swords);              // extend.subSym1 [0, 5, 8, 9, 13]
        Assert.True(spin.PopsJackpot);
        Assert.Equal(1, spin.Scatters);                           // one Scatter: it takes no free game
        Assert.False(spin.OpensFreeGame);
        Assert.Empty(spin.Wins);
        Assert.Equal(0, step.Won);                                // the lines pay nothing; the pool pays the 50,001,600
        Assert.Equal(new JackpotPop(JackpotTier.Grand, 0), step.Pop);
        Assert.Null(step.Next);

        // trialJpl "TWITCHER_JP_GRAND;50000000" after the pop: the pool goes back to 10,000 coins of the bet level.
        Assert.Equal(50_000_000, WitcherGame.Pools.Seed(JackpotTier.Grand, Bet100K));
    }

    [Fact]
    public void Session_3_pays_the_claw_and_the_jaskier_through_a_reel_of_geralt()
    {
        var matrix = Grid("K", "K", "K", "5", "5", "J", "J", "5", "6", "7", "5", "5", "6", "8", "6");
        var step = Play(new WitcherDraws().Paid(matrix).Swords(matrix), random => Game.Spin(Bet100K, Cc30SlotLevers.None, random));
        var spin = WitcherGame.ReadShown(step.Shown).Spin!;

        // payLines ["J;60000.00;3;3;4", "5;2400000.00;4;12;40"], told in the pay table's order.
        Assert.Equal([new WayWin(Jaskier, 4, 12, 40), new WayWin(Claw, 3, 3, 4)], spin.Wins);
        Assert.Equal(2_460_000, step.Won);                        // winAmount 2460000
        Assert.Empty(spin.Swords);                                // a reel Geralt fills takes none
        Assert.Null(step.Pop);
    }

    [Fact]
    public void Session_4_opens_the_free_game_and_plays_its_eight_spins_as_the_recording_has_them()
    {
        var opening = Grid("8", "7", "6", "7", "A", "5", "9", "A", "J", "4", "3", "A", "6", "2", "7");
        var paid = Play(new WitcherDraws().Paid(opening).Swords(opening), random => Game.Spin(Bet100K, Cc30SlotLevers.None, random));
        var spin = WitcherGame.ReadShown(paid.Shown).Spin!;

        Assert.Equal(3, spin.Scatters);                           // one on each of reels 2, 3 and 4
        Assert.True(spin.OpensFreeGame);
        Assert.Empty(spin.Wins);
        Assert.Equal(0, paid.Won);
        Assert.Equal(PlayCommand.FreeSpin, paid.Next);            // isFinished false
        var session = WitcherGame.Read(paid.State);
        Assert.Equal((8, 8, 2, 0), (session.FreeLeft, session.FreeTotal, session.Multiplier, session.Bar));

        // Grid, ways, fwm, fmbl, flwc and freeGameWinAmount of each free spin of the recording, in order.
        (string[] Cells, WayWin[] Wins, int Fwm, int Fmbl, int Flwc, long Total)[] recorded =
        [
            (["9", "2", "10", "J", "4", "10", "K", "K", "K", "Q", "7", "8", "K1", "8", "10"], [new WayWin(Wolf, 3, 3, 6)], 2, 1, 1, 90_000),
            (["K1", "3", "J", "3", "8", "8", "K", "K", "K", "3", "10", "Q", "8", "K1", "3"],
                [new WayWin(Renfri, 5, 27, 388), new WayWin(Scroll, 3, 12, 10)], 2, 3, 2, 53_070_000),
            (["Q", "2", "9", "10", "8", "J", "K", "K", "K", "J", "2", "2", "10", "K1", "5"], [], 3, 0, 1, 53_070_000),
            (["4", "9", "5", "9", "5", "4", "K", "K", "K", "J", "4", "Q", "5", "8", "K1"],
                [new WayWin(Sabrina, 5, 9, 188), new WayWin(Jaskier, 3, 3, 30), new WayWin(Book, 3, 3, 8)], 3, 1, 1, 62_100_000),
            (["8", "4", "K1", "2", "7", "Q", "K", "K", "K", "J", "10", "Q", "K1", "3", "K1"],
                [new WayWin(Ciri, 3, 9, 88), new WayWin(Pouch, 3, 9, 12), new WayWin(Caltrop, 5, 54, 8)], 4, 0, 3, 68_760_000),
            (["6", "8", "7", "4", "7", "5", "K", "K", "K", "6", "J", "J", "10", "10", "5"], [new WayWin(Pouch, 3, 3, 12)], 4, 0, 0, 68_940_000),
            (["6", "2", "10", "4", "7", "4", "K", "K", "K", "Q", "2", "Q", "K1", "4", "4"], [], 4, 1, 1, 68_940_000),
            (["10", "Q", "10", "6", "2", "J", "K", "K", "K", "Q", "3", "Q", "K1", "6", "K1"], [], 4, 3, 2, 68_940_000),
        ];

        var state = paid.State;
        for (var at = 0; at < recorded.Length; at++)
        {
            var (names, wins, fwm, fmbl, flwc, total) = recorded[at];
            var cells = Grid(names);
            var step = Play(new WitcherDraws().Free(cells), random => Game.Advance(state, PlayCommand.FreeSpin, 0, random))!;
            var free = WitcherGame.ReadShown(step.Shown).Free!;

            Assert.Equal(cells, free.Matrix);
            Assert.Equal(wins, free.Wins);
            Assert.Equal((fwm, fmbl, flwc), (free.MultiplierAfter, free.BarAfter, free.Landed));
            Assert.Equal(7 - at, free.Left);                      // freeGameRemain 7, 6 … 0
            Assert.Equal(Bet100K.Pay(wins.Sum(win => win.Coins)), step.Won);
            Assert.Equal(total, Bet100K.Pay(WitcherGame.Read(step.State).FreeWonCoins));
            Assert.Equal(at == recorded.Length - 1 ? null : PlayCommand.FreeSpin, step.Next);
            Assert.Null(step.Pop);                                // a free spin never pops
            state = step.State;
        }

        Assert.Equal(68_940_000, Bet100K.Pay(WitcherGame.Read(state).FreeWonCoins));
        Assert.Null(Game.Advance(state, PlayCommand.FreeSpin, 0, new WitcherExactly([])));
    }

    /// <summary>
    /// The multiplier a way is told with is the one the wilds of Triss and Yennefer stood for on the spin, not the one the bar
    /// rose to: the recording's fifth free spin fills the bar to a multiplier of four while telling its three ways at three.
    /// </summary>
    [Fact]
    public void A_way_is_told_with_the_multiplier_of_its_own_spin_not_of_the_next()
    {
        var cells = Grid("8", "4", "K1", "2", "7", "Q", "K", "K", "K", "J", "10", "Q", "K1", "3", "K1");
        var free = WitcherFreeSpin.Read(cells, multiplier: 3, bar: 1, left: 3);

        Assert.Equal(4, free.MultiplierAfter);
        Assert.Equal(0, free.BarAfter);
        Assert.Equal(3, free.Multiplier);
        Assert.All(free.Wins, win => Assert.True(free.Multiplied(win)));  // payLines "…;3.0" on all three
    }

    /// <summary>A way that takes no wild of Triss and Yennefer is told at one, whatever the bar stands at.</summary>
    [Fact]
    public void A_way_that_takes_no_magic_wild_is_told_at_one()
    {
        var cells = Grid("6", "8", "7", "4", "7", "5", "K", "K", "K", "6", "J", "J", "10", "10", "5");
        var free = WitcherFreeSpin.Read(cells, multiplier: 4, bar: 0, left: 2);

        Assert.Equal([new WayWin(Pouch, 3, 3, 12)], free.Wins);   // payLines ["7;180000.00;3;3;12;1.0"]
        Assert.False(free.Multiplied(free.Wins[0]));
    }

    private static T Play<T>(WitcherDraws draws, Func<IRandomSource, T> play)
    {
        ArgumentNullException.ThrowIfNull(draws);
        var scripted = draws.ToArray();
        var random = new WitcherExactly(scripted);
        var result = play(random);
        Assert.True(random.Spent, $"The rules took {random.Taken} of the {scripted.Length} scripted draws.");
        return result;
    }
}
