using System.Globalization;
using System.Numerics;
using Games.Slots.ThanTai;
using Games.Slots.ThanTai.WildPops;

namespace Games.Slots.Tests;

/// <summary>
/// Thần Tài WildPops' return (docs/cong/SO-LUAT-NHOM-A.md §22, option B: 93.582% with the jackpot, X2 apart), two ways.
/// <para>
/// Exactly, as §22 reckons it. One line over every 11⁵ way of its five cells through the real <see cref="LinePays.Read"/>: every line reads alike
/// and the 25 lines add up. The lines of Jackpots and Wilds only, over the whole grid, each cell other, Wild or Jackpot (27 ways a reel):
/// - the chance a spin pops on a line of Jackpots (a);
/// - the chance it shows a line of five Wilds and no such line (b);
/// - the pay of the line that pops, which it does not pay.
/// The jackpot as a renewal: after a pop it is back at its seed, 5,000 line stakes, and each spin of every line feeds it a quarter of a line stake,
/// so for D = 12,000 spins a pop pays no more than 8,000 line stakes and five Wilds pay their 8,000; after that they take the jackpot. Spins below
/// before the cycle ends: t1 = (1 − (1 − a)^D) / a; above: t2 = (1 − a)^D / (a + b); a pop every t1 + t2 spins. Free spins, scatters and Lucky
/// Cat Treasure as Sunwin's (ThanTaiRtpTests).
/// </para>
/// <para>
/// And by simulation of the real draws, each paid spin with the free spins it brings, the jackpot a pool every spin feeds and every pop empties
/// back to its seed, each spin settled against it as the store settles it (<see cref="SpinOutcome.AgainstPool"/>). Set SLOTS_RTP_SPINS for a longer
/// run, SLOTS_RTP_REPORT for a file.
/// </para>
/// </summary>
public sealed class ThanTaiWildPopsRtpTests
{
    private const short Gid = 2204;
    private const long Stake = 100;
    private const int LineCount = 25;
    private const long TotalBet = Stake * LineCount;
    private const long Seed = 5_000 * Stake;
    private const long Contribution = TotalBet * 100 / PayRates.Scale;
    private const long FiveWilds = 8_000 * Stake;
    private const int DefaultSpins = 400_000;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("SLOTS_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    [Fact]
    public void Than_tai_wild_pops_returns_option_b_reckoned_exactly()
    {
        var exact = Reckoning.Exact();
        Report(
            "ThanTai WildPops exact",
            string.Format(
                CultureInfo.InvariantCulture,
                "total {0:P3}: lines {1:P3}, five Wilds the house pays {2:P3}, bonus {3:P3}, jackpot {4:P3} (a pop 1 in {5:N0} spins, {6:P1} of them by five Wilds, below 8,000 stakes {7:P1} of the spins), free spins x{8:N4}",
                exact.Total,
                exact.Lines,
                exact.FiveWildsPaid,
                exact.Bonus,
                exact.Jackpot,
                1 / exact.PopRate,
                exact.PopsByFiveWilds,
                exact.Below,
                1 + exact.FreeChain));

        // docs/cong/SO-LUAT-NHOM-A.md §22, option B: 73.282 · 2.883 · 6.319 · 4.467 (× 1.0763) = 93.582%; a pop 1 in 5,769; 4.8%; 90.6%.
        Assert.Equal(0.9358, exact.Total, 4);
        Assert.Equal(0.7328, exact.Lines, 4);
        Assert.Equal(0.0288, exact.FiveWildsPaid, 4);
        Assert.Equal(0.0632, exact.Bonus, 4);
        Assert.Equal(0.0447, exact.Jackpot, 4);
        Assert.Equal(5_769, Math.Round(1 / exact.PopRate));
        Assert.Equal(0.048, exact.PopsByFiveWilds, 3);
        Assert.Equal(0.906, exact.Below, 3);
    }

    [Fact]
    public void A_simulation_of_the_real_draws_settled_against_the_pool_meets_the_exact_return()
    {
        var machine = new ThanTaiWildPopsMachine(Gid);
        int[] lines = [.. Enumerable.Range(0, LineCount)];
        Assert.Equal(TotalBet, machine.TotalBet(Stake, lines));
        var random = new SeededRandom(20261215);
        var spins = Spins;
        var pool = Seed;
        double sum = 0;
        double squares = 0;
        double jackpots = 0;
        long pops = 0;
        long popsByFiveWilds = 0;
        long freeSpins = 0;
        long below = 0;
        long every = 0;
        for (var paid = 0; paid < spins; paid++)
        {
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

                // As SlotSpinStore settles it: what a pop pays now is the pool with this spin's contribution.
                var drawn = machine.Evaluate(machine.Draw(random), Stake, lines);
                var worth = pool + Contribution;
                var outcome = drawn.AgainstPool(worth);
                every++;
                below += worth <= FiveWilds ? 1 : 0;
                pool += Contribution;
                back += outcome.Won;
                if (outcome.Jackpot)
                {
                    pops++;
                    if (!drawn.Jackpot)
                    {
                        // Five Wilds took it: only ever a jackpot above their 8,000 line stakes.
                        Assert.True(worth > FiveWilds);
                        popsByFiveWilds++;
                    }

                    fromPool += pool;
                    pool = Seed;
                }
                else if (drawn.PoolOrPay is not null)
                {
                    Assert.True(worth <= FiveWilds);
                }

                if (outcome.OpensBonus)
                {
                    back += machine.Bonus.Pays(machine.Bonus.Draw(random, outcome.BonusSymbols), Stake, LineCount);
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
        var withoutJackpot = exact.Total - (exact.Jackpot * (1 + exact.FreeChain));
        var expectedPops = every * exact.PopRate;
        Report(
            $"ThanTai WildPops simulated, {spins} paid spins",
            string.Format(
                CultureInfo.InvariantCulture,
                "without the jackpot {0:P3} (± {1:P3}; exact {2:P3}), jackpot {3:P3} ({4} pops, {5} by five Wilds; exact {6:N0}), below 8,000 stakes {7:P1}, {8:N4} free spins a paid one",
                mean,
                deviation,
                withoutJackpot,
                jackpots / spins,
                pops,
                popsByFiveWilds,
                expectedPops,
                below / (double)every,
                freeSpins / (double)spins));

        // Five deviations: a seeded run does not wander; a table, a reading or a settling that changed does.
        Assert.InRange(mean, withoutJackpot - (5 * deviation) - 0.0005, withoutJackpot + (5 * deviation) + 0.0005);
        Assert.InRange(pops, expectedPops - (5 * Math.Sqrt(expectedPops)), expectedPops + (5 * Math.Sqrt(expectedPops)));
        Assert.InRange(freeSpins / (double)spins, exact.FreeChain * 0.97, exact.FreeChain * 1.03);
    }

    private static void Report(string name, string numbers)
    {
        var line = name + ": " + numbers;
        TestContext.Current.SendDiagnosticMessage(line);
        if (Environment.GetEnvironmentVariable("SLOTS_RTP_REPORT") is { Length: > 0 } file)
        {
            lock (typeof(ThanTaiWildPopsRtpTests))
            {
                File.AppendAllText(file, line + Environment.NewLine);
            }
        }
    }

    /// <summary>The exact parts of the return, each over the total bet of a spin of every line.</summary>
    private sealed record Reckoning(double Lines, double FiveWildsPaid, double Bonus, double FreeSpinsASpin, double PopRate, double PopsByFiveWilds, double Below, double Jackpot)
    {
        /// <summary>The free spins a paid spin brings, on average: each spin awards f, so f / (1 − f).</summary>
        public double FreeChain => FreeSpinsASpin / (1 - FreeSpinsASpin);

        public double Total => (Lines + FiveWildsPaid + Bonus + Jackpot) * (1 + FreeChain);

        public static Reckoning Exact()
        {
            var table = ThanTaiWildPopsMachine.Reel.Weights;
            decimal total = ThanTaiWildPopsMachine.Reel.Total;
            decimal ways = 0;
            decimal rate = 0;
            decimal popRates = 0;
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
                                var read = ThanTaiWildPopsMachine.Pays.Read(cells);

                                // A line pops exactly when it is Jackpots and Wilds with a Jackpot; five Wilds read 8,000 and never pop.
                                var jackpotsAndWilds = !cells.ContainsAnyExcept(ThanTaiGrid.Wild, ThanTaiGrid.Jackpot);
                                Assert.Equal(jackpotsAndWilds && cells.Contains(ThanTaiGrid.Jackpot), read.Pops);
                                if (!cells.ContainsAnyExcept(ThanTaiGrid.Wild))
                                {
                                    Assert.Equal(FiveWilds / Stake * PayRates.Scale, read.RateBp);
                                }
                                else if (read.Pops)
                                {
                                    popRates += weight * read.RateBp;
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
            var wild = Chance(ThanTaiGrid.Wild);
            var jackpot = Chance(ThanTaiGrid.Jackpot);
            var grid = Walk(wild, jackpot);

            // The grid's walk agrees with the line's: as many lines of five Wilds, and of Jackpots and Wilds read without the pop.
            Assert.Equal(LineCount * Math.Pow(wild, 5), grid.FiveWildLines, 12);
            Assert.Equal(LineCount * (double)(popRates / (ways * PayRates.Scale)), grid.PopLineRates, 10);

            // Each line costs one line stake: the expected rate of a line is the lines' share of the return. A line of Jackpots and Wilds pays its
            // reading without the pop, but for the one that pops.
            var lines = (double)((rate + popRates) / (ways * PayRates.Scale)) - (grid.PoppedRate / PayRates.Scale / LineCount);

            // The renewal: for D spins after a pop the jackpot pays no more than five Wilds; it pops on a line of Jackpots (a), and above them
            // on five Wilds too (b).
            const long belowSpins = (FiveWilds - Seed) / Contribution;
            var (popsOnJackpots, popsOnFiveWilds) = (grid.Pops, grid.FiveWildsAlone);
            var stays = Math.Pow(1 - popsOnJackpots, belowSpins);
            var t1 = (1 - stays) / popsOnJackpots;
            var t2 = stays / (popsOnJackpots + popsOnFiveWilds);
            var popRate = 1 / (t1 + t2);
            var above = t2 / (t1 + t2);
            var fiveWildsPaid = FiveWilds / (double)TotalBet * (grid.FiveWildLines - (popsOnFiveWilds * above));

            var scatters = Counts(ThanTaiGrid.Scatter);
            var cats = Counts(ThanTaiGrid.LuckyCat);
            double freeSpins = 0;
            for (var n = 0; n < scatters.Length; n++)
            {
                freeSpins += scatters[n] * ThanTaiGrid.FreeSpinsFor(n);
            }

            var treasure = ThanTaiGrid.LuckyCatTreasure;
            var prizes = Mean(treasure.Prizes, item => treasure.PrizeOf(item)!.Value);
            var length = Mean(treasure.Picks, picks => picks);
            double bonus = 0;
            for (var n = treasure.LeastSymbols; n < cats.Length; n++)
            {
                bonus += cats[n] * treasure.MultipliersFor(n).Average() * length * prizes;
            }

            var jackpotShare = (Contribution / (double)TotalBet) + (popRate * Seed / TotalBet);

            // Every cycle ends on one pop: on five Wilds when it reached them and they came before a line of Jackpots.
            return new Reckoning(lines, fiveWildsPaid, bonus, freeSpins, popRate, stays * popsOnFiveWilds / (popsOnJackpots + popsOnFiveWilds), 1 - above, jackpotShare);
        }

        /// <summary>
        /// The lines of Jackpots and Wilds over the whole grid: each reel's three cells other, Wild or Jackpot, 27 ways a reel, walked reel by
        /// reel while a line may still run through. Each line in a 25-bit mask.
        /// </summary>
        private static GridLines Walk(double wild, double jackpot)
        {
            var paths = new ThanTaiWildPopsMachine(Gid).Lines;
            var runs = new uint[ThanTaiGrid.ReelCount, 27];
            var jackpots = new uint[ThanTaiGrid.ReelCount, 27];
            var chances = new double[27];
            for (var way = 0; way < 27; way++)
            {
                chances[way] = 1;
                for (var row = 0; row < 3; row++)
                {
                    var cell = way / (int)Math.Pow(3, row) % 3;
                    chances[way] *= cell switch { 0 => 1 - wild - jackpot, 1 => wild, _ => jackpot };
                    for (var reel = 0; reel < ThanTaiGrid.ReelCount; reel++)
                    {
                        for (var line = 0; line < LineCount; line++)
                        {
                            if (paths[line][reel] == row && cell != 0)
                            {
                                runs[reel, way] |= 1u << line;
                                jackpots[reel, way] |= cell == 2 ? 1u << line : 0;
                            }
                        }
                    }
                }
            }

            // What a line of Jackpots and Wilds reads without the pop, by which of its reels hold a Jackpot.
            var rates = new long[32];
            Span<short> cells = stackalloc short[5];
            for (var pattern = 1; pattern < 32; pattern++)
            {
                for (var reel = 0; reel < 5; reel++)
                {
                    cells[reel] = (pattern & (1 << reel)) != 0 ? ThanTaiGrid.Jackpot : ThanTaiGrid.Wild;
                }

                rates[pattern] = ThanTaiWildPopsMachine.Pays.Read(cells).RateBp;
            }

            var sums = new GridLines();
            var held = new uint[ThanTaiGrid.ReelCount];
            Step(0, (1u << LineCount) - 1, 1.0);
            return sums;

            void Step(int reel, uint alive, double chance)
            {
                if (reel == ThanTaiGrid.ReelCount)
                {
                    uint withJackpot = 0;
                    foreach (var jackpotsOfReel in held)
                    {
                        withJackpot |= jackpotsOfReel;
                    }

                    var popping = alive & withJackpot;
                    var fiveWilds = alive & ~withJackpot;
                    sums.FiveWildLines += chance * BitOperations.PopCount(fiveWilds);
                    if (popping == 0)
                    {
                        sums.FiveWildsAlone += fiveWilds != 0 ? chance : 0;
                        return;
                    }

                    sums.Pops += chance;
                    var first = true;
                    for (var rest = popping; rest != 0; rest &= rest - 1)
                    {
                        var line = BitOperations.TrailingZeroCount(rest);
                        var pattern = 0;
                        for (var at = 0; at < ThanTaiGrid.ReelCount; at++)
                        {
                            pattern |= (int)((held[at] >> line) & 1) << at;
                        }

                        sums.PopLineRates += chance * rates[pattern] / PayRates.Scale;
                        if (first)
                        {
                            // The line of lowest id pops (ThanTaiWildPopsMachine.Evaluate): it is not paid its reading.
                            sums.PoppedRate += chance * rates[pattern];
                            first = false;
                        }
                    }

                    return;
                }

                for (var way = 0; way < 27; way++)
                {
                    var still = alive & runs[reel, way];
                    if (still == 0)
                    {
                        continue;
                    }

                    held[reel] = jackpots[reel, way];
                    Step(reel + 1, still, chance * chances[way]);
                }
            }
        }

        private static double Chance(short symbol) =>
            ThanTaiWildPopsMachine.Reel.Weights.Single(entry => entry.Symbol == symbol).Weight / (double)ThanTaiWildPopsMachine.Reel.Total;

        /// <summary>The chance of each count of a symbol over the fifteen cells, every cell drawn alike.</summary>
        private static double[] Counts(short symbol)
        {
            var p = Chance(symbol);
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

    /// <summary>The grid's sums: chances, and lines or line stakes weighted by their chance.</summary>
    private sealed class GridLines
    {
        /// <summary>The chance a spin shows a line of Jackpots and Wilds: it pops (a).</summary>
        public double Pops { get; set; }

        /// <summary>The chance a spin shows a line of five Wilds and no line that pops (b).</summary>
        public double FiveWildsAlone { get; set; }

        /// <summary>Lines of five Wilds a spin shows, on average.</summary>
        public double FiveWildLines { get; set; }

        /// <summary>What the lines of Jackpots and Wilds a spin shows read without the pop, in line stakes, on average.</summary>
        public double PopLineRates { get; set; }

        /// <summary>What the line that pops reads without the pop, in parts of ten thousand of a line stake, on average.</summary>
        public double PoppedRate { get; set; }
    }
}
