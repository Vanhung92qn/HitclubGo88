using Games.Slots.Cc30;
using Games.Slots.SonTinhThuyTinh;
using static Games.Slots.SonTinhThuyTinh.SonTinhThuyTinhSymbols;
using static Games.Slots.Tests.SonTinhThuyTinhCells;

namespace Games.Slots.Tests;

/// <summary>
/// The three sessions the vendor's server played for the client's tutorial (ktek_slot_9999/_frompack/TutorialData9999b.json,
/// game_user2), played again through <see cref="SonTinhThuyTinhGame"/> with the same cells laid by hand: every line, count and
/// amount must come out as that server sent it. CI has no client repository, so the recorded cells and numbers are copied here,
/// each test naming the frame it is taken from.
///
/// The recording stakes <c>betValuePerLine</c> 2,500 and 25,000, which are bet levels 5 and 6 of this ladder.
/// </summary>
public sealed class SonTinhThuyTinhRecordedTests
{
    /// <summary>The recording's betValuePerLine 2,500: a spin of 50,000.</summary>
    private static readonly CoinBet Bet50K = SonTinhThuyTinhGame.Ladder.Of("50")!.Value;

    /// <summary>The recording's betValuePerLine 25,000: a spin of 500,000.</summary>
    private static readonly CoinBet Bet500K = SonTinhThuyTinhGame.Ladder.Of("60")!.Value;

    [Fact]
    public void The_recordings_two_bets_are_the_amounts_the_vendors_server_charged()
    {
        Assert.Equal((50_000L, 2_500L, 20), (Bet50K.TotalBet, Bet50K.Coin, Bet50K.Coins));
        Assert.Equal((500_000L, 25_000L, 20), (Bet500K.TotalBet, Bet500K.Coin, Bet500K.Coins));
    }

    /// <summary>Group 1, the one frame: three elephants on line 1 pay 40 coins and the session is over.</summary>
    [Fact]
    public void A_paid_spin_pays_three_elephants_on_line_one()
    {
        var spin = SonTinhThuyTinhSpin.Read(Wire(
            "9", "8", "10", "R", "8",
            "3", "3", "3", "4", "2",
            "4", "6", "6", "7", "10"));
        var step = SonTinhThuyTinhGame.Opened(Bet50K, spin, [], OutcomeSource.Drawn);

        Assert.Equal([new PayLineWin(1, Elephant, 3, 40)], spin.Wins);   // payLines ["1;3;100000.00;3"]
        Assert.Equal(100_000, step.Won);                                 // winAmount 100000
        Assert.Null(step.Next);                                          // isFinished true
        Assert.Null(step.Pop);
        Assert.False(spin.OpensFreeGame);
        Assert.False(spin.OpensMiniGame);
    }

    /// <summary>Group 2: three Bonuses open the mini game, the three picks pay 100 coins each, and the session ends.</summary>
    [Fact]
    public void Three_bonuses_open_a_mini_game_of_three_picks()
    {
        var spin = SonTinhThuyTinhSpin.Read(Wire(
            "10", "R", "6", "3", "A",
            "3", "5", "2", "R", "5",
            "6", "4", "R", "7", "7"));
        Assert.Equal(3, spin.Bonuses);
        Assert.Empty(spin.Wins);                                          // no payLines
        Assert.Equal(0, spin.WonCoins);                                   // no winAmount

        // The recorded player opened chests 0, 1 and 2, each worth 100: the unshuffled board holds 100 in its first eight.
        var step = SonTinhThuyTinhGame.Opened(Bet500K, spin, UnshuffledChests(), OutcomeSource.Drawn);
        Assert.Equal(0, step.Won);
        Assert.Equal(PlayCommand.MiniGame, step.Next);                    // isFinished false
        var opened = SonTinhThuyTinhGame.ReadShown(step.Shown).After;
        Assert.Equal(3, opened.MiniLeft);                                 // miniGameRemain 3
        Assert.Equal(1, opened.MiniCount);                                // miniGameCount 1
        Assert.Equal(new int[15], opened.Revealed);                       // miniGameMatrix all zeros

        long[] totals = [2_500_000, 5_000_000, 7_500_000];                // the frames' winAmount after each pick
        var state = step.State;
        for (var pick = 0; pick < 3; pick++)
        {
            var picked = SonTinhThuyTinhGame.Picked(SonTinhThuyTinhGame.Read(state), pick)!;
            var after = SonTinhThuyTinhGame.ReadShown(picked.Shown).After;
            Assert.Equal(2_500_000, picked.Won);                          // miniGameResult 100, a coin of 25,000
            Assert.Equal(2 - pick, after.MiniLeft);
            Assert.Equal(totals[pick], after.WonCoins * Bet500K.Coin);
            state = picked.State;
        }

        var ended = SonTinhThuyTinhGame.Read(state).Session;
        Assert.Equal([100, 100, 100, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], ended.Revealed);
        Assert.Equal(SonTinhThuyTinhPhase.Finished, ended.Phase);
    }

    /// <summary>
    /// Group 3: three Scatters pay 40 coins and open five free spins; the fifth of them is all Wild on the top row and pops the
    /// jackpot. Every grid, line and amount is the recorded one.
    /// </summary>
    [Fact]
    public void Three_scatters_open_five_free_spins_and_the_fifth_pops_the_jackpot()
    {
        var paid = SonTinhThuyTinhSpin.Read(Wire(
            "10", "A", "6", "3", "A",
            "3", "5", "2", "A", "5",
            "6", "4", "9", "7", "7"));
        Assert.Equal(3, paid.Scatters);
        Assert.Empty(paid.Wins);                                          // the Scatter pay never rides in payLines
        Assert.Equal(40, paid.WonCoins);
        Assert.Equal(5, paid.FreeSpins);

        var step = SonTinhThuyTinhGame.Opened(Bet500K, paid, [], OutcomeSource.Drawn);
        Assert.Equal(1_000_000, step.Won);                                // winAmount 1000000
        Assert.Equal(PlayCommand.FreeSpin, step.Next);
        var after = SonTinhThuyTinhGame.ReadShown(step.Shown).After;
        Assert.Equal((5, 5), (after.FreeLeft, after.FreeTotal));          // freeSpinRemain 5, freeSpinCount 5

        // Free spin 1: a big Wild over reel 2, five lines of three tigers.
        var free1 = SonTinhThuyTinhSpin.Read(Wire(
            "10", "K", "6", "3", "R",
            "3", "K", "2", "A", "5",
            "6", "K", "6", "7", "7"));
        Assert.Equal(
            [
                new PayLineWin(3, Tiger, 3, 20),
                new PayLineWin(5, Tiger, 3, 20),
                new PayLineWin(9, Tiger, 3, 20),
                new PayLineWin(17, Tiger, 3, 20),
                new PayLineWin(20, Tiger, 3, 20),
            ],
            free1.Wins);
        var state = Play(step.State, free1, 2_500_000, left: 4, total: 3_500_000);

        // Free spin 2: nothing.
        var free2 = SonTinhThuyTinhSpin.Read(Wire(
            "9", "6", "8", "A", "3",
            "4", "7", "2", "10", "5",
            "6", "4", "9", "7", "7"));
        Assert.Empty(free2.Wins);
        state = Play(state, free2, 0, left: 3, total: 3_500_000);

        // Free spin 3: a big Wild over reel 4, four trays of rice on line 17.
        var free3 = SonTinhThuyTinhSpin.Read(Wire(
            "2", "9", "3", "K", "3",
            "4", "3", "2", "K", "5",
            "9", "7", "9", "K", "7"));
        Assert.Equal([new PayLineWin(17, Rice, 4, 35)], free3.Wins);
        state = Play(state, free3, 875_000, left: 2, total: 4_375_000);

        // Free spin 4: two lines of three bears, a lone Wild on reel 3.
        var free4 = SonTinhThuyTinhSpin.Read(Wire(
            "7", "8", "K", "R", "A",
            "7", "3", "7", "5", "6",
            "A", "7", "4", "10", "J"));
        Assert.Equal([new PayLineWin(7, Bear, 3, 15), new PayLineWin(16, Bear, 3, 15)], free4.Wins);
        state = Play(state, free4, 750_000, left: 1, total: 5_125_000);

        // Free spin 5: both big Wilds and a Wild on the top row of every other reel.
        var free5 = SonTinhThuyTinhSpin.Read(Wire(
            "K", "K", "K", "K", "K",
            "3", "K", "8", "K", "7",
            "5", "K", "6", "K", "3"));
        Assert.Equal(
            [
                new PayLineWin(4, Tiger, 5, 140),
                new PayLineWin(5, Rooster, 4, 80),
                new PayLineWin(10, Elephant, 4, 100),
                new PayLineWin(13, Chung, 5, 40),
                new PayLineWin(15, Chung, 5, 40),
                new PayLineWin(18, Elephant, 4, 100),
                new PayLineWin(20, Rooster, 4, 80),
            ],
            free5.Wins);

        // Lines 2, 8 and 16 are all Wild; the frame told line 2 alone, and none of the three paid.
        Assert.Equal(2, free5.JackpotLine);                               // payLineJackPot ["2;5;250010000.00;K"]
        Assert.DoesNotContain(free5.Wins, win => win.Line is 2 or 8 or 16);

        var last = SonTinhThuyTinhGame.FreeSpun(SonTinhThuyTinhGame.Read(state), free5, []);
        Assert.Equal(14_500_000, last.Won);                               // freeSpinResult.winAmount 14500000
        Assert.Equal(new JackpotPop(JackpotTier.Grand, 0), last.Pop);
        Assert.Null(last.Next);                                           // isFinished true
        var end = SonTinhThuyTinhGame.ReadShown(last.Shown).After;
        Assert.Equal((0, 5), (end.FreeLeft, end.FreeTotal));              // freeSpinCount stays 5, no retrigger
        Assert.Equal(2, end.PoppedLine);

        // The frame's winAmount 269,635,000 is the pool it popped, 250,010,000, plus what the house paid of its own.
        Assert.Equal(269_635_000 - 250_010_000, end.WonCoins * Bet500K.Coin);
    }

    private static string Play(string state, SonTinhThuyTinhSpin spin, long won, int left, long total)
    {
        var step = SonTinhThuyTinhGame.FreeSpun(SonTinhThuyTinhGame.Read(state), spin, []);
        var after = SonTinhThuyTinhGame.ReadShown(step.Shown).After;
        Assert.Equal(won, step.Won);
        Assert.Equal(left, after.FreeLeft);
        Assert.Equal(total, after.WonCoins * Bet500K.Coin);
        Assert.Equal(PlayCommand.FreeSpin, step.Next);
        Assert.Null(step.Pop);
        return step.State;
    }
}
