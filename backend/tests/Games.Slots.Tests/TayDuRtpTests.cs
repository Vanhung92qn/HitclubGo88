using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.TayDu;

namespace Games.Slots.Tests;

/// <summary>
/// Tây Du's return (docs/THIET-KE-SLOT-CC30-WAYS.md W4: ~93.5% with the jackpots), by simulation of the real draws: each paid spin, its
/// Đại Náo Thiên Cung played out — 8 spins of held Wilds, the raw win times the multiplier at its end — and each Tiệc Bàn Đào counted at
/// its winner's pool at its seed, by <see cref="TayDuOdds.Winners"/>, with the 1.7% every paid spin feeds the pools (what a pool pays above
/// its seed is what was fed). TAYDU_RTP_SPINS sets the paid spins for a longer run; SLOTS_RTP_REPORT names a file for the numbers.
/// </summary>
public sealed class TayDuRtpTests
{
    private const int DefaultSpins = 300_000;

    private const double Target = 0.935;

    /// <summary>A paid spin's bet, in coins.</summary>
    private const double Bet = 100;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("TAYDU_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    [Fact]
    public void A_simulation_of_the_real_draws_returns_the_approved_rate()
    {
        var random = new Xoshiro(412);
        var spins = Spins;
        var lines = new Moments();
        var plain = new Moments();
        long freeGames = 0;
        long peaches = 0;
        long both = 0;
        var rows = new long[TayDuSpin.AllRows + 1];
        var tiers = new long[5];
        var multipliers = new long[64];
        double freeCoins = 0;
        long hits = 0;
        for (var paid = 0; paid < spins; paid++)
        {
            var spin = TayDuSpin.Draw(random);
            double won = spin.WonCoins;
            rows[spin.Rows]++;
            hits += spin.Wins.Count > 0 ? 1 : 0;
            if (spin.OpensPeaches)
            {
                peaches++;
                tiers[(int)PeachBanquet.Draw(random).Winner]++;
            }

            if (spin.OpensFreeGame)
            {
                freeGames++;
                both += spin.OpensPeaches ? 1 : 0;
                var free = TayDuFree.Starting;
                while (free.Left > 0)
                {
                    var next = TayDuFreeSpin.Draw(free.Wilds, random);
                    free = new TayDuFree(free.Left - 1, free.Total, free.RawCoins + next.WonCoins, free.Multiplier + next.Raise, next.Wilds);
                }

                multipliers[Math.Min(free.Multiplier, multipliers.Length - 1)]++;
                won += free.WonCoins;
                freeCoins += free.WonCoins;
            }

            lines.Add(spin.WonCoins / Bet);
            plain.Add(won / Bet);
        }

        var peachValue = PeachValue();
        var peachReturn = peaches * peachValue / Bet / spins;
        var contribution = TayDuGame.Pools.Tiers.Sum(tier => TayDuGame.Pools.ContributionBp(tier)) / (double)PayRates.Scale;
        var total = plain.Mean + peachReturn + contribution;
        var peachDeviation = Math.Sqrt(peaches) * peachValue / Bet / spins;
        var deviation = Math.Sqrt((plain.Deviation * plain.Deviation) + (peachDeviation * peachDeviation));
        var games = Math.Max(1, freeGames);
        Report(
            $"TayDu simulated, {spins} paid spins",
            string.Format(
                CultureInfo.InvariantCulture,
                "total {0:P3} ± {1:P3}: paid ways {2:P3} (hit {3:P1}), free game {4:P3}, Tiệc Bàn Đào {5:P3}, fed {6:P2}; rows 3/4/5/6 {7}/{8}/{9}/{10}; free game 1 in {11:N0}, pays {12:N1} bets on average, multiplier {13:N3} on average (×1 {14}, ×2 {15}, ×3 {16}, ×4+ {17}); Tiệc Bàn Đào 1 in {18:N0}, with a free game {19}; tiers MINOR/MAJOR/GRAND {20}/{21}/{22}",
                total,
                deviation,
                lines.Mean,
                hits / (double)spins,
                freeCoins / Bet / spins,
                peachReturn,
                contribution,
                rows[3],
                rows[4],
                rows[5],
                rows[6],
                spins / (double)games,
                freeCoins / Bet / games,
                Enumerable.Range(0, multipliers.Length).Sum(at => at * (double)multipliers[at]) / games,
                multipliers[1],
                multipliers[2],
                multipliers[3],
                multipliers.Skip(4).Sum(),
                spins / (double)Math.Max(1, peaches),
                both,
                tiers[(int)JackpotTier.Minor],
                tiers[(int)JackpotTier.Major],
                tiers[(int)JackpotTier.Grand]));

        // Five deviations of the run, and the half point the tables are tuned to: a seeded run does not wander; a table, a reading or a
        // draw that changed does.
        Assert.InRange(total, Target - (5 * deviation) - 0.005, Target + (5 * deviation) + 0.005);
        Assert.True(freeGames > 0 && peaches > 0, "Every feature shows in the run.");
    }

    // What one Tiệc Bàn Đào pays on average, in coins: each winner's pool at its seed, by the winners' weights.
    private static double PeachValue()
    {
        var weights = TayDuOdds.Winners.Weights;
        var total = weights.Sum(entry => entry.Weight);
        return weights.Sum(entry => entry.Weight * (double)TayDuGame.Pools.SeedCoins((JackpotTier)entry.Symbol) / total);
    }

    private static void Report(string name, string numbers)
    {
        var line = name + ": " + numbers;
        TestContext.Current.SendDiagnosticMessage(line);
        if (Environment.GetEnvironmentVariable("SLOTS_RTP_REPORT") is { Length: > 0 } file)
        {
            lock (typeof(TayDuRtpTests))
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
