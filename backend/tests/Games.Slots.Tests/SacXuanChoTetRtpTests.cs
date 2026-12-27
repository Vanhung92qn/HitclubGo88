using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.SacXuanChoTet;

namespace Games.Slots.Tests;

/// <summary>
/// Sắc Xuân Chợ Tết's return (docs/cong/go88/THIET-KE-SLOT-SAC-XUAN-CHO-TET.md §4: 95 % with the jackpot, half a point either
/// way, at both ends of the ladder). Reckoned by simulation, not exactly: a win takes its cells away and the grid falls again
/// until nothing wins, the free game's two multipliers climb over the whole of it, and a board is paid by the SUM of the
/// multipliers of the sides that won — a chain no closed form reaches. Each run plays whole sessions through
/// <see cref="SacXuanChoTetGame.Spin"/> and <see cref="ICc30Slot.Advance"/>, so the number measured is the number the store
/// would book.
///
/// 🔴 What a run of this size can and cannot say. The ways settle quickly, but the jackpot pops about once in eighty thousand
/// paid spins and pays some 1,600 bets, so a run of a million wanders by more than half a point and would need twenty million
/// to be read to a quarter of one. So this test does not read the whole off its own run: it reads each PART against what a
/// 12,000,000-spin run at each end measured (the pins below, recorded in §4 of the design), reads the pops against a Poisson
/// band round the pinned rate, and reads the BAND it was given against the pins added up. A run long enough to say it for
/// itself — SACXUAN_RTP_SPINS at <see cref="LongRun"/> or more — asserts its own whole as well.
///
/// The pool is the level's own and is seeded a fixed number of COINS, and a spin costs a fixed number of coins, so the
/// jackpot's share of the bet is the SAME at every bet level: the return does not move along the ladder, and the two ends are
/// played to prove it. SLOTS_RTP_REPORT names a file for the numbers.
/// </summary>
public sealed class SacXuanChoTetRtpTests
{
    private const int DefaultSpins = 1_000_000;

    /// <summary>A run from which the whole may be read for itself: eight million paid spins, some 100 pops.</summary>
    private const int LongRun = 8_000_000;

    // Measured over 8,000,000 paid spins at each end of the ladder, 2026-12-28 (SACXUAN_RTP_SPINS=8000000):
    //
    //   bet "70"  94.7444 % ± 0.2955 %   paid 54.8634 + its falls 5.9686 + free spins 26.9061 + their falls 5.0176 + the pools 1.9888
    //   bet "10"  94.6136 % ± 0.2937 %   paid 54.8426 + its falls 5.9392 + free spins 26.9686 + their falls 4.9356 + the pools 1.9275
    //
    // The two ends differ by 0.13 of a point, well within one run's own error, and all of the difference is in the pools: the
    // ladder is flat, as a pool seeded and fed in the level's own coins must make it. The free game opens 1 in 151 paid spins
    // and runs 10.62 free spins a time; a board of the paid game falls again 0.4334 times a spin; 193 pops over the 16,000,000
    // spins of the two runs, and 493 over the 40,000,000 of every run this lane measured, 1 in 81,136 — pinned at the round
    // 1 in 80,000 it is half a deviation from, because the pool's own share is read off the pin and not off a count of pops.
    // The pins are the two runs averaged.
    private const double PinnedPaid = 0.548_53;
    private const double PinnedPaidRespin = 0.059_54;
    private const double PinnedFreeSpin = 0.269_37;
    private const double PinnedFreeRespin = 0.049_77;
    private const double PinnedPool = 0.020_00;
    private const double PinnedPopRate = 1 / 80_000.0;

    /// <summary>The free game opens once in this many paid spins: three Scatters over six reels at 7.31 % a reel.</summary>
    private const double PinnedTrigger = 1 / 151.0;

    /// <summary>What the whole is, as the long runs measured it: the five parts, which is what the band is read against.</summary>
    public const double Pinned = PinnedPaid + PinnedPaidRespin + PinnedFreeSpin + PinnedFreeRespin + PinnedPool;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("SACXUAN_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    /// <summary>The band the lane was given: 95 % with the jackpot, half a point either way (the lead, 2026-12-27).</summary>
    [Fact]
    public void The_parts_the_long_runs_measured_add_up_to_the_approved_rate()
    {
        Assert.InRange(Pinned, 0.945, 0.955);

        // A pop pays what the pool holds: its seed of 800 bets, and the 1 % of every spin since the last pop.
        Assert.Equal(PinnedPool, (PinnedPopRate * SacXuanChoTetGame.SeedCoins / SacXuanChoTetSymbols.SpinCoins) + 0.01, 5);

        // The free game is a little over a third of the whole, and the paid game the rest: the two ends of a slot of this shape.
        Assert.InRange((PinnedFreeSpin + PinnedFreeRespin) / Pinned, 0.30, 0.40);
    }

    /// <param name="betId">The bet staked: the cheapest, "10", and the dearest, "70".</param>
    [Theory]
    [InlineData("10", 990_610_100UL)]
    [InlineData("70", 990_670_100UL)]
    public void Each_part_of_the_return_is_what_the_long_runs_measured(string betId, ulong seed)
    {
        var spins = Spins;
        var run = Play(SacXuanChoTetGame.Ladder.Of(betId)!.Value, seed, spins);
        Report("Sắc Xuân Chợ Tết, bet " + betId, run.ToString());

        // Four deviations of a one-million run, taken from how far the two twelve-million runs stand apart.
        Assert.InRange(run.PaidPart, PinnedPaid - 0.006, PinnedPaid + 0.006);
        Assert.InRange(run.PaidRespinPart, PinnedPaidRespin - 0.005, PinnedPaidRespin + 0.005);
        Assert.InRange(run.FreeSpinPart, PinnedFreeSpin - 0.016, PinnedFreeSpin + 0.016);
        Assert.InRange(run.FreeRespinPart, PinnedFreeRespin - 0.010, PinnedFreeRespin + 0.010);

        // The free game, steady because it opens some six thousand times in a run of a million.
        Assert.InRange(run.TriggerRate, PinnedTrigger * 0.94, PinnedTrigger * 1.06);
        Assert.InRange(run.FreeSpinsEach, 10.3, 10.9);

        // 🔴 A Scatter stands through the whole fall it was drawn on, because no win takes one away. Were a respin to count
        // them again, this would run far past 10.9 — the lane's first draft measured 14.1 (the design, §3).
        Assert.InRange(run.FreeScattersEach, 0.050, 0.068);

        // And the fall itself: a board of the paid game wins, and so falls, a little under half the time.
        Assert.InRange(run.PaidRespinsEach, 0.420, 0.450);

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
        var slot = (ICc30Slot)new SacXuanChoTetGame();
        var random = new Xoshiro(seed);
        double stake = bet.TotalBet;
        var whole = new Moments();
        var pool = SacXuanChoTetGame.Pools.Seed(JackpotTier.Grand, bet);
        var contribution = SacXuanChoTetGame.Pools.Contribution(JackpotTier.Grand, bet);
        var run = new Run();
        for (var paid = 0; paid < spins; paid++)
        {
            pool += contribution;
            run.Fed += contribution / stake;
            var step = slot.Spin(bet, Cc30SlotCarries.None, Cc30SlotLevers.None, random);
            double won = step.Won;
            run.Paid += step.Won / stake;
            run.Triggers += SacXuanChoTetGame.ReadShown(step.Shown).FreeAwarded > 0 ? 1 : 0;
            while (step.Next is { } next)
            {
                var before = SacXuanChoTetGame.ReadShown(step.Shown);
                if (next == PlayCommand.FreeSpin)
                {
                    run.FreeSpins++;
                }
                else if (!before.Free)
                {
                    run.PaidRespins++;
                }

                step = slot.Advance(step.State, next, 0, random)
                    ?? throw new InvalidOperationException("A session that waits for a command its version will not take.");
                won += step.Won;
                var now = SacXuanChoTetGame.ReadShown(step.Shown);
                if (now.Command == PlayCommand.FreeSpin)
                {
                    run.FreeSpinPay += step.Won / stake;
                    run.FreeScatters += now.Board.Scatters;
                    run.FreeBoards++;
                }
                else if (now.Free)
                {
                    run.FreeRespinPay += step.Won / stake;
                }
                else
                {
                    run.PaidRespinPay += step.Won / stake;
                }

                if (step.Pop is { } pop)
                {
                    run.Pops++;
                    won += pool + pop.Boost;
                    run.Jackpot += pool / stake;
                    pool = SacXuanChoTetGame.Pools.Seed(JackpotTier.Grand, bet);
                }
            }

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
            lock (typeof(SacXuanChoTetRtpTests))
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

        public double PaidRespinPay { get; set; }

        public double FreeSpinPay { get; set; }

        public double FreeRespinPay { get; set; }

        public double Jackpot { get; set; }

        public double Fed { get; set; }

        public long Triggers { get; set; }

        public long FreeSpins { get; set; }

        public long FreeBoards { get; set; }

        public long FreeScatters { get; set; }

        public long PaidRespins { get; set; }

        public long Pops { get; set; }

        /// <summary>What the paid spins themselves paid, over what they staked.</summary>
        public double PaidPart => Paid / Spins;

        /// <summary>What the falls of the PAID game paid.</summary>
        public double PaidRespinPart => PaidRespinPay / Spins;

        /// <summary>What the free spins paid, their own falls left out.</summary>
        public double FreeSpinPart => FreeSpinPay / Spins;

        /// <summary>What the falls inside the free game paid.</summary>
        public double FreeRespinPart => FreeRespinPay / Spins;

        public double TriggerRate => Triggers / (double)Spins;

        public double FreeSpinsEach => FreeSpins / (double)Math.Max(1, Triggers);

        /// <summary>How many Scatters a free spin shows: each of them adds a spin, and only the spin that drew it may.</summary>
        public double FreeScattersEach => FreeScatters / (double)Math.Max(1, FreeBoards);

        /// <summary>How often a paid spin falls again: how often it wins at all.</summary>
        public double PaidRespinsEach => PaidRespins / (double)Spins;

        public override string ToString() => string.Format(
            CultureInfo.InvariantCulture,
            "total {0:P4} ± {1:P4} over {2:N0} paid spins — paid spins {3:P4} + their falls {4:P4} + free spins {5:P4} + their falls {6:P4} + the pools {7:P4}; fed to the pools {8:P4}; the free game opens 1 in {9:N0} and runs {10:N2} spins a time, each showing {11:N4} Scatters; a paid spin falls again {12:N4} times; {13:N0} pops, 1 in {14:N0} paid spins",
            Total,
            Deviation,
            Spins,
            PaidPart,
            PaidRespinPart,
            FreeSpinPart,
            FreeRespinPart,
            Jackpot / Spins,
            Fed / Spins,
            1 / Math.Max(double.Epsilon, TriggerRate),
            FreeSpinsEach,
            FreeScattersEach,
            PaidRespinsEach,
            Pops,
            Spins / (double)Math.Max(1, Pops));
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
