using System.Globalization;
using Games.Slots.ThuyCung;

namespace Games.Slots.Tests;

/// <summary>
/// Thủy Cung's return (docs/THIET-KE-SLOT-LON.md §16, TC8: ~93.5% with the jackpot). Exactly where it can be: one line over every
/// 7⁵ way of its five cells through the real <see cref="LinePays.Read"/> (every cell is drawn from the same table, so every line
/// reads alike and the 20 lines add up), and "Kho báu" from its tables. The rest by simulation of the real draws - the bottles
/// and the clams count by the best line of a spin, which no sum of lines tells -, each paid spin played with the free spins it
/// brings, the jackpot as a pool every spin feeds 1% of its bet and a pop empties back to its seed. Set SLOTS_RTP_SPINS for a
/// longer run, SLOTS_RTP_REPORT for a file.
/// </summary>
public sealed class ThuyCungRtpTests
{
    private const long Stake = 100;
    private const int LineCount = 20;
    private const long TotalBet = Stake * LineCount;
    private const long Seed = 5_000 * Stake;
    private const int ContributionBp = 100;
    private const int DefaultSpins = 1_000_000;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("SLOTS_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    [Fact]
    public void A_line_and_a_treasure_return_what_their_tables_reckon_exactly()
    {
        var weights = ThuyCungMachine.Reel.Weights;
        double total = weights.Sum(entry => entry.Weight);
        double lineMultiple = 0;
        double pop = 0;
        Span<short> cells = stackalloc short[5];
        var count = weights.Count;
        var odometer = new int[5];
        for (var way = 0; way < Math.Pow(count, 5); way++)
        {
            var remaining = way;
            double chance = 1;
            for (var reel = 0; reel < 5; reel++)
            {
                odometer[reel] = remaining % count;
                remaining /= count;
                cells[reel] = weights[odometer[reel]].Symbol;
                chance *= weights[odometer[reel]].Weight / total;
            }

            var read = ThuyCungMachine.Pays.Read(cells);
            if (read.Pops)
            {
                // The first pop of a spin pays the pool alone (ThuyCungMachine.Evaluate).
                pop += chance;
                continue;
            }

            lineMultiple += chance * read.RateBp / PayRates.Scale;
        }

        var treasure = ThuyCungMachine.Treasure.Sizes.Select(size => TreasureValue(size.Run)).ToArray();
        Report(
            "ThuyCung exact",
            string.Format(
                CultureInfo.InvariantCulture,
                "a line returns {0:P3} of its stake, pops 1 in {1:N0}; Kho bau is worth {2:N1} / {3:N1} / {4:N1} line stakes on 3 / 4 / 5 bottles",
                lineMultiple,
                1 / pop,
                treasure[0],
                treasure[1],
                treasure[2]));

        // Three bottles: 206.24 (a three-item round has two compasses at the most, so its compasses weigh 95, not 100); four: 329;
        // five: 17.5 × 11.4 items + 285.25 = 484.75.
        Assert.Equal(0.7631, lineMultiple, 4);
        Assert.Equal(206.2398, treasure[0], 4);
        Assert.Equal(329.0, treasure[1], 6);
        Assert.Equal(484.75, treasure[2], 6);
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

        // The approved ~93.5%, within five deviations of the run and a half point of the lane's calibration (scratchpad, 6M spins: 93.8%).
        Assert.InRange(mean, 0.930 - (5 * deviation), 0.945 + (5 * deviation));
        Assert.InRange(freeSpins / (double)spins, 0.075, 0.095);
        Assert.InRange(spins / (double)Math.Max(1, bonuses), 100, 160);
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
