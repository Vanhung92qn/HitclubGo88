using System.Globalization;
using System.Numerics;
using Games.Slots.HaiTac;
using static Games.Slots.HaiTac.HaiTacMachine;

namespace Games.Slots.Tests;

/// <summary>
/// Hải Tặc's return (docs/THIET-KE-SLOT-LON.md §18, HT13: ~93.5% with the jackpot, X2 apart), reckoned exactly at the rules step. A paid spin: the
/// cells of a reel are drawn alike and apart, and a Wild reel then turns whole into the Wild when any cell shows it; so a line's cell on reel 2, 3 or
/// 4 is the Wild with the chance the reel is covered, else a symbol of its table but the Wild — every way of a line's five cells, so weighed, read
/// through the real <see cref="HaiTacMachine.Pays"/> (every line reads alike, the 25 add up). The Free and Bonus symbols: on each reel nothing when it
/// is covered, else a binomial of its three cells, convolved over the five. The pop: no reel covered, every way of the Jackpots on the grid read
/// through the real <see cref="HaiTacMachine.Evaluate"/>. The chain: a Markov chain over the eight sets of stuck reels for its eight spins, each set's
/// line read through the real <see cref="HaiTacMachine.FreePays"/>, doubled for five Free symbols. The pool pays its 1% of every spin, free ones
/// too, and its seed once a pop. A seeded simulation of the real draws, chains played spin by spin, cross-checks the whole.
/// </summary>
public sealed class HaiTacRtpTests
{
    private const long Stake = 1_000;
    private const long TotalBet = Stake * LineCount;
    private const long Seed = 5_000 * Stake;
    private const int ContributionBp = 100;
    private const int DefaultSpins = 1_000_000;

    /// <summary>The approved return, as these weights give it exactly.</summary>
    private const double Approved = 0.9350;

    private static readonly int[] EveryLine = [.. Enumerable.Range(0, LineCount)];
    private static readonly int[] WildReels = [1, 2, 3];

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("SLOTS_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    [Fact]
    public void The_whole_return_is_reckoned_exactly_through_the_real_rules()
    {
        var exact = Reckoning.Exact();
        Report(
            "HaiTac exact",
            string.Format(
                CultureInfo.InvariantCulture,
                "total {0:P3}: lines {1:P3}, bonus {2:P3} (opens 1 in {3:N1}), jackpot {4:P3} (pops 1 in {5:N0}), free spins {6:P3} (a chain 1 in {7:N1}, " +
                "{8:P1} of them ×2, {9:N3} total bets a chain at ×1; stuck at its end: {10})",
                exact.Total,
                exact.Lines,
                exact.Bonus,
                1 / exact.Opens,
                exact.Pool,
                1 / exact.Pops,
                exact.Chain,
                1 / exact.Chains,
                exact.Doubled / exact.Chains,
                exact.ChainValue,
                string.Join(", ", exact.StuckAtEnd.Select((p, set) => string.Create(CultureInfo.InvariantCulture, $"{Convert.ToString(set, 2).PadLeft(3, '0')} {p:P2}")))));

        Assert.Equal(Approved, exact.Total, 4);
        Assert.Equal(0.5734, exact.Lines, 4);
        Assert.Equal(0.0650, exact.Bonus, 4);
        Assert.Equal(0.0129, exact.Pool, 4);
        Assert.Equal(0.2837, exact.Chain, 4);
        Assert.InRange(1 / exact.Opens, 240, 250);
        Assert.InRange(1 / exact.Chains, 105, 110);
        Assert.InRange(1 / exact.Pops, 90_000, 97_000);
    }

    [Fact]
    public void A_simulation_of_the_real_draws_returns_the_approved_rate()
    {
        var machine = new HaiTacMachine();
        var random = new SeededRandom(20261107);
        var spins = Spins;
        var pool = Seed;
        double sum = 0;
        double squares = 0;
        long bonuses = 0;
        long chains = 0;
        long doubled = 0;
        long pops = 0;
        long hits = 0;
        long most = 0;
        long mostChain = 0;
        var stuck = new long[4];
        for (var paid = 0; paid < spins; paid++)
        {
            var outcome = machine.Evaluate(machine.Draw(random), Stake, EveryLine);
            pool += TotalBet * ContributionBp / PayRates.Scale;
            var back = outcome.Won;
            hits += outcome.Lines.Count > 0 ? 1 : 0;
            if (outcome.Jackpot)
            {
                pops++;
                back += pool;
                pool = Seed;
            }

            if (outcome.OpensBonus)
            {
                bonuses++;
                back += machine.Bonus.Pays(machine.Bonus.Draw(random, outcome.BonusSymbols), Stake, LineCount);
            }

            if (outcome.FreeSpins > 0)
            {
                // The chain, spin by spin: its own set from its state, its Wilds sticking, its pay doubled for five Free symbols.
                chains++;
                doubled += outcome.FreeSpinMultiplier == 2 ? 1 : 0;
                var state = ChainState.Opened(outcome.FreeSpinMultiplier);
                long chain = 0;
                for (var spin = 0; spin < outcome.FreeSpins; spin++)
                {
                    var symbols = machine.DrawFree(random, state);
                    var free = machine.EvaluateFree(symbols, Stake, EveryLine, state.Multiplier);
                    Assert.True(free.FreeSpins == 0 && !free.Jackpot && !free.OpensBonus);
                    pool += TotalBet * ContributionBp / PayRates.Scale;
                    chain += free.Won;
                    state = machine.After(state, symbols);
                }

                back += chain;
                mostChain = Math.Max(mostChain, chain);
                stuck[BitOperations.PopCount((uint)state.StickyReels)]++;
            }

            most = Math.Max(most, back);
            var ratio = back / (double)TotalBet;
            sum += ratio;
            squares += ratio * ratio;
        }

        var mean = sum / spins;
        var deviation = Math.Sqrt(Math.Max(0, (squares / spins) - (mean * mean)) / spins);
        var exact = Reckoning.Exact();
        Report(
            $"HaiTac simulated, {spins} paid spins",
            string.Format(
                CultureInfo.InvariantCulture,
                "total {0:P3} (± {1:P3}), {2} pops, bonus 1 in {3:N0}, a chain 1 in {4:N1} ({5:P1} ×2), lines hit {6:P2} of paid spins; " +
                "most a paid spin returned {7:N0} total bets, most a chain {8:N0}; reels stuck at a chain's end 0/1/2/3: {9}",
                mean,
                deviation,
                pops,
                spins / (double)Math.Max(1, bonuses),
                spins / (double)Math.Max(1, chains),
                doubled / (double)Math.Max(1, chains),
                hits / (double)spins,
                most / (double)TotalBet,
                mostChain / (double)TotalBet,
                string.Join(" / ", stuck.Select(count => (count / (double)Math.Max(1, chains)).ToString("P2", CultureInfo.InvariantCulture)))));

        Assert.InRange(mean, Approved - (5 * deviation), Approved + (5 * deviation));
        Assert.InRange(spins / (double)Math.Max(1, chains), 1 / exact.Chains * 0.95, 1 / exact.Chains * 1.05);
        Assert.InRange(spins / (double)Math.Max(1, bonuses), 1 / exact.Opens * 0.95, 1 / exact.Opens * 1.05);
    }

    private static void Report(string name, string numbers)
    {
        var line = name + ": " + numbers;
        TestContext.Current.SendDiagnosticMessage(line);
        if (Environment.GetEnvironmentVariable("SLOTS_RTP_REPORT") is { Length: > 0 } file)
        {
            lock (typeof(HaiTacRtpTests))
            {
                File.AppendAllText(file, line + Environment.NewLine);
            }
        }
    }

    /// <summary>The exact parts of the return of a paid spin of every line, each over its total bet: its lines, its bonus round, the pool, its chain.</summary>
    /// <param name="Chains">The chance a paid spin awards a chain.</param>
    /// <param name="Doubled">The chance a paid spin awards a chain at ×2.</param>
    /// <param name="ChainValue">What a chain at ×1 returns, in total bets.</param>
    /// <param name="StuckAtEnd">The chance of each set of stuck reels at a chain's end (bit n: reel n + 2).</param>
    private sealed record Reckoning(double Lines, double Bonus, double Opens, double Pool, double Pops, double Chain, double Chains, double Doubled, double ChainValue, double[] StuckAtEnd)
    {
        public double Total => Lines + Bonus + Pool + Chain;

        public static Reckoning Exact()
        {
            // A paid spin's line, every way of its five cells after the cover; a line of five Jackpots pops, the pool pays it.
            var lines = LineRate([.. Enumerable.Range(0, 5).Select(reel => LineCell(Reels[reel], IsWildReel(reel) ? Covered(Reels[reel]) : 0))], Pays);

            // The Free and Bonus symbols over the fifteen cells after the cover.
            var frees = CountDistribution(Free);
            var flasks = CountDistribution(Flask);
            var prizes = Mean(TreasureHunt.Prizes, item => TreasureHunt.PrizeOf(item)!.Value);
            var length = Mean(TreasureHunt.Picks, picks => picks);
            double bonus = 0;
            double opens = 0;
            for (var n = TreasureHunt.LeastSymbols; n < flasks.Length; n++)
            {
                opens += flasks[n];
                bonus += flasks[n] * TreasureHunt.MultipliersFor(n).Average() * length * prizes;
            }

            // The chain: each set of stuck reels' line, and how the set grows over the eight spins.
            var bySet = new double[8];
            for (var set = 0; set < bySet.Length; set++)
            {
                var sticky = set << 1;
                bySet[set] = LineRate(
                    [.. Enumerable.Range(0, 5).Select(reel => (sticky >> reel & 1) == 1 ? [(Wild, 1.0)] : LineCell(FreeReels[reel], 0))],
                    FreePays);
            }

            var chances = new double[8];
            chances[0] = 1;
            double chain = 0;
            for (var spin = 0; spin < ChainSpins; spin++)
            {
                var next = new double[8];
                for (var set = 0; set < chances.Length; set++)
                {
                    for (var added = 0; added < 8; added++)
                    {
                        if ((added & set) != 0)
                        {
                            continue;
                        }

                        var p = chances[set];
                        for (var bit = 0; bit < 3; bit++)
                        {
                            if ((set >> bit & 1) == 0)
                            {
                                var covered = Covered(FreeReels[bit + 1]);
                                p *= (added >> bit & 1) == 1 ? covered : 1 - covered;
                            }
                        }

                        next[set | added] += p;
                    }
                }

                chances = next;
                chain += chances.Select((p, set) => p * bySet[set]).Sum();
            }

            var fours = frees[4];
            var fives = frees.Skip(5).Sum();
            var chained = (fours + (2 * fives)) * chain;
            var freeSpins = ChainSpins * (fours + fives);

            var pops = PopChance();
            var jackpot = (ContributionBp / (double)PayRates.Scale * (1 + freeSpins)) + (pops * Seed / TotalBet);
            return new Reckoning(lines, bonus, opens, jackpot, pops, chained, fours + fives, fives, chain, chances);
        }

        /// <summary>The chance a paid spin pops: no reel covered, and five Jackpots on a line, read on every way of the Jackpots on the grid.</summary>
        private static double PopChance()
        {
            var machine = new HaiTacMachine();
            var uncovered = WildReels.Aggregate(1.0, (product, reel) => product * (1 - Covered(Reels[reel])));
            var grid = new short[15];
            double pops = 0;
            for (var mask = 0; mask < 1 << 15; mask++)
            {
                double chance = 1;
                for (var at = 0; at < 15; at++)
                {
                    var reel = at % 5;
                    var p = ChanceOf(Reels[reel], Jackpot) / (1 - ChanceOf(Reels[reel], Wild));
                    var held = (mask >> at & 1) == 1;
                    grid[at] = held ? Jackpot : Eight;
                    chance *= held ? p : 1 - p;
                }

                pops += machine.Evaluate(grid, Stake, EveryLine).Jackpot ? chance : 0;
            }

            return uncovered * pops;
        }
    }

    private static bool IsWildReel(int reel) => WildReels.Contains(reel);

    /// <summary>The expected rate of a line, in its stakes, over every way of its cells; a line that pops pays from the pool, not here.</summary>
    private static double LineRate((short Symbol, double Chance)[][] cells, LinePays pays)
    {
        double rate = 0;
        Span<short> line = stackalloc short[5];
        var ways = cells.Aggregate(1, (product, cell) => product * cell.Length);
        for (var way = 0; way < ways; way++)
        {
            var remaining = way;
            double chance = 1;
            for (var reel = 0; reel < 5; reel++)
            {
                var (symbol, p) = cells[reel][remaining % cells[reel].Length];
                remaining /= cells[reel].Length;
                line[reel] = symbol;
                chance *= p;
            }

            var read = pays.Read(line);
            rate += read.Pops ? 0 : chance * read.RateBp / PayRates.Scale;
        }

        return rate;
    }

    private static double ChanceOf(WeightedSymbols table, short symbol) =>
        table.Weights.Where(entry => entry.Symbol == symbol).Sum(entry => entry.Weight) / (double)table.Total;

    /// <summary>The chance a reel is covered: any of its three cells shows the Wild.</summary>
    private static double Covered(WeightedSymbols table) => 1 - Math.Pow(1 - ChanceOf(table, Wild), 3);

    /// <summary>A line's cell on a reel: the Wild with the chance the reel is covered, else a symbol of its table but the Wild.</summary>
    private static (short Symbol, double Chance)[] LineCell(WeightedSymbols table, double covered)
    {
        var rest = 1 - ChanceOf(table, Wild);
        (short, double)[] others = [.. table.Weights.Where(entry => entry.Symbol != Wild).Select(entry => (entry.Symbol, (1 - covered) * entry.Weight / (double)table.Total / rest))];
        return covered > 0 ? [(Wild, covered), .. others] : others;
    }

    /// <summary>The chance of each count of a symbol over the 15 cells of a paid spin, after the cover.</summary>
    private static double[] CountDistribution(short symbol)
    {
        double[] counts = [1];
        for (var reel = 0; reel < 5; reel++)
        {
            var covered = IsWildReel(reel) ? Covered(Reels[reel]) : 0;
            var p = ChanceOf(Reels[reel], symbol) / (1 - ChanceOf(Reels[reel], Wild));
            double[] cells = [covered + ((1 - covered) * Math.Pow(1 - p, 3)), (1 - covered) * 3 * p * (1 - p) * (1 - p), (1 - covered) * 3 * p * p * (1 - p), (1 - covered) * p * p * p];
            var next = new double[counts.Length + 3];
            for (var a = 0; a < counts.Length; a++)
            {
                for (var b = 0; b < cells.Length; b++)
                {
                    next[a + b] += counts[a] * cells[b];
                }
            }

            counts = next;
        }

        return counts;
    }

    private static double Mean(WeightedSymbols bag, Func<short, int> value) =>
        bag.Weights.Sum(entry => (double)entry.Weight * value(entry.Symbol)) / bag.Total;
}
