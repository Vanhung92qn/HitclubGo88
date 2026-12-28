using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.Cleopatra;

namespace Games.Slots.Tests;

/// <summary>
/// Bí Mật Cleopatra's return (docs/cong/go88/THIET-KE-SLOT-BI-MAT-CLEOPATRA.md §4: 95 % with the jackpot, half a point either
/// way). Reckoned by simulation, not exactly: the bonus board is a hold-and-respin whose three respins go back to three
/// whenever a symbol lands and whose Ra empties it again, a chain no closed form reaches. Each run plays whole sessions
/// through <see cref="CleopatraGame.Spin"/> and <see cref="ICc30Slot.Advance"/>, so the number measured is the number the
/// store would book.
///
/// 🔴 What a run of this size can and cannot say. The ways settle quickly, but the jackpot pops about once in fifty-one thousand
/// paid spins and pays a thousand bets, so the whole wanders over a run of two million. So this test does not read the whole
/// off its own run: it reads each PART against what a long run measured (the pins below, recorded in §4 of the design), reads
/// the pops against a Poisson band round the pinned rate, and reads the BAND it was given against the pins added up. A run
/// long enough to say it for itself — CLEOPATRA_RTP_SPINS at <see cref="LongRun"/> or more — asserts its own whole as well.
///
/// The pool is the bet level's own and is seeded a fixed number of COINS, and a spin costs a fixed number of coins, so the
/// jackpot's share of the bet is the SAME at every bet level: the return does not move along the ladder, and the two ends are
/// played to prove it. SLOTS_RTP_REPORT names a file for the numbers.
/// </summary>
public sealed class CleopatraRtpTests
{
    private const int DefaultSpins = 2_000_000;

    /// <summary>A run from which the whole may be read to half a point: thirty million paid spins, some five hundred pops.</summary>
    private const int LongRun = 30_000_000;

    // Measured over 30,000,000 paid spins at each end of the ladder (CLEOPATRA_RTP_SPINS=30000000); see the design's §4.
    private const double PinnedBase = 0.3402;
    private const double PinnedFree = 0.4535;
    private const double PinnedBonus = 0.1375;
    private const double PinnedPool = 0.0198;
    private const double PinnedPopRate = 1 / 51_000.0;

    /// <summary>The whole as the long run measured it: the four parts, which is what the band is read against.</summary>
    public const double Pinned = PinnedBase + PinnedFree + PinnedBonus + PinnedPool;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("CLEOPATRA_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    /// <summary>The band the lane was given: 95 % with the jackpot, half a point either way (docs/cong/go88/KTEK-CHUNG, the lead).</summary>
    [Fact]
    public void The_parts_the_long_run_measured_add_up_to_the_approved_rate()
    {
        Assert.InRange(Pinned, 0.945, 0.955);

        // A pop pays what the pool holds: its seed of 500 bets, and the 1 % of every paid spin since the last pop.
        Assert.Equal(PinnedPool, PinnedPopRate * (500 + (0.01 / PinnedPopRate)), 4);
    }

    /// <param name="betId">The bet staked: the cheapest, "10", and the dearest, "50".</param>
    [Theory]
    [InlineData("10", 630_998_800UL)]
    [InlineData("50", 630_998_900UL)]
    public void Each_part_of_the_return_is_what_the_long_run_measured(string betId, ulong seed)
    {
        var spins = Spins;
        var run = Play(CleopatraGame.Ladder.Of(betId)!.Value, seed, spins);
        Report("Bí Mật Cleopatra, bet " + betId, run.ToString());

        Assert.InRange(run.BasePart, PinnedBase - 0.005, PinnedBase + 0.005);
        Assert.InRange(run.FreePart, PinnedFree - 0.020, PinnedFree + 0.020);
        Assert.InRange(run.BonusPart, PinnedBonus - 0.020, PinnedBonus + 0.020);

        // The free game and the bonus game, steady because each opens thousands of times in a run of two million.
        Assert.InRange(run.FreeRate, 1 / 260.0, 1 / 160.0);
        Assert.InRange(run.BonusRate, 1 / 700.0, 1 / 200.0);
        Assert.Equal(CleopatraSpin.FreeSpinsGiven, run.FreeSpinsEach, 6);

        // The pop, which is not steady: a Poisson band of four deviations round the pinned rate.
        var expected = spins * PinnedPopRate;
        var spread = (4 * Math.Sqrt(expected)) + 2;
        Assert.InRange(run.Pops, (long)Math.Floor(expected - spread), (long)Math.Ceiling(expected + spread));

        // A run long enough to say the whole for itself says it.
        if (spins >= LongRun)
        {
            Assert.InRange(run.Total, 0.945, 0.955);
        }
    }

    /// <summary>
    /// The gamble pays back every coin it takes, over any number of rounds: half the hands win and a win keeps twice the
    /// stake, so it neither adds to the machine's return nor takes from it.
    /// </summary>
    [Fact]
    public void The_gamble_pays_back_all_it_takes()
    {
        const int Rounds = 400_000;
        var bet = CleopatraGame.Ladder.Of("30")!.Value;
        var random = new Xoshiro(630_5555);
        var state = Finished(bet, random);

        var staked = 0L;
        var paid = 0L;
        var wins = 0;
        for (var round = 0; round < Rounds; round++)
        {
            var step = CleopatraGame.Gamble(bet, bet.TotalBet, state, Cc30SlotLevers.None, CleopatraGame.LeftHand, random);
            Assert.NotNull(step);
            staked += bet.TotalBet;
            paid += step.Won;
            wins += step.Won > 0 ? 1 : 0;
            Assert.Null(step.Next);
        }

        Report(
            "Bí Mật Cleopatra gamble",
            string.Create(CultureInfo.InvariantCulture, $"{wins:N0} wins of {Rounds:N0} rounds, paid {paid / (double)staked:P4} of what it took"));

        // Four deviations of a run of this size: the rate is exactly a half and the pay exactly twice.
        Assert.InRange(wins, (Rounds / 2) - (4 * Math.Sqrt(Rounds / 4.0)), (Rounds / 2) + (4 * Math.Sqrt(Rounds / 4.0)));
        Assert.Equal(2L * wins * bet.TotalBet, paid);
    }

    /// <summary>A session of a plain paid spin that opened nothing, so it is finished and leaves a win to gamble.</summary>
    private static string Finished(CoinBet bet, IRandomSource random)
    {
        while (true)
        {
            var spin = CleopatraSpin.Draw(random);
            if (spin.OpensBonus || spin.OpensFreeGame)
            {
                continue;
            }

            return CleopatraGame.Opened(bet, spin, CleopatraBonus.Open(spin.Matrix, random), false, OutcomeSource.Drawn).State;
        }
    }

    private static Run Play(CoinBet bet, ulong seed, int spins)
    {
        var slot = (ICc30Slot)new CleopatraGame();
        var random = new Xoshiro(seed);
        double stake = bet.TotalBet;
        var whole = new Moments();
        var pool = CleopatraGame.Pools.Seed(JackpotTier.Grand, bet);
        var contribution = CleopatraGame.Pools.Contribution(JackpotTier.Grand, bet);
        var run = new Run();
        for (var paid = 0; paid < spins; paid++)
        {
            pool += contribution;
            run.Fed += contribution / stake;
            var step = slot.Spin(bet, Cc30SlotCarries.None, Cc30SlotLevers.None, random);
            double won = step.Won;
            run.Paid += step.Won / stake;
            var opened = CleopatraGame.ReadShown(step.Shown);
            var spin = opened.Spin ?? throw new InvalidOperationException("A paid spin that shows none.");
            run.Triggers += spin.OpensFreeGame ? 1 : 0;
            run.Bonuses += spin.OpensBonus ? 1 : 0;
            while (step.Next is { } next)
            {
                var free = next == PlayCommand.FreeSpin;
                step = slot.Advance(step.State, next, 0, random)
                    ?? throw new InvalidOperationException("A session that waits for a command its version will not take.");
                won += step.Won;
                if (free)
                {
                    run.FreeSpins++;
                    run.Free += step.Won / stake;
                }
                else
                {
                    run.Respins++;
                    run.Bonus += step.Won / stake;
                }

                if (step.Pop is { } pop)
                {
                    run.Pops++;
                    won += pool + pop.Boost;
                    run.Jackpot += pool / stake;
                    pool = CleopatraGame.Pools.Seed(JackpotTier.Grand, bet);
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
            lock (typeof(CleopatraRtpTests))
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

        public double Free { get; set; }

        public double Bonus { get; set; }

        public double Jackpot { get; set; }

        public double Fed { get; set; }

        public long Triggers { get; set; }

        public long Bonuses { get; set; }

        public long FreeSpins { get; set; }

        public long Respins { get; set; }

        public long Pops { get; set; }

        /// <summary>What the paid spins themselves paid, over what they staked.</summary>
        public double BasePart => Paid / Spins;

        /// <summary>What the free spins paid, the pools left out.</summary>
        public double FreePart => Free / Spins;

        /// <summary>What the bonus boards paid.</summary>
        public double BonusPart => Bonus / Spins;

        public double FreeRate => Triggers / (double)Spins;

        public double BonusRate => Bonuses / (double)Spins;

        public double FreeSpinsEach => FreeSpins / (double)Math.Max(1, Triggers);

        public double RespinsEach => Respins / (double)Math.Max(1, Bonuses);

        public override string ToString() => string.Format(
            CultureInfo.InvariantCulture,
            "total {0:P4} ± {1:P4} over {2:N0} paid spins — paid spins {3:P4} + free spins {4:P4} + bonus boards {5:P4} + the pools {6:P4}; fed to the pools {7:P4}; the free game opens 1 in {8:N0} and runs {9:N2} spins; the bonus opens 1 in {10:N0} and runs {11:N2} respins; {12:N0} pops, 1 in {13:N0} paid spins",
            Total,
            Deviation,
            Spins,
            BasePart,
            FreePart,
            BonusPart,
            Jackpot / Spins,
            Fed / Spins,
            1 / Math.Max(double.Epsilon, FreeRate),
            FreeSpinsEach,
            1 / Math.Max(double.Epsilon, BonusRate),
            RespinsEach,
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
