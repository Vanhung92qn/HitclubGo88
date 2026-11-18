using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.TuThanThu;

namespace Games.Slots.Tests;

/// <summary>
/// Tứ Thần Thú's return (docs/THIET-KE-SLOT-CC30-CASCADE.md C3: ~93.5% with the jackpot), by simulation of the real draws through the
/// game's own steps: each paid spin with its whole chain of tumbles and guardians played out. Chains, the bar and the guardians leave no
/// product to reckon, so the reckoning is the simulation, run long once (20,000,000 paid spins, TuThanThuOdds.Approved) and short here.
/// The GRAND counts at its seed, plus the 1% every paid spin feeds it. TUTHANTHU_RTP_SPINS sets the paid spins; SLOTS_RTP_REPORT names a
/// file for the numbers.
/// </summary>
public sealed class TuThanThuRtpTests
{
    private const int DefaultSpins = 200_000;

    // The long run of the approved odds (2026-11-19, 20,000,000 paid spins, seed 411): what a shorter run must not stray from.
    private const double Total = 0.9373;
    private const double PaidSpins = 0.3318;
    private const double ChainEvery = 1.72;

    // The default short run itself (200,000 paid spins, seed 411): seeded, so it lands on its own numbers to the draw. Five deviations of
    // it are ±4.5 points — wide enough to miss a table that moved the return by three; its own figures are not.
    private const double ShortTotal = 0.9451;
    private const double ShortPaidSpins = 0.3332;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("TUTHANTHU_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    [Fact]
    public void A_simulation_of_the_real_draws_returns_the_approved_rate()
    {
        var game = new TuThanThuGame();
        var random = new Xoshiro(411);
        var bet = TuThanThuGame.Ladder.Of("10")!.Value;
        var spins = Spins;
        var all = new Moments();
        var paid = new Moments();
        double tumbles = 0;
        double guarded = 0;
        var freed = new long[5];
        long chains = 0;
        long steps = 0;
        long longest = 0;
        long capped = 0;
        long grands = 0;
        for (var at = 0; at < spins; at++)
        {
            var step = game.Spin(bet, Cc30SlotCarries.None, Cc30SlotLevers.None, random);
            double won = step.Won / (double)bet.Coin;
            paid.Add(won / bet.Coins);
            var chain = 0;
            while (step.Next is { } next)
            {
                var ran = TuThanThuGame.Read(step.State).Ran;
                step = game.Advance(step.State, next, 0, random)!;
                var coins = step.Won / (double)bet.Coin;
                won += coins;
                if (ran == 0 && TuThanThuGame.Read(step.State).Ran == 0)
                {
                    tumbles += coins;
                }
                else
                {
                    guarded += coins;
                }

                grands += step.Pop is null ? 0 : 1;
                chain++;
            }

            var end = TuThanThuGame.Read(step.State);
            freed[end.Ran]++;
            chains += chain > 0 ? 1 : 0;
            steps += chain;
            longest = Math.Max(longest, chain);
            capped += chain >= TuThanThuOdds.Approved.StepCap ? 1 : 0;
            all.Add(won / bet.Coins);
        }

        var bets = spins * (double)bet.Coins;
        var jackpot = (grands * (double)TuThanThuGame.Pools.SeedCoins(JackpotTier.Grand) / bets) + (TuThanThuGame.Pools.ContributionBp(JackpotTier.Grand) / (double)PayRates.Scale);
        var total = all.Mean + jackpot;
        Report(
            $"TuThanThu simulated, {spins} paid spins",
            string.Format(
                CultureInfo.InvariantCulture,
                "{0:P2} ± {1:P2} with the jackpot: paid spins {2:P2}, tumbles before a guardian {3:P2} (a chain 1 in {4:N2}, {5:N2} steps, longest {6}, capped {7}), " +
                "with guardians {8:P2} (Huyền Vũ 1 in {9:N0}, Thanh Long 1 in {10:N0}, Bạch Hổ 1 in {11:N0}, Chu Tước 1 in {12:N0}), GRAND {13:P2} ({14} pops)",
                total,
                all.Deviation,
                paid.Mean,
                tumbles / bets,
                spins / (double)Math.Max(1, chains),
                steps / (double)Math.Max(1, chains),
                longest,
                capped,
                guarded / bets,
                spins / (double)Math.Max(1, freed[1] + freed[2] + freed[3] + freed[4]),
                spins / (double)Math.Max(1, freed[2] + freed[3] + freed[4]),
                spins / (double)Math.Max(1, freed[3] + freed[4]),
                spins / (double)Math.Max(1, freed[4]),
                jackpot,
                grands));

        // Five deviations of this run from the long one: a seeded run does not wander; a table, a reading or a draw that changed does.
        Assert.InRange(total, Total - (5 * all.Deviation), Total + (5 * all.Deviation));
        Assert.InRange(paid.Mean, PaidSpins - (5 * paid.Deviation), PaidSpins + (5 * paid.Deviation));
        Assert.InRange(spins / (double)chains, ChainEvery * 0.95, ChainEvery * 1.05);
        if (spins == DefaultSpins)
        {
            Assert.InRange(total, ShortTotal - 0.0005, ShortTotal + 0.0005);
            Assert.InRange(paid.Mean, ShortPaidSpins - 0.0005, ShortPaidSpins + 0.0005);
        }
    }

    private static void Report(string name, string numbers)
    {
        var line = name + ": " + numbers;
        TestContext.Current.SendDiagnosticMessage(line);
        if (Environment.GetEnvironmentVariable("SLOTS_RTP_REPORT") is { Length: > 0 } file)
        {
            File.AppendAllText(file, line + Environment.NewLine);
        }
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
