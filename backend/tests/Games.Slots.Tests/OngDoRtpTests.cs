using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.OngDo;

namespace Games.Slots.Tests;

/// <summary>
/// Ông Đồ's return (docs/THIET-KE-SLOT-CC30.md §16, OD1: ~93.5% with the jackpots), two ways. Exactly: every cell is drawn on its
/// own, so the ways of a symbol are a product over the reels of expected counts; a ribbon is a chain over which of the five cells
/// the next spin shows are golds (the words' coins and letters, given that, are the table's) — the paid ribbon a stationary chain
/// that a free game resets to a fresh one, the free game a chain over (golds, spins left) from a fresh ribbon. Jackpots count at
/// their seeds, plus the 1.5% every paid spin feeds them (what the pools pay above their seeds is exactly what was fed). And by
/// simulation of the real draws: each paid spin under the ribbon the last one left, the free games played out. ONGDO_RTP_SPINS
/// sets the paid spins for a longer run; SLOTS_RTP_REPORT names a file for the numbers.
/// </summary>
public sealed class OngDoRtpTests
{
    private const int DefaultSpins = 300_000;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("ONGDO_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    [Fact]
    public void The_game_returns_the_approved_rate_reckoned_exactly()
    {
        var exact = Reckoning.Of();
        Report(
            "OngDo exact",
            string.Format(
                CultureInfo.InvariantCulture,
                "{0:P3}: ways {1:P3} (free spins {2:P3}), words of the paid spins {3:P3}, free game {4:P3} (1 in {5:N0} paid spins, {6:N2} spins, {7:N1} bets), jackpots {8:P3} (Hũ Tài 1 in {9:N0}, Hũ Lộc 1 in {10:N0} — of the paid spins alone 1 in {11:N0}), fed to the pools {12:P2}",
                exact.Total,
                exact.Lines,
                exact.FreeLines,
                exact.Words,
                exact.FreeGame,
                1 / exact.TriggerRate,
                exact.FreeSpins,
                exact.FreeGame / exact.TriggerRate,
                exact.Jackpots,
                1 / exact.Grand,
                1 / exact.Major,
                1 / exact.PaidMajor,
                Reckoning.Contribution));

        // The reckoning of the lane's weights (2026-11-07), pinned; OD1: ~93.5% (± 0.5 point) in the parts proposed.
        Assert.Equal(0.9350, exact.Total, 4);
        Assert.InRange(exact.Total, 0.930, 0.940);
        Assert.InRange(exact.Lines, 0.49, 0.52);
        Assert.InRange(exact.Words, 0.12, 0.14);
        Assert.InRange(exact.FreeGame, 0.26, 0.29);
        Assert.InRange(exact.Jackpots, 0.02, 0.03);
        Assert.InRange(1 / exact.TriggerRate, 330, 400);
    }

    [Fact]
    public void A_simulation_of_the_real_draws_meets_the_exact_return()
    {
        var random = new Xoshiro(418);
        var spins = Spins;
        var lines = new Moments();
        var plain = new Moments();
        var roll = BonusRoll.Starting;
        long triggers = 0;
        long freeSpins = 0;
        long grands = 0;
        long majors = 0;
        long paidMajors = 0;
        var golds = new long[4];
        for (var paid = 0; paid < spins; paid++)
        {
            var spin = OngDoSpin.Draw(roll, free: false, random);
            roll = spin.Roll;
            double won = spin.WonCoins;
            if (spin.Jackpot == JackpotTier.Major)
            {
                majors++;
                paidMajors++;
            }

            Assert.NotEqual(JackpotTier.Grand, spin.Jackpot);
            if (spin.Golds > 0)
            {
                triggers++;
                golds[spin.Golds]++;
                var game = FreeGame.Open(spin.FreeSpinsWon, random);
                while (game.Left > 0)
                {
                    var played = FreeGame.Spin(game, random);
                    freeSpins++;
                    won += played.Spin.WonCoins;
                    grands += played.Spin.Jackpot == JackpotTier.Grand ? 1 : 0;
                    majors += played.Spin.Jackpot == JackpotTier.Major ? 1 : 0;
                    game = played.After;
                }

                roll = OngDoSpin.DrawRoll(free: false, random);
            }

            lines.Add(spin.WayCoins / Reckoning.Bet);
            plain.Add(won / Reckoning.Bet);
        }

        var exact = Reckoning.Of();
        var jackpots = ((grands * Reckoning.GrandSeed) + (majors * Reckoning.MajorSeed)) / spins;
        Report(
            $"OngDo simulated, {spins} paid spins",
            string.Format(
                CultureInfo.InvariantCulture,
                "ways {0:P3} ± {1:P3} (exact {2:P3}); without the jackpots {3:P3} ± {4:P3} (exact {5:P3}); jackpots at their seeds {6:P3} (exact {7:P3}); free game 1 in {8:N0} (exact {9:N0}), {10:N2} spins (exact {11:N2}); golds at a trigger 1/2/3: {12}/{13}/{14}; Hũ Tài {15}, Hũ Lộc {16} ({17} of a paid spin)",
                lines.Mean,
                lines.Deviation,
                exact.Lines,
                plain.Mean,
                plain.Deviation,
                exact.Plain,
                jackpots,
                exact.Jackpots - Reckoning.Contribution,
                spins / (double)Math.Max(1, triggers),
                1 / exact.TriggerRate,
                freeSpins / (double)Math.Max(1, triggers),
                exact.FreeSpins,
                golds[1],
                golds[2],
                golds[3],
                grands,
                majors,
                paidMajors));

        // Five deviations: a seeded run does not wander; a table, a reading or a draw that changed does.
        Assert.InRange(lines.Mean, exact.Lines - (5 * lines.Deviation) - 0.0002, exact.Lines + (5 * lines.Deviation) + 0.0002);
        Assert.InRange(plain.Mean, exact.Plain - (5 * plain.Deviation) - 0.0005, exact.Plain + (5 * plain.Deviation) + 0.0005);
        AssertRate(triggers, spins, exact.TriggerRate);
        AssertRate(majors, spins, exact.Major);
        AssertRate(grands, spins, exact.Grand);
        Assert.InRange(freeSpins / (double)Math.Max(1, triggers), exact.FreeSpins * 0.95, exact.FreeSpins * 1.05);
    }

    private static void AssertRate(long count, int trials, double rate)
    {
        var expected = trials * rate;
        var deviation = Math.Sqrt(expected * (1 - rate));
        Assert.InRange(count, expected - (5 * deviation) - 2, expected + (5 * deviation) + 2);
    }

    private static void Report(string name, string numbers)
    {
        var line = name + ": " + numbers;
        TestContext.Current.SendDiagnosticMessage(line);
        if (Environment.GetEnvironmentVariable("SLOTS_RTP_REPORT") is { Length: > 0 } file)
        {
            lock (typeof(OngDoRtpTests))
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

    /// <summary>The exact return of Ông Đồ's tables, in bets of a paid spin (50 coins).</summary>
    private sealed record Reckoning(
        double Lines,
        double FreeLines,
        double Words,
        double FreeGame,
        double Grand,
        double Major,
        double PaidMajor,
        double TriggerRate,
        double FreeSpins)
    {
        public const double Bet = 50;

        public static readonly double GrandSeed = OngDoGame.Pools.SeedCoins(JackpotTier.Grand) / Bet;

        public static readonly double MajorSeed = OngDoGame.Pools.SeedCoins(JackpotTier.Major) / Bet;

        public static readonly double Contribution =
            (OngDoGame.Pools.ContributionBp(JackpotTier.Grand) + OngDoGame.Pools.ContributionBp(JackpotTier.Major)) / (double)PayRates.Scale;

        // A free game as long as this many spins left is cut there: what lies past it is far below the reckoning's precision.
        private const int MostLeft = 600;

        public double Jackpots => (Grand * GrandSeed) + (Major * MajorSeed) + Contribution;

        /// <summary>Without the jackpots: what the simulation compares.</summary>
        public double Plain => Lines + Words + FreeGame;

        public double Total => Plain + Jackpots;

        public static Reckoning Of()
        {
            var gold = Golds();
            var paid = OngDoOdds.NormalScatterPpm / (double)OngDoOdds.ChanceScale;
            var free = OngDoOdds.FreeScatterPpm / (double)OngDoOdds.ChanceScale;
            var lines = LinesOf(reel => OngDoOdds.ScatterPpm(reel, free: false) / (double)OngDoOdds.ChanceScale);
            var freeLines = LinesOf(_ => free);
            var paidWord = paid * MeanCredit(OngDoOdds.NormalCredits) / Bet;
            var freeWord = free * MeanCredit(OngDoOdds.FreeCredits) / Bet;

            // The paid ribbon: which of the cells the next spin shows over reels 1..5 are golds (bit p for reel p + 1). A spin
            // whose Scatters take a gold opens the free game, after which the level's ribbon is a fresh one.
            var fresh = new double[32];
            for (var bits = 0; bits < 32; bits++)
            {
                fresh[bits] = Math.Pow(gold, Count(bits)) * Math.Pow(1 - gold, 5 - Count(bits));
            }

            var moves = new double[32, 32];
            var triggers = new double[32, 4];
            for (var bits = 0; bits < 32; bits++)
            {
                for (var hits = 0; hits < 8; hits++)
                {
                    var chance = 1.0;
                    var taken = 0;
                    for (var at = 0; at < 3; at++)
                    {
                        var hit = (hits >> at & 1) == 1;
                        chance *= hit ? paid : 1 - paid;
                        taken += hit && (bits >> (2 * at) & 1) == 1 ? 1 : 0;
                    }

                    if (taken > 0)
                    {
                        triggers[bits, taken] += chance;
                        for (var next = 0; next < 32; next++)
                        {
                            moves[bits, next] += chance * fresh[next];
                        }
                    }
                    else
                    {
                        moves[bits, bits >> 1] += chance * (1 - gold);
                        moves[bits, (bits >> 1) | 16] += chance * gold;
                    }
                }
            }

            var stationary = (double[])fresh.Clone();
            for (var step = 0; step < 20_000; step++)
            {
                var next = new double[32];
                for (var from = 0; from < 32; from++)
                {
                    for (var to = 0; to < 32; to++)
                    {
                        next[to] += stationary[from] * moves[from, to];
                    }
                }

                stationary = next;
            }

            double words = 0;
            double paidMajor = 0;
            var opened = new double[4];
            for (var bits = 0; bits < 32; bits++)
            {
                var open = 0;
                for (var at = 0; at < 3; at++)
                {
                    open += (bits >> (2 * at) & 1) == 0 ? 1 : 0;
                }

                words += stationary[bits] * open * paidWord;

                // Tấn, Tài, Lộc over reels 1, 3, 5, each a word of six alike, all three taken.
                paidMajor += open == 3 ? stationary[bits] * Math.Pow(paid, 3) * Cover(3, 3) : 0;
                for (var taken = 1; taken <= 3; taken++)
                {
                    opened[taken] += stationary[bits] * triggers[bits, taken];
                }
            }

            double freeGame = 0;
            double freeSpins = 0;
            double grand = 0;
            var major = paidMajor;
            for (var taken = 1; taken <= 3; taken++)
            {
                var (value, length, grands, majors) = Free(OngDoSpin.FreeSpinsPerGold * taken, fresh, gold, free, freeLines, freeWord);
                freeGame += opened[taken] * value;
                freeSpins += opened[taken] * length;
                grand += opened[taken] * grands;
                major += opened[taken] * majors;
            }

            var rate = opened.Sum();
            return new Reckoning(lines, freeLines, words, freeGame, grand, major, paidMajor, rate, freeSpins / rate);
        }

        /// <summary>A free game from a fresh ribbon: its value in bets without the jackpots, its spins, its pops of each jackpot.</summary>
        private static (double Value, double Spins, double Grand, double Major) Free(
            int start, double[] fresh, double gold, double scatter, double lines, double word)
        {
            var grandBy = new double[6];
            var majorBy = new double[6];
            for (var words = 0; words <= 5; words++)
            {
                for (var taken = 0; taken <= words; taken++)
                {
                    var chance = Binomial(words, taken, scatter);
                    grandBy[words] += chance * Cover(taken, 4);
                    majorBy[words] += chance * Cover(taken, 3);
                }
            }

            var mass = new double[32, MostLeft + 1];
            for (var bits = 0; bits < 32; bits++)
            {
                mass[bits, start] = fresh[bits];
            }

            double value = 0;
            double spins = 0;
            double grand = 0;
            double major = 0;
            while (true)
            {
                var alive = 0.0;
                var next = new double[32, MostLeft + 1];
                for (var bits = 0; bits < 32; bits++)
                {
                    var golds = Count(bits);
                    for (var left = 1; left <= MostLeft; left++)
                    {
                        var here = mass[bits, left];
                        if (here == 0)
                        {
                            continue;
                        }

                        alive += here;
                        spins += here;
                        value += here * (lines + ((5 - golds) * word));
                        grand += here * grandBy[5 - golds];
                        major += here * majorBy[5 - golds];
                        for (var taken = 0; taken <= golds; taken++)
                        {
                            var then = Math.Min(MostLeft, left - 1 + (OngDoSpin.MoreSpinsPerGold * taken));
                            var chance = here * Binomial(golds, taken, scatter);
                            next[bits >> 1, then] += chance * (1 - gold);
                            next[(bits >> 1) | 16, then] += chance * gold;
                        }
                    }
                }

                if (alive < 1e-15)
                {
                    return (value, spins, grand, major);
                }

                for (var bits = 0; bits < 32; bits++)
                {
                    next[bits, 0] = 0;
                }

                mass = next;
            }
        }

        /// <summary>
        /// The ways in bets: for each symbol and each run, the product of the expected counts on the run's reels times the odds the
        /// next reel shows neither it nor the Wild. A Scatter on a reel covers one of its three cells. Reel 1 has no Wild, so a run
        /// always shows its own symbol.
        /// </summary>
        private static double LinesOf(Func<int, double> scatter)
        {
            double total = 0;
            foreach (var symbol in OngDoSymbols.Pays.Symbols)
            {
                var counts = new double[6];
                var none = new double[6];
                for (var reel = 1; reel <= 5; reel++)
                {
                    var table = OngDoOdds.CellsOf(reel);
                    var shows = table.Weights.Where(entry => entry.Symbol == symbol || entry.Symbol == OngDoSymbols.Wild).Sum(entry => entry.Weight) / (double)table.Total;
                    var chance = scatter(reel);
                    counts[reel] = shows * (3 - chance);
                    none[reel] = ((1 - chance) * Math.Pow(1 - shows, 3)) + (chance * Math.Pow(1 - shows, 2));
                }

                for (var run = 3; run <= 5; run++)
                {
                    var product = 1.0;
                    for (var reel = 1; reel <= run; reel++)
                    {
                        product *= counts[reel];
                    }

                    total += OngDoSymbols.Pays.PayOf(symbol, run) * product * (run < 5 ? none[run + 1] : 1);
                }
            }

            return total / Bet;
        }

        /// <summary>The chance a cell entering a ribbon is a gold.</summary>
        private static double Golds() =>
            OngDoOdds.EnteringGlyphs.Weights.Where(entry => Glyphs.IsGold((Glyph)entry.Symbol)).Sum(entry => entry.Weight) / (double)OngDoOdds.EnteringGlyphs.Total;

        private static double MeanCredit(WeightedSymbols credits) =>
            credits.Weights.Sum(entry => (double)entry.Symbol * entry.Weight) / credits.Total;

        /// <summary>The odds that <paramref name="taken"/> words, each one of six alike, hold <paramref name="need"/> given ones.</summary>
        private static double Cover(int taken, int need)
        {
            double covered = 0;
            for (var without = 0; without <= need; without++)
            {
                covered += (without % 2 == 0 ? 1 : -1) * Choose(need, without) * Math.Pow(6 - without, taken);
            }

            return covered / Math.Pow(6, taken);
        }

        private static double Binomial(int trials, int hits, double chance) =>
            Choose(trials, hits) * Math.Pow(chance, hits) * Math.Pow(1 - chance, trials - hits);

        private static double Choose(int n, int k)
        {
            double result = 1;
            for (var at = 1; at <= k; at++)
            {
                result = result * (n - k + at) / at;
            }

            return result;
        }

        private static int Count(int bits) => System.Numerics.BitOperations.PopCount((uint)bits);
    }
}
