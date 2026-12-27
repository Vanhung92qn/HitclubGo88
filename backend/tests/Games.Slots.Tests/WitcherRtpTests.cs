using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.Witcher;
using static Games.Slots.Witcher.WitcherSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// The Witcher's return (docs/cong/go88/THIET-KE-SLOT-WITCHER.md §4: 94–96 % with the jackpot), two ways. Exactly: every cell is
/// drawn on its own, so a symbol's ways are a product over the reels of expected counts, and a run of exactly L reels is that
/// product times the chance the next reel shows none — a symbol is never carried by wilds alone, because reel 2 holds no wild in
/// the paid game and none but the symbol itself in the free game. The free game is an exact chain over (multiplier, marks of the
/// bar) across its eight spins, and the jackpot is the chance of the twin swords on all five reels at the pool's seed, plus the
/// one per cent of every paid spin that feeds it. The version keeps ONE pool, of bet level 1 (WitcherGame.PoolLevel), so that seed
/// is the same number of coins whatever a spin stakes: the jackpot's share of the bet is largest at the cheapest level and smallest
/// at the dearest, and the band holds at both ends. And by simulation of the real draws, each paid spin played with whatever it
/// opens. WITCHER_RTP_SPINS sets the paid spins for a longer run; SLOTS_RTP_REPORT names a file for the numbers.
/// </summary>
public sealed class WitcherRtpTests
{
    private const int DefaultSpins = 2_000_000;

    private static int Spins => int.TryParse(Environment.GetEnvironmentVariable("WITCHER_RTP_SPINS"), out var spins) ? spins : DefaultSpins;

    /// <param name="betId">The bet staked: the cheapest, "10", and the dearest, "50".</param>
    /// <param name="jackpotPart">What the one pool returns at that bet, its 1 % feed counted in.</param>
    /// <param name="total">The whole return at that bet.</param>
    [Theory]
    [InlineData("10", 0.0118, 0.9512)]
    [InlineData("50", 0.0100, 0.9494)]
    public void The_return_reckoned_exactly_is_the_approved_rate(string betId, double jackpotPart, double total)
    {
        var bet = WitcherGame.Ladder.Of(betId)!.Value;
        var exact = Reckoning.Of(bet);
        Report(
            "Witcher exact, bet " + betId,
            string.Format(
                CultureInfo.InvariantCulture,
                "total {0:P4}: lines {1:P4}, free game {2:P4} (1 in {3:N0} paid spins, worth {4:N2} × the bet), jackpot {5:P4} (1 in {6:N0}), fed to the pool {7:P2}",
                exact.Total,
                exact.Lines,
                exact.FreePart,
                1 / exact.FreeRate,
                exact.FreeRound,
                exact.JackpotPart,
                1 / exact.JackpotRate,
                exact.Contribution));

        // Pinned: a weight, a pay or a chance that moves shows up here before it shows up in the band.
        Assert.Equal(0.6403, exact.Lines, 4);
        Assert.Equal(0.2991, exact.FreePart, 4);
        Assert.Equal(jackpotPart, exact.JackpotPart, 4);
        Assert.Equal(total, exact.Total, 4);

        // The band the lane was given: 94–96 %, the jackpot counted in — at both ends of the ladder.
        Assert.InRange(exact.Total, 0.94, 0.96);
        Assert.Equal(0.01, exact.Contribution, 10);
    }

    [Fact]
    public void A_simulation_of_the_real_draws_meets_the_exact_return()
    {
        var bet = WitcherGame.Ladder.Of("50")!.Value;
        double total = bet.TotalBet;
        var random = new Xoshiro(9_985_620);
        var spins = Spins;
        var lines = new Moments();
        var whole = new Moments();
        long triggers = 0;
        long freeSpins = 0;
        long pops = 0;
        double freeWon = 0;
        for (var paid = 0; paid < spins; paid++)
        {
            var spin = WitcherSpin.Draw(random);
            double plain = bet.Pay(spin.WonCoins);
            pops += spin.PopsJackpot ? 1 : 0;
            double free = 0;
            if (spin.OpensFreeGame)
            {
                triggers++;
                var multiplier = WitcherFreeSpin.FirstMultiplier;
                var bar = 0;
                for (var left = WitcherSpin.FreeSpins - 1; left >= 0; left--)
                {
                    var played = WitcherFreeSpin.Draw(random, multiplier, bar, left);
                    freeSpins++;
                    free += bet.Pay(played.WonCoins);
                    multiplier = played.MultiplierAfter;
                    bar = played.BarAfter;
                }
            }

            freeWon += free / total;
            lines.Add(plain / total);
            whole.Add((plain + free) / total);
        }

        var exact = Reckoning.Of(bet);
        Report(
            string.Create(CultureInfo.InvariantCulture, $"Witcher simulated, {spins:N0} paid spins"),
            string.Format(
                CultureInfo.InvariantCulture,
                "lines {0:P4} ± {1:P4} (exact {2:P4}); with the free game {3:P4} ± {4:P4} (exact {5:P4}); free {6:P4} (exact {7:P4}), 1 in {8:N0} (exact {9:N0}), {10:N2} spins a trigger; the swords on all five {11:N0} times (exact 1 in {12:N0})",
                lines.Mean,
                lines.Deviation,
                exact.Lines,
                whole.Mean,
                whole.Deviation,
                exact.Lines + exact.FreePart,
                freeWon / spins,
                exact.FreePart,
                spins / (double)Math.Max(1, triggers),
                1 / exact.FreeRate,
                freeSpins / (double)Math.Max(1, triggers),
                pops,
                1 / exact.JackpotRate));

        // Five deviations: a seeded run does not wander, but a table, a reading or a draw that changed does.
        Assert.InRange(lines.Mean, exact.Lines - (5 * lines.Deviation) - 0.0002, exact.Lines + (5 * lines.Deviation) + 0.0002);
        Assert.InRange(
            whole.Mean,
            exact.Lines + exact.FreePart - (5 * whole.Deviation) - 0.002,
            exact.Lines + exact.FreePart + (5 * whole.Deviation) + 0.002);
        AssertRate(triggers, spins, exact.FreeRate);
        Assert.Equal(WitcherSpin.FreeSpins * triggers, freeSpins);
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
            lock (typeof(WitcherRtpTests))
            {
                File.AppendAllText(file, line + Environment.NewLine);
            }
        }
    }

    /// <param name="Lines">What the paid spins' ways return, as a share of the bet.</param>
    /// <param name="FreePart">What the free game returns over all paid spins.</param>
    /// <param name="FreeRound">What one free game returns, in bets.</param>
    /// <param name="FreeRate">The chance a paid spin opens the free game.</param>
    /// <param name="JackpotPart">The one pool's seed, in bets of the level staked, at the rate it pops, plus what every paid spin feeds it.</param>
    /// <param name="JackpotRate">The chance a paid spin pops the jackpot.</param>
    /// <param name="Contribution">What a paid spin feeds the pool, as a share of the bet.</param>
    private readonly record struct Exact(
        double Lines, double FreePart, double FreeRound, double FreeRate, double JackpotPart, double JackpotRate, double Contribution)
    {
        public double Total => Lines + FreePart + JackpotPart;
    }

    private static class Reckoning
    {
        private const int Coins = 20;

        private static readonly double Geralt = 1.0 / WitcherReels.GeraltIn;

        private static readonly double Scatter = (double)WitcherReels.ScatterOf / WitcherReels.ScatterIn;

        private static readonly double Magic = (double)WitcherReels.MagicOf / WitcherReels.MagicIn;

        /// <param name="bet">What the spin stakes: the one pool's seed is a fixed number of coins of bet level 1, so what it is
        /// worth in bets falls as the bet rises (WitcherGame.PoolOwner).</param>
        public static Exact Of(CoinBet bet)
        {
            var jackpotRate = (1 - Geralt) / Math.Pow(WitcherReels.SwordsIn, WitcherSpin.SwordsForJackpot);
            var contribution = WitcherGame.Pools.ContributionBp(JackpotTier.Grand) / (double)PayRates.Scale;
            var freeRound = FreeGame();
            var freeRate = Math.Pow(Scatter, WitcherSpin.ScattersForFreeGame);
            var seed = WitcherGame.Pools.Seed(JackpotTier.Grand, WitcherGame.PoolOwner) / (double)bet.TotalBet;
            return new Exact(
                Lines: Paid() / Coins,
                FreePart: freeRate * freeRound,
                FreeRound: freeRound,
                FreeRate: freeRate,
                JackpotPart: (jackpotRate * seed) + contribution,
                JackpotRate: jackpotRate,
                Contribution: contribution);
        }

        /// <summary>What a paid spin's ways pay, in coins.</summary>
        private static double Paid()
        {
            var coins = 0.0;
            foreach (var (symbol, share) in Shares())
            {
                // Reel 1 is Geralt's whole or three draws; reels 2 to 4 give one of their three cells to a Scatter now and then.
                var first = Rows * (Geralt + ((1 - Geralt) * share));
                var middle = share * (Rows - Scatter);
                var blankMiddle = (Scatter * Math.Pow(1 - share, Rows - 1)) + ((1 - Scatter) * Math.Pow(1 - share, Rows));
                var last = Rows * share;
                var blankLast = Math.Pow(1 - share, Rows);
                coins += (Table.PayOf(symbol, 3) * first * middle * middle * blankMiddle)
                    + (Table.PayOf(symbol, 4) * first * middle * middle * middle * blankLast)
                    + (Table.PayOf(symbol, 5) * first * middle * middle * middle * last);
            }

            return coins;
        }

        /// <summary>What one free spin's ways pay at this multiplier, in coins.</summary>
        private static double Free(int multiplier)
        {
            var coins = 0.0;
            foreach (var (symbol, share) in Shares())
            {
                // Reels 1 and 5 hold the multiplying wild; reel 3 is Geralt's whole, so it never breaks a run.
                var edge = Rows * (((1 - Magic) * share) + (multiplier * Magic));
                var blankEdge = Math.Pow(1 - Magic - ((1 - Magic) * share), Rows);
                var inner = Rows * share;
                var blankInner = Math.Pow(1 - share, Rows);
                coins += (Table.PayOf(symbol, 3) * edge * inner * Rows * blankInner)
                    + (Table.PayOf(symbol, 4) * edge * inner * Rows * inner * blankEdge)
                    + (Table.PayOf(symbol, 5) * edge * inner * Rows * inner * edge);
            }

            return coins;
        }

        /// <summary>What a whole free game returns, in bets: a chain over the multiplier and the marks of the bar.</summary>
        private static double FreeGame()
        {
            // Six cells can hold the multiplying wild, each on its own.
            var landed = new double[(2 * Rows) + 1];
            for (var count = 0; count < landed.Length; count++)
            {
                landed[count] = Choose(2 * Rows, count) * Math.Pow(Magic, count) * Math.Pow(1 - Magic, (2 * Rows) - count);
            }

            var state = new Dictionary<(int Multiplier, int Bar), double> { [(WitcherFreeSpin.FirstMultiplier, 0)] = 1 };
            var coins = 0.0;
            for (var spin = 0; spin < WitcherSpin.FreeSpins; spin++)
            {
                var next = new Dictionary<(int Multiplier, int Bar), double>();
                foreach (var ((multiplier, bar), chance) in state)
                {
                    coins += chance * Free(multiplier);
                    for (var count = 0; count < landed.Length; count++)
                    {
                        var marks = bar + count;
                        var after = multiplier;
                        while (marks >= WitcherFreeSpin.BarMarks)
                        {
                            marks -= WitcherFreeSpin.BarMarks;
                            after++;
                        }

                        next[(after, marks)] = next.GetValueOrDefault((after, marks)) + (chance * landed[count]);
                    }
                }

                state = next;
            }

            return coins / Coins;
        }

        private static IEnumerable<(short Symbol, double Share)> Shares()
        {
            double total = WitcherReels.Paying.Total;
            foreach (var (symbol, weight) in WitcherReels.Paying.Weights)
            {
                yield return (symbol, weight / total);
            }
        }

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
