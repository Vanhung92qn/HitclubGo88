using System.Globalization;
using Games.Slots.ThanTai;
using Games.Slots.ThanTai.Classic;

namespace Games.Slots.Tests;

/// <summary>
/// Thần Tài's return (docs/THIET-KE-SLOT-LON.md §3, Q2: ~93.5% with the jackpot, X2 apart), two ways. Exactly: one line over
/// every 11⁵ way of its five cells through the real <see cref="LinePays.Read"/> (every cell is drawn from the same table, so
/// every line reads alike and the 25 lines add up) — but the pop over the whole grid, as the machine pays it: once a spin, every
/// further line of five jackpot symbols paid as four (<see cref="PopReckoning"/>) —, the scatters and bonus symbols over the
/// fifteen cells, the free spins as a
/// chain (each spin awards f on average, so a paid spin brings f / (1 − f) free ones) and the bonus round from its tables. And by
/// simulation of the real draws, each paid spin played with the free spins it brings, the jackpot as a pool that every spin
/// feeds 1% of its bet and a pop empties back to its seed. Set SLOTS_RTP_SPINS for a longer run, SLOTS_RTP_REPORT for a file.
/// </summary>
public sealed class ThanTaiRtpTests
{
    private const long Stake = 100;
    private const int LineCount = 25;
    private const long TotalBet = Stake * LineCount;
    private const long Seed = 5_000 * Stake;
    private const int ContributionBp = 100;
    private const int DefaultSpins = 1_000_000;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("SLOTS_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    [Fact]
    public void Than_tai_returns_the_approved_rate_reckoned_exactly()
    {
        var exact = Reckoning.Exact();
        Report(
            "ThanTai exact",
            string.Format(
                CultureInfo.InvariantCulture,
                "total {0:P3}: lines {1:P3}, bonus {2:P3} (1 in {3:N0}), free spins {4:P3} (a trigger 1 in {5:N0}, {6:N4} awarded a spin), jackpot {7:P3} (a pop 1 in {8:N0} spins)",
                exact.Total,
                exact.Lines,
                exact.Bonus,
                1 / exact.BonusRate,
                exact.Total - (exact.PerSpin),
                1 / exact.TriggerRate,
                exact.FreeSpinsASpin,
                exact.Jackpot,
                1 / exact.PopRate));

        // Corrected 2026-12-14: the reckoning before counted a pop for every line of five jackpot symbols (0.9358, 0.0128, a pop
        // 1 in 72,631); the machine pops once a spin.
        Assert.Equal(0.9357, exact.Total, 4);
        Assert.Equal(0.7935, exact.Lines, 4);
        Assert.Equal(0.0632, exact.Bonus, 4);
        Assert.Equal(0.0126, exact.Jackpot, 4);
        Assert.Equal(75_627, Math.Round(1 / exact.PopRate));
    }

    [Fact]
    public void A_simulation_of_the_real_draws_meets_the_exact_return()
    {
        var machine = new ThanTaiClassicMachine();
        int[] lines = [.. Enumerable.Range(0, LineCount)];
        Assert.Equal(TotalBet, machine.TotalBet(Stake, lines));
        var random = new SeededRandom(20261106);
        var spins = Spins;
        var pool = Seed;
        double sum = 0;
        double squares = 0;
        double jackpots = 0;
        long bonuses = 0;
        long triggers = 0;
        long pops = 0;
        long freeSpins = 0;
        for (var paid = 0; paid < spins; paid++)
        {
            // One paid spin and every free spin it brings: what the chain returns over what was charged.
            long back = 0;
            long fromPool = 0;
            var left = 1;
            var first = true;
            while (left > 0)
            {
                left--;
                if (!first)
                {
                    freeSpins++;
                }

                var outcome = machine.Evaluate(machine.Draw(random), Stake, lines);
                pool += TotalBet * ContributionBp / PayRates.Scale;
                back += outcome.Won;
                if (outcome.Jackpot)
                {
                    pops++;
                    fromPool += pool;
                    pool = Seed;
                }

                if (outcome.OpensBonus)
                {
                    bonuses++;
                    back += machine.Bonus.Pays(machine.Bonus.Draw(random, outcome.BonusSymbols), Stake, LineCount);
                }

                if (first && outcome.FreeSpins > 0)
                {
                    triggers++;
                }

                left += outcome.FreeSpins;
                first = false;
            }

            var ratio = back / (double)TotalBet;
            sum += ratio;
            squares += ratio * ratio;
            jackpots += fromPool / (double)TotalBet;
        }

        var exact = Reckoning.Exact();
        var mean = sum / spins;
        var deviation = Math.Sqrt(Math.Max(0, (squares / spins) - (mean * mean)) / spins);
        Report(
            $"ThanTai simulated, {spins} paid spins",
            string.Format(
                CultureInfo.InvariantCulture,
                "without the jackpot {0:P3} (± {1:P3}; exact {2:P3}), jackpot {3:P3} ({4} pops), bonus 1 in {5:N0}, free trigger 1 in {6:N0}, {7:N4} free spins a paid one",
                mean,
                deviation,
                exact.Total - (exact.Jackpot * (1 + exact.FreeChain)),
                jackpots / spins,
                pops,
                spins / (double)Math.Max(1, bonuses),
                spins / (double)Math.Max(1, triggers),
                freeSpins / (double)spins));

        // Five deviations: a seeded run does not wander; a table or a draw that changed does.
        var withoutJackpot = exact.Total - (exact.Jackpot * (1 + exact.FreeChain));
        Assert.InRange(mean, withoutJackpot - (5 * deviation) - 0.0005, withoutJackpot + (5 * deviation) + 0.0005);
        Assert.InRange(freeSpins / (double)spins, exact.FreeChain * 0.97, exact.FreeChain * 1.03);
    }

    private static void Report(string name, string numbers)
    {
        var line = name + ": " + numbers;
        TestContext.Current.SendDiagnosticMessage(line);
        if (Environment.GetEnvironmentVariable("SLOTS_RTP_REPORT") is { Length: > 0 } file)
        {
            lock (typeof(ThanTaiRtpTests))
            {
                File.AppendAllText(file, line + Environment.NewLine);
            }
        }
    }

    /// <summary>The exact parts of the return, each over the total bet of a spin of every line.</summary>
    private sealed record Reckoning(double Lines, double Bonus, double BonusRate, double TriggerRate, double FreeSpinsASpin, double PopRate, double Jackpot)
    {
        /// <summary>The free spins a paid spin brings, on average: each spin awards f, so f / (1 − f).</summary>
        public double FreeChain => FreeSpinsASpin / (1 - FreeSpinsASpin);

        /// <summary>What one spin returns, paid or free.</summary>
        public double PerSpin => Lines + Bonus + Jackpot;

        public double Total => PerSpin * (1 + FreeChain);

        public static Reckoning Exact()
        {
            var table = ThanTaiClassicMachine.Reel.Weights;
            decimal total = ThanTaiClassicMachine.Reel.Total;
            decimal ways = 0;
            decimal rate = 0;
            decimal popWays = 0;
            Span<short> cells = stackalloc short[5];
            foreach (var (a, wa) in table)
            {
                foreach (var (b, wb) in table)
                {
                    foreach (var (c, wc) in table)
                    {
                        foreach (var (d, wd) in table)
                        {
                            foreach (var (e, we) in table)
                            {
                                decimal weight = (long)wa * wb * wc * wd * we;
                                ways += weight;
                                cells[0] = a;
                                cells[1] = b;
                                cells[2] = c;
                                cells[3] = d;
                                cells[4] = e;
                                var read = ThanTaiClassicMachine.Pays.Read(cells);
                                if (read.Pops)
                                {
                                    popWays += weight;
                                }
                                else
                                {
                                    rate += weight * read.RateBp;
                                }
                            }
                        }
                    }
                }
            }

            Assert.Equal(total * total * total * total * total, ways);

            // Each line costs one stake: the expected rate of a line is the lines' share of the return.
            var lines = (double)(rate / (ways * PayRates.Scale));

            // The pop, over the grid: once a spin however many lines of five jackpot symbols it shows, every further one paid as
            // four (ThanTaiClassicMachine.Evaluate). A line pops exactly when its five cells hold the jackpot symbol itself: the real
            // read above agrees (popWays). Counted line by line, the pop would be the average NUMBER of such lines (the reckoning
            // before 2026-12-14), above the chance of one.
            var jackpotChance = ThanTaiClassicMachine.Reel.Weights.Single(entry => entry.Symbol == ThanTaiGrid.Jackpot).Weight / (double)total;
            Assert.Equal((double)(popWays / ways), Math.Pow(jackpotChance, 5), 15);
            var (popRate, furtherLines) = PopReckoning.Of(new ThanTaiClassicMachine().Lines, LineGrid.Rows, [.. Enumerable.Repeat(jackpotChance, 5)]);
            lines += furtherLines * ThanTaiClassicMachine.Pays.RateOf(ThanTaiGrid.Jackpot, 4) / PayRates.Scale / LineCount;

            var scatters = Counts(ThanTaiGrid.Scatter);
            var cats = Counts(ThanTaiGrid.LuckyCat);
            double freeSpins = 0;
            double triggers = 0;
            for (var n = 0; n < scatters.Length; n++)
            {
                freeSpins += scatters[n] * ThanTaiGrid.FreeSpinsFor(n);
                triggers += ThanTaiGrid.FreeSpinsFor(n) > 0 ? scatters[n] : 0;
            }

            var treasure = ThanTaiGrid.LuckyCatTreasure;
            var prizes = Mean(treasure.Prizes, item => treasure.PrizeOf(item)!.Value);
            var length = Mean(treasure.Picks, picks => picks);
            double bonus = 0;
            double opens = 0;
            for (var n = treasure.LeastSymbols; n < cats.Length; n++)
            {
                opens += cats[n];
                bonus += cats[n] * treasure.MultipliersFor(n).Average() * length * prizes;
            }

            var jackpot = (ContributionBp / (double)PayRates.Scale) + (popRate * Seed / TotalBet);
            return new Reckoning(lines, bonus, opens, triggers, freeSpins, popRate, jackpot);
        }

        /// <summary>The chance of each count of a symbol over the fifteen cells, every cell drawn alike.</summary>
        private static double[] Counts(short symbol)
        {
            var p = ThanTaiClassicMachine.Reel.Weights.Single(entry => entry.Symbol == symbol).Weight / (double)ThanTaiClassicMachine.Reel.Total;
            var counts = new double[16];
            for (var n = 0; n <= 15; n++)
            {
                counts[n] = Choose(15, n) * Math.Pow(p, n) * Math.Pow(1 - p, 15 - n);
            }

            return counts;
        }

        private static double Choose(int n, int k)
        {
            double result = 1;
            for (var i = 1; i <= k; i++)
            {
                result = result * (n - k + i) / i;
            }

            return result;
        }

        private static double Mean(WeightedSymbols bag, Func<short, int> value) =>
            bag.Weights.Sum(entry => (double)entry.Weight * value(entry.Symbol)) / bag.Total;
    }
}
