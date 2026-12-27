using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.NgoKhong;

namespace Games.Slots.Tests;

/// <summary>
/// Hắc Thoại Ngộ Không's return (docs/cong/go88/THIET-KE-SLOT-NGO-KHONG.md §4: 95 % with the jackpot, half a point either way,
/// at both ends of the ladder). Reckoned by simulation, not exactly: a spin cascades until it destroys nothing, a Yêu Vương
/// keeps what is left of it across that cascade, and the jackpot needs six kills in ONE free game — a chain no closed form
/// reaches. Each run plays whole sessions through <see cref="NgoKhongGame.Spin"/> and <see cref="ICc30Slot.Advance"/>, so the
/// number measured is the number the store would book.
///
/// 🔴 What a run of this size can and cannot say. The lines settle quickly, but the jackpot pops about once in eleven and a half
/// thousand paid spins and pays some five hundred bets, so the whole wanders by three quarters of a point over a run of two
/// million and would need twenty million to be read to half a point. So this test does not read the whole off its own run: it
/// reads each PART against what a 30,000,000-spin run measured (the pins below, recorded in §4 of the design), reads the pops
/// against a Poisson band round the pinned rate, and reads the BAND it was given against the pins added up. A run long enough
/// to say it for itself — NGOKHONG_RTP_SPINS at <see cref="LongRun"/> or more — asserts its own whole as well.
///
/// The pool is the level's own and is seeded a fixed number of COINS, and a spin costs a fixed number of coins, so the jackpot's
/// share of the bet is the SAME at every bet level: the return does not move along the ladder, and the two ends are played to
/// prove it. SLOTS_RTP_REPORT names a file for the numbers.
/// </summary>
public sealed class NgoKhongRtpTests
{
    private const int DefaultSpins = 2_000_000;

    /// <summary>A run from which the whole may be read to half a point: twenty million paid spins, some 1,700 pops.</summary>
    private const int LongRun = 20_000_000;

    // Measured over 30,000,000 paid spins at each end of the ladder, 2026-12-27 (NGOKHONG_RTP_SPINS=30000000):
    //
    //   bet "b0"  95.3475 % ± 0.1651 %   paid spins 70.2375 + later steps 21.0527 + the pools 3.6119 + the seeds 0.4453
    //   bet "10"  95.3411 % ± 0.1658 %   paid spins 70.2231 + later steps 21.0267 + the pools 3.6219 + the seeds 0.4693
    //
    // The two ends differ by 0.0064 of a point, a twenty-fifth of one run's own error: the ladder is flat, as a pool seeded and
    // fed in the level's own coins must make it. Of the first two parts the monsters paid 12.92 % and the ways 78.37 %; the free
    // game opens 1 in 247 and runs 8.87 free spins and 9.71 respins, killing 1.261 Yêu Vương; 1,959 pops, 1 in 15,314 paid
    // spins; Erlang Shen dead in 6,126 sessions. The pins below are the "b0" run's.
    private const double PinnedBase = 0.702_38;
    private const double PinnedLater = 0.210_53;
    private const double PinnedPool = 0.036_12;
    private const double PinnedBoost = 0.004_45;
    private const double PinnedPopRate = 1 / 15_314.0;

    /// <summary>What the destroyed monsters paid, over the stake: the half of the game the ways do not pay.</summary>
    private const double PinnedCredits = 0.129_25;

    /// <summary>The whole as the long run measured it: the four parts, which is what the band is read against.</summary>
    public const double Pinned = PinnedBase + PinnedLater + PinnedPool + PinnedBoost;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("NGOKHONG_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    /// <summary>The band the lane was given: 95 % with the jackpot, half a point either way (the lead, 2026-12-27).</summary>
    [Fact]
    public void The_parts_the_long_run_measured_add_up_to_the_approved_rate()
    {
        Assert.InRange(Pinned, 0.945, 0.955);

        // A pop pays what the pool holds: its seed of 400 bets, and the 1 % of every spin since the last pop.
        Assert.Equal(PinnedPool, PinnedPopRate * (400 + (0.01 / PinnedPopRate)), 4);

        // And the house adds two seeds more when Erlang Shen died in that session — about a tenth of the pops, by the long run.
        Assert.InRange(PinnedBoost / (2 * 400 * PinnedPopRate), 0.05, 0.15);
    }

    /// <param name="betId">The bet staked: the cheapest, "10", and the dearest, "b0".</param>
    [Theory]
    [InlineData("10", 621_983_100UL)]
    [InlineData("b0", 621_983_200UL)]
    public void Each_part_of_the_return_is_what_the_long_run_measured(string betId, ulong seed)
    {
        var spins = Spins;
        var run = Play(NgoKhongGame.Ladder.Of(betId)!.Value, seed, spins);
        Report("Hắc Thoại Ngộ Không, bet " + betId, run.ToString());

        // Four deviations of a two-million run, measured: the paid spins move a tenth of a point, the free game half of one.
        Assert.InRange(run.BasePart, PinnedBase - 0.005, PinnedBase + 0.005);
        Assert.InRange(run.LaterPart, PinnedLater - 0.012, PinnedLater + 0.012);

        // 🔴 The split the kill rule governs: a board that kills pays its monsters INSTEAD of its ways, so letting the ways
        // through on a killing board would move both of these at once (it moved them 12.9 -> 15.3 and 78.4 -> 69.5 when it
        // slipped through once).
        Assert.InRange(run.CreditPart, PinnedCredits - 0.004, PinnedCredits + 0.004);
        Assert.InRange(run.WayPart, PinnedBase + PinnedLater - PinnedCredits - 0.012, PinnedBase + PinnedLater - PinnedCredits + 0.012);

        // The free game, steady because it opens eight thousand times in a run of two million.
        Assert.InRange(run.TriggerRate, 1 / 260.0, 1 / 234.0);
        Assert.InRange(run.FreeSpinsEach, 8.6, 9.2);
        Assert.InRange(run.RespinsEach, 9.3, 10.2);
        Assert.InRange(run.KillsEach, 1.19, 1.33);

        // The pop, which is not steady: a Poisson band of four deviations round the pinned rate.
        var expected = spins * PinnedPopRate;
        var spread = 4 * Math.Sqrt(expected);
        Assert.InRange(run.Pops, (long)Math.Floor(expected - spread), (long)Math.Ceiling(expected + spread));

        // A run long enough to say the whole for itself says it.
        if (spins >= LongRun)
        {
            Assert.InRange(run.Total, 0.945, 0.955);
        }
    }

    private static Run Play(CoinBet bet, ulong seed, int spins)
    {
        var slot = (ICc30Slot)new NgoKhongGame();
        var random = new Xoshiro(seed);
        double stake = bet.TotalBet;
        var whole = new Moments();
        var pool = NgoKhongGame.Pools.Seed(JackpotTier.Grand, bet);
        var contribution = NgoKhongGame.Pools.Contribution(JackpotTier.Grand, bet);
        var run = new Run();
        for (var paid = 0; paid < spins; paid++)
        {
            pool += contribution;
            run.Fed += contribution / stake;
            var step = slot.Spin(bet, Cc30SlotCarries.None, Cc30SlotLevers.None, random);
            double won = step.Won;
            run.Paid += step.Won / stake;
            var opened = NgoKhongGame.ReadShown(step.Shown);
            run.Triggers += opened.FreeAwarded > 0 ? 1 : 0;
            run.Credits += opened.Board.CreditCoins * (double)bet.Coin / stake;
            while (step.Next is { } next)
            {
                if (next == PlayCommand.FreeSpin)
                {
                    run.FreeSpins++;
                }
                else
                {
                    run.Respins++;
                }

                step = slot.Advance(step.State, next, 0, random)
                    ?? throw new InvalidOperationException("A session that waits for a command its version will not take.");
                won += step.Won;
                run.Later += step.Won / stake;
                run.Credits += NgoKhongGame.ReadShown(step.Shown).Board.CreditCoins * (double)bet.Coin / stake;
                if (step.Pop is { } pop)
                {
                    run.Pops++;
                    won += pool + pop.Boost;
                    run.Jackpot += pool / stake;
                    run.Boost += pop.Boost / stake;
                    pool = NgoKhongGame.Pools.Seed(JackpotTier.Grand, bet);
                }
            }

            var last = NgoKhongGame.Read(step.State);
            run.Kills += last.Killed.Count;
            run.Erlangs += last.ErlangKilled ? 1 : 0;
            whole.Add(won / stake);
        }

        run.Spins = spins;
        run.Total = whole.Mean;
        run.Deviation = whole.Deviation;
        return run;
    }

    private static void Report(string name, string numbers)
    {
        var line = name + ": " + numbers;
        TestContext.Current.SendDiagnosticMessage(line);
        if (Environment.GetEnvironmentVariable("SLOTS_RTP_REPORT") is { Length: > 0 } file)
        {
            lock (typeof(NgoKhongRtpTests))
            {
                File.AppendAllText(file, line + Environment.NewLine);
            }
        }
    }

    private sealed class Run
    {
        public int Spins { get; set; }

        public double Total { get; set; }

        public double Deviation { get; set; }

        public double Paid { get; set; }

        public double Later { get; set; }

        public double Jackpot { get; set; }

        public double Boost { get; set; }

        public double Fed { get; set; }

        /// <summary>What the destroyed monsters paid, over the stake: the rest of the lines and the free game is the ways.</summary>
        public double Credits { get; set; }

        /// <summary>What the destroyed monsters paid, a spin.</summary>
        public double CreditPart => Credits / Spins;

        /// <summary>What the ways paid, a spin: everything the steps paid that the monsters did not.</summary>
        public double WayPart => BasePart + LaterPart - CreditPart;

        public long Triggers { get; set; }

        public long FreeSpins { get; set; }

        public long Respins { get; set; }

        public long Pops { get; set; }

        public long Kills { get; set; }

        public long Erlangs { get; set; }

        /// <summary>What the paid spins themselves paid, over what they staked.</summary>
        public double BasePart => Paid / Spins;

        /// <summary>What the free spins and the respins paid, the pools left out.</summary>
        public double LaterPart => Later / Spins;

        public double TriggerRate => Triggers / (double)Spins;

        public double FreeSpinsEach => FreeSpins / (double)Math.Max(1, Triggers);

        public double RespinsEach => Respins / (double)Math.Max(1, Triggers);

        public double KillsEach => Kills / (double)Math.Max(1, Triggers);

        public override string ToString() => string.Format(
            CultureInfo.InvariantCulture,
            "total {0:P4} ± {1:P4} over {2:N0} paid spins — paid spins {3:P4} + later steps {4:P4} + the pools {5:P4} + the house's two seeds {6:P4} (of the first two, the monsters paid {16:P4} and the ways {17:P4}); fed to the pools {7:P4}; the free game opens 1 in {8:N0} and runs {9:N2} spins and {10:N2} respins a time; {11:N0} kills ({12:N3} a free game), Erlang Shen dead in {13:N0}; {14:N0} pops, 1 in {15:N0} paid spins",
            Total,
            Deviation,
            Spins,
            BasePart,
            LaterPart,
            Jackpot / Spins,
            Boost / Spins,
            Fed / Spins,
            1 / Math.Max(double.Epsilon, TriggerRate),
            FreeSpinsEach,
            RespinsEach,
            Kills,
            KillsEach,
            Erlangs,
            Pops,
            Spins / (double)Math.Max(1, Pops),
            CreditPart,
            WayPart);
    }

    private sealed class Moments
    {
        private double _sum;
        private double _squares;
        private long _count;

        public double Mean => _sum / _count;

        /// <summary>The deviation of the mean.</summary>
        public double Deviation => Math.Sqrt(Math.Max(0, (_squares / _count) - (Mean * Mean)) / _count);

        public void Add(double value)
        {
            _sum += value;
            _squares += value * value;
            _count++;
        }
    }
}
