using Games.Slots.Cc30;
using Games.Slots.LanSinh;
using static Games.Slots.LanSinh.LanSinhSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// The one session the old server played for the client's tutorial (cc30-lan-sinhphu-quy-9738/TutorialData9738.json, 16 frames,
/// docs/HOP-DONG-SLOT-CC30-WAYS.md §2), played again through <see cref="LanSinhGame"/>: each spin read from the recorded cells, golden
/// strip and turned Wild, Lì Xì Phát Lộc from the recorded reveals. Every count, coin and amount must come out as the old server sent
/// it. CI has no client repository, so the recorded frames are copied here.
/// </summary>
public sealed class LanSinhRecordedTests
{
    // bId "50": a coin of 1,000, 20,000 a spin.
    private static readonly CoinBet Bet = LanSinhGame.Ladder.Of("50")!.Value;

    private static short[] Grid(string matrix) => [.. matrix.Split(':').Select(code => LanSinhSymbols.Parse(code) ?? throw new FormatException(code))];

    private static LanSinhSpin Free(string stopped, GoldenStrip? strip = null, bool envelopes = false, params WildTurn[] turns) =>
        LanSinhSpin.Read(Grid(stopped), strip, turns, free: true, envelopes);

    [Fact]
    public void The_bet_is_a_twentieth_coin_and_the_level_5_pools_start_at_their_seeds()
    {
        Assert.Equal((1_000L, 20_000L, "50"), (Bet.Coin, Bet.TotalBet, Bet.Id));
        Assert.Equal(["10", "20", "30", "40", "50", "60", "70", "80", "90", "a0"], LanSinhGame.Ladder.All.Select(bet => bet.Id));
        Assert.Equal(1_000_000, LanSinhGame.Ladder.Of("a0")!.Value.TotalBet);

        // trialJpl of frame 0: 9738_5_* at 1,000,000 · 2,000,000 · 10,000,000 (+60) · 20,000,000 (+100) after one paid spin.
        Assert.Equal(1_000_000, LanSinhGame.Pools.Seed(JackpotTier.Mini, Bet));
        Assert.Equal(2_000_000, LanSinhGame.Pools.Seed(JackpotTier.Minor, Bet));
        Assert.Equal(10_000_000, LanSinhGame.Pools.Seed(JackpotTier.Major, Bet));
        Assert.Equal(20_000_000, LanSinhGame.Pools.Seed(JackpotTier.Grand, Bet));
        Assert.Equal([0L, 0, 60, 100], LanSinhGame.Pools.Tiers.Select(tier => LanSinhGame.Pools.Contribution(tier, Bet)));

        // The ten levels' GRAND seeds of DEFAULT_TRIAL_JACKPOT (Config9738.ts:41-82): 1e6 … 1e9.
        Assert.Equal(
            [1_000_000L, 2_000_000, 5_000_000, 10_000_000, 20_000_000, 50_000_000, 100_000_000, 200_000_000, 500_000_000, 1_000_000_000],
            LanSinhGame.Ladder.All.Select(bet => LanSinhGame.Pools.Seed(JackpotTier.Grand, bet)));
    }

    [Fact]
    public void The_recorded_session_plays_as_the_old_server_played_it()
    {
        var random = new Xoshiro(9738);
        long sessionWon = 0;

        // Frame 0 (v 1): three Scatters from reel 1, "A;2000.0000;3;1;2", fg 8.
        var paid = LanSinhSpin.Read(Grid("C:A:7:7:B:A:8:8:8:A:B:B:5:5:5:C:4:4:4:4"), null, [], free: false, envelopes: false);
        var step = LanSinhGame.Opened(Bet, LanSinhCarry.Starting, paid, null, OutcomeSource.Drawn, random);
        Assert.Equal([new WayWin(Scatter, 3, 1, 2)], paid.Wins);
        Assert.Equal(8, paid.FreeSpinsWon);
        sessionWon += Took(step, 2_000, PlayCommand.FreeSpin);
        var session = LanSinhGame.Read(step.State);
        Assert.Equal(new LanSinhFree(8, 8, 0), session.Free);
        Assert.Null(step.Carry);                                               // ami 0:0, nothing gathered
        Assert.Equal(2_000, sessionWon);                                       // wat

        // Frames 1-7: the free spins, fRe 7 … 1; what each wins (wa), fa, ami.
        (LanSinhSpin Spin, long Wa, long Fa, int Left, string Ami)[] free =
        [
            (Free("C:C:4:4:9:2:2:2:9:9:9:7:C:C:9:9:5:5:C:C"), 0, 0, 7, "0:0"),
            (Free("2:2:2:3:7:7:2:2:5:8:8:8:8:8:8:4:9:9:6:6"), 30_000, 30_000, 6, "0:0"),
            (Free("C:C:Q:Q:6:C:C:3:KS:KS:KS:KS:KS:KS:KS:KS:9:5:3:B", new GoldenStrip(Horse, [2, 3])), 128_000, 158_000, 5, "0:8"),
            (Free("3:3:3:3:KS:KS:KS:KS:KS:KS:KS:KS:KS:KS:KS:KS:5:C:C:C", new GoldenStrip(Pouch, [0, 1, 2, 3])), 2_560_000, 2_718_000, 4, "0:20"),
            (Free("7:7:7:9:5:2:2:2:8:K:7:7:C:C:5:5:4:6:6:6", null, false, new WildTurn(9, true)), 0, 2_718_000, 3, "0:24"),
            (Free("B:3:3:3:7:7:3:3:8:8:8:3:C:C:C:3:C:Q:Q:Q"), 60_000, 2_778_000, 2, "0:24"),
            (Free("3:3:3:3:2:2:2:4:KS:KS:KS:KS:7:7:6:6:6:6:7:7", new GoldenStrip(Orange, [2]), envelopes: true), 0, 2_778_000, 1, "0:0"),
        ];

        foreach (var (spin, wa, fa, left, ami) in free)
        {
            step = LanSinhGame.Played(session, spin, random);
            sessionWon += Took(step, wa, spin.Envelopes ? PlayCommand.MiniGame : PlayCommand.FreeSpin);
            session = LanSinhGame.Read(step.State);
            Assert.Equal((left, 8, fa), (session.Free!.Left, session.Free.Total, session.Free.WonCoins * Bet.Coin));
            Assert.Equal(ami, $"{session.Lion.Level}:{session.Lion.Wilds}");
        }

        // Frame 5's turned Wild: mx0's second grid, and mx.
        Assert.Equal(Grid("7:7:7:9:5:2:2:2:KS:K1:KS:KS:C:C:5:5:4:6:6:6"), free[4].Spin.Matrix);
        Assert.Equal(2_780_000, sessionWon);                                   // wat of frames 6, 7

        // Frames 8-14: the picks of cells 10, 9, 8, 7, 6, 5, 4 reveal GRAND, MAJOR, MINOR, MINI, MINI, MINOR, MINI.
        var board = new EnvelopeBoard(
            JackpotTier.Mini,
            [JackpotTier.Grand, JackpotTier.Major, JackpotTier.Minor, JackpotTier.Mini, JackpotTier.Mini, JackpotTier.Minor, JackpotTier.Mini]);
        Assert.True(LuckyEnvelopes.Fits(board));
        session = session with { Envelopes = LuckyEnvelopes.Open(board) };
        Assert.Equal(Enumerable.Range(0, 12), session.Envelopes!.Closed);      // lrea of frame 7, bpRe 11

        (int Cell, long Grand, long Major, long Minor, long Mini, int Closed)[] picks =
        [
            (10, 500_000, 0, 0, 0, 11),
            (9, 500_000, 250_000, 0, 0, 10),
            (8, 500_000, 250_000, 100_000, 0, 9),
            (7, 500_000, 250_000, 100_000, 50_000, 8),
            (6, 500_000, 250_000, 100_000, 100_000, 7),
            (5, 500_000, 250_000, 200_000, 100_000, 6),
            (4, 500_000, 250_000, 200_000, 100_000, 5),
        ];

        foreach (var (cell, grand, major, minor, mini, closed) in picks)
        {
            var reveal = LuckyEnvelopes.Pick(session.Envelopes!, cell)!;
            step = LanSinhGame.Picked(session, reveal);
            session = LanSinhGame.Read(step.State);
            var state = session.Envelopes!;
            Assert.Equal(closed, state.Closed.Count);                          // lrea; bpRe = closed − 1
            Assert.Equal(                                                      // bic
                (grand, major, minor, mini),
                (state.ExtraCoins(JackpotTier.Grand) * Bet.Coin, state.ExtraCoins(JackpotTier.Major) * Bet.Coin,
                    state.ExtraCoins(JackpotTier.Minor) * Bet.Coin, state.ExtraCoins(JackpotTier.Mini) * Bet.Coin));
            if (!reveal.Won)
            {
                Assert.Null(step.Pop);
                Assert.Equal(PlayCommand.MiniGame, step.Next);
            }
        }

        // Frame 14: the third MINI — "9738_5_MINI;1000000.0", jpAmt 1,000,000, wa 1,100,000: the pool at its seed and the two MINI extras.
        Assert.Equal(new JackpotPop(JackpotTier.Mini, 100_000), step.Pop);
        Assert.Equal(0, step.Won);
        Assert.Equal(PlayCommand.FreeSpin, step.Next);
        sessionWon += LanSinhGame.Pools.Seed(JackpotTier.Mini, Bet) + step.Pop!.Boost;
        Assert.Equal(3_880_000, sessionWon);

        // Frame 15 (v 16): the last free spin, nothing won; the session finishes with fa 2,778,000.
        step = LanSinhGame.Played(session, Free("Q:Q:B:B:5:5:8:8:3:3:3:Q:2:2:8:8:B:B:Q:Q"), random);
        Assert.Equal((0L, (PlayCommand?)null), (step.Won, step.Next));
        session = LanSinhGame.Read(step.State);
        Assert.Equal((LanSinhPhase.Finished, 0, 2_778_000L), (session.Phase, session.Free!.Left, session.Free.WonCoins * Bet.Coin));
    }

    [Fact]
    public void The_recorded_golden_strips_cover_their_reels_as_the_free_spins_showed_them()
    {
        // Frame 4: "3:0,1,2,3" — reel 0 the pouch, reels 1-3 the gold Wild; frame 3 "2:2,3" and frame 7 "4:2" only gold.
        var cells = Grid("9:9:9:9:9:9:9:9:9:9:9:9:9:9:9:9:5:C:C:C");
        LanSinhSpin.Cover(cells, new GoldenStrip(Pouch, [0, 1, 2, 3]), free: true);
        Assert.Equal(Grid("3:3:3:3:KS:KS:KS:KS:KS:KS:KS:KS:KS:KS:KS:KS:5:C:C:C"), cells);

        // A paid spin's strip shows its symbol on every reel it covers.
        cells = Grid("9:9:9:9:9:9:9:9:9:9:9:9:9:9:9:9:9:9:9:9");
        LanSinhSpin.Cover(cells, new GoldenStrip(Horse, [1, 2]), free: false);
        Assert.Equal(Grid("9:9:9:9:2:2:2:2:2:2:2:2:9:9:9:9:9:9:9:9"), cells);
    }

    // What a step pays into the wallet, without a pool: its win; and what it waits for next.
    private static long Took(Cc30SlotStep step, long won, PlayCommand? next)
    {
        Assert.Equal(won, step.Won);
        Assert.Null(step.Pop);
        Assert.Equal(next, step.Next);
        return step.Won;
    }
}
