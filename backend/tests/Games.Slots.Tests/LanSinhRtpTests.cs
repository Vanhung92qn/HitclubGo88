using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.LanSinh;

namespace Games.Slots.Tests;

/// <summary>
/// Lân Sinh Phú Quý's return (docs/THIET-KE-SLOT-CC30-WAYS.md W4: ~93.5% with the jackpots), by simulation of the real draws: each paid
/// spin, its free game played out with every spin it adds, and each Lì Xì Phát Lộc counted at what it pays on average — the pools at
/// their seeds plus the house's extras, by <see cref="LanSinhOdds.Winners"/> — with the 0.8% every paid spin feeds the pools (what a pool
/// pays above its seed is what was fed). LANSINH_RTP_SPINS sets the paid spins for a longer run; SLOTS_RTP_REPORT names a file for the numbers.
/// </summary>
public sealed class LanSinhRtpTests
{
    private const int DefaultSpins = 300_000;

    private const double Target = 0.935;

    /// <summary>A paid spin's bet, in coins.</summary>
    private const double Bet = 20;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("LANSINH_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    [Fact]
    public void A_simulation_of_the_real_draws_returns_the_approved_rate()
    {
        var random = new Xoshiro(330);
        var spins = Spins;
        var lines = new Moments();
        var plain = new Moments();
        long triggers = 0;
        long freeSpins = 0;
        long retriggers = 0;
        long paidEnvelopes = 0;
        long freeEnvelopes = 0;
        long strips = 0;
        long turns = 0;
        long wilds = 0;
        var runs = new long[6];
        var tiers = new long[5];
        double freeCoins = 0;
        for (var paid = 0; paid < spins; paid++)
        {
            var spin = LanSinhSpin.Draw(free: false, random);
            double won = spin.WonCoins;
            wilds += spin.Wilds;
            strips += spin.Stack is null ? 0 : 1;
            turns += spin.Turned ? 1 : 0;
            if (spin.Envelopes)
            {
                paidEnvelopes++;
                tiers[(int)LuckyEnvelopes.Draw(random).Winner]++;
            }

            var left = spin.FreeSpinsWon;
            if (left > 0)
            {
                triggers++;
                runs[spin.ScatterReels]++;
                while (left > 0)
                {
                    var free = LanSinhSpin.Draw(free: true, random);
                    freeSpins++;
                    retriggers += free.FreeSpinsWon > 0 ? 1 : 0;
                    left += free.FreeSpinsWon - 1;
                    won += free.WonCoins;
                    freeCoins += free.WonCoins;
                    if (free.Envelopes)
                    {
                        freeEnvelopes++;
                        tiers[(int)LuckyEnvelopes.Draw(random).Winner]++;
                    }
                }
            }

            lines.Add(spin.WonCoins / Bet);
            plain.Add(won / Bet);
        }

        var envelopeValue = EnvelopeValue();
        var envelopes = (paidEnvelopes + freeEnvelopes) * envelopeValue / Bet / spins;
        var contribution = LanSinhGame.Pools.Tiers.Sum(tier => LanSinhGame.Pools.ContributionBp(tier)) / (double)PayRates.Scale;
        var total = plain.Mean + envelopes + contribution;
        var envelopeDeviation = Math.Sqrt(paidEnvelopes + freeEnvelopes) * envelopeValue / Bet / spins;
        var deviation = Math.Sqrt((plain.Deviation * plain.Deviation) + (envelopeDeviation * envelopeDeviation));
        Report(
            $"LanSinh simulated, {spins} paid spins",
            string.Format(
                CultureInfo.InvariantCulture,
                "total {0:P3} ± {1:P3}: paid ways {2:P3}, free game {3:P3}, Lì Xì {4:P3} (paid {5:P3}), fed {6:P2}; free game 1 in {7:N0} (runs 3/4/5: {8}/{9}/{10}), {11:N2} spins a game, +5 in {12:N0} free spins; Lì Xì 1 in {13:N0} paid spins, {14:N4} a free spin; tiers MINI/MINOR/MAJOR/GRAND {15}/{16}/{17}/{18}; strip 1 in {19:N1}, turn 1 in {20:N1}, Wilds {21:N3} a paid spin; Lì Xì pays {22:N1} bets on average",
                total,
                deviation,
                lines.Mean,
                freeCoins / Bet / spins,
                envelopes,
                paidEnvelopes * envelopeValue / Bet / spins,
                contribution,
                spins / (double)Math.Max(1, triggers),
                runs[3],
                runs[4],
                runs[5],
                freeSpins / (double)Math.Max(1, triggers),
                freeSpins / (double)Math.Max(1, retriggers),
                spins / (double)Math.Max(1, paidEnvelopes),
                freeEnvelopes / (double)Math.Max(1, freeSpins),
                tiers[1],
                tiers[2],
                tiers[3],
                tiers[4],
                spins / (double)Math.Max(1, strips),
                spins / (double)Math.Max(1, turns),
                wilds / (double)spins,
                envelopeValue / Bet));

        // Five deviations of the run, and the half point the tables are tuned to: a seeded run does not wander; a table, a reading or a
        // draw that changed does.
        Assert.InRange(total, Target - (5 * deviation) - 0.005, Target + (5 * deviation) + 0.005);
        Assert.True(triggers > 0 && paidEnvelopes > 0 && freeEnvelopes > 0, "Every feature shows in the run.");
    }

    // What one Lì Xì pays on average, in coins: each winner's pool at its seed and the house's extra, by the winners' weights.
    private static double EnvelopeValue()
    {
        var weights = LanSinhOdds.Winners.Weights;
        var total = weights.Sum(entry => entry.Weight);
        return weights.Sum(entry =>
        {
            var tier = (JackpotTier)entry.Symbol;
            return entry.Weight * (double)(LanSinhGame.Pools.SeedCoins(tier) + LuckyEnvelopes.BoostCoins(tier)) / total;
        });
    }

    private static void Report(string name, string numbers)
    {
        var line = name + ": " + numbers;
        TestContext.Current.SendDiagnosticMessage(line);
        if (Environment.GetEnvironmentVariable("SLOTS_RTP_REPORT") is { Length: > 0 } file)
        {
            lock (typeof(LanSinhRtpTests))
            {
                File.AppendAllText(file, line + Environment.NewLine);
            }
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
