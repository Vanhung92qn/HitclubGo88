using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.TuLinh;
using static Games.Slots.TuLinh.TuLinhSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// Kho Báu Tứ Linh's return (docs/cong/go88/THIET-KE-SLOT-KHO-BAU-TU-LINH.md §10: 95 % with the jackpots, within half a point at
/// EVERY extra level, and the same whichever free game the player chooses), two ways.
/// <para>
/// Exactly: every cell is drawn on its own, so a symbol's ways over a run are a product of expected counts over its reels, and the
/// run pays only when a reel of it showed the symbol and not just the wild — which is the difference of two such products. The
/// Scatter pays no line; six of fifteen open the choice, and their values are what a FREE GAME gem is worth. The jackpots are the
/// golden bowl's seed at its chance, a round of free spins' seed at its chance, and the share of every paid spin that feeds the pools.
/// </para>
/// <para>And by simulation of the real draws, every extra level played both ways. TULINH_RTP_SPINS sets the paid spins; SLOTS_RTP_REPORT names a file.</para>
/// </summary>
public sealed class TuLinhRtpTests
{
    private const int DefaultSpins = 200_000;

    /// <summary>The band the lane was given.</summary>
    private const double Low = 0.945;

    private const double High = 0.955;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("TULINH_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    /// <param name="extraLevel">The extra bet, 1 to 5: what the player buys gold with.</param>
    /// <param name="lines">What the paid spins' ways return.</param>
    /// <param name="free">What a FREE GAME round returns, per paid spin.</param>
    /// <param name="total">The whole return, the jackpots counted in.</param>
    [Theory]
    [InlineData(1, 0.8304, 0.0902, 0.9506)]
    [InlineData(2, 0.8359, 0.0837, 0.9496)]
    [InlineData(3, 0.8586, 0.0615, 0.9501)]
    [InlineData(4, 0.8737, 0.0460, 0.9497)]
    [InlineData(5, 0.8715, 0.0490, 0.9505)]
    public void The_return_reckoned_exactly_is_the_approved_rate(int extraLevel, double lines, double free, double total)
    {
        var exact = Reckoning.Of(extraLevel);
        Report(
            "Kho Báu Tứ Linh exact, extra " + extraLevel.ToString(CultureInfo.InvariantCulture),
            string.Format(
                CultureInfo.InvariantCulture,
                "total {0:P4}: lines {1:P4}, FREE GAME {2:P4} (1 in {3:N0} paid spins, {4:N2} Scatters, {5:N1} coins a gem, {6:N2} spins), bowl {7:P4} (1 in {8:N0}), round jackpot {9:P4}, fed to the pools {10:P2}",
                exact.Total,
                exact.Lines,
                exact.Free,
                1 / exact.FreeRate,
                exact.Scatters,
                exact.ScatterCoins,
                exact.FreeSpins,
                exact.BowlPart,
                1 / exact.BowlRate,
                exact.RoundPart,
                exact.Contribution));

        // Pinned: a weight, a pay or a chance that moves shows up here before it shows up in the band.
        Assert.Equal(lines, exact.Lines, 4);
        Assert.Equal(free, exact.Free, 4);
        Assert.Equal(total, exact.Total, 4);
        Assert.InRange(exact.Total, Low, High);

        // The three jackpot parts are the design's budget: 1.5 %, 0.5 % and 1 % fed, at every extra level.
        Assert.Equal(0.015, exact.BowlPart, 3);
        Assert.Equal(0.005, exact.RoundPart, 3);
        Assert.Equal(0.01, exact.Contribution, 10);
    }

    /// <summary>The bet level moves nothing: a coin prices the stake and the win alike, and the pools are seeded in coins.</summary>
    [Fact]
    public void The_bet_level_leaves_the_return_where_it_is()
    {
        foreach (var extraLevel in TuLinhGame.Ladder.ExtraKeys)
        {
            var cheapest = TuLinhGame.Ladder.At(1, extraLevel)!.Value;
            foreach (var betLevel in Enumerable.Range(1, TuLinhGame.Ladder.Coins.Count))
            {
                var bet = TuLinhGame.Ladder.At(betLevel, extraLevel)!.Value;
                Assert.Equal(bet.Coin * (long)bet.Coins, bet.TotalBet);

                // A win of so many coins pays the coin, and a seed is so many coins of the same coin: both shares are the coin's
                // over the coin's, so the whole return is the bet level's to within nothing at all.
                Assert.Equal(TuLinhGame.Pay(cheapest, 1_000) / (double)cheapest.TotalBet, TuLinhGame.Pay(bet, 1_000) / (double)bet.TotalBet, 12);
                foreach (var tier in JackpotTiers.All)
                {
                    Assert.Equal(
                        TuLinhGame.Pools.Seed(tier, cheapest) / (double)cheapest.TotalBet,
                        TuLinhGame.Pools.Seed(tier, bet) / (double)bet.TotalBet,
                        12);
                }
            }
        }
    }

    /// <summary>
    /// Neither free game is worth picking over the other: the player chooses, so a branch that paid more would be the only one
    /// anyone ever picked. TOP UP has no ways of its own, so it is measured by playing it.
    /// </summary>
    [Fact]
    public void The_two_free_games_are_worth_the_same()
    {
        foreach (var extraLevel in TuLinhGame.Ladder.ExtraKeys)
        {
            var exact = Reckoning.Of(extraLevel);
            var random = new Xoshiro((ulong)(9_991_628 + extraLevel));
            const int rounds = 100_000;
            double coins = 0;
            for (var round = 0; round < rounds; round++)
            {
                coins += TopUpRound(random, extraLevel, Scatters(random, extraLevel));
            }

            var measured = coins / rounds;
            Report(
                "Kho Báu Tứ Linh TOP UP, extra " + extraLevel.ToString(CultureInfo.InvariantCulture),
                string.Create(CultureInfo.InvariantCulture, $"{measured:N1} coins a round; FREE GAME {exact.FreeCoins:N1}"));

            // Within a hundredth of a point of the stake, which is the band's own resolution.
            Assert.InRange((measured - exact.FreeCoins) * exact.FreeRate / exact.Stake, -0.0025, 0.0025);
        }
    }

    [Fact]
    public void A_simulation_of_the_real_draws_meets_the_exact_return()
    {
        foreach (var extraLevel in TuLinhGame.Ladder.ExtraKeys)
        {
            foreach (var topUp in new[] { false, true })
            {
                Simulate(extraLevel, topUp);
            }
        }
    }

    private static void Simulate(int extraLevel, bool topUp)
    {
        var bet = TuLinhGame.Ladder.At(5, extraLevel)!.Value;
        double stake = bet.TotalBet;
        var random = new Xoshiro((ulong)(628_000 + (extraLevel * 10) + (topUp ? 1 : 0)));
        var spins = Spins;
        var whole = new Moments();
        long triggers = 0;
        long bowls = 0;
        double jackpots = 0;
        for (var paid = 0; paid < spins; paid++)
        {
            var spin = TuLinhSpin.DrawPaid(random, extraLevel);
            double won = spin.LineCoins;
            if (spin.HasWild && random.NextBelow(TuLinhReels.Ppm) < TuLinhReels.Bowl(extraLevel))
            {
                bowls++;
                var tier = TuLinhReels.BowlTier(extraLevel, random);
                var seed = TuLinhGame.Pools.SeedCoins(tier);
                won += seed;
                jackpots += seed;
            }

            if (spin.OpensFreeGame)
            {
                triggers++;
                won += topUp
                    ? TopUpRound(random, extraLevel, spin.Scatters)
                    : FreeGameRound(random, extraLevel, spin.ScatterCredits);
                if (random.NextBelow(TuLinhReels.Ppm) < TuLinhReels.RoundJackpot(extraLevel))
                {
                    var seed = TuLinhGame.Pools.SeedCoins(TuLinhReels.RoundTier(extraLevel));
                    won += seed;
                    jackpots += seed;
                }
            }

            whole.Add((TuLinhGame.Pay(bet, (long)won) / stake) + Fed);
        }

        var exact = Reckoning.Of(extraLevel);
        Report(
            string.Create(
                CultureInfo.InvariantCulture,
                $"Kho Báu Tứ Linh simulated, extra {extraLevel}, {(topUp ? "TOP UP" : "FREE GAME")}, {spins:N0} paid spins"),
            string.Format(
                CultureInfo.InvariantCulture,
                "{0:P4} ± {1:P4} (exact {2:P4}); free 1 in {3:N0} (exact {4:N0}); bowl 1 in {5:N0} (exact {6:N0}); jackpot seeds {7:P4}",
                whole.Mean,
                whole.Deviation,
                exact.Total,
                spins / (double)Math.Max(1, triggers),
                1 / exact.FreeRate,
                spins / (double)Math.Max(1, bowls),
                1 / exact.BowlRate,
                jackpots / spins / exact.Stake));

        // Five deviations: a seeded run does not wander, but a table, a reading or a draw that changed does.
        Assert.InRange(whole.Mean, exact.Total - (5 * whole.Deviation) - 0.002, exact.Total + (5 * whole.Deviation) + 0.002);

        // And the band the lane was given, measured rather than reckoned.
        Assert.InRange(whole.Mean, Low - (5 * whole.Deviation), High + (5 * whole.Deviation));
    }

    /// <summary>What every paid spin feeds the pools, as a share of its own stake: it comes back to the players.</summary>
    private static double Fed =>
        JackpotTiers.All.Sum(tier => TuLinhGame.Pools.ContributionBp(tier)) / (double)PayRates.Scale;

    /// <summary>
    /// A trigger's Scatters, drawn as a trigger's are: every cell is drawn on its own with the same chance, so how many of them
    /// there are is a binomial conditioned on six or more, and which cells they sit on is any six or more of the fifteen. Drawing
    /// whole boards until one triggers would be the same distribution and 445 times the work.
    /// </summary>
    private static IReadOnlyList<TuLinhCell> Scatters(Xoshiro random, int extraLevel)
    {
        var count = TriggerCount(random, extraLevel);
        var cells = Enumerable.Range(0, Cells).ToArray();
        for (var at = cells.Length - 1; at > 0; at--)
        {
            var with = random.NextBelow(at + 1);
            (cells[at], cells[with]) = (cells[with], cells[at]);
        }

        var values = TuLinhReels.ScatterValues(extraLevel);
        return [.. cells.Take(count).Order().Select(cell => new TuLinhCell(cell, values[random.NextBelow(values.Count)]))];
    }

    /// <summary>How many Scatters a trigger shows, from the binomial conditioned on six or more.</summary>
    private static int TriggerCount(Xoshiro random, int extraLevel)
    {
        var weights = Reckoning.TriggerWeights(extraLevel);
        var draw = random.NextBelow(weights[^1]);
        for (var at = 0; at < weights.Count; at++)
        {
            if (draw < weights[at])
            {
                return ScattersForFreeGame + at;
            }
        }

        return ScattersForFreeGame;
    }

    /// <summary>One FREE GAME round, in coins: its ways and its gems, over whatever it retriggers.</summary>
    private static double FreeGameRound(IRandomSource random, int extraLevel, int credits)
    {
        double coins = 0;
        for (var left = TuLinhReels.FreeSpins; left > 0; left--)
        {
            var spin = TuLinhSpin.DrawFree(random, extraLevel);
            coins += spin.FreeCoins(credits);
            left += spin.Retriggers ? TuLinhReels.FreeRetriggerSpins : 0;
        }

        return coins;
    }

    /// <summary>One TOP UP round, in coins: what the board is worth when its spins run out or it fills.</summary>
    private static double TopUpRound(IRandomSource random, int extraLevel, IReadOnlyList<TuLinhCell> scatters)
    {
        var board = TuLinhTopUp.Open(scatters);
        for (var left = TuLinhReels.TopUpSpins; left > 0 && !board.Full; left--)
        {
            board = board.Spin(random, extraLevel);
            left += board.Full ? 0 : board.Plus.Count;
        }

        return board.TotalCoins;
    }

    private static void Report(string name, string numbers)
    {
        var line = name + ": " + numbers;
        TestContext.Current.SendDiagnosticMessage(line);
        if (Environment.GetEnvironmentVariable("SLOTS_RTP_REPORT") is { Length: > 0 } file)
        {
            lock (typeof(TuLinhRtpTests))
            {
                File.AppendAllText(file, line + Environment.NewLine);
            }
        }
    }

    /// <param name="Stake">What a spin costs at this extra level, in coins.</param>
    /// <param name="Lines">What the paid spins' ways return, as a share of the stake.</param>
    /// <param name="Free">What a FREE GAME round returns, per paid spin, as a share of the stake.</param>
    /// <param name="FreeCoins">What one FREE GAME round returns, in coins.</param>
    /// <param name="FreeRate">How often six Scatters open the choice.</param>
    /// <param name="Scatters">How many Scatters a trigger shows.</param>
    /// <param name="ScatterCoins">What those Scatters are worth in all, which is what one gem pays.</param>
    /// <param name="FreeSpins">How many spins a FREE GAME round plays, its retriggers counted.</param>
    /// <param name="BowlPart">What the golden bowl's seeds return.</param>
    /// <param name="BowlRate">How often the bowl opens.</param>
    /// <param name="RoundPart">What a round of free spins' own jackpot returns.</param>
    /// <param name="Contribution">What every paid spin feeds the pools.</param>
    private sealed record Reckoning(
        double Stake,
        double Lines,
        double Free,
        double FreeCoins,
        double FreeRate,
        double Scatters,
        double ScatterCoins,
        double FreeSpins,
        double BowlPart,
        double BowlRate,
        double RoundPart,
        double Contribution)
    {
        public double Total => Lines + Free + BowlPart + RoundPart + Contribution;

        private static readonly Dictionary<int, Reckoning> Cache = [];

        public static Reckoning Of(int extraLevel)
        {
            lock (Cache)
            {
                if (Cache.TryGetValue(extraLevel, out var kept))
                {
                    return kept;
                }
            }

            var reckoned = Reckon(extraLevel);
            lock (Cache)
            {
                Cache[extraLevel] = reckoned;
            }

            return reckoned;
        }

        private static Reckoning Reckon(int extraLevel)
        {
            double stake = TuLinhGame.Ladder.At(1, extraLevel)!.Value.Coins;
            var paid = Enumerable.Range(0, Reels).Select(reel => Shares(TuLinhReels.PaidCells(extraLevel, reel))).ToArray();
            var freeReel = Shares(TuLinhReels.FreeCells(extraLevel));
            var free = Enumerable.Repeat(freeReel, Reels).ToArray();

            // Six Scatters of fifteen cells: the Scatter weighs the same on every reel, so the count is binomial.
            var scatter = paid[0].GetValueOrDefault(Scatter);
            double rate = 0;
            double weighted = 0;
            for (var k = ScattersForFreeGame; k <= Cells; k++)
            {
                var chance = Binomial(Cells, k, scatter);
                rate += chance;
                weighted += k * chance;
            }

            var scatters = weighted / rate;
            var values = TuLinhReels.ScatterValues(extraLevel);
            var credits = scatters * values.Average();

            // A free spin adds three more spins when three gems land, so a round plays 8 / (1 − 3 · that).
            var gem = freeReel.GetValueOrDefault(Gem);
            double retrigger = 0;
            for (var k = TuLinhReels.FreeRetriggerGems; k <= Cells; k++)
            {
                retrigger += Binomial(Cells, k, gem);
            }

            var spins = TuLinhReels.FreeSpins / (1 - (TuLinhReels.FreeRetriggerSpins * retrigger));
            var freeCoins = spins * (Ways(free, Gem) + (Cells * gem * credits));

            // The bowl opens on a paid board that shows a wild; its tiers are drawn by their weights.
            var wild = 1 - Math.Pow(1 - paid[1].GetValueOrDefault(Wild), 3 * 3);
            var bowlRate = wild * TuLinhReels.Bowl(extraLevel) / TuLinhReels.Ppm;
            var bowlSeed = BowlSeed(extraLevel);
            var roundSeed = TuLinhGame.Pools.SeedCoins(TuLinhReels.RoundTier(extraLevel));
            var roundRate = rate * TuLinhReels.RoundJackpot(extraLevel) / TuLinhReels.Ppm;
            return new Reckoning(
                stake,
                Ways(paid, Wild) / stake,
                rate * freeCoins / stake,
                freeCoins,
                rate,
                scatters,
                credits,
                spins,
                bowlRate * bowlSeed / stake,
                bowlRate,
                roundRate * roundSeed / stake,
                JackpotTiers.All.Sum(tier => TuLinhGame.Pools.ContributionBp(tier)) / (double)PayRates.Scale);
        }

        /// <summary>The mean seed the bowl pays at this extra level: its tiers by the weights it draws them with.</summary>
        private static double BowlSeed(int extraLevel)
        {
            var weights = TuLinhReels.BowlWeights(extraLevel);
            return weights.Sum(entry => (double)TuLinhGame.Pools.SeedCoins(entry.Tier) * entry.Weight) / weights.Sum(entry => entry.Weight);
        }

        private static Dictionary<short, double> Shares(WeightedSymbols cells)
        {
            double all = cells.Total;
            return cells.Weights.ToDictionary(entry => entry.Symbol, entry => entry.Weight / all);
        }

        /// <summary>
        /// What the ways return in coins, every symbol of the table over every run: the product of expected counts, less the
        /// product of the counts that show only the wild — a run of wilds alone pays nothing — times the chance the run ends there.
        /// </summary>
        private static double Ways(Dictionary<short, double>[] reels, short wild)
        {
            double coins = 0;
            foreach (var symbol in Table.Symbols)
            {
                if (reels.All(reel => reel.GetValueOrDefault(symbol) == 0))
                {
                    continue;
                }

                var counts = new double[Reels];
                var wildOnly = new double[Reels];
                var breaks = new double[Reels];
                for (var reel = 0; reel < Reels; reel++)
                {
                    var own = reels[reel].GetValueOrDefault(symbol);
                    var stands = reels[reel].GetValueOrDefault(wild);
                    counts[reel] = Rows * (own + stands);
                    wildOnly[reel] = Rows * stands * Math.Pow(1 - own, Rows - 1);
                    breaks[reel] = Math.Pow(1 - own - stands, Rows);
                }

                for (var run = 3; run <= Reels; run++)
                {
                    var pay = Table.PayOf(symbol, run);
                    if (pay == 0)
                    {
                        continue;
                    }

                    double ways = 1, onlyWilds = 1;
                    for (var reel = 0; reel < run; reel++)
                    {
                        ways *= counts[reel];
                        onlyWilds *= wildOnly[reel];
                    }

                    coins += pay * (ways - onlyWilds) * (run == Reels ? 1 : breaks[run]);
                }
            }

            return coins;
        }

        /// <summary>The running weights of the Scatter count conditioned on a trigger, scaled to whole numbers a draw can use.</summary>
        public static List<int> TriggerWeights(int extraLevel)
        {
            var scatter = (double)TuLinhReels.ScatterWeight / TuLinhReels.Per;
            Level(extraLevel);
            var running = new List<int>();
            double sum = 0;
            for (var k = ScattersForFreeGame; k <= Cells; k++)
            {
                sum += Binomial(Cells, k, scatter);
                running.Add((int)Math.Round(sum * 1_000_000_000));
            }

            return running;
        }

        /// <summary>Refuses an extra level the game does not have, so a weight table is never read past its end.</summary>
        private static void Level(int extraLevel) => TuLinhReels.ScatterValues(extraLevel);

        private static double Binomial(int trials, int hits, double chance) =>
            Combinations(trials, hits) * Math.Pow(chance, hits) * Math.Pow(1 - chance, trials - hits);

        private static double Combinations(int trials, int hits)
        {
            double result = 1;
            for (var at = 0; at < hits; at++)
            {
                result = result * (trials - at) / (at + 1);
            }

            return result;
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
