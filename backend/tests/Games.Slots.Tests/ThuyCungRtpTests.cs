using System.Globalization;
using System.Numerics;
using Games.Slots.ThuyCung;

namespace Games.Slots.Tests;

/// <summary>
/// Thủy Cung's return (docs/THIET-KE-SLOT-LON.md §16, TC8: ~93.5% with the jackpot), reckoned exactly through the real rules. A
/// line: every 7⁵ way of its five cells through <see cref="LinePays.Read"/> (every cell is drawn from the same table, so every line
/// reads alike and the 20 lines add up). The bottles, the clams and the tridents count on a line by their own cells alone: every
/// way of the 15 cells holding one of them, weighed by the reel's chance, read through the real <see cref="ThuyCungMachine.Evaluate"/>.
/// A paid spin brings 1 / (1 − μ) spins with the free spins it chains, μ the free spins a spin awards; the jackpot, fed 1% of every
/// spin's bet and brought back to its seed after each pop, pays that 1% and its seed once a pop. A seeded simulation of the real
/// draws, its free spins played, cross-checks the whole. Set SLOTS_RTP_SPINS for a longer run, SLOTS_RTP_REPORT for a file.
/// </summary>
public sealed class ThuyCungRtpTests
{
    private const long Stake = 100;
    private const int LineCount = 20;
    private const long TotalBet = Stake * LineCount;
    private const long Seed = 5_000 * Stake;
    private const int ContributionBp = 100;
    private const int Cells = 15;
    private const int DefaultSpins = 1_000_000;

    /// <summary>The approved return, as these weights give it exactly (review C9: 50/30/15/5 compasses gave 93.92%).</summary>
    private const double Approved = 0.9350;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("SLOTS_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    [Fact]
    public void The_whole_return_is_reckoned_exactly_through_the_real_rules()
    {
        var weights = ThuyCungMachine.Reel.Weights;
        double total = weights.Sum(entry => entry.Weight);

        // A line, every way of its cells.
        double lineMultiple = 0;
        Span<short> cells = stackalloc short[5];
        var count = weights.Count;
        for (var way = 0; way < Math.Pow(count, 5); way++)
        {
            var remaining = way;
            double chance = 1;
            for (var reel = 0; reel < 5; reel++)
            {
                var (symbol, weight) = weights[remaining % count];
                remaining /= count;
                cells[reel] = symbol;
                chance *= weight / total;
            }

            // The first pop of a spin pays the pool alone (ThuyCungMachine.Evaluate); the pool is reckoned below.
            var read = ThuyCungMachine.Pays.Read(cells);
            lineMultiple += read.Pops ? 0 : chance * read.RateBp / PayRates.Scale;
        }

        // The bottles, the clams, the tridents: every way of 15 cells holding one of them; the other cells hold a shell, which
        // none of them is and which opens, awards and pops nothing.
        var machine = new ThuyCungMachine();
        int[] lines = [.. Enumerable.Range(0, LineCount)];
        var grid = new short[Cells];
        double opens = 0;
        double treasure = 0;
        double freeSpins = 0;
        double pops = 0;
        foreach (var symbol in new[] { ThuyCungMachine.Bottle, ThuyCungMachine.Clam, ThuyCungMachine.Jackpot })
        {
            var p = weights.Single(entry => entry.Symbol == symbol).Weight / total;
            for (var mask = 0; mask < 1 << Cells; mask++)
            {
                for (var cell = 0; cell < Cells; cell++)
                {
                    grid[cell] = ((mask >> cell) & 1) == 1 ? symbol : ThuyCungMachine.Shell;
                }

                var held = BitOperations.PopCount((uint)mask);
                var chance = Math.Pow(p, held) * Math.Pow(1 - p, Cells - held);
                var outcome = machine.Evaluate(grid, Stake, lines);
                if (symbol == ThuyCungMachine.Bottle && outcome.OpensBonus)
                {
                    opens += chance;
                    treasure += chance * TreasureValue(outcome.BonusSymbols);
                }
                else if (symbol == ThuyCungMachine.Clam)
                {
                    freeSpins += chance * outcome.FreeSpins;
                }
                else if (symbol == ThuyCungMachine.Jackpot && outcome.Jackpot)
                {
                    pops += chance;
                }
            }
        }

        var chain = 1 / (1 - freeSpins);
        var bonus = treasure / LineCount;
        var jackpot = (ContributionBp / (double)PayRates.Scale) + (pops * Seed / TotalBet);
        var whole = (lineMultiple + bonus + jackpot) * chain;
        var sizes = ThuyCungMachine.Treasure.Sizes.Select(size => TreasureValue(size.Run)).ToArray();
        Report(
            "ThuyCung exact",
            string.Format(
                CultureInfo.InvariantCulture,
                "total {0:P3}: lines {1:P3}, Kho bau {2:P3} (opens 1 in {3:N1}; worth {4:N2} / {5:N2} / {6:N2} line stakes on 3 / 4 / 5 bottles), jackpot {7:P3} (pops 1 in {8:N0}); {9:N6} free spins a spin, {10:N6} spins a paid one",
                whole,
                lineMultiple * chain,
                bonus * chain,
                1 / opens,
                sizes[0],
                sizes[1],
                sizes[2],
                jackpot * chain,
                1 / pops,
                freeSpins,
                chain));

        Assert.Equal(0.7631, lineMultiple, 4);
        Assert.Equal(126.4, 1 / opens, 1);
        Assert.Equal(0.0820, freeSpins, 4);
        Assert.Equal(102_068, Math.Round(1 / pops));
        // Three bottles: 197.15 (a three-item round has two compasses at the most, so its compasses weigh 96, not 100).
        Assert.Equal(197.1481, sizes[0], 4);
        Assert.Equal(313.4560, sizes[1], 4);
        Assert.Equal(461.5400, sizes[2], 4);
        Assert.Equal(Approved, whole, 4);
    }

    [Fact]
    public void A_simulation_of_the_real_draws_returns_the_approved_rate()
    {
        var machine = new ThuyCungMachine();
        int[] lines = [.. Enumerable.Range(0, LineCount)];
        Assert.Equal(TotalBet, machine.TotalBet(Stake, lines));
        var random = new SeededRandom(20261106);
        var spins = Spins;
        var pool = Seed;
        double sum = 0;
        double squares = 0;
        double lineSum = 0;
        double bonusSum = 0;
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
                lineSum += outcome.Won / (double)TotalBet;
                if (outcome.Jackpot)
                {
                    pops++;
                    fromPool += pool;
                    pool = Seed;
                }

                if (outcome.OpensBonus)
                {
                    bonuses++;
                    var bonus = machine.Bonus.Pays(machine.Bonus.Draw(random, outcome.BonusSymbols), Stake, LineCount);
                    back += bonus;
                    bonusSum += bonus / (double)TotalBet;
                }

                if (first && outcome.FreeSpins > 0)
                {
                    triggers++;
                }

                left += outcome.FreeSpins;
                first = false;
            }

            var ratio = (back + fromPool) / (double)TotalBet;
            sum += ratio;
            squares += ratio * ratio;
            jackpots += fromPool / (double)TotalBet;
        }

        var mean = sum / spins;
        var deviation = Math.Sqrt(Math.Max(0, (squares / spins) - (mean * mean)) / spins);
        Report(
            $"ThuyCung simulated, {spins} paid spins",
            string.Format(
                CultureInfo.InvariantCulture,
                "total {0:P3} (± {1:P3}): lines {2:P3}, Kho bau {3:P3} (1 in {4:N0}), jackpot {5:P3} ({6} pops), free trigger 1 in {7:N0}, {8:N4} free spins a paid one",
                mean,
                deviation,
                lineSum / spins,
                bonusSum / spins,
                spins / (double)Math.Max(1, bonuses),
                jackpots / spins,
                pops,
                spins / (double)Math.Max(1, triggers),
                freeSpins / (double)spins));

        // The exact return within five deviations of the run (σ ≈ 0.8% at a million spins: the ×8000 bottles and the pool); the
        // free spins and the rounds by the exact chances (0.0893 free spins and 1 round in 116 a paid spin).
        Assert.InRange(mean, Approved - (5 * deviation), Approved + (5 * deviation));
        Assert.InRange(freeSpins / (double)spins, 0.080, 0.099);
        Assert.InRange(spins / (double)Math.Max(1, bonuses), 100, 135);
    }

    /// <summary>E[Σ held × multiplier] of a round of this size, in line stakes: every count, compass count and pot, by its weight.</summary>
    private static double TreasureValue(int run)
    {
        var treasure = ThuyCungMachine.Treasure;
        var size = treasure.Sizes.Single(entry => entry.Run == run);
        double countTotal = size.Items.Weights.Sum(entry => entry.Weight);
        var potMean = treasure.Pots.Average();
        double value = 0;
        foreach (var (count, countWeight) in size.Items.Weights)
        {
            var allowed = Math.Min(count - 1, treasure.MostCompasses);
            double compassTotal = treasure.CompassWeights.Take(allowed + 1).Sum();
            for (var compasses = 0; compasses <= allowed; compasses++)
            {
                var chance = countWeight / countTotal * (treasure.CompassWeights[compasses] / compassTotal);
                var potChance = size.PotPercent / 100.0;
                var withPot = (count - compasses - 1) * size.Pearl + potMean;
                var withoutPot = (count - compasses) * size.Pearl;
                value += chance * (1 + compasses) * ((potChance * withPot) + ((1 - potChance) * withoutPot));
            }
        }

        return value;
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
}
