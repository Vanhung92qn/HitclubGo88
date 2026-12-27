using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.NguLong;
using static Games.Slots.NguLong.NguLongSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// Ngũ Long's return (docs/cong/go88/THIET-KE-SLOT-NGU-LONG.md §4: 95 % with the jackpot, within half a point at every bet level),
/// two ways. Exactly: every cell is drawn on its own, so a symbol's ways over a run are a product of expected counts over its reels,
/// and the run pays when at least one of those reels showed the symbol itself and not only the wild — which is an
/// inclusion-exclusion over "no reel showed the symbol" and "no reel showed the wild", the second of those being the share that
/// pays at multiplier one. The Scatter pays for its own run from reel 1, and opens the free game; one free game is its dragon's
/// spins, each worth a base plus its drawn multiplier, over a retrigger that grants another dragon's. The jackpot is the chance of
/// the jackpot symbol on five reels, and on exactly four, at the pool's seed — free spins carry it too — plus the share of every
/// paid spin that feeds the pools. And by simulation of the real draws, each paid spin played with whatever it opens.
/// NGULONG_RTP_SPINS sets the paid spins for a longer run; SLOTS_RTP_REPORT names a file for the numbers.
/// </summary>
public sealed class NguLongRtpTests
{
    private const int DefaultSpins = 1_000_000;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("NGULONG_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    /// <param name="betId">The bet staked: the cheapest coin, "11", and the dearest, "51".</param>
    /// <param name="jackpotPart">What the two pools return at that bet level, the share that feeds them counted in.</param>
    /// <param name="total">The whole return at that bet.</param>
    [Theory]
    [InlineData("11", 0.0207, 0.9506)]
    [InlineData("51", 0.0198, 0.9497)]
    public void The_return_reckoned_exactly_is_the_approved_rate(string betId, double jackpotPart, double total)
    {
        var bet = NguLongGame.Ladder.Of(betId)!.Value;
        var exact = Reckoning.Of(bet);
        Report(
            "Ngũ Long exact, bet " + betId,
            string.Format(
                CultureInfo.InvariantCulture,
                "total {0:P4}: lines {1:P4}, Scatter {2:P4}, free game {3:P4} (1 in {4:N0} paid spins, {5:N2} spins a trigger), jackpot {6:P4} (Grand 1 in {7:N0}, Major 1 in {8:N0}), fed to the pools {9:P2}",
                exact.Total,
                exact.Lines,
                exact.Scatter,
                exact.FreePart,
                1 / exact.FreeRate,
                exact.FreeSpins,
                exact.JackpotPart,
                1 / exact.GrandRate,
                1 / exact.MajorRate,
                exact.Contribution));

        // Pinned: a weight, a pay or a chance that moves shows up here before it shows up in the band.
        Assert.Equal(0.6323, exact.Lines, 4);
        Assert.Equal(0.0176, exact.Scatter, 4);
        Assert.Equal(0.2800, exact.FreePart, 4);
        Assert.Equal(jackpotPart, exact.JackpotPart, 4);
        Assert.Equal(total, exact.Total, 4);

        // The band the lane was given: 95 % within half a point, the jackpot counted in, at both ends of the ladder.
        Assert.InRange(exact.Total, 0.945, 0.955);
        Assert.Equal(0.015, exact.Contribution, 10);
    }

    /// <summary>
    /// The extra bet ("Cược Xu") multiplies the stake and the win alike (Info_page1.png), and the pools it keys are seeded in its own
    /// coins, so it moves no share of anything: every extra level of a bet level returns the same.
    /// </summary>
    [Fact]
    public void The_extra_bet_leaves_the_return_where_it_is()
    {
        foreach (var betLevel in Enumerable.Range(1, NguLongGame.Ladder.Coins.Count))
        {
            var first = Reckoning.Of(NguLongGame.Ladder.At(betLevel, 1)!.Value).Total;
            foreach (var extraLevel in NguLongGame.Ladder.ExtraKeys)
            {
                Assert.Equal(first, Reckoning.Of(NguLongGame.Ladder.At(betLevel, extraLevel)!.Value).Total, 12);
            }
        }
    }

    /// <summary>
    /// No dragon is worth picking over another: the player chooses one when the free game opens and again at every retrigger, so a
    /// dragon that paid more would be the only one anyone ever picked (Info_page5.png offers all seven as equals). The mystery
    /// dragon draws one of the other six, so it is their mean.
    /// </summary>
    [Fact]
    public void Every_dragon_of_the_free_game_is_worth_the_same()
    {
        var byOption = NguLongDragons.All.ToDictionary(
            dragon => dragon.Option,
            dragon => dragon.Option == NguLongDragons.Mystery
                ? NguLongDragons.Plain.Average(Reckoning.FreeShareOf)
                : Reckoning.FreeShareOf(dragon));
        Report(
            "Ngũ Long dragons",
            string.Join(
                ", ",
                NguLongDragons.All.Select(dragon => string.Create(
                    CultureInfo.InvariantCulture,
                    $"{dragon.Option} {dragon.Name} {(dragon.Spins == 0 ? NguLongDragons.Plain.Average(plain => plain.Spins) : dragon.Spins):N2} spins {byOption[dragon.Option]:P4}"))));

        var rates = byOption.Values.ToList();

        // Within a hundredth of a point of each other, and of the share the band was built on.
        Assert.InRange(rates.Max() - rates.Min(), 0, 0.0001);
        foreach (var rate in rates)
        {
            Assert.Equal(0.2800, rate, 4);
        }
    }

    [Fact]
    public void A_simulation_of_the_real_draws_meets_the_exact_return()
    {
        var bet = NguLongGame.Ladder.Of("51")!.Value;
        double stake = bet.TotalBet;
        var random = new Xoshiro(9_987_627);
        var spins = Spins;
        var paidOnly = new Moments();
        var whole = new Moments();
        long triggers = 0;
        long freeSpins = 0;
        long grands = 0;
        long majors = 0;
        double freeWon = 0;
        for (var paid = 0; paid < spins; paid++)
        {
            var spin = NguLongSpin.Draw(random, bet.BetLevel);
            double plain = NguLongGame.Pay(bet, spin.WonCoins);
            Count(spin, ref grands, ref majors);
            double free = 0;
            if (spin.OpensFreeGame)
            {
                triggers++;
                var owed = 1;
                while (owed > 0)
                {
                    owed--;
                    var dragon = NguLongDragons.Picked(1 + random.NextBelow(NguLongDragons.All.Count), random)!;
                    for (var left = dragon.Spins; left > 0; left--)
                    {
                        var played = NguLongSpin.DrawFree(random, bet.BetLevel, dragon);
                        freeSpins++;
                        free += NguLongGame.Pay(bet, played.WonCoins);
                        Count(played, ref grands, ref majors);
                        owed += played.OpensFreeGame ? 1 : 0;
                    }
                }
            }

            freeWon += free / stake;
            paidOnly.Add(plain / stake);
            whole.Add((plain + free) / stake);
        }

        var exact = Reckoning.Of(bet);
        var drawn = exact.Lines + exact.Scatter + exact.FreePart;
        Report(
            string.Create(CultureInfo.InvariantCulture, $"Ngũ Long simulated, {spins:N0} paid spins"),
            string.Format(
                CultureInfo.InvariantCulture,
                "paid spins {0:P4} ± {1:P4} (exact {2:P4}); with the free game {3:P4} ± {4:P4} (exact {5:P4}); free {6:P4} (exact {7:P4}), 1 in {8:N0} (exact {9:N0}), {10:N2} spins a trigger (exact {11:N2}); Grand {12:N0} times (exact 1 in {13:N0}), Major {14:N0} (exact 1 in {15:N0})",
                paidOnly.Mean,
                paidOnly.Deviation,
                exact.Lines + exact.Scatter,
                whole.Mean,
                whole.Deviation,
                drawn,
                freeWon / spins,
                exact.FreePart,
                spins / (double)Math.Max(1, triggers),
                1 / exact.FreeRate,
                freeSpins / (double)Math.Max(1, triggers),
                exact.FreeSpins,
                grands,
                1 / exact.GrandRate,
                majors,
                1 / exact.MajorRate));

        // Five deviations: a seeded run does not wander, but a table, a reading or a draw that changed does.
        Assert.InRange(
            paidOnly.Mean,
            exact.Lines + exact.Scatter - (5 * paidOnly.Deviation) - 0.0002,
            exact.Lines + exact.Scatter + (5 * paidOnly.Deviation) + 0.0002);
        Assert.InRange(whole.Mean, drawn - (5 * whole.Deviation) - 0.002, drawn + (5 * whole.Deviation) + 0.002);
        AssertRate(triggers, spins, exact.FreeRate);
        AssertRate(grands, (int)(spins + freeSpins), exact.GrandRate);
        AssertRate(majors, (int)(spins + freeSpins), exact.MajorRate);
    }

    private static void Count(NguLongSpin spin, ref long grands, ref long majors)
    {
        grands += spin.Pops == JackpotTier.Grand ? 1 : 0;
        majors += spin.Pops == JackpotTier.Major ? 1 : 0;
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
            lock (typeof(NguLongRtpTests))
            {
                File.AppendAllText(file, line + Environment.NewLine);
            }
        }
    }

    /// <param name="Lines">What the paid spins' ways return, as a share of the stake.</param>
    /// <param name="Scatter">What the paid spins' Scatter runs return.</param>
    /// <param name="FreePart">What the free game returns over all paid spins, retriggers counted.</param>
    /// <param name="FreeRate">The chance a paid spin opens the free game.</param>
    /// <param name="FreeSpins">How many free spins one trigger gives, retriggers counted.</param>
    /// <param name="JackpotPart">The pools' seeds, in stakes, at the rate they pop, plus what every paid spin feeds them.</param>
    /// <param name="GrandRate">The chance one spin, paid or free, pops KIM TÀI.</param>
    /// <param name="MajorRate">The chance one spin pops NGÂN LỘC.</param>
    /// <param name="Contribution">What a paid spin feeds the two pools, as a share of the stake.</param>
    private readonly record struct Exact(
        double Lines,
        double Scatter,
        double FreePart,
        double FreeRate,
        double FreeSpins,
        double JackpotPart,
        double GrandRate,
        double MajorRate,
        double Contribution)
    {
        public double Total => Lines + Scatter + FreePart + JackpotPart;
    }

    private static class Reckoning
    {
        private const double FreeScatter = NguLongReels.FreeScatterOf / (double)NguLongReels.PerHundred;

        private const double PaidScatter = NguLongReels.ScatterOf / (double)NguLongReels.PerHundred;

        private const double PaidWild = NguLongReels.WildOf / (double)NguLongReels.PerHundred;

        private const double FreeWild = NguLongReels.FreeWildOf / (double)NguLongReels.PerHundred;

        public static Exact Of(CoinBet bet)
        {
            var freeRate = Trigger(FreeScatter);
            var dragons = NguLongDragons.Plain.Select(FreeGameOf).ToList();
            var paidRate = Trigger(PaidScatter);
            var jackpot = NguLongReels.JackpotOf[bet.BetLevel - 1] / (double)NguLongReels.JackpotIn;
            var grandRate = Math.Pow(jackpot, Reels);
            var majorRate = Math.Pow(jackpot, 4) * (1 - jackpot);

            // A free spin carries the jackpot symbol too (the recorded frames pop the Grand on one), so the seeds are met on every
            // spin a paid one leads to, not only on the paid one itself. Free spins feed no pool: only a paid spin does.
            var spinsAPaid = 1 + (paidRate * FreeSpinsOf());
            var seeds = ((grandRate * NguLongGame.Pools.SeedCoins(JackpotTier.Grand))
                + (majorRate * NguLongGame.Pools.SeedCoins(JackpotTier.Major))) * bet.Coins / (double)bet.TotalBet;
            var contribution = NguLongGame.Pools.Tiers.Sum(NguLongGame.Pools.ContributionBp) / (double)PayRates.Scale;
            return new Exact(
                Lines: LineCoins(NguLongSpin.PaidReelRows, PaidWild, PaidScatter, MeanMultiplier(NguLongReels.Multipliers)) / NguLongSpin.Credits,
                Scatter: ScatterCoins(PaidScatter) / NguLongSpin.Credits,
                FreePart: paidRate * dragons.Average(),
                FreeRate: paidRate,
                FreeSpins: FreeSpinsOf(),
                JackpotPart: (seeds * spinsAPaid) + contribution,
                GrandRate: grandRate,
                MajorRate: majorRate,
                Contribution: contribution);
        }

        /// <summary>What this dragon returns over all paid spins: one free game of it, at the rate a paid spin opens one.</summary>
        public static double FreeShareOf(NguLongDragon dragon) => Trigger(PaidScatter) * FreeGameOf(dragon);

        /// <summary>What one free game of this dragon returns, in stakes, counting the retriggers it leads to.</summary>
        public static double FreeGameOf(NguLongDragon dragon)
        {
            ArgumentNullException.ThrowIfNull(dragon);
            var (bare, slope) = FreeParts();
            var batch = dragon.Spins * (bare + (slope * MeanMultiplier(dragon.Multipliers)));

            // A retrigger grants another dragon's free game, and the player picks again: every dragon is worth the same by design,
            // so what a retrigger is worth is what this one is. Expected retriggers over the batch: its spins times the rate.
            return batch / (1 - (dragon.Spins * Trigger(FreeScatter)));
        }

        /// <summary>How many free spins one trigger gives, retriggers counted, the player picking any of the seven options.</summary>
        private static double FreeSpinsOf()
        {
            var mean = NguLongDragons.Plain.Average(dragon => (double)dragon.Spins);
            return mean / (1 - (mean * Trigger(FreeScatter)));
        }

        /// <summary>What one free spin returns in stakes: a base, and so much for every unit of the multiplier its wild carries.</summary>
        private static (double Bare, double Slope) FreeParts()
        {
            var at1 = LineCoins(FreeReelRows, FreeWild, FreeScatter, 1) / (double)NguLongSpin.Credits;
            var at2 = LineCoins(FreeReelRows, FreeWild, FreeScatter, 2) / (double)NguLongSpin.Credits;
            var slope = at2 - at1;
            return (at1 - slope + (ScatterCoins(FreeScatter) / NguLongSpin.Credits), slope);
        }

        private static double MeanMultiplier(IReadOnlyList<(int Multiplier, int Weight)> weights) =>
            weights.Sum(entry => (double)entry.Multiplier * entry.Weight) / weights.Sum(entry => entry.Weight);

        /// <summary>The chance a run of Scatters from reel 1 is long enough to open the free game.</summary>
        private static double Trigger(double scatter) =>
            Enumerable.Range(NguLongSpin.ScattersForFreeGame, Reels - NguLongSpin.ScattersForFreeGame + 1).Sum(run => RunOf(scatter, run));

        /// <summary>What the Scatter pays over a spin, in coins of the pay table.</summary>
        private static double ScatterCoins(double scatter) =>
            Enumerable.Range(0, Reels + 1).Sum(run => RunOf(scatter, run) * ScatterBets(run) * NguLongSpin.Credits);

        /// <summary>The chance exactly this many reels from reel 1 show the Scatter, each in turn.</summary>
        private static double RunOf(double scatter, int run) =>
            Math.Pow(scatter, run) * (run == Reels ? 1 : 1 - scatter);

        /// <summary>
        /// What the ways pay over one spin, in coins of the pay table, every way a wild took part in paying this multiplier. A reel
        /// shows at most one Scatter and — on reels 2, 3 and 4 — at most one wild, each on a row of its own; the rest of it is drawn
        /// from the paying symbols.
        /// </summary>
        private static double LineCoins(IReadOnlyList<int> reelRows, double wild, double scatter, double multiplier)
        {
            var coins = 0.0;
            double all = NguLongReels.Paying.Total;
            foreach (var (symbol, weight) in NguLongReels.Paying.Weights)
            {
                var share = weight / all;

                // Per reel: the expected count of the symbol (its own cells and the wild, which stands for it); the same restricted
                // to reels that show no cell of the symbol itself; the same restricted to reels with no wild; and the chance a reel
                // breaks the run, which only a reel with neither can.
                var counts = new double[Reels];
                var wildOnly = new double[Reels];
                var noWild = new double[Reels];
                var breaks = new double[Reels];
                for (var reel = 0; reel < Reels; reel++)
                {
                    var wildHere = WildReels.Contains(reel) ? wild : 0;
                    foreach (var (chance, rows, holdsWild) in States(reelRows[reel], wildHere, scatter))
                    {
                        counts[reel] += chance * ((rows * share) + holdsWild);
                        wildOnly[reel] += chance * holdsWild * Math.Pow(1 - share, rows);
                        if (holdsWild == 0)
                        {
                            noWild[reel] += chance * rows * share;
                            breaks[reel] += chance * Math.Pow(1 - share, rows);
                        }
                    }
                }

                for (var run = 2; run <= Reels; run++)
                {
                    var pay = Table.PayOf(symbol, run);
                    if (pay == 0)
                    {
                        continue;
                    }

                    double ways = 1, onlyWilds = 1, noWilds = 1;
                    for (var reel = 0; reel < run; reel++)
                    {
                        ways *= counts[reel];
                        onlyWilds *= wildOnly[reel];
                        noWilds *= noWild[reel];
                    }

                    // The run must end where it ends: the next reel shows neither the symbol nor the wild.
                    var ends = run == Reels ? 1 : breaks[run];

                    // Of the ways that pay, those that took no wild pay once; the rest pay the multiplier.
                    coins += pay * ends * (((ways - onlyWilds - noWilds) * multiplier) + noWilds);
                }
            }

            return coins;
        }

        /// <summary>What one reel may show: the chance of it, how many of its rows are left to the paying symbols, and whether it holds the wild.</summary>
        private static IEnumerable<(double Chance, int Rows, int HoldsWild)> States(int rows, double wild, double scatter)
        {
            for (var holdsWild = 0; holdsWild <= 1; holdsWild++)
            {
                for (var holdsScatter = 0; holdsScatter <= 1; holdsScatter++)
                {
                    var chance = (holdsWild == 1 ? wild : 1 - wild) * (holdsScatter == 1 ? scatter : 1 - scatter);
                    if (chance > 0)
                    {
                        yield return (chance, rows - holdsWild - holdsScatter, holdsWild);
                    }
                }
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
