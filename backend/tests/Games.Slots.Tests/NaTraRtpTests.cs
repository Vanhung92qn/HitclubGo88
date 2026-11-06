using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.NaTra;
using static Games.Slots.NaTra.NaTraSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// Na Tra's return (docs/THIET-KE-SLOT-CC30.md §3, Q2: ~93.5% with the jackpots at every extra level, the two free options
/// worth the same), two ways. Exactly: every cell is drawn on its own, so the ways of a symbol are a product over the reels of
/// expected counts (less the runs of Wilds alone), the Scatters and Wilds a convolution over the fifteen cells, Đại Chiến a
/// chain (each spin brings 3 more with the odds of three Spirits), Luyện Công a Markov chain over (empty cells, spins left),
/// and the jackpot pick a chain over what its board has revealed. Jackpots count at their seeds, plus the 1% every paid spin
/// feeds them (what the pools pay above their seeds is exactly what was fed). And by simulation of the real draws, each paid
/// spin played with whatever it opens — both free options from the same trigger. NATRA_RTP_SPINS sets the paid spins of a
/// level for a longer run; SLOTS_RTP_REPORT names a file for the numbers.
/// </summary>
public sealed class NaTraRtpTests
{
    private const int DefaultSpins = 300_000;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("NATRA_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    public static TheoryData<int> Extras => [1, 2, 3, 4, 5];

    [Fact]
    public void Every_extra_level_returns_the_approved_rate_reckoned_exactly()
    {
        // The reckoning of the lane's weights (2026-11-06): with Đại Chiến, with Luyện Công.
        (double FreeGame, double TopUp)[] pinned = [(0.9350, 0.9351), (0.9350, 0.9349), (0.9351, 0.9352), (0.9349, 0.9352), (0.9353, 0.9350)];
        foreach (var level in NaTraLevel.Levels)
        {
            var exact = Reckoning.Of(level);
            Report(
                $"NaTra extra {level.Extra} ({level.Coins} coins) exact",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "with Đại Chiến {0:P3}, with Luyện Công {1:P3}: lines {2:P3}, Đại Chiến {3:P3}, Luyện Công {4:P3} (the option 1 in {5:N0}), Thiên Kiếp {6:P3} (1 in {7:N0}), 15 Scatters {8:E2}, fed to the pools {9:P2}",
                    exact.With(freeGame: true),
                    exact.With(freeGame: false),
                    exact.Lines,
                    exact.FreeGamePart,
                    exact.TopUpPart,
                    1 / exact.OptionRate,
                    exact.Pick,
                    1 / exact.PickRate,
                    exact.Fifteen,
                    exact.Contribution));

            Assert.Equal(pinned[level.Extra - 1].FreeGame, exact.With(freeGame: true), 4);
            Assert.Equal(pinned[level.Extra - 1].TopUp, exact.With(freeGame: false), 4);
            // Q2: ~93.5% (± 0.5 point) at every level, the two options within a point of each other.
            Assert.InRange(exact.With(freeGame: true), 0.930, 0.940);
            Assert.InRange(exact.With(freeGame: false), 0.930, 0.940);
            Assert.InRange(Math.Abs(exact.FreeGamePart - exact.TopUpPart), 0, 0.01);
        }
    }

    [Theory]
    [MemberData(nameof(Extras))]
    public void A_simulation_of_the_real_draws_meets_the_exact_return(int extra)
    {
        var level = NaTraLevel.Of(extra)!;
        var bet = NaTraGame.Ladder.At(5, extra)!.Value;
        double total = bet.TotalBet;
        var random = new Xoshiro((ulong)(421 * extra));
        var spins = Spins;
        var lines = new Moments();
        var free = new Moments();
        var topUp = new Moments();
        long options = 0;
        long picks = 0;
        long freeSpins = 0;
        long topUpSpins = 0;
        long jackpotPops = 0;
        double freeJackpots = 0;
        double topUpJackpots = 0;
        for (var paid = 0; paid < spins; paid++)
        {
            var spin = NaTraSpin.Draw(level, random);
            double plain = bet.Pay(spin.WonCoins);
            double jackpot = spin.PopsAtOnce ? NaTraGame.Pools.Seed(level.TopTier, bet) : 0;
            if (spin.Pick is { } board)
            {
                picks++;
                var state = JackpotPick.Open(board);
                var cell = 0;
                while (!state.Won)
                {
                    state = JackpotPick.Pick(state, cell++)!.After;
                }

                jackpot += NaTraGame.Pools.Seed(board.Winner, bet) + NaTraGame.Boost(bet, board.Winner, state.BonusPercent);
                jackpotPops++;
            }

            double freeWon = 0;
            double topUpWon = 0;
            double freePops = 0;
            double topUpPops = 0;
            if (spin.OpensOption)
            {
                options++;
                var game = FreeGame.Open(spin.ScatterCoins);
                while (game.Left > 0)
                {
                    var played = FreeGame.Spin(level, game, random);
                    freeSpins++;
                    freeWon += bet.Pay(played.WonCoins);
                    freePops += played.Pops ? NaTraGame.Pools.Seed(level.TopTier, bet) : 0;
                    game = played.After;
                }

                var fires = TopUp.Open(spin.Scatters);
                while (fires.Left > 0)
                {
                    var played = TopUp.Spin(level, fires, random);
                    topUpSpins++;
                    topUpWon += bet.Pay(played.WonCoins);
                    topUpPops += played.Pops ? NaTraGame.Pools.Seed(level.TopTier, bet) : 0;
                    fires = played.After;
                }
            }

            lines.Add(plain / total);
            free.Add((plain + freeWon) / total);
            topUp.Add((plain + topUpWon) / total);
            freeJackpots += (jackpot + freePops) / total;
            topUpJackpots += (jackpot + topUpPops) / total;
        }

        var exact = Reckoning.Of(level);
        Report(
            $"NaTra extra {extra} simulated, {spins} paid spins",
            string.Format(
                CultureInfo.InvariantCulture,
                "lines {16:P3} ± {17:P3} (exact {18:P3}); without the jackpots: with Đại Chiến {0:P3} ± {1:P3} (exact {2:P3}), with Luyện Công {3:P3} ± {4:P3} (exact {5:P3}); jackpots at their seeds {6:P3} / {7:P3} (exact {8:P3} / {9:P3}); option 1 in {10:N0} (exact {11:N0}), {12:N2} Đại Chiến spins, {13:N2} Luyện Công spins a trigger; pick 1 in {14:N0} (exact {15:N0})",
                free.Mean,
                free.Deviation,
                exact.FreeGamePlain,
                topUp.Mean,
                topUp.Deviation,
                exact.TopUpPlain,
                freeJackpots / spins,
                topUpJackpots / spins,
                exact.With(freeGame: true) - exact.FreeGamePlain - exact.Contribution,
                exact.With(freeGame: false) - exact.TopUpPlain - exact.Contribution,
                spins / (double)Math.Max(1, options),
                1 / exact.OptionRate,
                freeSpins / (double)Math.Max(1, options),
                topUpSpins / (double)Math.Max(1, options),
                spins / (double)Math.Max(1, picks),
                1 / exact.PickRate,
                lines.Mean,
                lines.Deviation,
                exact.Lines));

        // Five deviations: a seeded run does not wander; a table, a reading or a draw that changed does. The lines alone, with
        // little spread, hold the ways reading to the reckoning far closer than the features' long tails let the whole do.
        Assert.InRange(lines.Mean, exact.Lines - (5 * lines.Deviation) - 0.0002, exact.Lines + (5 * lines.Deviation) + 0.0002);
        Assert.InRange(free.Mean, exact.FreeGamePlain - (5 * free.Deviation) - 0.0005, exact.FreeGamePlain + (5 * free.Deviation) + 0.0005);
        Assert.InRange(topUp.Mean, exact.TopUpPlain - (5 * topUp.Deviation) - 0.0005, exact.TopUpPlain + (5 * topUp.Deviation) + 0.0005);
        AssertRate(options, spins, exact.OptionRate);
        AssertRate(picks, spins, exact.PickRate);
        Assert.InRange(freeSpins / (double)Math.Max(1, options), exact.FreeSpins * 0.95, exact.FreeSpins * 1.05);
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
            lock (typeof(NaTraRtpTests))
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

    /// <summary>The exact parts of a level's return, each over the bet of a paid spin.</summary>
    private sealed record Reckoning(
        double Lines,
        double FreeGamePlain,
        double FreeGameJackpots,
        double TopUpPlain,
        double TopUpJackpots,
        double Pick,
        double Fifteen,
        double Contribution,
        double OptionRate,
        double PickRate,
        double FreeSpins)
    {
        public double FreeGamePart => FreeGamePlain - Lines + FreeGameJackpots;

        public double TopUpPart => TopUpPlain - Lines + TopUpJackpots;

        /// <summary>The whole return, a trigger always played with the one option.</summary>
        public double With(bool freeGame) =>
            (freeGame ? FreeGamePlain + FreeGameJackpots : TopUpPlain + TopUpJackpots) + Pick + Fifteen + Contribution;

        public static Reckoning Of(NaTraLevel level)
        {
            double bet = level.Coins;
            var edge = Odds(level.Edge);
            var middle = Odds(level.Middle);
            var free = Odds(level.Free);
            var top = NaTraGame.Pools.SeedCoins(level.TopTier);

            // The paid spin's ways: the Wild on reels 2 to 4.
            Dictionary<short, double>[] reels = [edge, middle, middle, middle, edge];
            var lines = level.Edge.Weights.Select(entry => entry.Symbol).Where(symbol => Pays.PayOf(symbol, 5) > 0).Sum(symbol => WaysValue(symbol, reels, Wild));

            // Scatters and Wilds over the fifteen cells.
            var cells = Cells(reels);
            var meanValue = level.ScatterValues.Weights.Sum(entry => entry.Symbol * (double)entry.Weight) / level.ScatterValues.Total;

            // Đại Chiến: the free reels, the Spirit standing for all on every reel.
            Dictionary<short, double>[] freeReels = [free, free, free, free, free];
            var freeLines = level.Free.Weights.Select(entry => entry.Symbol).Where(symbol => symbol != Spirit).Sum(symbol => WaysValue(symbol, freeReels, Spirit));
            var spirit = free[Spirit];
            var more = Enumerable.Range(FreeGame.SpiritsForMore, 15 - FreeGame.SpiritsForMore + 1).Sum(count => Binomial(15, count, spirit));
            var freeSpins = FreeGame.Spins / (1 - (FreeGame.MoreSpins * more));
            var popRate = level.SpiritPopPpm / 1e6;
            var freePops = Enumerable.Range(1, 15).Sum(count => Binomial(15, count, spirit) * (1 - Math.Pow(1 - popRate, count)));

            // Luyện Công: the landings of an empty cell.
            var landing = level.TopUpCell.Weights.ToDictionary(entry => (TopUpLanding)entry.Symbol, entry => entry.Weight / (double)level.TopUpCell.Total);
            var topUpOdds = TopUpOdds(15 - NaTraSpin.ScattersForOption, landing[TopUpLanding.Green], landing[TopUpLanding.Blue], landing[TopUpLanding.PlusSpin]);
            double optionRate = 0;
            double freePlain = 0;
            double freeJackpots = 0;
            double topUpPlain = 0;
            double topUpJackpots = 0;
            double fifteen = 0;
            double pickRate = 0;
            for (var scatters = 0; scatters <= 15; scatters++)
            {
                for (var wilds = 0; wilds <= 15 - scatters; wilds++)
                {
                    var odds = cells[scatters, wilds];
                    if (odds == 0)
                    {
                        continue;
                    }

                    if (scatters >= NaTraSpin.ScattersForOption)
                    {
                        optionRate += odds;
                        var value = scatters * meanValue;
                        freePlain += odds * freeSpins * (freeLines + (15 * spirit * value));
                        freeJackpots += odds * freeSpins * freePops * top;
                        var (multiple, full) = topUpOdds[15 - scatters];
                        topUpPlain += odds * multiple * value;
                        topUpJackpots += odds * full * top;
                        fifteen += scatters == 15 ? odds * top : 0;
                    }
                    else if (wilds > 0)
                    {
                        pickRate += odds * Math.Min(1, wilds * level.PickPerWildPpm / 1e6);
                    }
                }
            }

            var pickValue = PickValue(level);
            return new Reckoning(
                lines / bet,
                (lines + freePlain) / bet,
                freeJackpots / bet,
                (lines + topUpPlain) / bet,
                topUpJackpots / bet,
                pickRate * pickValue / bet,
                fifteen / bet,
                JackpotTiers.All.Sum(tier => NaTraGame.Pools.ContributionBp(tier)) / (double)PayRates.Scale,
                optionRate,
                pickRate,
                freeSpins);
        }

        private static Dictionary<short, double> Odds(WeightedSymbols table) =>
            table.Weights.ToDictionary(entry => entry.Symbol, entry => entry.Weight / (double)table.Total);

        /// <summary>
        /// A symbol's expected coins over the ways: for a run of r reels, the product of each reel's expected count of the symbol
        /// or the Wild, less the runs that show no cell of the symbol itself, times the odds the next reel shows neither.
        /// </summary>
        private static double WaysValue(short symbol, Dictionary<short, double>[] reels, short wild)
        {
            double value = 0;
            double counts = 1;
            double wildsAlone = 1;
            for (var reel = 0; reel < 5; reel++)
            {
                var own = reels[reel].GetValueOrDefault(symbol);
                var stand = reels[reel].GetValueOrDefault(wild);
                counts *= 3 * (own + stand);
                wildsAlone *= 3 * stand * (1 - own) * (1 - own);
                if (reel >= 2)
                {
                    var stop = reel < 4 ? Math.Pow(1 - reels[reel + 1].GetValueOrDefault(symbol) - reels[reel + 1].GetValueOrDefault(wild), 3) : 1;
                    value += Pays.PayOf(symbol, reel + 1) * (counts - wildsAlone) * stop;
                }
            }

            return value;
        }

        /// <summary>The odds of each (Scatters, Wilds) over the fifteen cells.</summary>
        private static double[,] Cells(Dictionary<short, double>[] reels)
        {
            var odds = new double[16, 16];
            odds[0, 0] = 1;
            var placed = 0;
            foreach (var reel in reels)
            {
                var scatter = reel.GetValueOrDefault(Scatter);
                var wild = reel.GetValueOrDefault(Wild);
                for (var row = 0; row < 3; row++)
                {
                    var next = new double[16, 16];
                    for (var scatters = 0; scatters <= placed; scatters++)
                    {
                        for (var wilds = 0; wilds + scatters <= placed; wilds++)
                        {
                            var here = odds[scatters, wilds];
                            next[scatters, wilds] += here * (1 - scatter - wild);
                            next[scatters + 1, wilds] += here * scatter;
                            next[scatters, wilds + 1] += here * wild;
                        }
                    }

                    odds = next;
                    placed++;
                }
            }

            return odds;
        }

        private static double Binomial(int n, int k, double p)
        {
            double ways = 1;
            for (var i = 0; i < k; i++)
            {
                ways = ways * (n - i) / (i + 1);
            }

            return ways * Math.Pow(p, k) * Math.Pow(1 - p, n - k);
        }

        /// <summary>
        /// Luyện Công from each count of empty cells up to <paramref name="empties"/> and six spins: the expected coins over the
        /// purples' coins, and the odds of a full board. A spin takes (total + greens) × (1 + blues); a +1 SPIN keeps the cells
        /// and adds a spin, so each count of empty cells is solved over its spins until it settles.
        /// </summary>
        private static (double Multiple, double Full)[] TopUpOdds(int empties, double green, double blue, double plus)
        {
            const int MostSpins = 80;
            var nothing = 1 - green - blue - plus;
            var solved = new (double A, double B, double F)[empties + 1][];
            for (var empty = 0; empty <= empties; empty++)
            {
                var current = new (double A, double B, double F)[MostSpins + 1];
                Array.Fill(current, (1, 0, empty == 0 ? 1 : 0));
                if (empty > 0)
                {
                    var outcomes = new List<(int Greens, int Blues, int Pluses, double Odds)>();
                    for (var greens = 0; greens <= empty; greens++)
                    {
                        for (var blues = 0; blues + greens <= empty; blues++)
                        {
                            for (var pluses = 0; pluses + blues + greens <= empty; pluses++)
                            {
                                var rest = empty - greens - blues - pluses;
                                var ways = Factorial(empty) / (Factorial(greens) * Factorial(blues) * Factorial(pluses) * Factorial(rest));
                                outcomes.Add((greens, blues, pluses, ways * Math.Pow(green, greens) * Math.Pow(blue, blues) * Math.Pow(plus, pluses) * Math.Pow(nothing, rest)));
                            }
                        }
                    }

                    for (var round = 0; round < 1_000; round++)
                    {
                        var next = new (double A, double B, double F)[MostSpins + 1];
                        next[0] = (1, 0, 0);
                        double change = 0;
                        for (var spins = 1; spins <= MostSpins; spins++)
                        {
                            double a = 0;
                            double b = 0;
                            double f = 0;
                            foreach (var (greens, blues, pluses, odds) in outcomes)
                            {
                                var left = empty - greens - blues;
                                var spinsLeft = Math.Min(spins - 1 + pluses, MostSpins);
                                var (a2, b2, f2) = left == 0 ? (1, 0, 1) : spinsLeft == 0 ? (1, 0, 0) : left == empty ? current[spinsLeft] : solved[left][spinsLeft];
                                a += odds * a2 * (1 + blues);
                                b += odds * ((a2 * greens * (1 + blues)) + b2);
                                f += odds * f2;
                            }

                            next[spins] = (a, b, f);
                            change = Math.Max(change, Math.Abs(a - current[spins].A) + Math.Abs(b - current[spins].B));
                        }

                        current = next;
                        if (change < 1e-14)
                        {
                            break;
                        }
                    }
                }

                solved[empty] = current;
            }

            return [.. solved.Select(table => (table[TopUp.Spins].A + table[TopUp.Spins].B, table[TopUp.Spins].F))];
        }

        private static double Factorial(int n) => n <= 1 ? 1 : n * Factorial(n - 1);

        /// <summary>
        /// A jackpot pick's expected coins: the winner by the level's weights, its seed, and the bonuses revealed before its
        /// third value — under a reveal order drawn evenly among those that end on that winner.
        /// </summary>
        private static double PickValue(NaTraLevel level)
        {
            var values = level.PickBoard.Distinct().ToArray();
            var held = values.Select(value => level.PickBoard.Count(board => board == value)).ToArray();
            var memo = new Dictionary<int, (double[] Odds, double[] Bonus)>();

            // From what is revealed (a count per distinct value): the odds each tier wins, and the bonus percent it is won with.
            (double[] Odds, double[] Bonus) From(int[] revealed)
            {
                var key = revealed.Aggregate(0, (sum, count) => (sum * 4) + count);
                if (memo.TryGetValue(key, out var known))
                {
                    return known;
                }

                var odds = new double[5];
                var bonus = new double[5];
                var bonusNow = values.Select((value, at) => revealed[at] * NaTraLevel.BonusPercentOf(value)).Sum();
                var left = held.Sum() - revealed.Sum();
                for (var at = 0; at < values.Length; at++)
                {
                    var remaining = held[at] - revealed[at];
                    if (remaining == 0)
                    {
                        continue;
                    }

                    var chance = remaining / (double)left;
                    if (NaTraLevel.IsOpenTier(values[at]) && revealed[at] == 2)
                    {
                        odds[values[at]] += chance;
                        bonus[values[at]] += chance * bonusNow;
                        continue;
                    }

                    var next = revealed.ToArray();
                    next[at]++;
                    var (subOdds, subBonus) = From(next);
                    for (var tier = 1; tier <= 4; tier++)
                    {
                        odds[tier] += chance * subOdds[tier];
                        bonus[tier] += chance * subBonus[tier];
                    }
                }

                memo[key] = (odds, bonus);
                return (odds, bonus);
            }

            var (winOdds, winBonus) = From(new int[values.Length]);
            double value = 0;
            foreach (var (tier, weight) in level.PickWinners.Weights)
            {
                var averageBonus = winBonus[tier] / winOdds[tier];
                value += weight / (double)level.PickWinners.Total * NaTraGame.Pools.SeedCoins((JackpotTier)tier) * (1 + (averageBonus / 100));
            }

            return value;
        }
    }
}
