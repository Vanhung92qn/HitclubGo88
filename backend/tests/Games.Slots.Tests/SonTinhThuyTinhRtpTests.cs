using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.SonTinhThuyTinh;
using static Games.Slots.SonTinhThuyTinh.SonTinhThuyTinhSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// The return of Sơn Tinh Thuỷ Tinh (docs/cong/go88/THIET-KE-SLOT-SON-TINH-THUY-TINH.md §4: 95 % with the jackpot, half a point
/// either way), two ways.
/// <para>
/// Exactly: every cell is drawn on its own, so a line's best reading is always the first cell that is not a Wild — every other
/// symbol's run breaks there without a cell of its own — and the line is a sum over (that cell, its symbol, where the run ends).
/// All twenty lines read alike, because the cells of a reel are drawn alike, so the board is twenty times one line. The Scatters
/// and the Bonuses are counted over the whole grid by convolution; the free spins are a chain, each of them able to give more of
/// its own; and the jackpot is the chance of five Wilds on one of the twenty lines, at the seed of the pool. The seed is a number
/// of COINS, so the return is the same at every bet level.
/// </para>
/// <para>And by simulation of the real draws, each paid spin played out with everything it opens. STTT_RTP_SPINS sets the paid
/// spins for a longer run; SLOTS_RTP_REPORT names a file for the numbers.</para>
/// </summary>
public sealed class SonTinhThuyTinhRtpTests
{
    private const int DefaultSpins = 1_000_000;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("STTT_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    [Fact]
    public void The_return_reckoned_exactly_is_the_approved_rate()
    {
        var exact = Reckoning.Of();
        Report(
            "Son Tinh Thuy Tinh exact",
            string.Format(
                CultureInfo.InvariantCulture,
                "total {0:P4}: lines {1:P4}, scatters {2:P4}, mini game {3:P4} (1 in {4:N1}), free spins {5:N4} a paid spin (1 in {6:N1}, {7:N3} a trigger), jackpot {8:P4} (1 in {9:N0}), fed to the pool {10:P2}",
                exact.Total,
                exact.Lines,
                exact.Scatter,
                exact.Mini,
                1 / exact.BonusRate,
                exact.FreeSpins,
                1 / exact.FreeRate,
                exact.FreeGiven,
                exact.JackpotPart,
                1 / exact.PopRate,
                exact.Contribution));

        // Pinned: a weight, a pay or a chance that moves shows up here before it shows up in the band.
        Assert.Equal(0.6629, exact.Lines, 4);
        Assert.Equal(0.0229, exact.Scatter, 4);
        Assert.Equal(0.1986, exact.Mini, 4);
        Assert.Equal(0.0152, exact.JackpotPart, 4);
        Assert.Equal(0.0580, exact.FreeSpins, 4);
        Assert.Equal(0.9510, exact.Total, 4);

        // The band the lane was given: 95 %, the jackpot counted in, half a point either way.
        Assert.InRange(exact.Total, 0.945, 0.955);
        Assert.Equal(0.01, exact.Contribution, 10);

        // The same at every bet level, because the pool's seed is a number of coins and so is everything else.
        foreach (var bet in SonTinhThuyTinhGame.Ladder.All)
        {
            Assert.Equal(
                exact.JackpotPart,
                (exact.PopRate * (1 + exact.FreeSpins) * SonTinhThuyTinhGame.Pools.Seed(JackpotTier.Grand, bet) / bet.TotalBet) + exact.Contribution,
                12);
        }
    }

    [Fact]
    public void A_simulation_of_the_real_draws_meets_the_exact_return()
    {
        var random = new Xoshiro(9_999_625);
        var spins = Spins;
        var paid = new Moments();
        var whole = new Moments();
        long triggers = 0;
        long freeSpins = 0;
        long minis = 0;
        long pops = 0;
        for (var at = 0; at < spins; at++)
        {
            var spin = SonTinhThuyTinhSpin.Draw(random);
            double own = spin.WonCoins;
            pops += spin.PopsJackpot ? 1 : 0;
            var extra = 0.0;
            if (spin.OpensMiniGame)
            {
                minis++;
                extra += MiniGame(random);
            }

            var left = spin.FreeSpins;
            if (left > 0)
            {
                triggers++;
            }

            while (left > 0)
            {
                left--;
                var free = SonTinhThuyTinhSpin.Draw(random);
                freeSpins++;
                extra += free.WonCoins;
                pops += free.PopsJackpot ? 1 : 0;
                left += free.FreeSpins;
                if (free.OpensMiniGame)
                {
                    minis++;
                    extra += MiniGame(random);
                }
            }

            paid.Add(own / Lines);
            whole.Add((own + extra) / Lines);
        }

        var exact = Reckoning.Of();
        var board = exact.Lines + exact.Scatter + exact.Mini;
        Report(
            string.Create(CultureInfo.InvariantCulture, $"Son Tinh Thuy Tinh simulated, {spins:N0} paid spins"),
            string.Format(
                CultureInfo.InvariantCulture,
                "the paid spin alone {0:P4} ± {1:P4}; with what it opens {2:P4} ± {3:P4} (exact {4:P4}); free game 1 in {5:N1} (exact {6:N1}), {7:N3} spins a trigger with its retriggers (exact {8:N3}); mini game 1 in {9:N1} (exact {10:N1}); five Wilds on a line {11:N0} times in {12:N0} spins (exact 1 in {13:N0})",
                paid.Mean,
                paid.Deviation,
                whole.Mean,
                whole.Deviation,
                board * (1 + exact.FreeSpins),
                spins / (double)Math.Max(1, triggers),
                1 / exact.FreeRate,
                freeSpins / (double)Math.Max(1, triggers),
                exact.FreeSpins / exact.FreeRate,
                (spins + freeSpins) / (double)Math.Max(1, minis),
                1 / exact.BonusRate,
                pops,
                spins + freeSpins,
                1 / exact.PopRate));

        // Five deviations: a seeded run does not wander, but a table, a reading or a draw that changed does.
        Assert.InRange(whole.Mean, (board * (1 + exact.FreeSpins)) - (5 * whole.Deviation) - 0.002, (board * (1 + exact.FreeSpins)) + (5 * whole.Deviation) + 0.002);
        AssertRate(triggers, spins, exact.FreeRate);
        AssertRate(minis, spins + freeSpins, exact.BonusRate);
        AssertRate(pops, spins + freeSpins, exact.PopRate);
    }

    /// <summary>
    /// The hand-rolled loop above and the session machine itself draw the same thing in the same order: what the machine books
    /// over a short run is to the coin what the loop reckons, so the figures above measure the game that is played.
    /// </summary>
    [Fact]
    public void The_session_machine_pays_what_the_simulation_reckons()
    {
        const int Rounds = 20_000;
        var game = new SonTinhThuyTinhGame();
        var bet = SonTinhThuyTinhGame.Ladder.Of("60")!.Value;
        var seed = SonTinhThuyTinhGame.Pools.Seed(JackpotTier.Grand, bet);

        var byLoop = 0L;
        var loose = new Xoshiro(625_9999);
        for (var at = 0; at < Rounds; at++)
        {
            var spin = SonTinhThuyTinhSpin.Draw(loose);
            byLoop += bet.Pay(spin.WonCoins) + (spin.PopsJackpot ? seed : 0);
            if (spin.OpensMiniGame)
            {
                byLoop += bet.Pay(MiniGame(loose));
            }

            for (var left = spin.FreeSpins; left > 0;)
            {
                left--;
                var free = SonTinhThuyTinhSpin.Draw(loose);
                byLoop += bet.Pay(free.WonCoins) + (free.PopsJackpot ? seed : 0);
                left += free.FreeSpins;
                if (free.OpensMiniGame)
                {
                    byLoop += bet.Pay(MiniGame(loose));
                }
            }
        }

        var byMachine = 0L;
        var machine = new Xoshiro(625_9999);
        for (var at = 0; at < Rounds; at++)
        {
            var step = game.Spin(bet, Cc30SlotLevers.None, machine);
            byMachine += step.Won + (step.Pop is null ? 0 : seed);
            while (step.Next is { } next)
            {
                var argument = 0;
                if (next == PlayCommand.MiniGame)
                {
                    var revealed = SonTinhThuyTinhGame.Read(step.State).Session.Revealed;
                    while (revealed[argument] != 0)
                    {
                        argument++;
                    }
                }

                step = game.Advance(step.State, next, argument, machine)!;
                byMachine += step.Won + (step.Pop is null ? 0 : seed);
            }
        }

        Assert.Equal(byLoop, byMachine);
        Assert.True(byLoop > 0);
    }

    /// <summary>What one mini game pays, in coins: three of the fifteen chests, which is three of a shuffled board.</summary>
    private static long MiniGame(IRandomSource random)
    {
        var boxes = SonTinhThuyTinhReels.DrawBoxes(random);
        var coins = 0L;
        for (var pick = 0; pick < SonTinhThuyTinhMiniGame.Picks; pick++)
        {
            coins += boxes[pick];
        }

        return coins;
    }

    private static void AssertRate(long count, long trials, double rate)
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
            lock (typeof(SonTinhThuyTinhRtpTests))
            {
                File.AppendAllText(file, line + Environment.NewLine);
            }
        }
    }

    /// <param name="Lines">What the twenty lines of a paid spin return, as a share of the bet.</param>
    /// <param name="Scatter">What the Scatters of a paid spin pay, as a share of the bet.</param>
    /// <param name="Mini">What the mini game returns over all paid spins.</param>
    /// <param name="FreeSpins">How many free spins a paid spin plays, retriggers counted.</param>
    /// <param name="FreeRate">The chance a spin opens the free game.</param>
    /// <param name="FreeGiven">How many free spins one trigger gives.</param>
    /// <param name="BonusRate">The chance a spin opens the mini game.</param>
    /// <param name="JackpotPart">The pool's seed at the rate it pops, over paid and free spins, plus what every paid spin feeds it.</param>
    /// <param name="PopRate">The chance a spin shows five Wilds on one of the twenty lines.</param>
    /// <param name="Contribution">What a paid spin feeds the pool, as a share of the bet.</param>
    private readonly record struct Exact(
        double Lines,
        double Scatter,
        double Mini,
        double FreeSpins,
        double FreeRate,
        double FreeGiven,
        double BonusRate,
        double JackpotPart,
        double PopRate,
        double Contribution)
    {
        public double Total => ((Lines + Scatter + Mini) * (1 + FreeSpins)) + JackpotPart;
    }

    private static class Reckoning
    {
        public static Exact Of()
        {
            var side = Share(SonTinhThuyTinhReels.Side);
            var bag = Share(SonTinhThuyTinhReels.Middle);
            var big = 1.0 / SonTinhThuyTinhReels.BigWildIn;
            var middle = new double[bag.Length];
            for (var symbol = 0; symbol < bag.Length; symbol++)
            {
                middle[symbol] = (1 - big) * bag[symbol];
            }

            middle[Wild] = big;
            double[][] reels = [side, middle, side, middle, side];

            var scatters = Anywhere(Scatter, side, bag, big);
            var bonuses = Anywhere(Bonus, side, bag, big);
            var freeRate = 0.0;
            var freeGiven = 0.0;
            var scatterPay = 0.0;
            for (var count = ScatterForPay; count < scatters.Length; count++)
            {
                scatterPay += scatters[count] * ScatterPay(count);
                freeRate += scatters[count];
                freeGiven += scatters[count] * ScatterFreeSpins(count);
            }

            freeGiven /= freeRate;
            var bonusRate = 0.0;
            for (var count = SonTinhThuyTinhSpin.BonusesForMiniGame; count < bonuses.Length; count++)
            {
                bonusRate += bonuses[count];
            }

            // Every one of the twenty lines takes one row on reels 1 and 5 and any row on reel 3, and the nine pairs they take
            // are all nine: so a line of five Wilds is both big Wilds, one row Wild on reel 1 and reel 5 at once, and a Wild
            // anywhere on reel 3.
            var wild = side[Wild];
            var popRate = big * big
                * (1 - Math.Pow(1 - (wild * wild), Rows))
                * (1 - Math.Pow(1 - wild, Rows));

            // Each free spin gives as much again as a paid spin does, so the spins played settle at g / (1 - g).
            var growth = freeRate * freeGiven;
            var freeSpins = growth / (1 - growth);
            var seed = SonTinhThuyTinhGame.Pools.SeedCoins(JackpotTier.Grand) / (double)Lines;
            var contribution = SonTinhThuyTinhGame.Pools.ContributionBp(JackpotTier.Grand) / (double)PayRates.Scale;
            return new Exact(
                Lines: Line(reels) * SonTinhThuyTinhSymbols.Lines / Lines,
                Scatter: scatterPay / Lines,
                Mini: bonusRate * MiniCoins / Lines,
                FreeSpins: freeSpins,
                FreeRate: freeRate,
                FreeGiven: freeGiven,
                BonusRate: bonusRate,
                JackpotPart: (popRate * (1 + freeSpins) * seed) + contribution,
                PopRate: popRate,
                Contribution: contribution);
        }

        /// <summary>A spin stakes one coin on each of the twenty lines, so a coin is a twentieth of the bet.</summary>
        private const int Lines = SonTinhThuyTinhSymbols.Lines;

        private const int ScatterForPay = SonTinhThuyTinhSpin.ScattersForFreeGame;

        /// <summary>What one mini game pays, in coins: three chests of a board of fifteen.</summary>
        private static readonly double MiniCoins =
            SonTinhThuyTinhMiniGame.Picks * SonTinhThuyTinhMiniGame.Values.Average();

        private static double[] Share(WeightedSymbols bag)
        {
            var share = new double[Bonus + 1];
            double total = bag.Total;
            foreach (var (symbol, weight) in bag.Weights)
            {
                share[symbol] = weight / total;
            }

            return share;
        }

        /// <summary>What one line pays, in coins.</summary>
        private static double Line(double[][] reels)
        {
            var coins = 0.0;
            for (var first = 0; first < Reels; first++)
            {
                // Every cell before the first non-Wild one is a Wild.
                var lead = 1.0;
                for (var reel = 0; reel < first; reel++)
                {
                    lead *= reels[reel][Wild];
                }

                if (lead == 0)
                {
                    continue;
                }

                foreach (var symbol in Paying)
                {
                    var starts = lead * reels[first][symbol];
                    if (starts == 0)
                    {
                        continue;
                    }

                    var runs = 1.0;
                    for (var ends = first + 1; ends <= Reels; ends++)
                    {
                        // The run covers the cells before `ends`; it stops there because that cell is neither the symbol nor a Wild.
                        var stops = ends == Reels ? 1 : 1 - (reels[ends][symbol] + reels[ends][Wild]);
                        var pay = Multiples[symbol][ends];
                        if (pay > 0 && stops > 0)
                        {
                            coins += starts * runs * stops * pay;
                        }

                        if (ends < Reels)
                        {
                            runs *= reels[ends][symbol] + reels[ends][Wild];
                        }
                    }
                }
            }

            return coins;
        }

        /// <summary>The chance of so many of the symbol over the whole grid, 0 to fifteen.</summary>
        private static double[] Anywhere(short symbol, double[] side, double[] bag, double big)
        {
            var chances = new double[Cells + 1];
            chances[0] = 1;
            double[] onSide = [.. Enumerable.Range(0, Rows + 1).Select(count => Binomial(count, side[symbol]))];
            double[] onMiddle =
            [
                big + ((1 - big) * Binomial(0, bag[symbol])),
                .. Enumerable.Range(1, Rows).Select(count => (1 - big) * Binomial(count, bag[symbol])),
            ];
            for (var reel = 0; reel < Reels; reel++)
            {
                var reelChances = SonTinhThuyTinhReels.IsBigWildReel(reel) ? onMiddle : onSide;
                var next = new double[chances.Length];
                for (var had = 0; had < chances.Length; had++)
                {
                    if (chances[had] == 0)
                    {
                        continue;
                    }

                    for (var more = 0; more < reelChances.Length; more++)
                    {
                        next[had + more] += chances[had] * reelChances[more];
                    }
                }

                chances = next;
            }

            return chances;
        }

        /// <summary>So many of the symbol on one reel of three cells, each drawn on its own.</summary>
        private static double Binomial(int count, double share) =>
            Choose(Rows, count) * Math.Pow(share, count) * Math.Pow(1 - share, Rows - count);

        private static double Choose(int of, int take)
        {
            var value = 1.0;
            for (var at = 0; at < take; at++)
            {
                value = value * (of - at) / (at + 1);
            }

            return value;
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
