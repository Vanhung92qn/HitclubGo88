using System.Globalization;
using Games.Slots.TayDuKy;
using static Games.Slots.TayDuKy.TayDuKyMachine;

namespace Games.Slots.Tests;

/// <summary>
/// Tây Du Ký's return (lead 2026-12-27: 94-95% with the jackpot's share), reckoned exactly at the rules step - the lesson of Thủy Cung, whose
/// simulation hid 0.4 points. The cells of a reel are drawn alike and apart; a Wild reel then turns whole into its Wild when any cell shows it. So a
/// line's cell on reel 2 or 4 is the Wild with the chance the reel is covered, else a symbol of its table but the Wild: every way of a line's five
/// cells, so weighed, read through the real <see cref="TayDuKyMachine.ReadLine"/> (every line reads alike, the 20 add up). The free spin and bonus
/// symbols: on each reel nothing when it is covered, else a binomial of its three cells, convolved over the five. The pop: both Wild reels covered,
/// and every way of the Jackpots on reels 1, 3, 5, read through the real <see cref="TayDuKyMachine.Evaluate"/>. A paid spin brings 1 / (1 − μ)
/// spins with the free spins it chains; the pool pays its 1% and its seed once a pop. A seeded simulation of the real draws cross-checks the whole.
/// </summary>
public sealed class TayDuKyRtpTests
{
    private const long Stake = 100;
    private const long TotalBet = Stake * LineCount;

    /// <summary>The seed of each of the three pools: the three numbers the lobby tile prints at the line stake 100 (<c>jackPotDefault</c>).</summary>
    private const long Seed = 10_000 * Stake;

    private const int ContributionBp = 100;
    private const int DefaultSpins = 1_000_000;

    /// <summary>
    /// The spins a paid one chains, at the most: with 0.1 free spins a spin, a chain this long never happens; free spins that brought more than
    /// they took would chain forever, and the simulation fails on them here rather than spinning on.
    /// </summary>
    private const int MostChained = 1_000;

    /// <summary>The approved return, as these weights give it exactly.</summary>
    private const double Approved = 0.9457;

    private static readonly int[] WildReels = [1, 3];
    private static readonly int[] JackpotReels = [0, 2, 4];

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("SLOTS_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    [Fact]
    public void The_whole_return_is_reckoned_exactly_through_the_real_rules()
    {
        var machine = new TayDuKyMachine(SlotMachines.TayDuKyGid);
        int[] lines = [.. Enumerable.Range(0, LineCount)];

        // A line, every way of its five cells after the cover.
        var cells = Enumerable.Range(0, 5).Select(LineCell).ToArray();
        double lineMultiple = 0;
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

            var read = ReadLine(line);
            if (!read.Pops)
            {
                lineMultiple += chance * read.RateBp / PayRates.Scale;
            }
        }

        // The free spin and bonus symbols over the 15 cells.
        var frees = CountDistribution(Free);
        var bonuses = CountDistribution(BonusSymbol);
        var freeSpins = frees.Select((p, count) => p * FreeSpinsFor(count)).Sum();
        var opens = bonuses.Where((_, count) => Gifts.RateFor(count) > 0).Sum();
        var gifts = Mean(Gifts.Counts) * Mean(Gifts.Prices);
        var bonus = bonuses.Select((p, count) => p * Gifts.RateFor(count) * gifts).Sum() / LineCount;

        // The pop: both Wild reels covered, the Jackpots of reels 1, 3, 5 on the rows of a line.
        var grid = new short[15];
        for (var row = 0; row < LineGrid.Rows; row++)
        {
            grid[(row * 5) + 1] = WildMonkeyKing;
            grid[(row * 5) + 3] = WildTangMonk;
        }

        double jackpotRows = 0;
        for (var mask = 0; mask < 1 << 9; mask++)
        {
            double chance = 1;
            for (var at = 0; at < 9; at++)
            {
                var reel = JackpotReels[at / 3];
                var row = at % 3;
                var p = ChanceOf(reel, Jackpot);
                var held = (mask >> at & 1) == 1;
                grid[(row * 5) + reel] = held ? Jackpot : Ten;
                chance *= held ? p : 1 - p;
            }

            jackpotRows += machine.Evaluate(grid, Stake, lines).Jackpot ? chance : 0;
        }

        var pops = Covered(1) * Covered(3) * jackpotRows;
        var chain = 1 / (1 - freeSpins);
        var jackpot = (ContributionBp / (double)PayRates.Scale) + (pops * Seed / TotalBet);
        var whole = (lineMultiple + bonus + jackpot) * chain;
        Report(
            "Tây Du Ký exact",
            string.Format(
                CultureInfo.InvariantCulture,
                "total {0:P3}: lines {1:P3}, bonus {2:P3} (opens 1 in {3:N1}), jackpot {4:P3} (pops 1 in {5:N0}); free trigger 1 in {6:N1}, {7:N6} free spins a spin, {8:N6} spins a paid one",
                whole,
                lineMultiple * chain,
                bonus * chain,
                1 / opens,
                jackpot * chain,
                1 / pops,
                1 / frees.Skip(3).Sum(),
                freeSpins,
                chain));

        Assert.Equal(Approved, whole, 4);

        // The band the lead approved on 2026-12-27, the jackpot's share counted in.
        Assert.InRange(whole, 0.94, 0.95);
        Assert.InRange(1 / opens, 100, 125);
        Assert.InRange(1 / frees.Skip(3).Sum(), 45, 55);
        Assert.InRange(1 / pops, 70_000, 100_000);
    }

    [Fact]
    public void A_simulation_of_the_real_draws_returns_the_approved_rate()
    {
        var machine = new TayDuKyMachine(SlotMachines.TayDuKyGid);
        int[] lines = [.. Enumerable.Range(0, LineCount)];
        var random = new SeededRandom(20261227);
        var spins = Spins;
        var pool = Seed;
        double sum = 0;
        double squares = 0;
        long rounds = 0;
        long triggers = 0;
        long pops = 0;
        long freeSpins = 0;
        for (var paid = 0; paid < spins; paid++)
        {
            long back = 0;
            var left = 1;
            var first = true;
            var chained = 0;
            while (left > 0)
            {
                Assert.True(++chained <= MostChained, $"Paid spin {paid} chained more than {MostChained} spins.");
                left--;
                freeSpins += first ? 0 : 1;
                var outcome = machine.Evaluate(machine.Draw(random), Stake, lines);
                pool += TotalBet * ContributionBp / PayRates.Scale;
                back += outcome.Won;
                if (outcome.Jackpot)
                {
                    pops++;
                    back += pool;
                    pool = Seed;
                }

                if (outcome.OpensBonus)
                {
                    rounds++;
                    back += Gifts.Pays(Gifts.Draw(random, outcome.BonusSymbols), Stake, LineCount);
                }

                triggers += first && outcome.FreeSpins > 0 ? 1 : 0;
                left += outcome.FreeSpins;
                first = false;
            }

            var ratio = back / (double)TotalBet;
            sum += ratio;
            squares += ratio * ratio;
        }

        var mean = sum / spins;
        var deviation = Math.Sqrt(Math.Max(0, (squares / spins) - (mean * mean)) / spins);
        Report(
            $"Tây Du Ký simulated, {spins} paid spins",
            string.Format(
                CultureInfo.InvariantCulture,
                "total {0:P3} (± {1:P3}), {2} pops, bonus 1 in {3:N0}, free trigger 1 in {4:N0}, {5:N4} free spins a paid one",
                mean,
                deviation,
                pops,
                spins / (double)Math.Max(1, rounds),
                spins / (double)Math.Max(1, triggers),
                freeSpins / (double)spins));

        Assert.InRange(mean, Approved - (5 * deviation), Approved + (5 * deviation));
        Assert.InRange(freeSpins / (double)spins, 0.09, 0.12);
    }

    private static double ChanceOf(int reel, short symbol)
    {
        var table = TayDuKyMachine.Reels[reel].Weights;
        return table.Where(entry => entry.Symbol == symbol).Sum(entry => entry.Weight) / (double)table.Sum(entry => entry.Weight);
    }

    private static short WildOf(int reel) => reel == 1 ? WildMonkeyKing : WildTangMonk;

    /// <summary>The chance a Wild reel is covered: any of its three cells shows its Wild.</summary>
    private static double Covered(int reel) => 1 - Math.Pow(1 - ChanceOf(reel, WildOf(reel)), 3);

    /// <summary>A line's cell on a reel after the cover: the Wild with the chance the reel is covered, else a symbol of its table but the Wild.</summary>
    private static (short Symbol, double Chance)[] LineCell(int reel)
    {
        var table = TayDuKyMachine.Reels[reel].Weights;
        double total = table.Sum(entry => entry.Weight);
        if (!WildReels.Contains(reel))
        {
            return [.. table.Select(entry => (entry.Symbol, entry.Weight / total))];
        }

        var wild = WildOf(reel);
        var covered = Covered(reel);
        var rest = 1 - ChanceOf(reel, wild);
        return [(wild, covered), .. table.Where(entry => entry.Symbol != wild).Select(entry => (entry.Symbol, (1 - covered) * entry.Weight / total / rest))];
    }

    /// <summary>The chance of each count of a symbol over the 15 cells, after the cover.</summary>
    private static double[] CountDistribution(short symbol)
    {
        double[] counts = [1];
        for (var reel = 0; reel < 5; reel++)
        {
            var p = ChanceOf(reel, symbol);
            var covered = 0.0;
            if (WildReels.Contains(reel))
            {
                covered = Covered(reel);
                p /= 1 - ChanceOf(reel, WildOf(reel));
            }

            double[] cells =
            [
                covered + ((1 - covered) * Math.Pow(1 - p, 3)),
                (1 - covered) * 3 * p * (1 - p) * (1 - p),
                (1 - covered) * 3 * p * p * (1 - p),
                (1 - covered) * p * p * p,
            ];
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

    private static double Mean(WeightedSymbols table) =>
        table.Weights.Sum(entry => (double)entry.Symbol * entry.Weight) / table.Weights.Sum(entry => entry.Weight);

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
